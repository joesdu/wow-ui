using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.Hosting;
using WowUI.HotReload;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.Desktop;

/// <summary>
/// A <c>.wowui</c> source file and component <see cref="ComponentStyleKey.ScopeId"/> pair watched by
/// Debug Hot Reload's sub-100ms style and template fast path.
/// </summary>
public readonly record struct WowUiWatchEntry(string FilePath, ushort ScopeId);

/// <summary>
/// Configuration for <see cref="WowUIDeveloperToolsExtensions.UseDeveloperTools"/>.
/// Entirely trimmed away in Release / Native AOT builds when <see cref="DevToolsFeature.IsSupported"/> and
/// <see cref="HotReloadFeature.IsSupported"/> are <see langword="false"/>.
/// </summary>
public sealed class WowUIDeveloperToolsOptions
{
    /// <summary>Enables the native in-app F12 DevTools panel and element picker when <see cref="DevToolsFeature.IsSupported"/> is true. Default <see langword="true"/>.</summary>
    public bool EnableDevTools { get; set; } = true;

    /// <summary>Opens the F12 DevTools panel automatically when a window starts. Default <see langword="false"/>.</summary>
    public bool OpenDevToolsOnStartup { get; set; }

    /// <summary>When <see langword="true"/> (default), toggles layout bounds outlines on when opening F12 DevTools.</summary>
    public bool ShowLayoutBoundsOnOpen { get; set; } = true;

    /// <summary>Initial viewport dock edge for the in-app F12 DevTools panel. Default <see cref="DevToolsDockPosition.Right"/>.</summary>
    public DevToolsDockPosition InitialDockPosition { get; set; } = DevToolsDockPosition.Right;

    /// <summary>
    /// When <see langword="true"/>, reserves right/bottom padding on the inspected root so the app reflows alongside
    /// the docked F12 panel (Chrome split-dock behavior). Default <see langword="false"/> (toggleable live via header <c>Split</c>/<c>Float</c>).
    /// </summary>
    public bool SplitViewportOnOpen { get; set; }

    /// <summary>Keyboard shortcut toggling the in-app DevTools panel. Default <see cref="VirtualKey.F12"/>.</summary>
    public VirtualKey ToggleKey { get; set; } = VirtualKey.F12;

    /// <summary>Enables Chrome-style <c>Ctrl+Shift+C</c> interactive element picker toggle. Default <see langword="true"/>.</summary>
    public bool EnableElementPickerShortcut { get; set; } = true;

    /// <summary>
    /// Optional loopback HTTP/WebSocket port for <see cref="DevToolsRemoteServer"/> on the primary window
    /// (<c>0</c> = disabled; for example <c>9229</c> to inspect from an external browser). Default <c>0</c>.
    /// </summary>
    public int RemoteServerPort { get; set; }

    /// <summary>Optional callback handling theme preset/color/motion changes triggered from the DevTools Tokens tab.</summary>
    public Action<WowUIContext, DevToolsThemeUpdateRequest>? OnThemeUpdateRequested { get; set; }

    /// <summary>
    /// Enables Debug dual-path Hot Reload (<c>MetadataUpdateHandler</c> full remount + optional <c>.wowui</c>
    /// sub-100ms style/template fast path) when <see cref="HotReloadFeature.IsSupported"/> is true. Default <see langword="true"/>.
    /// </summary>
    public bool EnableHotReload { get; set; } = true;

    /// <summary>Optional explicit <see cref="HotReloadSession"/> override (defaults to <see cref="HotReloadSession.Default"/>).</summary>
    public HotReloadSession? HotReloadSession { get; set; }

    /// <summary>Optional project root directory used to enforce <c>WOW022</c> containment when watching <c>.wowui</c> files.</summary>
    public string? ProjectRoot { get; set; }

