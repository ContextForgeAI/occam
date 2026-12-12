using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OccamMcp.Core.Workers;

/// <summary>Long-lived Node HTTP extract worker — amortizes process startup across requests.</summary>
public static class HttpDaemonHost
{
    private static readonly long ProcessEpoch = Stopwatch.GetTimestamp();
    private static readonly object Gate = new();
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromSeconds(15);
    private static Process? _daemonProcess;
    private static Timer? _idleTimer;
    private static long _lastActivityUtcTicks = DateTime.UtcNow.Ticks;
    private static bool _shutdownHooked;
    private static volatile bool _lastReadyReceived;
    private static volatile bool _lastAddrInUseReceived;
    private static int _externalDaemonPort;
    private static int _spawnCount;

    internal static bool ForceInitialProbeMissForTests { get; set; }
    internal static int SpawnCountForTests => Volatile.Read(ref _spawnCount);
    internal static bool HasOwnedProcessForTests
    {
        get { lock (Gate) { return _daemonProcess is { HasExited: false }; } }
    }

    internal static void ResetStateForTests()
    {
        lock (Gate)
        {
            NodeWorkerLifecycle.TerminateAndDispose(_daemonProcess);
            _daemonProcess = null;
            _lastReadyReceived = false;
            _lastAddrInUseReceived = false;
            _externalDaemonPort = 0;
            Volatile.Write(ref _spawnCount, 0);
            ForceInitialProbeMissForTests = false;
        }
    }

