using System.Collections.Concurrent;
using System.Diagnostics;

namespace OccamMcp.Core.Workers;

/// <summary>
/// Canonical Node executable resolution for worker/daemon spawns.
/// Precedence: OCCAM_NODE_BIN → {OCCAM_HOME}/runtime/node-bin → {OCCAM_HOME}/bin/node →
/// well-known platform paths (filtered to >= 20.18.1) → bare "node" on PATH.
/// </summary>
public static class NodeRuntime
{
    public const string RuntimeNodeBinRelativePath = "runtime/node-bin";
    public const string MinSupportedVersionString = "20.18.1";
    public static readonly Version MinSupportedVersion = new(20, 18, 1);

    private static readonly ConcurrentDictionary<string, Version?> VersionCache = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, byte> WarnedPaths = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public static string ResolveExecutable()
    {
        var env = Environment.GetEnvironmentVariable("OCCAM_NODE_BIN");
        if (!string.IsNullOrWhiteSpace(env))
        {
            var path = Path.GetFullPath(env.Trim());
            if (File.Exists(path))
            {
                WarnIfBelowMinimum("OCCAM_NODE_BIN", path);
                return path;
            }
        }

        var home = WorkerPaths.ResolveOccamHome();
        if (!string.IsNullOrWhiteSpace(home))
        {
            var root = Path.GetFullPath(home.Trim());
            var recorded = TryReadInstallNodeBin(root);
            if (!string.IsNullOrWhiteSpace(recorded) && File.Exists(recorded))
            {
                WarnIfBelowMinimum("runtime/node-bin", recorded);
                return recorded;
            }

            var bundledName = OperatingSystem.IsWindows() ? "node.exe" : "node";
            var bundled = Path.Combine(root, "bin", bundledName);
            if (File.Exists(bundled))
            {
                WarnIfBelowMinimum("bundled bin/node", bundled);
                return bundled;
            }
        }

        // GUI MCP hosts often inherit PATH=/usr/bin:/bin (no Homebrew). Prefer well-known
        // absolute locations before falling back to a bare "node" PATH lookup, skipping any
        // binary older than MinSupportedVersion (undici 7.x requires Node >= 20.18.1).
        var candidates = new List<string>();
        foreach (var candidate in WellKnownNodePaths())
        {
            if (File.Exists(candidate))
            {
                candidates.Add(candidate);
            }
        }

        candidates.Add(OperatingSystem.IsWindows() ? "node.exe" : "node");
        return SelectBestCandidate(candidates, ProbeVersionCached);
    }

    public static bool TryParseNodeVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }

        var stop = s.IndexOfAny(['-', '+', ' ', '\t', '\r', '\n']);
        if (stop >= 0)
        {
            s = s[..stop];
        }

        var parts = s.Split('.');
        if (parts.Length < 2 || parts.Length > 3)
        {
            return false;
        }

        if (!int.TryParse(parts[0], out var major) || major < 0
            || !int.TryParse(parts[1], out var minor) || minor < 0)
        {
            return false;
        }

        var patch = 0;
        if (parts.Length == 3 && (!int.TryParse(parts[2], out patch) || patch < 0))
        {
            return false;
        }

        version = new Version(major, minor, patch);
        return true;
    }

    public static bool IsVersionSupported(Version version) => version >= MinSupportedVersion;

    public static string SelectBestCandidate(IEnumerable<string> candidates, Func<string, Version?> probeVersion)
    {
        string? bestPath = null;
        Version? bestVersion = null;
        string? firstCandidate = null;

        foreach (var candidate in candidates)
        {
            firstCandidate ??= candidate;
            var ver = probeVersion(candidate);
            if (ver is null)
            {
                continue;
            }

            if (IsVersionSupported(ver))
            {
                return candidate;
            }

            if (bestVersion is null || ver > bestVersion)
            {
                bestVersion = ver;
                bestPath = candidate;
            }
        }

        return bestPath
            ?? firstCandidate
            ?? (OperatingSystem.IsWindows() ? "node.exe" : "node");
    }

    public static Version? ProbeVersion(string executable) =>
        ProbeVersionCached(executable);

    private static Version? ProbeVersionCached(string executable) =>
        VersionCache.GetOrAdd(executable, ProbeVersionCore);

    private static Version? ProbeVersionCore(string executable)
    {
        const int timeoutMs = 3000;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = "--version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var deadline = Stopwatch.GetTimestamp() + (long)(timeoutMs * (Stopwatch.Frequency / 1000.0));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                KillProcessTreeBestEffort(proc);
                return null;
            }

            var remainingMs = (int)Math.Max(1, (deadline - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency);
            if (!stdoutTask.Wait(remainingMs))
            {
                KillProcessTreeBestEffort(proc);
                return null;
            }

            _ = stderrTask.Wait(50);

            return proc.ExitCode == 0 && TryParseNodeVersion(stdoutTask.Result, out var parsed)
                ? parsed
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static void KillProcessTreeBestEffort(Process proc)
    {
        try { proc.Kill(entireProcessTree: true); } catch { /* best-effort */ }
    }

    private static void WarnIfBelowMinimum(string source, string path)
    {
        var ver = ProbeVersionCached(path);
        if (ver is null || IsVersionSupported(ver))
        {
            return;
        }

        if (WarnedPaths.TryAdd(path, 0))
        {
            Console.Error.WriteLine(
                $"[occam.node] WARNING: {source} ({path}) is Node {ver}; " +
                $"Occam requires Node >= {MinSupportedVersionString}. Workers may fail with workers_unavailable.");
        }
    }

    /// <summary>Human message when an explicit/recorded Node path is missing (stderr diagnostics).</summary>
    public static string FormatMissingNodeMessage(string path) =>
        $"Occam's Node runtime is no longer available at:{Environment.NewLine}  {path}{Environment.NewLine}{Environment.NewLine}" +
        $"Reinstall Occam or set OCCAM_NODE_BIN to a working Node {MinSupportedVersionString}+ executable.";

    private static string? TryReadInstallNodeBin(string occamHome)
    {
        try
        {
            var file = Path.Combine(occamHome, "runtime", "node-bin");
            if (!File.Exists(file))
            {
                return null;
            }

            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                return line;
            }
        }
        catch
        {
            // best-effort
        }

        return null;
    }

    private static IEnumerable<string> WellKnownNodePaths()
    {
        if (OperatingSystem.IsMacOS())
        {
            yield return "/opt/homebrew/bin/node";
            yield return "/usr/local/bin/node";
        }
        else if (OperatingSystem.IsLinux())
        {
            yield return "/usr/bin/node";
            yield return "/usr/local/bin/node";
        }
        else if (OperatingSystem.IsWindows())
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(programFiles))
            {
                yield return Path.Combine(programFiles, "nodejs", "node.exe");
            }

            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(programFilesX86))
            {
                yield return Path.Combine(programFilesX86, "nodejs", "node.exe");
            }
        }
    }
}
