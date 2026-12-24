using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using WowUI.Core;
using WowUI.HotReload;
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

    /// <summary>Optional per-window file dialog service override.</summary>
    public IFileDialogService? FileDialogs { get; set; }

    /// <summary>Optional callback invoked with the cloned <see cref="WowUIDesktopOptions"/> before creating the window.</summary>
    public Action<WowUIDesktopOptions>? ConfigureOptions { get; set; }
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

    /// <summary>Snapshot of all currently open windows (primary and secondary).</summary>
    IReadOnlyList<WowUIDesktopSession> OpenWindows { get; }

    /// <summary>Raised whenever a window session is opened and registered.</summary>
    event Action<WowUIDesktopSession>? WindowOpened;

    /// <summary>Raised whenever a window session closes and is unregistered.</summary>
    event Action<WowUIDesktopSession>? WindowClosed;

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

internal sealed class WowUIDesktopWindowManager : IWowUIWindowManager
{
    private readonly List<WowUIDesktopSession> _openWindows = new();
    private Func<Action<WowUIDesktopSession, IServiceProvider>?, WowUIWindowOpenOptions?, WowUIDesktopSession>? _secondaryFactory;
    private Func<Type, bool>? _isSingletonComponentType;
    private WowUIDesktopSession? _mainWindow;

    public WowUIDesktopSession? MainWindow => _mainWindow;

    public IReadOnlyList<WowUIDesktopSession> OpenWindows => _openWindows.ToArray();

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

    internal void AttachFactory(
        Func<Action<WowUIDesktopSession, IServiceProvider>?, WowUIWindowOpenOptions?, WowUIDesktopSession> secondaryFactory,
        Func<Type, bool>? isSingletonComponentType = null)
    {
        _secondaryFactory = secondaryFactory;
        _isSingletonComponentType = isSingletonComponentType;
    }

    public WowUIDesktopSession OpenWindow<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TContent>(
        WowUIWindowOpenOptions? options = null)
        where TContent : WowComponent
    {
        EnsureFactoryAttached();
        var isSingleton = _isSingletonComponentType?.Invoke(typeof(TContent)) == true;
        return _secondaryFactory!((session, services) =>
        {
            if (HotReloadFeature.IsSupported && session.TryMountHotReloadRoot<TContent>(services, isSingleton))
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
        EnsureFactoryAttached();
        Action<WowUIDesktopSession, IServiceProvider>? mount = contentFactory is null
            ? null
            : (session, services) => session.Mount(contentFactory(services), ownsComponent: true);
        return _secondaryFactory!(mount, options);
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
        if (!_openWindows.Contains(session))
        {
            _openWindows.Add(session);
            WindowOpened?.Invoke(session);
        }
    }

    internal void RegisterSecondaryWindow(WowUIDesktopSession session)
    {
        if (!_openWindows.Contains(session))
        {
            _openWindows.Add(session);
            WindowOpened?.Invoke(session);
        }
    }

    internal void UnregisterWindow(WowUIDesktopSession session)
    {
        if (ReferenceEquals(_mainWindow, session))
        {
            _mainWindow = null;
        }
        if (_openWindows.Remove(session))
        {
            WindowClosed?.Invoke(session);
        }
    }

    internal bool HasActiveModalChild(WowUIDesktopSession owner)
    {
        for (var i = 0; i < _openWindows.Count; i++)
        {
            var candidate = _openWindows[i];
            if (!candidate.IsDisposed
                && !candidate.Window.IsClosing
                && candidate.IsModal
                && ReferenceEquals(candidate.Owner, owner))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Recursively collects and validates all open descendants owned by <paramref name="owner"/> in deepest-first order,
    /// firing <see cref="WowUIDesktopSession.Closing"/> with <see cref="WindowCloseReason.OwnerClosing"/> once per child.
    /// Returns <see langword="false"/> if any descendant cancels closing (leaving all windows open).
    /// </summary>
    internal bool TryPrepareCloseOwnedChildren(WowUIDesktopSession owner, List<WowUIDesktopSession> approved)
    {
        for (var i = _openWindows.Count - 1; i >= 0; i--)
        {
            var child = _openWindows[i];
            if (child.IsDisposed || child.Window.IsClosing || !ReferenceEquals(child.Owner, owner))
            {
                continue;
            }

            if (!child.TryPrepareCloseForCascade(WindowCloseReason.OwnerClosing, approved))
            {
                return false;
            }
        }
        return true;
    }

    internal void DisposeOwnedChildren(WowUIDesktopSession owner)
    {
        var owned = new List<WowUIDesktopSession>();
        for (var i = _openWindows.Count - 1; i >= 0; i--)
        {
            var child = _openWindows[i];
            if (!child.IsDisposed && ReferenceEquals(child.Owner, owner))
            {
                owned.Add(child);
            }
        }
        for (var i = 0; i < owned.Count; i++)
        {
            owned[i].Dispose();
        }
    }

    internal void DisposeAllSecondaryWindows()
    {
        var secondary = new List<WowUIDesktopSession>();
        for (var i = _openWindows.Count - 1; i >= 0; i--)
        {
            var session = _openWindows[i];
            if (!ReferenceEquals(session, _mainWindow) && !session.IsDisposed)
            {
                secondary.Add(session);
            }
        }
        for (var i = 0; i < secondary.Count; i++)
        {
            secondary[i].Dispose();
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
            Owner = resolvedOwner,
            IsModal = true,
            FileDialogs = options?.FileDialogs,
            ConfigureOptions = options?.ConfigureOptions
        };
    }

    private void EnsureFactoryAttached()
    {
        if (_secondaryFactory is null)
        {
            throw new InvalidOperationException("The WowUI desktop application has not been built yet.");
        }
    }
}