    internal static bool TimingsEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("OCCAM_TIMINGS")?.Trim(), "1", StringComparison.Ordinal);

    internal static double SinceEpochMs() =>
        Math.Round(Stopwatch.GetElapsedTime(ProcessEpoch).TotalMilliseconds, 1);

    internal static void LogTiming(string evt, string? detail = null)
    {
        if (!TimingsEnabled)
        {
            return;
        }

        Console.Error.WriteLine(detail is null
            ? $"[occam.daemon.timing] t={SinceEpochMs()}ms event={evt}"
            : $"[occam.daemon.timing] t={SinceEpochMs()}ms event={evt} {detail}");
    }

    public static bool IsEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("OCCAM_HTTP_DAEMON"), "0", StringComparison.Ordinal);

    public static int Port =>
        int.TryParse(Environment.GetEnvironmentVariable("OCCAM_HTTP_DAEMON_PORT"), out var port) && port > 0
            ? port
            : 39_218;

    public static int IdleTtlMs =>
        int.TryParse(Environment.GetEnvironmentVariable("OCCAM_HTTP_DAEMON_IDLE_TTL_MS"), out var ttlMs) && ttlMs >= 0
            ? ttlMs
            : 120_000;

    public static bool TryEnsureRunning(WorkerPaths paths, string caller = "extract")
    {
        if (!IsEnabled)
        {
            return false;
        }

        var script = ResolveDaemonScript(paths);
        if (script is null)
        {
            return false;
        }

        EnsureShutdownHook();
        EnsureIdleMonitor();
        var enterTs = Stopwatch.GetTimestamp();
        LogTiming("try_ensure_enter", $"caller={caller} port={Port}");
        lock (Gate)
        {
            var lockWaitMs = Math.Round(Stopwatch.GetElapsedTime(enterTs).TotalMilliseconds, 1);
            LogTiming("try_ensure_lock_acquired", $"caller={caller} lock_wait_ms={lockWaitMs}");
            if (_daemonProcess is { HasExited: false } && _lastReadyReceived)
            {
                MarkActivityUnsafe();
                LogTiming("try_ensure_owned_ready", $"caller={caller} pid={_daemonProcess.Id}");
                return true;
            }

            if (_externalDaemonPort == Port)
            {
                if (HttpDaemonClient.IsHealthy(Port, "external_reuse", timeoutMs: 1500))
                {
                    MarkActivityUnsafe();
                    LogTiming("try_ensure_external_reused", $"caller={caller} port={Port}");
                    return true;
                }

                _externalDaemonPort = 0;
            }

            var h0 = Stopwatch.GetTimestamp();
            if (!ForceInitialProbeMissForTests
                && HttpDaemonClient.IsPortOpenFast(Port, timeoutMs: 60)
                && HttpDaemonClient.IsHealthy(Port, "initial_check", timeoutMs: 500))
            {
                _externalDaemonPort = Port;
                LogTiming("try_ensure_already_healthy", $"caller={caller} check_ms={Math.Round(Stopwatch.GetElapsedTime(h0).TotalMilliseconds, 1)}");
                MarkActivityUnsafe();
                return true;
            }
            LogTiming("try_ensure_initial_unhealthy", $"caller={caller} check_ms={Math.Round(Stopwatch.GetElapsedTime(h0).TotalMilliseconds, 1)}");

            if (_daemonProcess is { HasExited: true })
            {
                NodeWorkerLifecycle.TerminateAndDispose(_daemonProcess);
                _daemonProcess = null;
                _lastReadyReceived = false;
            }

            if (_daemonProcess is { HasExited: false })
            {
                var w0 = Stopwatch.GetTimestamp();
                var healthy = WaitForHealthy(_daemonProcess, TimeSpan.FromSeconds(8));
                LogTiming("try_ensure_existing_wait_done", $"caller={caller} healthy={healthy} wait_ms={Math.Round(Stopwatch.GetElapsedTime(w0).TotalMilliseconds, 1)}");
                if (healthy)
                {
                    MarkActivityUnsafe();
                }

                return healthy;
            }

            var psi = new ProcessStartInfo
            {
                FileName = NodeRuntime.ResolveExecutable(),
                Arguments = NodeLaunchArguments.Build(browser: false, $"\"{script}\"", $"--port={Port}"),
                // stdout is captured + drained (must not corrupt the host's MCP stdout); stderr is inherited so
                // the daemon's diagnostics flow to the host's stderr instead of a never-read pipe that deadlocks.
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            EgressProxyConfig.ApplyTo(psi);

            var p0 = Stopwatch.GetTimestamp();
            _lastReadyReceived = false;
            _lastAddrInUseReceived = false;
            Interlocked.Increment(ref _spawnCount);
            _daemonProcess = WorkerProcessGroup.Start(psi);
            var readySignal = new ManualResetEventSlim(false);
            DrainStdoutAndSignalReady(_daemonProcess, readySignal);
            var procStartMs = Math.Round(Stopwatch.GetElapsedTime(p0).TotalMilliseconds, 1);
            LogTiming("try_ensure_proc_started", $"caller={caller} pid={_daemonProcess?.Id} proc_start_ms={procStartMs}");

            var w1 = Stopwatch.GetTimestamp();
            var started = _daemonProcess is not null && WaitForStartedProcessHealthy(_daemonProcess, readySignal, TimeSpan.FromSeconds(12));
            LogTiming("try_ensure_wait_done", $"caller={caller} started={started} wait_ms={Math.Round(Stopwatch.GetElapsedTime(w1).TotalMilliseconds, 1)} total_ms={Math.Round(Stopwatch.GetElapsedTime(enterTs).TotalMilliseconds, 1)}");
            if (started)
            {
                MarkActivityUnsafe();
            }

            return started;
        }
    }

    public static void MarkActivity()
    {
        lock (Gate)
        {
            MarkActivityUnsafe();
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            NodeWorkerLifecycle.TerminateAndDispose(_daemonProcess);
            _daemonProcess = null;
            _lastReadyReceived = false;
        }
    }

    private static void EnsureShutdownHook()
    {
        if (_shutdownHooked)
        {
            return;
        }

        _shutdownHooked = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
    }

    private static void EnsureIdleMonitor()
    {
        if (_idleTimer is not null)
        {
            return;
        }

        lock (Gate)
        {
            _idleTimer ??= new Timer(_ => OnIdleTimerTick(), null, IdlePollInterval, IdlePollInterval);
        }
    }

    private static void OnIdleTimerTick()
    {
        lock (Gate)
        {
            if (_daemonProcess is not { HasExited: false })
            {
                return;
            }

            var ttlMs = IdleTtlMs;
            if (ttlMs <= 0)
            {
                return;
            }

            var idleMs = (DateTime.UtcNow.Ticks - _lastActivityUtcTicks) / TimeSpan.TicksPerMillisecond;
            if (idleMs < ttlMs)
            {
                return;
            }

            NodeWorkerLifecycle.TerminateAndDispose(_daemonProcess);
            _daemonProcess = null;
            _lastReadyReceived = false;
        }
    }

    private static void MarkActivityUnsafe()
    {
        _lastActivityUtcTicks = DateTime.UtcNow.Ticks;
    }

    private static void DrainStdoutAndSignalReady(Process? process, ManualResetEventSlim readySignal)
    {
        if (process is null)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var reader = process.StandardOutput;
                while (reader.ReadLine() is { } line)
                {
                    if (!readySignal.IsSet && line.StartsWith("OCCAM_HTTP_DAEMON_READY", StringComparison.Ordinal))
                    {
                        _lastReadyReceived = true;
                        LogTiming("daemon_ready_signal_received", $"line={line}");
                        readySignal.Set();
                    }
                    else if (!readySignal.IsSet && line.StartsWith("OCCAM_HTTP_DAEMON_ADDRINUSE", StringComparison.Ordinal))
                    {
                        _lastAddrInUseReceived = true;
                        LogTiming("daemon_addrinuse_signal_received", $"line={line}");
                        readySignal.Set();
                    }
                }
            }
            catch
            {
                // Process exited or stream closed
            }
            finally
            {
                // Unblock waiter immediately if stdout closed (e.g. daemon crashed on startup).
                if (!readySignal.IsSet)
                {
                    readySignal.Set();
                }
            }
        });
    }

    private static bool WaitForStartedProcessHealthy(Process process, ManualResetEventSlim readySignal, TimeSpan timeout)
    {
        var started = Stopwatch.GetTimestamp();
        // Wait for the daemon's READY line (avoids Windows 1000ms TCP loopback SYN-retry penalties
        // caused by probing the port before Node calls server.listen). Cap fallback wait at 1500ms
        // so custom OCCAM_HTTP_DAEMON_SCRIPT overrides without the READY line still fall back cleanly.
        var readyWaitMs = (int)Math.Min(1_500, Math.Max(100, timeout.TotalMilliseconds));
        var signaled = readySignal.Wait(readyWaitMs);
        if (_lastAddrInUseReceived || (process.HasExited && process.ExitCode == 98))
        {
            NodeWorkerLifecycle.TerminateAndDispose(_daemonProcess);
            _daemonProcess = null;
            if (HttpDaemonClient.IsHealthy(Port, "addrinuse_reuse", timeoutMs: 2000))
            {
                _externalDaemonPort = Port;
                LogTiming("daemon_addrinuse_reused_external", $"port={Port}");
                return true;
            }

            return false;
        }

        if (process.HasExited)
        {
            LogTiming("daemon_exited_during_startup", $"exit_code={process.ExitCode}");
            return false;
        }

        if (signaled && _lastReadyReceived)
        {
            return true;
        }

        if (signaled && HttpDaemonClient.IsHealthy(Port, "ready_verify", timeoutMs: 500))
        {
            return true;
        }

        var remaining = timeout - Stopwatch.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
        {
            return HttpDaemonClient.IsHealthy(Port, "wait_final", timeoutMs: 500);
        }

        return WaitForHealthy(process, remaining);
    }

    private static bool WaitForHealthy(Process? process, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        var attempt = 0;
        while (Environment.TickCount64 < deadline)
        {
            if (process is { HasExited: true })
            {
                return false;
            }

            attempt++;
            if (HttpDaemonClient.IsHealthy(Port, $"wait_attempt_{attempt}", timeoutMs: 250))
            {
                return true;
            }

            Thread.Sleep(50);
        }

        return process is not { HasExited: true } && HttpDaemonClient.IsHealthy(Port, "wait_final", timeoutMs: 500);
    }

    private static string? ResolveDaemonScript(WorkerPaths paths)
    {
        var overridePath = Environment.GetEnvironmentVariable("OCCAM_HTTP_DAEMON_SCRIPT");
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            return overridePath;
        }

        var root = WorkerPaths.ResolveOccamHome();
        if (root is null)
        {
            return null;
        }

        var candidate = Path.Combine(root, "workers", "http-extract", "http-daemon.mjs");
        return File.Exists(candidate) ? candidate : null;
    }
}

