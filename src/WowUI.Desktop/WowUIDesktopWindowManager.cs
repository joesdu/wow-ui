using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Desktop;

/// <summary>
/// Options configuring a secondary or modal window opened via <see cref="IWowUIWindowManager"/>.
/// Unspecified values inherit defaults from the application's primary <see cref="WowUIDesktopOptions"/>.
/// </summary>
public sealed class WowUIWindowOpenOptions
{
    /// <summary>Window title override.</summary>
    public string? Title { get; set; }

    /// <summary>Initial client width in logical pixels.</summary>
    public int? Width { get; set; }

    /// <summary>Initial client height in logical pixels.</summary>
    public int? Height { get; set; }

    /// <summary>Minimum client width in logical pixels.</summary>
    public float? MinWidth { get; set; }

    /// <summary>Minimum client height in logical pixels.</summary>
    public float? MinHeight { get; set; }

    /// <summary>Whether to center the new window on screen.</summary>
    public bool? CenterOnScreen { get; set; }

    /// <summary>Window chrome mode override.</summary>
    public WindowChromeMode? ChromeMode { get; set; }

    /// <summary>Initial native window opacity override in <c>[0.0, 1.0]</c>.</summary>
    public float? Opacity { get; set; }

    /// <summary>Headless mode override (defaults to the application's <see cref="WowUIDesktopOptions.Headless"/>).</summary>
    public bool? Headless { get; set; }

    /// <summary>
    /// Optional parent window that owns this window. Closing the owner cascades
    /// <see cref="WindowCloseReason.OwnerClosing"/> to owned children first.
    /// </summary>
    public WowUIDesktopSession? Owner { get; set; }

    /// <summary>
    /// When <see langword="true"/> (with a non-null <see cref="Owner"/>), suppresses pointer, wheel, keyboard,
    /// and text input to <see cref="Owner"/> until this modal window closes.
    /// </summary>
    public bool IsModal { get; set; }

    /// <summary>When <see langword="true"/> (default), activates and focuses the newly opened window on show (subject to OS foreground rules).</summary>
    public bool ActivateOnShow { get; set; } = true;

    /// <summary>Optional per-window file dialog service override.</summary>
    public IFileDialogService? FileDialogs { get; set; }

    /// <summary>Optional callback invoked with the cloned <see cref="WowUIDesktopOptions"/> before creating the window.</summary>
    public Action<WowUIDesktopOptions>? ConfigureOptions { get; set; }
}

/// <summary>
/// Controls how <see cref="IWowUIWindowManager"/> hands off native window activation when the currently active
/// window closes (assuming closing is not canceled, not part of a cascade shutdown, and our process is active).
/// </summary>
public enum WindowCloseActivationPolicy : byte
{
    /// <summary>
    /// Default desktop strategy: modal windows restore their eligible <see cref="WowUIDesktopSession.Owner"/> first
    /// (falling back to activation history), while non-modal tool and independent windows restore the most recently
    /// active eligible open window.
    /// </summary>
    OwnerForModalElseMostRecentlyActive = 0,

    /// <summary>
    /// Always restores the most recently active eligible open window in <see cref="IWowUIWindowManager.ActivationHistory"/>,
    /// regardless of ownership.
    /// </summary>
    MostRecentlyActive = 1,

    /// <summary>
    /// Disables automatic activation handoff on close so the application can manage focus restoration manually via
    /// <see cref="IWowUIWindowManager.TryActivate"/> and <see cref="IWowUIWindowManager.ActiveWindowChanged"/>.
    /// </summary>
    None = 2
}

/// <summary>
/// Manages multiple independent and parent-child modal desktop windows within a <see cref="WowUIDesktopApplication"/>.
/// Each opened window receives its own isolated <see cref="NodeArena"/>, <see cref="Reactive.ReactiveScheduler"/>,
/// layout engine, render pipeline, overlay manager, and render backend.
/// </summary>
public interface IWowUIWindowManager
{
    /// <summary>The primary application window session, or <see langword="null"/> if not currently open.</summary>
    WowUIDesktopSession? MainWindow { get; }

    /// <summary>Currently active (focused) desktop window session within this application, or <see langword="null"/> when none is active.</summary>
    WowUIDesktopSession? ActiveWindow { get; }

