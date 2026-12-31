using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Embedded native WebView / Edge WebView2 host component (<c>ArcWebView.wowui</c> + <c>ArcWebView.wowui.cs</c>)
/// providing URL &amp; HTML string navigation, custom <c>app://</c> resource interception, initialization script injection,
/// <see cref="EvaluateScriptAsync"/>, zero-trust origin-allowlisted bidirectional JS↔C# messaging, DPI-aware physical
/// bounds synchronization, keyboard focus entry/exit, and automatic <see cref="PortalOverlayManager"/> airspace occlusion.
/// </summary>
public partial class ArcWebView
{
    private readonly ArcScopedState<string> _currentSource = new(string.Empty);
    private readonly ArcScopedState<string> _documentTitle = new(string.Empty);
    private readonly ArcScopedState<bool> _canGoBack = new(false);
    private readonly ArcScopedState<bool> _canGoForward = new(false);
    private readonly ArcScopedState<bool> _isNavigating = new(false);
    private readonly ArcScopedState<bool> _isAirspaceOccluded = new(false);
    private readonly ArcScopedState<bool> _isWebViewFocused = new(false);
    private readonly ArcScopedState<string?> _lastError = new(null);
    private readonly ArcScopedState<int> _receivedMessageCount = new(0);
    private readonly ArcScopedState<int> _rejectedMessageCount = new(0);

    private NodeId _viewportHostNode;
    private IWebViewService? _resolvedService;
    private IWebViewController? _controller;
    private PortalOverlayManager? _resolvedOverlays;
    private FocusManager? _resolvedFocusManager;
    private string? _lastAppliedSource;
    private string? _lastAppliedHtml;
    private float _lastDpiScale = 1f;

    /// <summary>Active <see cref="IWebViewController"/> while mounted, or <see langword="null"/> before mount / after unmount.</summary>
    public IWebViewController? Controller => _controller;

    /// <summary>Capabilities reported by the underlying <see cref="IWebViewService"/>.</summary>
    public WebViewCapabilities Capabilities => (_resolvedService ?? WebViewService ?? UnsupportedWebViewService.Instance).Capabilities;

    /// <summary>True when the current platform runtime provides a supported WebView engine.</summary>
    public bool IsEngineSupported => Capabilities.IsSupported;

    /// <summary>Current top-level document URI reported by the WebView engine.</summary>
    public string CurrentSource => _currentSource.Value;

    /// <summary>Current HTML document title reported by the WebView engine.</summary>
    public string DocumentTitle => _documentTitle.Value;

    /// <summary>True when back history is available.</summary>
    public bool CanGoBack => _canGoBack.Value;

    /// <summary>True when forward history is available.</summary>
    public bool CanGoForward => _canGoForward.Value;

    /// <summary>True while a top-level navigation is currently in flight.</summary>
    public bool IsNavigating => _isNavigating.Value;

    /// <summary>True while hidden/frozen to prevent airspace bleed-through over an open <see cref="PortalOverlayManager"/> overlay.</summary>
    public bool IsAirspaceOccluded => _isAirspaceOccluded.Value;

    /// <summary>True while keyboard focus is inside the WebView host.</summary>
    public bool IsWebViewFocused => _isWebViewFocused.Value;

    /// <summary>True when the most recent navigation failed with an error.</summary>
    public bool HasNavigationError => !string.IsNullOrEmpty(_lastError.Value);

    /// <summary>Total number of authorized JS-&gt;C# messages received since mount.</summary>
    public int ReceivedMessageCount => _receivedMessageCount.Value;

    /// <summary>Total number of untrusted JS-&gt;C# messages rejected by the origin allowlist since mount.</summary>
    public int RejectedMessageCount => _rejectedMessageCount.Value;

    /// <summary>Viewport host <see cref="NodeId"/> in <see cref="NodeArena"/> whose layout bounds drive the native child window.</summary>
    public NodeId ViewportHostNode => _viewportHostNode;

    internal float SafeHeightPx => ArcEditorsProShared.SanitizeDimension(HeightPx, 280f, minValue: 80f);

    internal ArcIconName AddressIcon => CurrentSource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || CurrentSource.StartsWith("app://", StringComparison.OrdinalIgnoreCase)
        ? ArcIconName.Lock
        : ArcIconName.Globe;

