using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Focus entry direction when transferring keyboard focus into or out of a native <see cref="IWebViewController"/>.</summary>
public enum WebViewFocusReason : byte
{
    Programmatic = 0,
    Next = 1,
    Previous = 2
}

/// <summary>Runtime capability probe describing native WebView availability on the current platform.</summary>
public sealed record WebViewCapabilities(
    bool IsSupported,
    string EngineName,
    string? EngineVersion = null,
    string? UnavailableReason = null);

/// <summary>Virtual host to local folder mapping (<c>https://{HostName}/...</c> -&gt; <paramref name="FolderPath"/>).</summary>
public sealed record WebViewVirtualHostMapping(string HostName, string FolderPath);

/// <summary>Intercepted web or custom-scheme (<c>app://</c>) resource request.</summary>
public sealed record WebViewResourceRequest(
    string Uri,
    string Method);

/// <summary>In-memory HTTP/custom-scheme response returned by <see cref="WebViewCreationOptions.ResourceRequestHandler"/>.</summary>
public sealed record WebViewResourceResponse(
    byte[] ContentBytes,
    string ContentType = "text/html; charset=utf-8",
    int StatusCode = 200,
    string ReasonPhrase = "OK")
{
    /// <summary>Creates a UTF-8 response for <paramref name="text"/>.</summary>
    public static WebViewResourceResponse FromUtf8(string text, string contentType = "text/html; charset=utf-8", int statusCode = 200)
        => new(Encoding.UTF8.GetBytes(text ?? string.Empty), contentType, statusCode);
}

/// <summary>Configuration options applied when creating an <see cref="IWebViewController"/>.</summary>
public sealed class WebViewCreationOptions
{
    /// <summary>Optional isolated user data directory (defaults on Windows to <c>%LOCALAPPDATA%\WowUI\WebView2</c>).</summary>
    public string? UserDataFolder { get; init; }

    /// <summary>Optional custom <c>User-Agent</c> header string.</summary>
    public string? CustomUserAgent { get; init; }

    /// <summary>
    /// Explicit origin allowlist governing incoming <c>window.chrome.webview.postMessage</c> calls.
    /// When <see langword="null"/> or empty, ALL incoming JS messages are rejected by default unless
    /// <see cref="AllowAllMessageOrigins"/> is explicitly set to <see langword="true"/>.
    /// </summary>
    public IReadOnlyCollection<string>? AllowedMessageOrigins { get; init; }

    /// <summary>Explicit opt-in bypassing <see cref="AllowedMessageOrigins"/> (default <see langword="false"/> for zero-trust security).</summary>
    public bool AllowAllMessageOrigins { get; init; }

    /// <summary>Enables browser DevTools inside the embedded WebView (default <see langword="false"/>).</summary>
    public bool EnableDevTools { get; init; }

    /// <summary>Enables the browser's default right-click context menu (default <see langword="true"/>).</summary>
    public bool EnableDefaultContextMenu { get; init; } = true;

    /// <summary>Enables the browser's built-in navigation error page (default <see langword="true"/>).</summary>
    public bool EnableBuiltInErrorPage { get; init; } = true;

    /// <summary>Optional virtual host folder mappings.</summary>
    public IReadOnlyList<WebViewVirtualHostMapping>? VirtualHostMappings { get; init; }

    /// <summary>Optional custom protocol (<c>app://</c>) and HTTP resource interceptor.</summary>
    public Func<WebViewResourceRequest, WebViewResourceResponse?>? ResourceRequestHandler { get; init; }
}

/// <summary>Cancellable event payload raised before top-level navigation begins.</summary>
public sealed class WebViewNavigationStartingArgs(string uri, bool isUserInitiated, bool isRedirected)
{
    public string Uri { get; } = uri;
    public bool IsUserInitiated { get; } = isUserInitiated;
    public bool IsRedirected { get; } = isRedirected;
    public bool Cancel { get; set; }
}

/// <summary>Event payload raised when top-level navigation finishes or fails.</summary>
public readonly record struct WebViewNavigationCompletedArgs(
    string Uri,
    bool IsSuccess,
    int WebErrorStatus,
    string? ErrorDescription = null);