    /// <summary>Registered <c>.wowui</c> files monitored by the sub-100ms style &amp; template fast path on mounted root components.</summary>
    public List<WowUiWatchEntry> WatchedWowUiFiles { get; } = [];

    /// <summary>Enables OS <see cref="FileSystemWatcher"/> instances for watched <c>.wowui</c> files (set <see langword="false"/> for deterministic tests).</summary>
    public bool EnableFileSystemWatcher { get; set; } = true;

    /// <summary>Debounce duration coalescing OS file-save notifications for fast-path hot reload. Default 15 ms.</summary>
    public TimeSpan StyleWatchDebounceDelay { get; set; } = TimeSpan.FromMilliseconds(15);

    /// <summary>Optional custom state capture hook invoked before Hot Reload remounts a root component (in addition to <see cref="IHotReloadState"/>).</summary>
    public Action<WowComponent, HotReloadStateBag>? CaptureRootState { get; set; }

    /// <summary>Optional custom state restore hook invoked after Hot Reload remounts a root component (in addition to <see cref="IHotReloadState"/>).</summary>
    public Action<WowComponent, HotReloadStateBag>? RestoreRootState { get; set; }

    /// <summary>Optional callback invoked on the UI thread after each Hot Reload remount, style swap, or template patch.</summary>
    public Action<HotReloadResult>? OnHotReloaded { get; set; }

    /// <summary>Optional callback invoked when fast-path <c>.wowui</c> parsing produces diagnostics.</summary>
    public Action<IReadOnlyList<HotReloadStyleDiagnostic>>? OnHotReloadDiagnostics { get; set; }

    /// <summary>Optional callback invoked when Hot Reload encounters a remount exception (the previous UI stays alive).</summary>
    public Action<Exception>? OnHotReloadError { get; set; }

    /// <summary>Registers a <c>.wowui</c> source file and its <see cref="ComponentStyleKey"/> for sub-100ms style &amp; template fast-path hot reload.</summary>
    public WowUIDeveloperToolsOptions WatchWowUiFile(string filePath, ComponentStyleKey styleKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        WatchedWowUiFiles.Add(new WowUiWatchEntry(filePath, styleKey.ScopeId));
        return this;
    }
}

/// <summary>
/// Trim-friendly per-window controller exposing Debug in-app F12 DevTools and Hot Reload state without
/// requiring callers or Release / Native AOT builds to reference DevTools or HotReload implementation types.
/// </summary>
public interface IWowUIDeveloperTools
{
    /// <summary>True when in-app F12 DevTools are enabled for this window session.</summary>
    bool IsDevToolsEnabled { get; }

    /// <summary>True while the native in-app F12 DevTools panel is mounted and visible.</summary>
    bool IsDevToolsOpen { get; }

    /// <summary>True while the Chrome-style interactive element picker (<c>Ctrl+Shift+C</c>) is active.</summary>
    bool IsElementPickerActive { get; }

    /// <summary>True when Debug Hot Reload is active for this window's mounted root component.</summary>
    bool IsHotReloadEnabled { get; }

    /// <summary>Number of successful full Hot Reload remounts completed on this window's root component.</summary>
    int HotReloadGeneration { get; }

    /// <summary>Number of successful sub-100ms style fast-path swaps completed on this window's root component.</summary>
    int StyleSwapGeneration { get; }

    /// <summary>Number of successful sub-100ms template fast-path patches completed on this window's root component.</summary>
    int TemplatePatchGeneration { get; }

    /// <summary>Remote DevTools HTTP URL when <see cref="WowUIDeveloperToolsOptions.RemoteServerPort"/> is active, otherwise <see langword="null"/>.</summary>
    string? RemoteEndpointUrl { get; }

    /// <summary>Opens the native in-app F12 DevTools panel.</summary>
    void OpenDevTools();

    /// <summary>Closes and unmounts the native in-app F12 DevTools panel (zero idle steady-state overhead).</summary>
    void CloseDevTools();