    internal string DisplayAddressText
    {
        get
        {
            if (!string.IsNullOrEmpty(CurrentSource)) return CurrentSource;
            if (!string.IsNullOrEmpty(Source)) return Source;
            return !string.IsNullOrEmpty(Html) ? "about:blank (inline HTML)" : "about:blank";
        }
    }

    internal string DisplayTitleText
        => !string.IsNullOrWhiteSpace(DocumentTitle)
            ? DocumentTitle
            : DisplayAddressText;

    internal string EngineLabelText
    {
        get
        {
            var caps = Capabilities;
            return string.IsNullOrWhiteSpace(caps.EngineVersion)
                ? caps.EngineName
                : $"{caps.EngineName} {caps.EngineVersion}";
        }
    }

    internal string UnavailableReasonText
        => Capabilities.UnavailableReason ?? "Native WebView is not available on this platform.";

    internal string LastErrorText => _lastError.Value ?? string.Empty;

    internal string StatusBadgeText
    {
        get
        {
            if (!IsEngineSupported) return "Unsupported";
            if (IsAirspaceOccluded) return "Overlay Paused";
            if (IsNavigating) return "Loading...";
            return Capabilities.EngineName;
        }
    }

    internal string SurfaceSummaryText
    {
        get
        {
            var allowMode = AllowAllMessageOrigins
                ? "Origins: *"
                : AllowedMessageOrigins is { Count: > 0 } list
                    ? string.Create(CultureInfo.InvariantCulture, $"Origins: {list.Count} allowlisted")
                    : "Origins: locked";
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{EngineLabelText} · {allowMode} · Messages: {ReceivedMessageCount} ok / {RejectedMessageCount} blocked");
        }
    }

    /// <summary>Navigates the embedded WebView to <paramref name="uri"/> (<c>https://</c>, <c>file://</c>, or <c>app://</c>).</summary>
    public void Navigate(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return;
        _lastAppliedSource = uri;
        _lastError.Value = null;
        _controller?.Navigate(uri);
    }

    /// <summary>Loads an inline <paramref name="html"/> document directly into the embedded WebView.</summary>
    public void NavigateToString(string html)
    {
        var content = html ?? string.Empty;
        _lastAppliedHtml = content;
        _lastError.Value = null;
        _controller?.NavigateToString(content);
    }

    /// <summary>Navigates backward one entry in WebView history when <see cref="CanGoBack"/> is <see langword="true"/>.</summary>
    public bool GoBack() => _controller?.GoBack() == true;

    /// <summary>Navigates forward one entry in WebView history when <see cref="CanGoForward"/> is <see langword="true"/>.</summary>
    public bool GoForward() => _controller?.GoForward() == true;

    /// <summary>Reloads the current WebView document.</summary>
    public void Reload()
    {
        _lastError.Value = null;
        _controller?.Reload();
    }

    /// <summary>Stops any in-progress navigation.</summary>
    public void Stop()
    {
        _isNavigating.Value = false;
        _controller?.Stop();
    }

    /// <summary>Evaluates <paramref name="javascript"/> inside the active WebView document and returns the JSON-encoded result.</summary>
    public Task<string> EvaluateScriptAsync(string javascript, CancellationToken cancellationToken = default)
        => _controller is not null
            ? _controller.EvaluateScriptAsync(javascript, cancellationToken)
            : Task.FromResult("null");

    /// <summary>Registers an initialization <paramref name="javascript"/> snippet executed on every new document creation.</summary>
    public Task<string> AddInitScriptAsync(string javascript, CancellationToken cancellationToken = default)
        => _controller is not null
            ? _controller.AddInitScriptAsync(javascript, cancellationToken)
            : Task.FromResult(string.Empty);

    /// <summary>Removes a previously registered initialization script by <paramref name="scriptId"/>.</summary>
    public void RemoveInitScript(string scriptId) => _controller?.RemoveInitScript(scriptId);

    /// <summary>Posts a plain string message from C# to the web page (<c>window.chrome.webview</c>).</summary>
    public bool PostWebMessageAsString(string message) => _controller?.PostWebMessageAsString(message) == true;

