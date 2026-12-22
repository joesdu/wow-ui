namespace WowUI.Platform.Abstractions;

/// <summary>Payload passed to native OS share sheets (<c>Intent.ActionSend</c> on Android, <c>UIActivityViewController</c> on iOS).</summary>
public sealed record MobileShareRequest(
    string? Text = null,
    string? Title = null,
    string? Url = null,
    string? FilePath = null,
    string? MimeType = null);

/// <summary>Cross-platform mobile system share sheet service.</summary>
public interface IMobileShareService
{
    /// <summary>True when a native or simulated share sheet is available.</summary>
    bool IsSupported { get; }

    /// <summary>Presents the OS share sheet for <paramref name="request"/> and returns <see langword="true"/> when launched.</summary>
    ValueTask<bool> ShareAsync(MobileShareRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Deterministic recording <see cref="IMobileShareService"/> used in headless tests and desktop simulations.</summary>
public sealed class HeadlessMobileShareService : IMobileShareService
{
    private readonly List<MobileShareRequest> _requests = [];

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <summary>All share requests dispatched so far.</summary>
    public IReadOnlyList<MobileShareRequest> Requests => _requests;

    /// <summary>Most recent share request, or <see langword="null"/> if none.</summary>
    public MobileShareRequest? LastRequest => _requests.Count > 0 ? _requests[^1] : null;

    /// <inheritdoc />
    public ValueTask<bool> ShareAsync(MobileShareRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Add(request);
        return ValueTask.FromResult(true);
    }
}

/// <summary>
/// Zero-reflection normalizer converting mobile Deep Links, Android App Links, and iOS Universal Links
/// into WowUI router paths (for example <c>wowui://detail/impeller?tab=1</c> -> <c>/detail/impeller?tab=1</c>
/// and <c>https://wowui.dev/charts?mode=trend</c> -> <c>/charts?mode=trend</c>).
/// </summary>
public static class MobileDeepLinkNormalizer
{
    /// <summary>
    /// Converts <paramref name="rawUri"/> to a normalized router path starting with <c>'/'</c>,
    /// or returns <see langword="null"/> when empty or invalid.
    /// </summary>
    public static string? NormalizeToRoutePath(string? rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            return null;
        }

        var trimmed = rawUri.Trim();
        if (trimmed.StartsWith('/'))
        {
            return trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return "/" + trimmed.TrimStart('/');
        }

        var isWebScheme = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);

        string path;
        if (isWebScheme)
        {
            path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
        }
        else
        {
            // Custom scheme (e.g. wowui://detail/impeller -> host="detail", path="/impeller" => "/detail/impeller").
            var host = uri.Host;
            var absPath = uri.AbsolutePath ?? string.Empty;
            if (!string.IsNullOrEmpty(host))
            {
                path = string.IsNullOrEmpty(absPath) || absPath == "/"
                    ? "/" + host
                    : "/" + host + (absPath.StartsWith('/') ? absPath : "/" + absPath);
            }
            else
            {
                path = string.IsNullOrEmpty(absPath) ? "/" : (absPath.StartsWith('/') ? absPath : "/" + absPath);
            }
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            path += uri.Query;
        }

        return path;
    }
}