    /// <summary>Snapshot of all currently open windows (primary and secondary).</summary>
    IReadOnlyList<WowUIDesktopSession> OpenWindows { get; }

    /// <summary>Snapshot of currently open windows ordered from most recently active (index 0) to least recently active.</summary>
    IReadOnlyList<WowUIDesktopSession> ActivationHistory { get; }

    /// <summary>
    /// Automatic activation handoff policy applied when the currently active window closes.
    /// Defaults to <see cref="WindowCloseActivationPolicy.OwnerForModalElseMostRecentlyActive"/>.
    /// </summary>
    WindowCloseActivationPolicy CloseActivationPolicy { get; set; }

    /// <summary>Raised whenever a window session is opened and registered.</summary>
    event Action<WowUIDesktopSession>? WindowOpened;

    /// <summary>Raised whenever a window session closes and is unregistered.</summary>
    event Action<WowUIDesktopSession>? WindowClosed;

    /// <summary>
    /// Raised whenever <see cref="ActiveWindow"/> changes, passing the new active window session
    /// (or <see langword="null"/> when the user switches to an external application or no eligible window remains active).
    /// </summary>
    event Action<WowUIDesktopSession?>? ActiveWindowChanged;

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="session"/> is open, visible, non-minimized, not modal-blocked,
    /// and backed by a desktop window that supports programmatic activation.
    /// </summary>
    bool CanActivate(WowUIDesktopSession session);

    /// <summary>
    /// Attempts to activate and focus <paramref name="session"/> subject to eligibility (<see cref="CanActivate"/>) and
    /// OS foreground/focus-stealing restrictions. Never steals foreground focus from another application.
    /// </summary>
    bool TryActivate(WowUIDesktopSession session);

    /// <summary>Opens a new independent or owned/modal window mounting <typeparamref name="TContent"/>.</summary>
    WowUIDesktopSession OpenWindow<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TContent>(
        WowUIWindowOpenOptions? options = null)
        where TContent : WowComponent;

    /// <summary>Opens a new independent or owned/modal window mounting the component returned by <paramref name="contentFactory"/> (or rootless when <see langword="null"/>).</summary>
    WowUIDesktopSession OpenWindow(
        Func<IServiceProvider, WowComponent>? contentFactory = null,
        WowUIWindowOpenOptions? options = null);

    /// <summary>Opens a modal child window owned by <paramref name="owner"/> (defaults to <see cref="MainWindow"/>) mounting <typeparamref name="TContent"/>.</summary>
    WowUIDesktopSession OpenModal<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TContent>(
        WowUIDesktopSession? owner = null,
        WowUIWindowOpenOptions? options = null)
        where TContent : WowComponent;

    /// <summary>Opens a modal child window owned by <paramref name="owner"/> (defaults to <see cref="MainWindow"/>) mounting the component returned by <paramref name="contentFactory"/>.</summary>
    WowUIDesktopSession OpenModal(
        Func<IServiceProvider, WowComponent>? contentFactory = null,
        WowUIDesktopSession? owner = null,
        WowUIWindowOpenOptions? options = null);

    /// <summary>
    /// Attempts to close <paramref name="session"/>, honoring <see cref="WowUIDesktopSession.Closing"/> cancellation
    /// and parent-to-child <see cref="WindowCloseReason.OwnerClosing"/> cascading.
    /// </summary>
    bool TryCloseWindow(WowUIDesktopSession session, WindowCloseReason reason = WindowCloseReason.Programmatic);

    /// <summary>
    /// Pumps events, renders dirty frames, and disposes any secondary windows that have closed.
    /// Invoked automatically on each iteration of <see cref="WowUIDesktopSession.Run"/> and callable directly in custom loops or tests.
    /// Returns the number of secondary windows that rendered a non-skipped frame or completed teardown.
    /// </summary>
    int TickSecondaryWindows(double deltaMs);
}

internal struct DesktopSessionList
{
    private WowUIDesktopSession[]? _items;
    private int _count;

    public readonly int Count => _count;
    public readonly WowUIDesktopSession this[int index] => _items![index];

    public readonly int IndexOf(WowUIDesktopSession item)
    {
        var items = _items;
        for (var i = 0; i < _count; i++)
        {
            if (ReferenceEquals(items![i], item)) return i;
        }
        return -1;
    }