    /// <summary>Toggles the native in-app F12 DevTools panel open or closed.</summary>
    void ToggleDevTools();

    /// <summary>Activates or deactivates the interactive element picker.</summary>
    void SetElementPickerActive(bool active);

    /// <summary>Refreshes the open F12 DevTools panel snapshot immediately.</summary>
    void RefreshDevTools();
}

/// <summary>
/// Extension methods enabling out-of-the-box Debug dual-path Hot Reload and native in-app F12 DevTools on
/// <see cref="WowUIDesktopApplicationBuilder"/>. Statically trimmed to zero bytes in Release / Native AOT builds.
/// </summary>
public static class WowUIDeveloperToolsExtensions
{
    /// <summary>
    /// Enables Debug dual-path Hot Reload (<c>MetadataUpdateHandler</c> full remount + sub-100ms <c>.wowui</c>
    /// style/template fast path) and native in-app F12 DevTools (with <c>Ctrl+Shift+C</c> element picker and
    /// optional remote server). In Release / Native AOT builds where both <see cref="DevToolsFeature.IsSupported"/>
    /// and <see cref="HotReloadFeature.IsSupported"/> are <see langword="false"/>, this call is a zero-overhead no-op
    /// and all DevTools/HotReload assemblies are trimmed out completely.
    /// </summary>
    public static WowUIDesktopApplicationBuilder UseDeveloperTools(
        this WowUIDesktopApplicationBuilder builder,
        Action<WowUIDeveloperToolsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!DevToolsFeature.IsSupported && !HotReloadFeature.IsSupported)
        {
            return builder;
        }

        var options = new WowUIDeveloperToolsOptions();
        var section = builder.Configuration.GetSection("WowUI:DevTools");
        if (bool.TryParse(section["OpenOnStartup"], out var openOnStartup))
        {
            options.OpenDevToolsOnStartup = openOnStartup;
        }
        if (bool.TryParse(section["SplitViewport"], out var splitViewport))
        {
            options.SplitViewportOnOpen = splitViewport;
        }
        if (int.TryParse(section["RemotePort"], out var remotePort) && remotePort is >= 0 and <= 65535)
        {
            options.RemoteServerPort = remotePort;
        }
        configure?.Invoke(options);
        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton<IWowUIDeveloperToolsRuntime, WowUIDeveloperToolsRuntime>();
        return builder;
    }

    /// <summary>
    /// Returns the live <see cref="DevToolsAgent"/> attached to <paramref name="session"/> in Debug builds,
    /// or <see langword="null"/> when DevTools are disabled or trimmed.
    /// </summary>
    public static DevToolsAgent? TryGetDevToolsAgent(this WowUIDesktopSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!DevToolsFeature.IsSupported) return null;
        return session.DeveloperToolsAttachment is WowUIDeveloperToolsAttachment impl ? impl.Agent : null;
    }

    /// <summary>
    /// Returns the live <see cref="InAppDevToolsPanel"/> attached to <paramref name="session"/> in Debug builds,
    /// or <see langword="null"/> when DevTools are disabled or trimmed.
    /// </summary>
    public static InAppDevToolsPanel? TryGetDevToolsPanel(this WowUIDesktopSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!DevToolsFeature.IsSupported) return null;
        return session.DeveloperToolsAttachment is WowUIDeveloperToolsAttachment impl ? impl.Panel : null;
    }

    /// <summary>
    /// Deterministically feeds updated <c>.wowui</c> source text into the watched fast-path style/template subscription
    /// for <paramref name="filePath"/> (Debug / test helper; returns <see cref="WowUiChangeClassification.Unchanged"/> when trimmed).
    /// </summary>
    public static WowUiChangeClassification TryProcessHotReloadSourceChange(
        this WowUIDesktopSession session,
        string filePath,
        string nextSource)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(nextSource);
        if (!HotReloadFeature.IsSupported) return WowUiChangeClassification.Unchanged;
        return session.DeveloperToolsAttachment is WowUIDeveloperToolsAttachment impl
            ? impl.ProcessWatchedSourceChange(filePath, nextSource)
            : WowUiChangeClassification.Unchanged;
    }

    /// <summary>Trim-safe bridge forwarding custom input router key-down events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsKeyDown(this WowUIDesktopSession session, VirtualKey key, KeyModifiers modifiers)
        => DevToolsFeature.IsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandleKeyDown(key, modifiers);

    /// <summary>Trim-safe bridge forwarding custom input router pointer-move events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsPointerMoved(this WowUIDesktopSession session, NodeId hit)
        => DevToolsFeature.IsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandlePointerMoved(hit);

    /// <summary>Trim-safe bridge forwarding custom input router pointer-down events to Debug F12 DevTools (returns true if consumed by picker).</summary>
    public static bool TryHandleDevToolsPointerDown(this WowUIDesktopSession session, NodeId hit)
        => DevToolsFeature.IsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandlePointerDown(hit);

    /// <summary>Trim-safe bridge forwarding custom input router pointer-up events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsPointerUp(this WowUIDesktopSession session)
        => DevToolsFeature.IsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandlePointerUp();

    /// <summary>Trim-safe bridge forwarding custom input router mouse-wheel events to Debug F12 DevTools.</summary>
    public static bool TryHandleDevToolsMouseWheel(this WowUIDesktopSession session, MouseWheelEvent wheel, NodeId hit)
        => DevToolsFeature.IsSupported && session.DeveloperToolsAttachment is { } dev && dev.HandleMouseWheel(wheel, hit);

    /// <summary>Trim-safe bridge returning a DevTools-specific cursor (e.g. resize splitter) when hovering inside the F12 panel.</summary>
    public static CursorKind? TryResolveDevToolsCursor(this WowUIDesktopSession session, NodeId hit)
        => DevToolsFeature.IsSupported && session.DeveloperToolsAttachment is { } dev ? dev.ResolveCursor(hit) : null;
}

