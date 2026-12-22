using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Hosting;

/// <summary>
/// Per-window UI runtime shared between an application host, its design systems and application services.
/// </summary>
public sealed class WowUIContext
{
    private readonly Action _requestFrame;
    private bool _themeInvalidated;

    public WowUIContext(
        NodeArena arena,
        NodeId root,
        ReactiveScheduler scheduler,
        FlexLayoutEngine layout,
        FocusManager focus,
        PortalOverlayManager overlays,
        AnimationController animations,
        IServiceProvider services,
        Action requestFrame)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(overlays);
        ArgumentNullException.ThrowIfNull(animations);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(requestFrame);
        Arena = arena;
        Root = root;
        Scheduler = scheduler;
        Layout = layout;
        Focus = focus;
        Overlays = overlays;
        Animations = animations;
        Services = services;
        _requestFrame = requestFrame;
    }

    public NodeArena Arena { get; }

    /// <summary>Host-owned root node; the application root component is mounted beneath it.</summary>
    public NodeId Root { get; }

    public ReactiveScheduler Scheduler { get; }
    public FlexLayoutEngine Layout { get; }
    public FocusManager Focus { get; }
    public PortalOverlayManager Overlays { get; }
    public AnimationController Animations { get; }
    public IServiceProvider Services { get; }

    /// <summary>Current viewport width in logical pixels.</summary>
    public float ViewportWidth { get; private set; }

    /// <summary>Current viewport height in logical pixels.</summary>
    public float ViewportHeight { get; private set; }

    /// <summary>Current device scale factor.</summary>
    public float ScaleFactor { get; private set; } = 1f;

    /// <summary>True once the platform host has reported hardware safe-area or virtual keyboard insets via <see cref="SetSafeArea"/>.</summary>
    public bool HasSafeArea { get; private set; }

    /// <summary>Latest display safe-area and virtual keyboard insets reported by the platform host.</summary>
    public SafeAreaInsets SafeArea { get; private set; }

    /// <summary>Raised whenever the platform host publishes new safe-area or virtual keyboard insets via <see cref="SetSafeArea"/>.</summary>
    public event Action<SafeAreaInsets>? SafeAreaChanged;

    /// <summary>Surface clear color (packed RGBA) presented behind the UI tree; set by the active design system.</summary>
    public uint ClearColorRgba { get; set; } = 0xFFFFFFFFu;

    /// <summary>Optional background applied to <see cref="Root"/>; set by the active design system.</summary>
    public ColorRgba? Background { get; set; }

    /// <summary>Optional inherited text color applied to <see cref="Root"/>; set by the active design system.</summary>
    public ColorRgba? Foreground { get; set; }

    /// <summary>Optional inherited layout direction applied to <see cref="Root"/>; synced by <see cref="LocalizationDesignSystem"/> or an explicit design system.</summary>
    public LayoutDirection? Direction { get; set; }

    /// <summary>Active application localization service attached to this window, if configured via <see cref="WowLocalizationHostingExtensions.UseLocalization{TBuilder}"/>.</summary>
    public IWowLocalizer? Localizer { get; set; }

    /// <summary>Most recently resolved theme applied by a primary design system, allowing companion libraries (e.g. Charts) to stay in sync without hard coupling.</summary>
    public ResolvedTheme? ActiveTheme { get; set; }

    /// <summary>Shared <see cref="StyleSheetCache"/> published by the primary design system, if any.</summary>
    public StyleSheetCache? ActiveStyleCache { get; set; }

    /// <summary>Native or host-provided file/folder dialog service for this window.</summary>
    public IFileDialogService FileDialogs { get; set; } = UnsupportedFileDialogService.Instance;

    /// <summary>True when a theme re-application is pending.</summary>
    public bool IsThemeInvalidated => _themeInvalidated;

    /// <summary>Updates viewport metrics. Called by the platform host.</summary>
    public void SetViewport(float width, float height, float scaleFactor)
    {
        ViewportWidth = width;
        ViewportHeight = height;
        ScaleFactor = scaleFactor;
    }

    /// <summary>Updates hardware safe-area and virtual keyboard insets. Called by mobile platform hosts.</summary>
    public void SetSafeArea(SafeAreaInsets safeArea)
    {
        var wasSet = HasSafeArea;
        HasSafeArea = true;
        if (!wasSet || SafeArea != safeArea)
        {
            SafeArea = safeArea;
            SafeAreaChanged?.Invoke(safeArea);
        }
    }

    /// <summary>Schedules a theme re-application (for example after a design system's theme signal changed) on the next frame.</summary>
    public void InvalidateTheme()
    {
        _themeInvalidated = true;
        _requestFrame();
    }

    /// <summary>Returns and clears the pending theme invalidation flag. Called by the platform host.</summary>
    public bool ConsumeThemeInvalidation()
    {
        var pending = _themeInvalidated;
        _themeInvalidated = false;
        return pending;
    }

    /// <summary>Requests a new frame from the host render loop.</summary>
    public void RequestFrame() => _requestFrame();
}