/// <summary>Verified incoming JS-&gt;C# web message payload from an authorized origin.</summary>
public readonly record struct WebViewMessageReceivedArgs(
    string SourceUri,
    string NormalizedOrigin,
    string? MessageAsString,
    string MessageAsJson);

/// <summary>Security audit notification raised when an incoming JS message is blocked by the origin allowlist.</summary>
public readonly record struct WebViewMessageRejectedArgs(
    string SourceUri,
    string NormalizedOrigin,
    string Reason);

/// <summary>
/// Strict RFC 6454 origin normalizer and allowlist validator protecting <see cref="IWebViewController"/>
/// message bridges against untrusted cross-origin script messages.
/// </summary>
public static class WebViewOriginGuard
{
    internal const string VirtualAppDomainSuffix = ".app.wowui.internal";

    /// <summary>Extracts a canonical normalized origin (<c>scheme://host[:port]</c>, <c>about:blank</c>, or <c>file://</c>) from <paramref name="uriOrOrigin"/>.</summary>
    public static string NormalizeOrigin(string? uriOrOrigin)
    {
        if (string.IsNullOrWhiteSpace(uriOrOrigin)) return "null";
        var trimmed = uriOrOrigin.Trim();

        if (trimmed.Equals("null", StringComparison.OrdinalIgnoreCase)) return "null";
        if (trimmed.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase)) return "about:blank";
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return "data:";

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return trimmed.ToLowerInvariant();
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme == "file") return "file://";

        var host = uri.Host.ToLowerInvariant();
        // Map internal rewritten virtual https://<host>.app.wowui.internal back to canonical app://<host>
        if (scheme == "https" && host.EndsWith(VirtualAppDomainSuffix, StringComparison.Ordinal))
        {
            var appHost = host[..^VirtualAppDomainSuffix.Length];
            return $"app://{appHost}";
        }

        if (scheme == "app")
        {
            return $"app://{host}";
        }

        if (uri.IsDefaultPort || uri.Port <= 0)
        {
            return $"{scheme}://{host}";
        }
        return $"{scheme}://{host}:{uri.Port}";
    }

    /// <summary>Rewrites <c>app://&lt;host&gt;/&lt;path&gt;</c> to <c>https://&lt;host&gt;.app.wowui.internal/&lt;path&gt;</c> for Chromium secure-context interception.</summary>
    public static string RewriteCustomAppUriForEngine(string uri, out bool wasRewritten)
    {
        wasRewritten = false;
        if (string.IsNullOrWhiteSpace(uri)) return string.Empty;
        if (!uri.StartsWith("app://", StringComparison.OrdinalIgnoreCase)) return uri;

        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && !string.IsNullOrEmpty(parsed.Host))
        {
            wasRewritten = true;
            var pathAndQuery = parsed.PathAndQuery;
            var frag = parsed.Fragment;
            return $"https://{parsed.Host.ToLowerInvariant()}{VirtualAppDomainSuffix}{pathAndQuery}{frag}";
        }
        return uri;
    }

    /// <summary>Reverses <see cref="RewriteCustomAppUriForEngine"/> back to canonical <c>app://&lt;host&gt;/&lt;path&gt;</c>.</summary>
    public static string RestoreCanonicalAppUri(string? engineUri)
    {
        if (string.IsNullOrWhiteSpace(engineUri)) return string.Empty;
        if (Uri.TryCreate(engineUri, UriKind.Absolute, out var parsed)
            && parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
            && parsed.Host.EndsWith(VirtualAppDomainSuffix, StringComparison.OrdinalIgnoreCase))
        {
            var appHost = parsed.Host[..^VirtualAppDomainSuffix.Length].ToLowerInvariant();
            return $"app://{appHost}{parsed.PathAndQuery}{parsed.Fragment}";
        }
        return engineUri;
    }

    /// <summary>Returns <see langword="true"/> only when <paramref name="sourceUri"/> is authorized by <paramref name="options"/>.</summary>
    public static bool IsOriginAuthorized(string? sourceUri, WebViewCreationOptions options, out string normalizedOrigin)
    {
        ArgumentNullException.ThrowIfNull(options);
        normalizedOrigin = NormalizeOrigin(sourceUri);

        if (options.AllowAllMessageOrigins)
        {
            return true;
        }

        var allowed = options.AllowedMessageOrigins;
        if (allowed is null || allowed.Count == 0)
        {
            return false;
        }

        foreach (var entry in allowed)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            var pattern = entry.Trim();
            if (pattern == "*") return true;

            // Wildcard subdomain support: e.g. https://*.example.com
            var wildcardIdx = pattern.IndexOf("://*.", StringComparison.Ordinal);
            if (wildcardIdx > 0)
            {
                var schemePrefix = pattern[..(wildcardIdx + 3)].ToLowerInvariant();
                var domainSuffix = pattern[(wildcardIdx + 4)..].TrimEnd('/').ToLowerInvariant();
                if (normalizedOrigin.StartsWith(schemePrefix, StringComparison.Ordinal)
                    && normalizedOrigin.EndsWith(domainSuffix, StringComparison.Ordinal)
                    && normalizedOrigin.Length > schemePrefix.Length + domainSuffix.Length)
                {
                    return true;
                }
                continue;
            }

            if (string.Equals(NormalizeOrigin(pattern), normalizedOrigin, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Platform-agnostic controller managing one embedded native browser instance (Win32 Edge WebView2 or deterministic headless host).
/// </summary>
public interface IWebViewController : IDisposable
{
    /// <summary>True once the underlying browser engine has completed asynchronous initialization.</summary>
    bool IsInitialized { get; }

    /// <summary>True once <see cref="Dispose"/> has been called.</summary>
    bool IsDisposed { get; }

    /// <summary>True while covered by a WowUI <c>PortalOverlayManager</c> overlay (native child window temporarily hidden).</summary>
    bool IsAirspaceOccluded { get; }

    /// <summary>Current top-level document URI.</summary>
    string Source { get; }

    /// <summary>Current document title.</summary>
    string DocumentTitle { get; }

    /// <summary>True when backward navigation history is available.</summary>
    bool CanGoBack { get; }

    /// <summary>True when forward navigation history is available.</summary>
    bool CanGoForward { get; }

    /// <summary>Last physical pixel rectangle <c>(X, Y, Width, Height)</c> applied to the native host window.</summary>
    (int X, int Y, int Width, int Height) PhysicalBounds { get; }

    event Action? Initialized;
    event Action<WebViewNavigationStartingArgs>? NavigationStarting;
    event Action<WebViewNavigationCompletedArgs>? NavigationCompleted;
    event Action<string>? SourceChanged;
    event Action<string>? DocumentTitleChanged;
    event Action<WebViewMessageReceivedArgs>? WebMessageReceived;
    event Action<WebViewMessageRejectedArgs>? WebMessageRejected;
    event Action<WebViewFocusReason>? MoveFocusOutRequested;

    /// <summary>Navigates the top-level frame to <paramref name="uri"/> (including <c>https://</c>, <c>file://</c>, or intercepted <c>app://</c>).</summary>
    void Navigate(string uri);

    /// <summary>Loads raw <paramref name="html"/> content directly into the WebView.</summary>
    void NavigateToString(string html);

    /// <summary>Navigates back one entry in history when <see cref="CanGoBack"/> is <see langword="true"/>.</summary>
    bool GoBack();

    /// <summary>Navigates forward one entry in history when <see cref="CanGoForward"/> is <see langword="true"/>.</summary>
    bool GoForward();

    /// <summary>Reloads the current document.</summary>
    void Reload();

    /// <summary>Stops any in-progress navigation.</summary>
    void Stop();

    /// <summary>Evaluates <paramref name="javascript"/> in the active document and returns the JSON-encoded result.</summary>
    Task<string> EvaluateScriptAsync(string javascript, CancellationToken cancellationToken = default);

    /// <summary>Registers <paramref name="javascript"/> to run automatically on every new document creation before page scripts.</summary>
    Task<string> AddInitScriptAsync(string javascript, CancellationToken cancellationToken = default);

    /// <summary>Removes a previously registered initialization script by <paramref name="scriptId"/>.</summary>
    void RemoveInitScript(string scriptId);

    /// <summary>Posts a plain string message from C# to the web page (<c>window.chrome.webview</c>).</summary>
    bool PostWebMessageAsString(string message);

    /// <summary>Posts a JSON payload message from C# to the web page (<c>window.chrome.webview</c>).</summary>
    bool PostWebMessageAsJson(string jsonMessage);

    /// <summary>Synchronizes the native child host bounds from logical coordinates and <paramref name="dpiScale"/>.</summary>
    void UpdateBounds(float logicalX, float logicalY, float logicalWidth, float logicalHeight, float dpiScale);

    /// <summary>Hides or restores the native child window when upper WowUI portal overlays open or close.</summary>
    void SetAirspaceOccluded(bool occluded);

    /// <summary>Transfers keyboard focus into the embedded WebView.</summary>
    void FocusWebView(WebViewFocusReason reason = WebViewFocusReason.Programmatic);
}

/// <summary>Platform factory creating <see cref="IWebViewController"/> instances and reporting engine capabilities.</summary>
public interface IWebViewService
{
    /// <summary>Capabilities of the current platform's WebView backend.</summary>
    WebViewCapabilities Capabilities { get; }

    /// <summary>Creates a new embedded WebView controller instance.</summary>
    IWebViewController CreateController(WebViewCreationOptions? options = null);
}

/// <summary>Graceful fallback <see cref="IWebViewService"/> used on platforms without a native WebView backend enabled.</summary>
public sealed class UnsupportedWebViewService(string? reason = null) : IWebViewService
{
    public static readonly UnsupportedWebViewService Instance = new();

    public WebViewCapabilities Capabilities { get; } = new(
        IsSupported: false,
        EngineName: "None",
        EngineVersion: null,
        UnavailableReason: reason ?? "Native WebView host is currently supported on Windows (Edge WebView2); WKWebView / WebKitGTK are not enabled on this runtime.");

    public IWebViewController CreateController(WebViewCreationOptions? options = null)
        => new UnsupportedWebViewController(Capabilities.UnavailableReason!);

    private sealed class UnsupportedWebViewController(string reason) : IWebViewController
    {
        public bool IsInitialized => false;
        public bool IsDisposed { get; private set; }
        public bool IsAirspaceOccluded { get; private set; }
        public string Source => string.Empty;
        public string DocumentTitle => string.Empty;
        public bool CanGoBack => false;
        public bool CanGoForward => false;
        public (int X, int Y, int Width, int Height) PhysicalBounds { get; private set; }

        public event Action? Initialized { add { } remove { } }
        public event Action<WebViewNavigationStartingArgs>? NavigationStarting { add { } remove { } }
        public event Action<WebViewNavigationCompletedArgs>? NavigationCompleted;
        public event Action<string>? SourceChanged { add { } remove { } }
        public event Action<string>? DocumentTitleChanged { add { } remove { } }
        public event Action<WebViewMessageReceivedArgs>? WebMessageReceived { add { } remove { } }
        public event Action<WebViewMessageRejectedArgs>? WebMessageRejected { add { } remove { } }
        public event Action<WebViewFocusReason>? MoveFocusOutRequested { add { } remove { } }

        public void Navigate(string uri)
            => NavigationCompleted?.Invoke(new WebViewNavigationCompletedArgs(uri, false, -1, reason));

        public void NavigateToString(string html)
            => NavigationCompleted?.Invoke(new WebViewNavigationCompletedArgs("about:blank", false, -1, reason));

        public bool GoBack() => false;
        public bool GoForward() => false;
        public void Reload() { }
        public void Stop() { }
        public Task<string> EvaluateScriptAsync(string javascript, CancellationToken cancellationToken = default) => Task.FromResult("null");
        public Task<string> AddInitScriptAsync(string javascript, CancellationToken cancellationToken = default) => Task.FromResult(string.Empty);
        public void RemoveInitScript(string scriptId) { }
        public bool PostWebMessageAsString(string message) => false;
        public bool PostWebMessageAsJson(string jsonMessage) => false;
        public void UpdateBounds(float logicalX, float logicalY, float logicalWidth, float logicalHeight, float dpiScale) { }
        public void SetAirspaceOccluded(bool occluded) => IsAirspaceOccluded = occluded;
        public void FocusWebView(WebViewFocusReason reason = WebViewFocusReason.Programmatic) { }
        public void Dispose() => IsDisposed = true;
    }
}

/// <summary>
/// Deterministic headless <see cref="IWebViewService"/> for automated testing without GPU or browser processes.
/// Faithfully simulates navigation history, HTML title parsing, <c>app://</c> custom resource handlers, init scripts,
/// script evaluation, origin-allowlist message bridge validation, DPI bounds scaling, airspace occlusion, and disposal tracking.
/// </summary>
public sealed class InMemoryWebViewService : IWebViewService
{
    private readonly List<InMemoryWebViewController> _controllers = [];

    public WebViewCapabilities Capabilities { get; set; } = new(true, "HeadlessWebView", "1.0-headless");

    /// <summary>Optional script evaluation handler invoked by <see cref="IWebViewController.EvaluateScriptAsync"/> in tests.</summary>
    public Func<InMemoryWebViewController, string, string>? ScriptEvaluator { get; set; }

    /// <summary>All controllers created through this service (for lifecycle and leak assertions).</summary>
    public IReadOnlyList<InMemoryWebViewController> CreatedControllers => _controllers;

    /// <summary>Number of currently alive (non-disposed) controllers.</summary>
    public int AliveControllerCount
    {
        get
        {
            var c = 0;
            for (var i = 0; i < _controllers.Count; i++)
            {
                if (!_controllers[i].IsDisposed) c++;
            }
            return c;
        }
    }

    public IWebViewController CreateController(WebViewCreationOptions? options = null)
    {
        if (!Capabilities.IsSupported)
        {
            return new UnsupportedWebViewService(Capabilities.UnavailableReason).CreateController(options);
        }

        var ctrl = new InMemoryWebViewController(this, options ?? new WebViewCreationOptions());
        _controllers.Add(ctrl);
        return ctrl;
    }
}

/// <summary>Headless controller instance produced by <see cref="InMemoryWebViewService"/>.</summary>
public sealed class InMemoryWebViewController : IWebViewController
{
    private readonly InMemoryWebViewService _owner;
    private readonly WebViewCreationOptions _options;
    private readonly List<(string Uri, string Html)> _history = [];
    private readonly Dictionary<string, string> _initScripts = new(StringComparer.Ordinal);
    private readonly List<string> _postedMessagesToPage = [];
    private int _historyIndex = -1;
    private int _nextScriptId;

    internal InMemoryWebViewController(InMemoryWebViewService owner, WebViewCreationOptions options)
    {
        _owner = owner;
        _options = options;
        IsInitialized = true;
    }

    public WebViewCreationOptions Options => _options;
    public bool IsInitialized { get; }
    public bool IsDisposed { get; private set; }
    public bool IsAirspaceOccluded { get; private set; }
    public bool IsFocused { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string DocumentTitle { get; private set; } = string.Empty;
    public string CurrentHtml { get; private set; } = string.Empty;
    public bool CanGoBack => _historyIndex > 0;
    public bool CanGoForward => _historyIndex >= 0 && _historyIndex < _history.Count - 1;
    public (int X, int Y, int Width, int Height) PhysicalBounds { get; private set; }
    public IReadOnlyDictionary<string, string> ActiveInitScripts => _initScripts;
    public IReadOnlyList<string> PostedMessagesToPage => _postedMessagesToPage;
    public List<string> ExecutedScripts { get; } = [];

    public event Action? Initialized;
    public event Action<WebViewNavigationStartingArgs>? NavigationStarting;
    public event Action<WebViewNavigationCompletedArgs>? NavigationCompleted;
    public event Action<string>? SourceChanged;
    public event Action<string>? DocumentTitleChanged;
    public event Action<WebViewMessageReceivedArgs>? WebMessageReceived;
    public event Action<WebViewMessageRejectedArgs>? WebMessageRejected;
    public event Action<WebViewFocusReason>? MoveFocusOutRequested;

    public void RaiseInitialized() => Initialized?.Invoke();

    public void Navigate(string uri)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(uri)) return;
        var starting = new WebViewNavigationStartingArgs(uri, isUserInitiated: false, isRedirected: false);
        NavigationStarting?.Invoke(starting);
        if (starting.Cancel) return;

        var html = string.Empty;
        if (_options.ResourceRequestHandler is { } interceptor)
        {
            var resp = interceptor(new WebViewResourceRequest(uri, "GET"));
            if (resp is not null)
            {
                if (resp.StatusCode >= 400)
                {
                    Source = uri;
                    SourceChanged?.Invoke(uri);
                    NavigationCompleted?.Invoke(new WebViewNavigationCompletedArgs(uri, false, resp.StatusCode, resp.ReasonPhrase));
                    return;
                }
                html = Encoding.UTF8.GetString(resp.ContentBytes);
            }
        }

        CommitHistoryEntry(uri, html);
    }

    public void NavigateToString(string html)
    {
        if (IsDisposed) return;
        var starting = new WebViewNavigationStartingArgs("about:blank", isUserInitiated: false, isRedirected: false);
        NavigationStarting?.Invoke(starting);
        if (starting.Cancel) return;

        CommitHistoryEntry("about:blank", html ?? string.Empty);
    }

    public bool GoBack()
    {
        if (IsDisposed || !CanGoBack) return false;
        _historyIndex--;
        ApplyHistoryEntry(_history[_historyIndex]);
        return true;
    }

    public bool GoForward()
    {
        if (IsDisposed || !CanGoForward) return false;
        _historyIndex++;
        ApplyHistoryEntry(_history[_historyIndex]);
        return true;
    }

    public void Reload()
    {
        if (IsDisposed || _historyIndex < 0) return;
        ApplyHistoryEntry(_history[_historyIndex]);
    }

    public void Stop() { }

    public Task<string> EvaluateScriptAsync(string javascript, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsDisposed) return Task.FromResult("null");
        ExecutedScripts.Add(javascript);
        if (_owner.ScriptEvaluator is { } eval)
        {
            return Task.FromResult(eval(this, javascript));
        }
        return Task.FromResult("\"ok\"");
    }

    public Task<string> AddInitScriptAsync(string javascript, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsDisposed) return Task.FromResult(string.Empty);
        var id = $"init-{++_nextScriptId}";
        _initScripts[id] = javascript ?? string.Empty;
        return Task.FromResult(id);
    }

    public void RemoveInitScript(string scriptId)
    {
        if (!string.IsNullOrEmpty(scriptId)) _initScripts.Remove(scriptId);
    }

    public bool PostWebMessageAsString(string message)
    {
        if (IsDisposed) return false;
        _postedMessagesToPage.Add(message ?? string.Empty);
        return true;
    }

    public bool PostWebMessageAsJson(string jsonMessage)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(jsonMessage)) return false;
        _postedMessagesToPage.Add(jsonMessage);
        return true;
    }

    /// <summary>Simulates a JavaScript <c>window.chrome.webview.postMessage</c> call from <paramref name="sourceUri"/>.</summary>
    public bool SimulatePageMessage(string sourceUri, string message, bool isJsonPayload = false)
    {
        if (IsDisposed) return false;
        if (!WebViewOriginGuard.IsOriginAuthorized(sourceUri, _options, out var normOrigin))
        {
            WebMessageRejected?.Invoke(new WebViewMessageRejectedArgs(
                sourceUri,
                normOrigin,
                $"Origin '{normOrigin}' is not in AllowedMessageOrigins."));
            return false;
        }

        var asJson = isJsonPayload ? message : JsonSerializer.Serialize(message, WebViewMessageJsonContext.Default.String);
        var asStr = isJsonPayload ? null : message;
        WebMessageReceived?.Invoke(new WebViewMessageReceivedArgs(sourceUri, normOrigin, asStr, asJson));
        return true;
    }

    /// <summary>Simulates pressing Tab/Shift+Tab out of the web page into the enclosing WowUI window.</summary>
    public void SimulateTabExit(WebViewFocusReason reason)
    {
        IsFocused = false;
        MoveFocusOutRequested?.Invoke(reason);
    }

    public void UpdateBounds(float logicalX, float logicalY, float logicalWidth, float logicalHeight, float dpiScale)
    {
        if (IsDisposed) return;
        var scale = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        var px = (int)MathF.Round(logicalX * scale);
        var py = (int)MathF.Round(logicalY * scale);
        var pw = Math.Max(0, (int)MathF.Round(logicalWidth * scale));
        var ph = Math.Max(0, (int)MathF.Round(logicalHeight * scale));
        PhysicalBounds = (px, py, pw, ph);
    }

    public void SetAirspaceOccluded(bool occluded)
    {
        if (IsDisposed) return;
        IsAirspaceOccluded = occluded;
    }

    public void FocusWebView(WebViewFocusReason reason = WebViewFocusReason.Programmatic)
    {
        if (!IsDisposed) IsFocused = true;
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        IsFocused = false;
        _initScripts.Clear();
        NavigationStarting = null;
        NavigationCompleted = null;
        SourceChanged = null;
        DocumentTitleChanged = null;
        WebMessageReceived = null;
        WebMessageRejected = null;
        MoveFocusOutRequested = null;
    }

    private void CommitHistoryEntry(string uri, string html)
    {
        if (_historyIndex < _history.Count - 1)
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        }
        var entry = (uri, html);
        _history.Add(entry);
        _historyIndex = _history.Count - 1;
        ApplyHistoryEntry(entry);
    }

    private void ApplyHistoryEntry((string Uri, string Html) entry)
    {
        Source = entry.Uri;
        CurrentHtml = entry.Html;
        SourceChanged?.Invoke(entry.Uri);

        var parsedTitle = TryExtractHtmlTitle(entry.Html) ?? entry.Uri;
        if (!string.Equals(DocumentTitle, parsedTitle, StringComparison.Ordinal))
        {
            DocumentTitle = parsedTitle;
            DocumentTitleChanged?.Invoke(parsedTitle);
        }

        NavigationCompleted?.Invoke(new WebViewNavigationCompletedArgs(entry.Uri, true, 0));
    }

    private static string? TryExtractHtmlTitle(string html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var open = html.IndexOf("<title>", StringComparison.OrdinalIgnoreCase);
        if (open < 0) return null;
        var close = html.IndexOf("</title>", open + 7, StringComparison.OrdinalIgnoreCase);
        if (close < 0) return null;
        return html[(open + 7)..close].Trim();
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal partial class WebViewMessageJsonContext : System.Text.Json.Serialization.JsonSerializerContext;

/// <summary>
/// Arena-scoped ambient registry pairing each window's <see cref="NodeArena"/> with its <see cref="IWebViewService"/>
/// and layout-frame bounds synchronization hooks.
/// </summary>
public static class WebViewAmbient
{
    private sealed class ArenaWebViewSlot(IWebViewService service)
    {
        public IWebViewService Service { get; } = service;
        public List<Action<float, bool>> FrameSubscribers { get; } = [];
    }

    private static readonly ConditionalWeakTable<NodeArena, ArenaWebViewSlot> Slots = [];

    /// <summary>Registers <paramref name="service"/> for <paramref name="arena"/>.</summary>
    public static IDisposable Register(NodeArena arena, IWebViewService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = new ArenaWebViewSlot(service);
        Slots.AddOrUpdate(arena, slot);
        return new ActionDisposable(() =>
        {
            if (Slots.TryGetValue(arena, out var existing) && ReferenceEquals(existing, slot))
            {
                Slots.Remove(arena);
            }
        });
    }

    /// <summary>Retrieves the <see cref="IWebViewService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IWebViewService? TryGet(NodeArena? arena)
        => arena is not null && Slots.TryGetValue(arena, out var slot) ? slot.Service : null;

    /// <summary>Subscribes a mounted WebView component to post-layout bounds and overlay-airspace updates.</summary>
    public static IDisposable SubscribeFrameSync(NodeArena arena, Action<float, bool> callback)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(callback);

        if (!Slots.TryGetValue(arena, out var slot))
        {
            slot = new ArenaWebViewSlot(UnsupportedWebViewService.Instance);
            Slots.AddOrUpdate(arena, slot);
        }

        slot.FrameSubscribers.Add(callback);
        return new ActionDisposable(() => slot.FrameSubscribers.Remove(callback));
    }

    /// <summary>Notifies all mounted WebView hosts in <paramref name="arena"/> after a layout pass completes.</summary>
    public static void NotifyFrameLayout(NodeArena arena, float dpiScale, bool hasOpenOverlays)
    {
        if (!Slots.TryGetValue(arena, out var slot) || slot.FrameSubscribers.Count == 0)
        {
            return;
        }

        for (var i = 0; i < slot.FrameSubscribers.Count; i++)
        {
            slot.FrameSubscribers[i](dpiScale, hasOpenOverlays);
        }
    }
}