/// <summary>
/// Internal zero-DevTools-dependency runtime factory resolved by <see cref="WowUIDesktopSession"/> only when
/// <see cref="DevToolsFeature.IsSupported"/> or <see cref="HotReloadFeature.IsSupported"/> is true.
/// </summary>
internal interface IWowUIDeveloperToolsRuntime
{
    IWowUIDeveloperToolsAttachment Attach(WowUIDesktopSession session, bool isPrimaryWindow);
}

/// <summary>
/// Internal per-window bridge between <see cref="WowUIDesktopSession"/> / <see cref="WowUIDesktopInputRouter"/>
/// and the Debug-only DevTools + HotReload implementation (contains no DevTools/HotReload types in its signature
/// so Release / Native AOT builds trim the concrete implementation completely).
/// </summary>
internal interface IWowUIDeveloperToolsAttachment : IWowUIDeveloperTools, IDisposable
{
    bool OwnsRootComponent { get; }

    bool TryMountHotReloadRoot<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(
        IServiceProvider services,
        bool isSingletonService)
        where TRoot : WowComponent;

    void OnRootMounted();
    void OnFirstFrameStarting();
    void OnThemeApplied(in ResolvedTheme theme);

    bool HandleKeyDown(VirtualKey key, KeyModifiers modifiers);
    bool HandlePointerMoved(NodeId hit);
    bool HandlePointerDown(NodeId hit);
    bool HandlePointerUp();
    bool HandleMouseWheel(MouseWheelEvent wheel, NodeId hit);
    CursorKind? ResolveCursor(NodeId hit);
}

internal sealed class WowUIDeveloperToolsRuntime(WowUIDeveloperToolsOptions options) : IWowUIDeveloperToolsRuntime
{
    private static int s_nextMountId;