internal static class HttpDaemonClient
{
    // P1-6: Configurable timeout instead of InfiniteTimeSpan to prevent hangs
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(3);
    private static readonly HttpClient SharedClient = new()
    {
        Timeout = DefaultTimeout,
    };

    public static bool IsPortOpenFast(int port, int timeoutMs = 60)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(20, timeoutMs)));
            socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), cts.Token)
                .AsTask()
                .GetAwaiter()
                .GetResult();
            HttpDaemonHost.LogTiming("port_probe", $"port={port} open=True ms={Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1)}");
            return true;
        }
        catch (Exception ex)
        {
            var err = ex.InnerException?.GetType().Name ?? ex.GetType().Name;
            HttpDaemonHost.LogTiming("port_probe", $"port={port} open=False err={err} ms={Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1)}");
            return false;
        }
    }

    public static bool IsHealthy(int port, string tag = "direct", int timeoutMs = 500)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(50, timeoutMs)));
            var response = SharedClient.GetAsync($"http://127.0.0.1:{port}/health", cts.Token)
                .GetAwaiter()
                .GetResult();
            var ok = response.IsSuccessStatusCode;
            HttpDaemonHost.LogTiming("is_healthy", $"tag={tag} ok={ok} ms={Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1)}");
            return ok;
        }
        catch (Exception ex)
        {
            var err = ex.InnerException?.GetType().Name ?? ex.GetType().Name;
            HttpDaemonHost.LogTiming("is_healthy", $"tag={tag} ok=False err={err} ms={Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1)}");
            return false;
        }
    }

    public static ExtractRunResult? TryExtract(
        string url,
        int timeoutMs,
        bool forceRecycle,
        string? headersFile,
        string? features,
        string? playbookOverlayJson,
        bool playbookOverlayStrict,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var port = HttpDaemonHost.Port;
        if (!IsHealthy(port, "try_extract_precheck"))
        {
            return null;
        }
        try
        {
            var postStart = Stopwatch.GetTimestamp();
            if (forceRecycle && TryRecycle(port, cancellationToken))
            {
                WaitUntilUnhealthy(port);
                return null;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Hung-daemon wait is the extract timeout plus a CPU-queue allowance of at most 15 s.
            cts.CancelAfter(timeoutMs + CpuQueueAllowanceMs);

            var request = new HttpDaemonExtractRequest
            {
                Url = url,
                ForceRecycle = forceRecycle,
                HeadersFile = headersFile,
                Features = features,
                PlaybookOverlayJson = playbookOverlayJson,
                PlaybookOverlayStrict = playbookOverlayStrict,
            };

            var json = JsonSerializer.Serialize(request, HttpDaemonJsonContext.Default.HttpDaemonExtractRequest);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = SharedClient.PostAsync($"http://127.0.0.1:{port}/extract", content, cts.Token)
                .GetAwaiter()
                .GetResult();

            using var stream = response.Content.ReadAsStream(cts.Token);
            var payload = JsonSerializer.Deserialize(stream, WorkerExtractJsonContext.Default.WorkerExtractResponse);
            if (payload is null)
            {
                return null;
            }

            HttpDaemonHost.MarkActivity();
            HttpDaemonHost.LogTiming("try_extract_post_done", $"ms={Math.Round(Stopwatch.GetElapsedTime(postStart).TotalMilliseconds, 1)} worker_latency_ms={payload.LatencyMs}");
            return WorkerExtractPayloadMapper.Map(payload);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ExtractRunResult(false, null, null, "timeout", timeoutMs, null, true);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// CPU-queue allowance added to the extract timeout. Measured cpu_queue stayed 0 ms because
    /// synchronous JSDOM blocks the event loop, while 8 concurrent extracts serialized behind each
    /// other. B3 Wikipedia parseMs is about 1.2–1.4 s, so 8 queued sections are about 12 s; 15 s
    /// covers that backlog and is the maximum allowance. A hung daemon is detected at timeoutMs + 15 s.
    /// </summary>
    internal const int CpuQueueAllowanceMs = 15_000;

    private static bool TryRecycle(int port, CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var response = SharedClient.PostAsync($"http://127.0.0.1:{port}/recycle", content, cts.Token)
                .GetAwaiter()
                .GetResult();
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static void WaitUntilUnhealthy(int port)
    {
        var deadline = Environment.TickCount64 + 3000;
        while (Environment.TickCount64 < deadline)
        {
            if (!IsHealthy(port, "recycle_exit", timeoutMs: 150))
            {
                return;
            }

            Thread.Sleep(30);
        }
    }
}

internal sealed class HttpDaemonExtractRequest
{
    [JsonPropertyName("url")]
    public string Url { get; init; } = string.Empty;

    [JsonPropertyName("force_recycle")]
    public bool ForceRecycle { get; init; }

    [JsonPropertyName("headers_file")]
    public string? HeadersFile { get; init; }

    [JsonPropertyName("features")]
    public string? Features { get; init; }

    [JsonPropertyName("playbook_overlay_json")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaybookOverlayJson { get; init; }

    [JsonPropertyName("playbook_overlay_strict")]
    public bool PlaybookOverlayStrict { get; init; }
}

[JsonSerializable(typeof(HttpDaemonExtractRequest))]
internal partial class HttpDaemonJsonContext : JsonSerializerContext;