    public void Add(WowUIDesktopSession item)
    {
        if (_items is null)
        {
            _items = new WowUIDesktopSession[4];
        }
        else if (_count == _items.Length)
        {
            var next = new WowUIDesktopSession[_items.Length * 2];
            for (var i = 0; i < _count; i++) next[i] = _items[i];
            _items = next;
        }
        _items[_count++] = item;
    }

    public bool Remove(WowUIDesktopSession item)
    {
        var idx = IndexOf(item);
        if (idx < 0) return false;
        var last = --_count;
        for (var i = idx; i < last; i++) _items![i] = _items[i + 1];
        _items![last] = null!;
        return true;
    }

    public void MoveToFront(WowUIDesktopSession item)
    {
        var idx = IndexOf(item);
        if (idx == 0) return;
        if (idx < 0)
        {
            Add(item);
            idx = _count - 1;
        }
        for (var i = idx; i > 0; i--) _items![i] = _items[i - 1];
        _items![0] = item;
    }

    public readonly WowUIDesktopSession[] ToArray()
    {
        if (_count == 0) return [];
        var copy = new WowUIDesktopSession[_count];
        for (var i = 0; i < _count; i++) copy[i] = _items![i];
        return copy;
    }
}

internal sealed class WowUIDesktopWindowManager : IWowUIWindowManager
{
    private DesktopSessionList _openWindows;
    private DesktopSessionList _activationHistory;
    private WowUIDesktopApplication? _application;
    private WowUIDesktopSession? _mainWindow;
    private WowUIDesktopSession? _activeWindow;
    internal int CascadeCloseDepth;
    private bool _suppressDeactivateToNull;

    public WowUIDesktopSession? MainWindow => _mainWindow;

    public WowUIDesktopSession? ActiveWindow => _activeWindow;

    public IReadOnlyList<WowUIDesktopSession> OpenWindows => _openWindows.ToArray();

    public IReadOnlyList<WowUIDesktopSession> ActivationHistory => _activationHistory.ToArray();

    public WindowCloseActivationPolicy CloseActivationPolicy { get; set; } =
        WindowCloseActivationPolicy.OwnerForModalElseMostRecentlyActive;

    internal bool HasSecondaryWindows
    {
        get
        {
            for (var i = 0; i < _openWindows.Count; i++)
            {
                if (!ReferenceEquals(_openWindows[i], _mainWindow)) return true;
            }
            return false;
        }
    }

    public event Action<WowUIDesktopSession>? WindowOpened;
    public event Action<WowUIDesktopSession>? WindowClosed;
    public event Action<WowUIDesktopSession?>? ActiveWindowChanged;

    public bool CanActivate(WowUIDesktopSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return IsEligibleActivationTarget(session, excludingClosing: null);
    }

    public bool TryActivate(WowUIDesktopSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return TryActivateCore(session, excludingClosing: null);
    }

    internal void AttachApplication(WowUIDesktopApplication application) => _application = application;

    public WowUIDesktopSession OpenWindow<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TContent>(
        WowUIWindowOpenOptions? options = null)
        where TContent : WowComponent
    {
        var app = EnsureApplicationAttached();
        var isSingleton = app.IsSingletonComponentType(typeof(TContent));
        return app.CreateSecondarySessionCore((session, services) =>
        {
            if (WowUIDesktopFeatureSwitches.IsHotReloadSupported && session.TryMountHotReloadRoot<TContent>(services, isSingleton))
            {
                return;
            }
            var registered = services.GetService<TContent>();
            session.Mount(registered ?? ActivatorUtilities.CreateInstance<TContent>(services), ownsComponent: registered is null);
        }, options);
    }

    public WowUIDesktopSession OpenWindow(
        Func<IServiceProvider, WowComponent>? contentFactory = null,
        WowUIWindowOpenOptions? options = null)
    {
        var app = EnsureApplicationAttached();
        Action<WowUIDesktopSession, IServiceProvider>? mount = contentFactory is null
            ? null
            : (session, services) => session.Mount(contentFactory(services), ownsComponent: true);
        return app.CreateSecondarySessionCore(mount, options);
    }