    public IWowUIDeveloperToolsAttachment Attach(WowUIDesktopSession session, bool isPrimaryWindow)
        => new WowUIDeveloperToolsAttachment(session, options, isPrimaryWindow, Interlocked.Increment(ref s_nextMountId));
}

internal sealed class WowUIDeveloperToolsAttachment : IWowUIDeveloperToolsAttachment
{
    private readonly WowUIDesktopSession _session;
    private readonly WowUIDeveloperToolsOptions _options;
    private readonly List<(string FilePath, IHotReloadStyleSubscription Subscription)> _styleWatchers = [];
    private DevToolsAgent? _agent;
    private InAppDevToolsPanel? _panel;
    private DevToolsRemoteServer? _remoteServer;
    private Action? _disposeHotReloadMount;
    private Func<int>? _reloadGenGetter;
    private Func<int>? _styleSwapGenGetter;
    private Func<int>? _templatePatchGenGetter;
    private bool _openOnStartupPending;
    private bool _pickerConsumedDown;
    private bool _reapplyingHotStyles;
    private bool _disposed;

    public WowUIDeveloperToolsAttachment(
        WowUIDesktopSession session,
        WowUIDeveloperToolsOptions options,
        bool isPrimaryWindow,
        int mountId)
    {
        _session = session;
        _options = options;
        MountId = mountId;

        if (DevToolsFeature.IsSupported && options.EnableDevTools)
        {
            InitializeDevTools(isPrimaryWindow);
        }
    }

    internal int MountId { get; }
    internal DevToolsAgent? Agent => _agent;
    internal InAppDevToolsPanel? Panel => _panel;

    public bool OwnsRootComponent => _disposeHotReloadMount is not null;
    public bool IsDevToolsEnabled => _agent is not null && _panel is not null;
    public bool IsDevToolsOpen => _panel is { IsOpen: true };
    public bool IsElementPickerActive => _agent is { Overlay.IsPickerActive: true };
    public bool IsHotReloadEnabled => _disposeHotReloadMount is not null;
    public int HotReloadGeneration => _reloadGenGetter?.Invoke() ?? 0;
    public int StyleSwapGeneration => _styleSwapGenGetter?.Invoke() ?? 0;
    public int TemplatePatchGeneration => _templatePatchGenGetter?.Invoke() ?? 0;
    public string? RemoteEndpointUrl => _remoteServer?.EndpointUrl;

    private void InitializeDevTools(bool isPrimaryWindow)
    {
        var styleCache = _session.Context.ActiveStyleCache ?? _session.DefaultStyleCache;
        _agent = new DevToolsAgent(
            _session.Arena,
            _session.Pipeline,
            _session.Backend,
            _session.Scheduler,
            styleCache,
            _session.ResolveEffectiveTheme);
        _agent.OnWakeRequested = _session.Window.PostWakeUp;
        if (_options.OnThemeUpdateRequested is { } onThemeReq)
        {
            _agent.OnThemeUpdateRequested = req => onThemeReq(_session.Context, req);
        }
        else
        {
            _agent.OnThemeUpdateRequested = HandleDefaultThemeUpdate;
        }
        _agent.AttachOverlay(_session.Context.Root);

        _panel = new InAppDevToolsPanel(_agent, () => _session.Context.Root)
        {
            DockPosition = _options.InitialDockPosition,
            SplitViewport = _options.SplitViewportOnOpen,
            Clipboard = _session.Platform.Clipboard,
            OnCloseRequested = CloseDevTools
        };
        _openOnStartupPending = _options.OpenDevToolsOnStartup;

        if (isPrimaryWindow && _options.RemoteServerPort > 0)
        {
            try
            {
                var server = new DevToolsRemoteServer(_agent, () => _session.Context.Root, _options.RemoteServerPort);
                server.Start();
                _remoteServer = server;
                _panel.RemoteEndpointUrl = server.EndpointUrl;
                _panel.OnOpenRemoteRequested = () => TryOpenRemoteBrowser(server.EndpointUrl);
            }
            catch
            {
                _remoteServer?.Dispose();
                _remoteServer = null;
            }
        }
    }