    /// <summary>Posts a JSON message payload from C# to the web page (<c>window.chrome.webview</c>).</summary>
    public bool PostWebMessageAsJson(string jsonMessage) => _controller?.PostWebMessageAsJson(jsonMessage) == true;

    /// <summary>Transfers keyboard focus into the embedded WebView.</summary>
    public void FocusWebView(WebViewFocusReason reason = WebViewFocusReason.Programmatic)
    {
        if (MountedArena is { } arena && !_viewportHostNode.IsNone && arena.IsAlive(_viewportHostNode))
        {
            _resolvedFocusManager?.Focus(_viewportHostNode, FocusOrigin.Programmatic);
        }
        _isWebViewFocused.Value = true;
        _controller?.FocusWebView(reason);
    }

    /// <summary>
    /// Computes the clipped viewport rectangle of <see cref="ViewportHostNode"/> in <see cref="NodeArena"/>
    /// and updates the native child window's physical bounds and overlay airspace occlusion state.
    /// </summary>
    public void SyncNativeLayout(float dpiScale = 1f, bool? forceOccluded = null)
    {
        if (_controller is null || MountedArena is not { } arena || _viewportHostNode.IsNone || !arena.IsAlive(_viewportHostNode))
        {
            return;
        }

        if (float.IsFinite(dpiScale) && dpiScale > 0f)
        {
            _lastDpiScale = dpiScale;
        }

        var occluded = forceOccluded ?? (_resolvedOverlays?.HasOpenOverlays == true);
        if (_isAirspaceOccluded.Peek() != occluded)
        {
            _isAirspaceOccluded.Value = occluded;
        }
        _controller.SetAirspaceOccluded(occluded);

        var clipped = ComputeClippedViewportRect(arena, _viewportHostNode);
        _controller.UpdateBounds(clipped.X, clipped.Y, clipped.Width, clipped.Height, _lastDpiScale);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var scheduler = ReactiveScheduler.Current;
        _currentSource.Attach(ref disposables, scheduler);
        _documentTitle.Attach(ref disposables, scheduler);
        _canGoBack.Attach(ref disposables, scheduler);
        _canGoForward.Attach(ref disposables, scheduler);
        _isNavigating.Attach(ref disposables, scheduler);
        _isAirspaceOccluded.Attach(ref disposables, scheduler);
        _isWebViewFocused.Attach(ref disposables, scheduler);
        _lastError.Attach(ref disposables, scheduler);
        _receivedMessageCount.Attach(ref disposables, scheduler);
        _rejectedMessageCount.Attach(ref disposables, scheduler);

        _resolvedService = WebViewService ?? WebViewAmbient.TryGet(ctx.Arena) ?? UnsupportedWebViewService.Instance;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        _resolvedService = WebViewService ?? WebViewAmbient.TryGet(arena) ?? UnsupportedWebViewService.Instance;
        _resolvedOverlays = OverlayManager ?? PortalOverlayManager.TryGetForArena(arena);
        _resolvedFocusManager = FocusManager ?? _resolvedOverlays?.FocusManager;

        var creationOptions = new WebViewCreationOptions
        {
            UserDataFolder = UserDataFolder,
            CustomUserAgent = CustomUserAgent,
            AllowedMessageOrigins = AllowedMessageOrigins,
            AllowAllMessageOrigins = AllowAllMessageOrigins,
            EnableDevTools = EnableDevTools,
            EnableDefaultContextMenu = EnableDefaultContextMenu,
            EnableBuiltInErrorPage = EnableBuiltInErrorPage,
            VirtualHostMappings = VirtualHostMappings,
            ResourceRequestHandler = ResourceRequestHandler
        };

        var controller = _resolvedService.CreateController(creationOptions);
        _controller = controller;
        _lastAppliedSource = null;
        _lastAppliedHtml = null;

        controller.NavigationStarting += HandleControllerNavigationStarting;
        controller.NavigationCompleted += HandleControllerNavigationCompleted;
        controller.SourceChanged += HandleControllerSourceChanged;
        controller.DocumentTitleChanged += HandleControllerTitleChanged;
        controller.WebMessageReceived += HandleControllerMessageReceived;
        controller.WebMessageRejected += HandleControllerMessageRejected;
        controller.MoveFocusOutRequested += HandleControllerMoveFocusOut;

        disposables.Add(new ActionDisposable(TeardownController));

        if (_resolvedOverlays is { } overlays)
        {
            void OnOverlayOpened(OverlayEntry entry)
            {
                _ = entry;
                UpdateOverlayOcclusion(overlays);
            }

            void OnOverlayClosed(OverlayEntry entry, OverlayDismissReason reason)
            {
                _ = entry;
                _ = reason;
                UpdateOverlayOcclusion(overlays);
            }

            overlays.OverlayOpened += OnOverlayOpened;
            overlays.OverlayClosed += OnOverlayClosed;
            UpdateOverlayOcclusion(overlays);

            disposables.Add(new ActionDisposable(() =>
            {
                overlays.OverlayOpened -= OnOverlayOpened;
                overlays.OverlayClosed -= OnOverlayClosed;
            }));
        }

        disposables.Add(WebViewAmbient.SubscribeFrameSync(arena, (dpiScale, hasOpenOverlays) =>
        {
            var effectivelyOccluded = hasOpenOverlays || (_resolvedOverlays?.HasOpenOverlays == true);
            SyncNativeLayout(dpiScale, effectivelyOccluded);
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            var src = Source;
            var html = Html;
            if (!string.IsNullOrEmpty(html))
            {
                if (!string.Equals(_lastAppliedHtml, html, StringComparison.Ordinal))
                {
                    NavigateToString(html);
                }
            }
            else if (!string.IsNullOrWhiteSpace(src))
            {
                if (!string.Equals(_lastAppliedSource, src, StringComparison.Ordinal))
                {
                    Navigate(src);
                }
            }

            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(DocumentTitle) ? "Embedded WebView" : DocumentTitle,
            value: DisplayAddressText,
            isFocusable: false);

        if (!_viewportHostNode.IsNone && arena.IsAlive(_viewportHostNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _viewportHostNode,
                role: SemanticsRole.Group,
                name: DisplayTitleText,
                value: StatusBadgeText,
                isFocusable: true);
        }
    }

    private void UpdateOverlayOcclusion(PortalOverlayManager overlays)
    {
        var occluded = overlays.HasOpenOverlays;
        _isAirspaceOccluded.Value = occluded;
        _controller?.SetAirspaceOccluded(occluded);
    }

    private void TeardownController()
    {
        var ctrl = _controller;
        _controller = null;
        _resolvedService = null;
        _resolvedOverlays = null;
        _resolvedFocusManager = null;
        if (ctrl is null) return;

        ctrl.NavigationStarting -= HandleControllerNavigationStarting;
        ctrl.NavigationCompleted -= HandleControllerNavigationCompleted;
        ctrl.SourceChanged -= HandleControllerSourceChanged;
        ctrl.DocumentTitleChanged -= HandleControllerTitleChanged;
        ctrl.WebMessageReceived -= HandleControllerMessageReceived;
        ctrl.WebMessageRejected -= HandleControllerMessageRejected;
        ctrl.MoveFocusOutRequested -= HandleControllerMoveFocusOut;
        ctrl.Dispose();
    }

    private void HandleControllerNavigationStarting(WebViewNavigationStartingArgs args)
    {
        _isNavigating.Value = true;
        _lastError.Value = null;
        OnNavigationStarting?.Invoke(args);
        if (args.Cancel)
        {
            _isNavigating.Value = false;
        }
    }

    private void HandleControllerNavigationCompleted(WebViewNavigationCompletedArgs args)
    {
        _isNavigating.Value = false;
        if (_controller is { } ctrl)
        {
            _canGoBack.Value = ctrl.CanGoBack;
            _canGoForward.Value = ctrl.CanGoForward;
            if (!string.IsNullOrEmpty(ctrl.Source)) _currentSource.Value = ctrl.Source;
            if (!string.IsNullOrEmpty(ctrl.DocumentTitle)) _documentTitle.Value = ctrl.DocumentTitle;
        }
        _lastError.Value = args.IsSuccess ? null : (args.ErrorDescription ?? $"Navigation failed ({args.WebErrorStatus}).");
        OnNavigationCompleted?.Invoke(args);
    }

    private void HandleControllerSourceChanged(string uri)
    {
        _currentSource.Value = uri;
        if (_controller is { } ctrl)
        {
            _canGoBack.Value = ctrl.CanGoBack;
            _canGoForward.Value = ctrl.CanGoForward;
        }
        OnSourceChanged?.Invoke(uri);
    }

    private void HandleControllerTitleChanged(string title)
    {
        _documentTitle.Value = title;
        OnTitleChanged?.Invoke(title);
    }

    private void HandleControllerMessageReceived(WebViewMessageReceivedArgs args)
    {
        _receivedMessageCount.Value = _receivedMessageCount.Peek() + 1;
        OnWebMessageReceived?.Invoke(args);
    }

    private void HandleControllerMessageRejected(WebViewMessageRejectedArgs args)
    {
        _rejectedMessageCount.Value = _rejectedMessageCount.Peek() + 1;
        OnWebMessageRejected?.Invoke(args);
    }

    private void HandleControllerMoveFocusOut(WebViewFocusReason reason)
    {
        _isWebViewFocused.Value = false;
        MoveSurroundingWowUiFocus(backward: reason == WebViewFocusReason.Previous);
    }

    private void HandleBackClick(RoutedEvent evt)
    {
        _ = evt;
        _ = GoBack();
    }

    private void HandleForwardClick(RoutedEvent evt)
    {
        _ = evt;
        _ = GoForward();
    }

    private void HandleReloadOrStopClick(RoutedEvent evt)
    {
        _ = evt;
        if (IsNavigating) Stop();
        else Reload();
    }

    private void HandleRetryClick(RoutedEvent evt)
    {
        _ = evt;
        Reload();
    }

    private void HandleViewportFocus(RoutedEvent evt)
    {
        _ = evt;
        _isWebViewFocused.Value = true;
        if (!IsAirspaceOccluded)
        {
            _controller?.FocusWebView(WebViewFocusReason.Programmatic);
        }
    }

    private void HandleViewportBlur(RoutedEvent evt)
    {
        _ = evt;
        _isWebViewFocused.Value = false;
    }

    private void HandleViewportKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Tab)
        {
            var backward = (evt.Modifiers & KeyModifiers.Shift) != 0;
            if (MoveSurroundingWowUiFocus(backward))
            {
                evt.PreventDefault();
            }
        }
        else if (key == VirtualKey.F5)
        {
            evt.PreventDefault();
            Reload();
        }
    }

