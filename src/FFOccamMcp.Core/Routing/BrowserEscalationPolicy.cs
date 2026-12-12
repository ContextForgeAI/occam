namespace OccamMcp.Core.Routing;

/// <summary>
/// Shared HTTP → browser escalation predicate for <see cref="OccamRouter"/> and the cascade facade.
/// Terminal codes never escalate: a browser render uses the same resolver and cannot repair them.
/// </summary>
public static class BrowserEscalationPolicy
{
    /// <summary>True when the HTTP outcome must be returned without starting the browser.</summary>
    public static bool IsTerminalHttpFailure(string? failureCode, int statusCode = 0)
    {
        if (statusCode is 404 or 410)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(failureCode))
        {
            return false;
        }

        var code = FailureCodeStrings.Normalize(failureCode);
        return code is "http_404"
            or "http_410"
            or "private_url_blocked"
            or "invalid_arguments"
            or "dns_error"
            or "response_too_large";
    }

    /// <summary>Browser escalation is allowed only when the HTTP failure is not terminal.</summary>
    public static bool ShouldEscalateToBrowser(string? failureCode, int statusCode = 0) =>
        !IsTerminalHttpFailure(failureCode, statusCode);

    /// <summary>
    /// True when the HTTP result must be returned without starting the browser.
    /// Terminal codes never escalate. Public reference pages keep the HTTP result because a
    /// browser render adds seconds and does not improve fidelity.
    /// </summary>
    public static bool ShouldKeepHttpResult(string url, string? failureCode, int statusCode = 0) =>
        IsTerminalHttpFailure(failureCode, statusCode)
        || DomainTierRegistry.IsPublicReferencePage(url);

    /// <summary>
    /// When the browser fails generically, keep the HTTP failure code so a typed HTTP result
    /// is not replaced by <c>extraction_failed</c>.
    /// </summary>
    public static string ChooseFailureCode(string? httpCode, string? browserCode)
    {
        if (IsGenericFailure(browserCode) && !string.IsNullOrWhiteSpace(httpCode))
        {
            return httpCode;
        }

        if (!string.IsNullOrWhiteSpace(browserCode))
        {
            return browserCode;
        }

        return string.IsNullOrWhiteSpace(httpCode) ? "extraction_failed" : httpCode;
    }

    private static bool IsGenericFailure(string? code) =>
        string.IsNullOrWhiteSpace(code)
        || string.Equals(code, "extraction_failed", StringComparison.OrdinalIgnoreCase)
        || string.Equals(code, "content_extraction_failed", StringComparison.OrdinalIgnoreCase);
}