    public bool TryMountHotReloadRoot<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRoot>(
        IServiceProvider services,
        bool isSingletonService)
        where TRoot : WowComponent
    {
        if (_disposed || !HotReloadFeature.IsSupported || !_options.EnableHotReload || isSingletonService)
        {
            return false;
        }

        var key = $"{typeof(TRoot).Name}#{MountId}";
        var handle = HotReloadHost.Mount(new HotReloadMountOptions<TRoot>
        {
            Key = key,
            Arena = _session.Arena,
            ParentNode = _session.Context.Root,
            Scheduler = _session.Scheduler,
            Session = _options.HotReloadSession,
            InitialStyleCache = _session.Context.ActiveStyleCache,
            Factory = () => services.GetService<TRoot>() ?? ActivatorUtilities.CreateInstance<TRoot>(services),
            BeforeUnmount = ClearTransientDevToolsState,
            WakeUiLoop = _session.Window.PostWakeUp,
            CaptureState = _options.CaptureRootState is { } cap ? (c, bag) => cap(c, bag) : null,
            RestoreState = _options.RestoreRootState is { } rest ? (c, bag) => rest(c, bag) : null,
            ConfigureAndApplyTheme = (component, _, _) =>
            {
                _session.AttachHotReloadedRoot(component);
                _session.ApplyTheme();
                RefreshDevTools();
            },
            OnError = _options.OnHotReloadError
        });

        handle.Reloaded += result =>
        {
            _options.OnHotReloaded?.Invoke(result);
            RefreshDevTools();
            _session.Pipeline.RequestFrame();
        };

        _disposeHotReloadMount = handle.Dispose;
        _reloadGenGetter = () => handle.ReloadGeneration;
        _styleSwapGenGetter = () => handle.StyleSwapGeneration;
        _templatePatchGenGetter = () => handle.TemplatePatchGeneration;

        for (var i = 0; i < _options.WatchedWowUiFiles.Count; i++)
        {
            var entry = _options.WatchedWowUiFiles[i];
            if (_options.EnableFileSystemWatcher && !File.Exists(entry.FilePath))
            {
                continue;
            }

            var sub = HotReloadHost.AttachStyleWatcher(handle, new WowUiStyleWatcherOptions
            {
                FilePath = entry.FilePath,
                ScopeId = entry.ScopeId,
                ProjectRoot = _options.ProjectRoot,
                ThemeProvider = _session.ResolveEffectiveTheme,
                DebounceDelay = _options.StyleWatchDebounceDelay,
                EnableFileSystemWatcher = _options.EnableFileSystemWatcher,
                OnStyleSwapped = (_, _) =>
                {
                    RefreshDevTools();
                    _session.Pipeline.RequestFrame();
                },
                OnTemplatePatched = _ =>
                {
                    RefreshDevTools();
                    _session.Pipeline.RequestFrame();
                },
                OnDiagnostics = _options.OnHotReloadDiagnostics
            });
            if (sub is not null)
            {
                _styleWatchers.Add((entry.FilePath, sub));
            }
        }

        OnRootMounted();
        return true;
    }

    public void OnRootMounted()
    {
        if (_openOnStartupPending && IsDevToolsEnabled)
        {
            _openOnStartupPending = false;
            OpenDevTools();
        }
        else if (IsDevToolsOpen)
        {
            RefreshDevTools();
        }
    }

    public void OnFirstFrameStarting()
    {
        if (_openOnStartupPending && IsDevToolsEnabled)
        {
            _openOnStartupPending = false;
            OpenDevTools();
        }
    }