    private bool MoveSurroundingWowUiFocus(bool backward)
    {
        if (MountedArena is not { } arena || _resolvedFocusManager is not { } fm || RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return false;
        }

        var scopeRoot = RootNode;
        while (true)
        {
            var parent = arena.GetTopology(scopeRoot).Parent;
            if (parent.IsNone || !arena.IsAlive(parent)) break;
            scopeRoot = parent;
        }

        var target = backward ? fm.MoveFocusPrevious(scopeRoot) : fm.MoveFocusNext(scopeRoot);
        return !target.IsNone;
    }

    private static LayoutRect ComputeClippedViewportRect(NodeArena arena, NodeId node)
    {
        var rect = OverlayPositioner.ComputeNodeViewportRect(arena, node);
        var x1 = rect.X;
        var y1 = rect.Y;
        var x2 = rect.X + rect.Width;
        var y2 = rect.Y + rect.Height;

        var cur = arena.GetTopology(node).Parent;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (arena.GetTag(cur) == ElementTag.ScrollView)
            {
                var clip = OverlayPositioner.ComputeNodeViewportRect(arena, cur);
                x1 = MathF.Max(x1, clip.X);
                y1 = MathF.Max(y1, clip.Y);
                x2 = MathF.Min(x2, clip.X + clip.Width);
                y2 = MathF.Min(y2, clip.Y + clip.Height);
            }
            cur = arena.GetTopology(cur).Parent;
        }

        var w = MathF.Max(0f, x2 - x1);
        var h = MathF.Max(0f, y2 - y1);
        return new LayoutRect(x1, y1, w, h);
    }
}