    public WowUIDesktopSession OpenModal<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TContent>(
        WowUIDesktopSession? owner = null,
        WowUIWindowOpenOptions? options = null)
        where TContent : WowComponent
    {
        var modalOptions = BuildModalOptions(owner, options);
        return OpenWindow<TContent>(modalOptions);
    }

    public WowUIDesktopSession OpenModal(
        Func<IServiceProvider, WowComponent>? contentFactory = null,
        WowUIDesktopSession? owner = null,
        WowUIWindowOpenOptions? options = null)
    {
        var modalOptions = BuildModalOptions(owner, options);
        return OpenWindow(contentFactory, modalOptions);
    }

    public bool TryCloseWindow(WowUIDesktopSession session, WindowCloseReason reason = WindowCloseReason.Programmatic)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.TryClose(reason);
    }

    public int TickSecondaryWindows(double deltaMs)
    {
        if (_openWindows.Count == 0) return 0;

        // If the primary window's scheduler holds un-flushed work (for example when a secondary window is ticked
        // before the primary window, or while the primary window is minimized), flush it first so shared design-system
        // provider notifications propagate to secondary windows on the very same tick while preserving scheduler isolation.
        if (_mainWindow is { IsDisposed: false } mainWin
            && mainWin.Scheduler.CheckAccess()
            && mainWin.Scheduler.HasPendingWork)
        {
            using var mainScope = mainWin.EnterSchedulerScope();
            mainWin.Scheduler.FlushFrame();
        }

        var activity = 0;
        // Snapshot so closing or opening windows during callbacks never mutates the iterated list.
        var snapshot = _openWindows.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
        {
            var session = snapshot[i];
            if (ReferenceEquals(session, _mainWindow) || session.IsDisposed) continue;

            if (session.Window.IsClosing || !session.Window.PollEvents())
            {
                session.Dispose();
                activity++;
                continue;
            }

            if (session.Window.IsMinimized || session.Window.LogicalWidth <= 0f || session.Window.LogicalHeight <= 0f)
            {
                continue;
            }

            var metrics = session.RenderFrame(deltaMs);
            if (!metrics.Skipped)
            {
                activity++;
            }
        }
        return activity;
    }

    internal bool AnySecondaryNeedsFrame()
    {
        for (var i = 0; i < _openWindows.Count; i++)
        {
            var session = _openWindows[i];
            if (ReferenceEquals(session, _mainWindow) || session.IsDisposed || session.Window.IsClosing) continue;
            if (session.Window.IsMinimized || session.Window.LogicalWidth <= 0f || session.Window.LogicalHeight <= 0f) continue;

            if (session.Pipeline.NeedsFrame(
                    session.Context.Root,
                    session.Window.LogicalWidth,
                    session.Window.LogicalHeight,
                    session.Window.ScaleFactor))
            {
                return true;
            }
        }
        return false;
    }

    internal void RegisterMainWindow(WowUIDesktopSession session)
    {
        _mainWindow = session;
        RegisterSecondaryWindow(session);
    }

    internal void RegisterSecondaryWindow(WowUIDesktopSession session)
    {
        if (_openWindows.IndexOf(session) < 0)
        {
            _openWindows.Add(session);
            if (_activationHistory.IndexOf(session) < 0)
            {
                _activationHistory.Add(session);
                if (session.Window.IsActive) _activationHistory.MoveToFront(session);
            }
            WindowOpened?.Invoke(session);
        }
    }

    internal void ActivateNewlyOpenedWindow(WowUIDesktopSession session, bool activateOnShow)
    {
        if (session.IsDisposed || session.IsTearingDown || session.Window.IsClosing) return;
        if (session.Window.IsActive)
        {
            _activationHistory.MoveToFront(session);
            SetActiveWindowCore(session);
        }
        else if (activateOnShow)
        {
            _ = TryActivateCore(session, excludingClosing: null);
        }
    }

    internal void UnregisterWindow(WowUIDesktopSession session)
    {
        if (ReferenceEquals(_mainWindow, session)) _mainWindow = null;
        _ = _activationHistory.Remove(session);
        var removed = _openWindows.Remove(session);
        if (ReferenceEquals(_activeWindow, session))
        {
            SyncFallbackActiveWindow(excluding: session);
        }
        if (removed) WindowClosed?.Invoke(session);
    }

    internal void OnSessionActivatedChanged(WowUIDesktopSession session, bool isActive)
    {
        if (isActive)
        {
            if (session.IsDisposed || session.IsTearingDown || session.Window.IsClosing || _openWindows.IndexOf(session) < 0) return;
            if (session.Window is HeadlessDesktopWindow) DeactivateOtherHeadlessWindows(excluding: session);
            _activationHistory.MoveToFront(session);
            SetActiveWindowCore(session);
            return;
        }

        if (_suppressDeactivateToNull) return;
        if (OperatingSystem.IsWindows()
            && session.Window is Platform.Desktop.Win32NativeWindow win32
            && win32.IsDeactivatingToSiblingWindow)
        {
            return;
        }

        if (ReferenceEquals(_activeWindow, session))
        {
            SyncFallbackActiveWindow(excluding: session);
        }
    }

    internal void HandleWindowClosingHandoff(WowUIDesktopSession closingSession, bool forceSubtreeWasActive)
    {
        if (CascadeCloseDepth > 0 || CloseActivationPolicy == WindowCloseActivationPolicy.None) return;

        if (!forceSubtreeWasActive && !closingSession.Window.IsActive && !ReferenceEquals(_activeWindow, closingSession))
        {
            return;
        }

        // Modal windows under the default policy restore their eligible owner first before consulting MRU history.
        if (CloseActivationPolicy == WindowCloseActivationPolicy.OwnerForModalElseMostRecentlyActive
            && closingSession.IsModal
            && closingSession.Owner is { } owner
            && !ReferenceEquals(owner, closingSession)
            && TryActivateCore(owner, excludingClosing: closingSession))
        {
            return;
        }

        for (var i = 0; i < _activationHistory.Count; i++)
        {
            var candidate = _activationHistory[i];
            if (!ReferenceEquals(candidate, closingSession) && TryActivateCore(candidate, excludingClosing: closingSession))
            {
                return;
            }
        }
    }

    internal bool HasActiveModalChild(WowUIDesktopSession owner, WowUIDesktopSession? excludingClosing = null)
    {
        for (var i = 0; i < _openWindows.Count; i++)
        {
            var candidate = _openWindows[i];
            if (!ReferenceEquals(candidate, excludingClosing)
                && !candidate.IsDisposed
                && !candidate.IsTearingDown
                && !candidate.Window.IsClosing
                && candidate.IsModal
                && ReferenceEquals(candidate.Owner, owner))
            {
                return true;
            }
        }
        return false;
    }

    private bool IsEligibleActivationTarget(WowUIDesktopSession candidate, WowUIDesktopSession? excludingClosing)
        => _openWindows.IndexOf(candidate) >= 0
            && !candidate.IsDisposed
            && !candidate.IsTearingDown
            && !candidate.Window.IsClosing
            && candidate.Window.SupportsActivation
            && candidate.Window.IsVisible
            && !candidate.Window.IsMinimized
            && !HasActiveModalChild(candidate, excludingClosing);

    private bool TryActivateCore(WowUIDesktopSession session, WowUIDesktopSession? excludingClosing)
    {
        if (!IsEligibleActivationTarget(session, excludingClosing)) return false;

        if (session.Window is HeadlessDesktopWindow headless)
        {
            if (!headless.SupportsActivation || !headless.IsHostProcessInForeground) return false;
            DeactivateOtherHeadlessWindows(excluding: session);
            if (!headless.TryActivate()) return false;
        }
        else if (!session.Window.TryActivate())
        {
            return false;
        }

        _activationHistory.MoveToFront(session);
        SetActiveWindowCore(session);
        return true;
    }

    private void DeactivateOtherHeadlessWindows(WowUIDesktopSession excluding)
    {
        var prevSuppress = _suppressDeactivateToNull;
        _suppressDeactivateToNull = true;
        try
        {
            for (var i = 0; i < _openWindows.Count; i++)
            {
                var other = _openWindows[i];
                if (!ReferenceEquals(other, excluding)
                    && !other.IsDisposed
                    && other.Window is HeadlessDesktopWindow otherHeadless
                    && otherHeadless.IsActive)
                {
                    otherHeadless.SimulateActivated(false);
                }
            }
        }
        finally
        {
            _suppressDeactivateToNull = prevSuppress;
        }
    }

    private void SetActiveWindowCore(WowUIDesktopSession? next)
    {
        if (ReferenceEquals(_activeWindow, next)) return;
        _activeWindow = next;
        ActiveWindowChanged?.Invoke(next);
    }

    private void SyncFallbackActiveWindow(WowUIDesktopSession? excluding)
    {
        WowUIDesktopSession? next = null;
        for (var i = 0; i < _activationHistory.Count; i++)
        {
            var candidate = _activationHistory[i];
            if (!ReferenceEquals(candidate, excluding)
                && !candidate.IsDisposed
                && !candidate.IsTearingDown
                && !candidate.Window.IsClosing
                && candidate.Window.IsActive)
            {
                next = candidate;
                break;
            }
        }
        SetActiveWindowCore(next);
    }

    /// <summary>
    /// Recursively collects and validates all open descendants owned by <paramref name="owner"/> in deepest-first order,
    /// firing <see cref="WowUIDesktopSession.Closing"/> with <see cref="WindowCloseReason.OwnerClosing"/> once per child.
    /// Returns <see langword="false"/> if any descendant cancels closing (leaving all windows open).
    /// </summary>
    internal bool TryPrepareCloseOwnedChildren(WowUIDesktopSession owner, ref DesktopSessionList approved)
    {
        for (var i = _openWindows.Count - 1; i >= 0; i--)
        {
            var child = _openWindows[i];
            if (child.IsDisposed || child.Window.IsClosing || !ReferenceEquals(child.Owner, owner))
            {
                continue;
            }

            if (!child.TryPrepareCloseForCascade(WindowCloseReason.OwnerClosing, ref approved))
            {
                return false;
            }
        }
        return true;
    }

    internal void DisposeOwnedChildren(WowUIDesktopSession owner)
    {
        var owned = default(DesktopSessionList);
        for (var i = _openWindows.Count - 1; i >= 0; i--)
        {
            var child = _openWindows[i];
            if (!child.IsDisposed && ReferenceEquals(child.Owner, owner))
            {
                owned.Add(child);
            }
        }
        CascadeCloseDepth++;
        try
        {
            for (var i = 0; i < owned.Count; i++) owned[i].Dispose();
        }
        finally
        {
            CascadeCloseDepth--;
        }
    }

    internal void DisposeAllSecondaryWindows()
    {
        var secondary = default(DesktopSessionList);
        for (var i = _openWindows.Count - 1; i >= 0; i--)
        {
            var session = _openWindows[i];
            if (!ReferenceEquals(session, _mainWindow) && !session.IsDisposed) secondary.Add(session);
        }
        CascadeCloseDepth++;
        try
        {
            for (var i = 0; i < secondary.Count; i++) secondary[i].Dispose();
        }
        finally
        {
            CascadeCloseDepth--;
        }
    }

    private WowUIWindowOpenOptions BuildModalOptions(WowUIDesktopSession? owner, WowUIWindowOpenOptions? options)
    {
        var resolvedOwner = owner ?? options?.Owner ?? _mainWindow
            ?? throw new InvalidOperationException("Cannot open a modal window without an active owner window.");
        if (resolvedOwner.IsClosed)
        {
            throw new InvalidOperationException("Cannot open a modal window owned by a closed window.");
        }

        return new WowUIWindowOpenOptions
        {
            Title = options?.Title,
            Width = options?.Width,
            Height = options?.Height,
            MinWidth = options?.MinWidth,
            MinHeight = options?.MinHeight,
            CenterOnScreen = options?.CenterOnScreen,
            ChromeMode = options?.ChromeMode,
            Opacity = options?.Opacity,
            Headless = options?.Headless,
            ActivateOnShow = options?.ActivateOnShow ?? true,
            Owner = resolvedOwner,
            IsModal = true,
            FileDialogs = options?.FileDialogs,
            ConfigureOptions = options?.ConfigureOptions
        };
    }

    private WowUIDesktopApplication EnsureApplicationAttached()
        => _application ?? throw new InvalidOperationException("The WowUI desktop application has not been built yet.");
}