    public void OnThemeApplied(in ResolvedTheme theme)
    {
        if (_disposed) return;

        if (!_reapplyingHotStyles && _styleWatchers.Count > 0)
        {
            _reapplyingHotStyles = true;
            try
            {
                for (var i = 0; i < _styleWatchers.Count; i++)
                {
                    _ = _styleWatchers[i].Subscription.ReapplyForTheme(in theme);
                }
            }
            finally
            {
                _reapplyingHotStyles = false;
            }
        }

        if (IsDevToolsOpen)
        {
            _panel!.Refresh();
        }
    }

    public void OpenDevTools()
    {
        if (_disposed || _agent is null || _panel is null) return;
        _openOnStartupPending = false;
        using var scope = _session.EnterSchedulerScope();

        if (_options.ShowLayoutBoundsOnOpen)
        {
            _agent.Overlay.ShowLayoutBounds = true;
        }

        if (!_panel.IsOpen)
        {
            _panel.Mount(_session.Arena, _session.Context.Root);
        }
        else
        {
            _panel.Refresh();
        }

        StyleResolver.ResolveDirtyTree(_session.Arena, _session.Context.Root);
        _session.Pipeline.RequestFrame();
    }

    public void CloseDevTools()
    {
        if (_disposed || _agent is null || _panel is null) return;
        _openOnStartupPending = false;
        using var scope = _session.EnterSchedulerScope();

        if (_panel.IsOpen)
        {
            _panel.Unmount(_session.Arena);
        }

        _pickerConsumedDown = false;
        _agent.Overlay.IsPickerActive = false;
        _agent.Overlay.ShowLayoutBounds = false;
        _agent.Overlay.HoveredNode = NodeId.None;
        _agent.Overlay.SelectedNode = NodeId.None;
        _session.Window.SetCursor(CursorKind.Default);
        _session.Pipeline.RequestFrame();
    }

    public void ToggleDevTools()
    {
        if (IsDevToolsOpen)
        {
            CloseDevTools();
        }
        else
        {
            OpenDevTools();
        }
    }

    public void SetElementPickerActive(bool active)
    {
        if (_disposed || _agent is null || _panel is null) return;
        if (active && !_panel.IsOpen)
        {
            OpenDevTools();
        }

        _agent.Overlay.IsPickerActive = active;
        if (!active)
        {
            _agent.Overlay.HoveredNode = NodeId.None;
            _session.Window.SetCursor(CursorKind.Default);
        }
        _session.Pipeline.RequestFrame();
    }

    public void RefreshDevTools()
    {
        if (_disposed || _panel is not { IsOpen: true }) return;
        _panel.Refresh();
    }

    internal WowUiChangeClassification ProcessWatchedSourceChange(string filePath, string nextSource)
    {
        if (_disposed || _styleWatchers.Count == 0) return WowUiChangeClassification.Unchanged;
        var fullTarget = TryNormalizePath(filePath);
        for (var i = 0; i < _styleWatchers.Count; i++)
        {
            var entryPath = TryNormalizePath(_styleWatchers[i].FilePath);
            if (string.Equals(entryPath, fullTarget, StringComparison.OrdinalIgnoreCase))
            {
                return _styleWatchers[i].Subscription.ProcessSourceChange(nextSource);
            }
        }
        return WowUiChangeClassification.Unchanged;
    }

    public bool HandleKeyDown(VirtualKey key, KeyModifiers modifiers)
    {
        if (_disposed || _agent is null || _panel is null) return false;

        if (key == _options.ToggleKey && modifiers == KeyModifiers.None)
        {
            ToggleDevTools();
            return true;
        }

        if (_options.EnableElementPickerShortcut
            && key == VirtualKey.C
            && (modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) == (KeyModifiers.Control | KeyModifiers.Shift)
            && (modifiers & (KeyModifiers.Alt | KeyModifiers.Meta)) == 0)
        {
            SetElementPickerActive(!_agent.Overlay.IsPickerActive);
            return true;
        }

        if (key == VirtualKey.Escape && _agent.Overlay.IsPickerActive)
        {
            SetElementPickerActive(false);
            return true;
        }

        if (_panel.IsOpen && _panel.HandlePanelKeyDown(key, modifiers))
        {
            return true;
        }

        return false;
    }

    public bool HandlePointerMoved(NodeId hit)
    {
        if (_disposed || _agent is null || _panel is null) return false;
        if (!_panel.IsOpen && !_agent.Overlay.IsPickerActive) return false;

        if (!hit.IsNone && _agent.IsNodeExcluded(hit))
        {
            _agent.Overlay.HoveredNode = _panel.TryGetTreeRowTarget(hit, out var rowTarget)
                ? rowTarget
                : NodeId.None;
            return false;
        }

        _agent.Overlay.HoveredNode = hit;

        if (_agent.Overlay.IsPickerActive && !hit.IsNone)
        {
            _session.Window.SetCursor(CursorKind.Crosshair);
            return true;
        }

        return false;
    }

    public bool HandlePointerDown(NodeId hit)
    {
        if (_disposed || _agent is null || _panel is null) return false;

        if (_agent.Overlay.IsPickerActive && !hit.IsNone && _session.Arena.IsAlive(hit) && !_agent.IsNodeExcluded(hit))
        {
            _pickerConsumedDown = true;
            _agent.Overlay.HoveredNode = NodeId.None;
            _agent.Overlay.SelectedNode = hit;
            _agent.Overlay.IsPickerActive = false;
            if (_panel.IsOpen)
            {
                _panel.SelectTab(DevToolsTab.Elements);
            }
            _session.Window.SetCursor(CursorKind.Default);
            _session.Pipeline.RequestFrame();
            return true;
        }

        _pickerConsumedDown = false;
        return false;
    }

    public bool HandlePointerUp()
    {
        if (_pickerConsumedDown)
        {
            _pickerConsumedDown = false;
            return true;
        }
        return false;
    }

    public bool HandleMouseWheel(MouseWheelEvent wheel, NodeId hit)
    {
        if (_disposed || _agent is null || _panel is not { IsOpen: true }) return false;
        if (hit.IsNone || !_agent.IsNodeExcluded(hit)) return false;

        _ = _panel.HandleWheelAt(hit, -wheel.DeltaY * 64f);
        return true;
    }

    public CursorKind? ResolveCursor(NodeId hit)
    {
        if (_disposed || _panel is not { IsOpen: true } || _agent is null) return null;
        if (hit.IsNone || !_agent.IsNodeExcluded(hit)) return null;
        return _panel.ResolveCursorForNode(hit);
    }

    private static void TryOpenRemoteBrowser(string url)
    {
        try
        {
            _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors on headless/restricted environments.
        }
    }

    private void ClearTransientDevToolsState()
    {
        _session.Input.CancelActiveInteraction();
        if (_agent is not null)
        {
            _agent.Overlay.HoveredNode = NodeId.None;
            _agent.Overlay.SelectedNode = NodeId.None;
        }
    }

    private void HandleDefaultThemeUpdate(DevToolsThemeUpdateRequest request)
    {
        if (request.Motion.HasValue)
        {
            _session.Context.Animations.MotionEnabled = request.Motion.Value;
        }
        _session.Context.InvalidateTheme();
    }

    private static string TryNormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _remoteServer?.Dispose();
        _remoteServer = null;

        if (_panel is not null)
        {
            _panel.Dispose();
            _panel = null;
        }

        _agent?.DetachOverlay();
        _agent = null;

        for (var i = 0; i < _styleWatchers.Count; i++)
        {
            _styleWatchers[i].Subscription.Dispose();
        }
        _styleWatchers.Clear();

        _disposeHotReloadMount?.Invoke();
        _disposeHotReloadMount = null;
        _reloadGenGetter = null;
        _styleSwapGenGetter = null;
        _templatePatchGenGetter = null;
    }
}
