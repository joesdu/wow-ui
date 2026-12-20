using System.Diagnostics;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Frameless or chromed application window shell (<c>ArcWindow.wowui</c> + <c>ArcWindow.wowui.cs</c>)
/// featuring an adaptive Windows/macOS/Linux title bar, leading/center/actions/toolbar/body/statusbar slots,
/// drag-to-move, double-click maximize, and optional <see cref="IWindowChromeController"/> integration.
/// </summary>
public partial class ArcWindow
{
    private const float DragThresholdPx = 4f;
    private const double DoubleClickMaxMs = 400.0;

    private static readonly ColorRgba s_trafficGlyphColor = ColorRgba.FromHex("#4D0000").WithAlpha(0.75f);

    private readonly ArcScopedState<bool> _localMaximized = new(false);
    private readonly ArcScopedState<bool> _trafficHovered = new(false);

    private IWindowChromeController? _windowController;
    private bool _controllerAttached;
    private bool _lastSyncedMaximized;
    private NodeId _titleBarNode = NodeId.None;
    private bool _pendingMaximizedDrag;
    private float _dragStartX;
    private float _dragStartY;
    private long _lastClickTs;
    private float _lastClickX;
    private float _lastClickY;

    /// <summary>Optional native/in-memory window controller bridging caption buttons and move drag.</summary>
    public IWindowChromeController? WindowController
    {
        get => _windowController;
        set
        {
            if (ReferenceEquals(_windowController, value)) return;
            DetachController();
            _windowController = value;
            AttachController();
        }
    }

    /// <summary>Optional leading slot placed next to the window title.</summary>
    public WowSlot? LeadingSlot
    {
        get => GetSlot("leading");
        set => SetSlot("leading", value);
    }

    /// <summary>Optional center slot centered inside the title bar.</summary>
    public WowSlot? CenterSlot
    {
        get => GetSlot("center");
        set => SetSlot("center", value);
    }

    /// <summary>Optional actions slot placed adjacent to window caption controls.</summary>
    public WowSlot? ActionsSlot
    {
        get => GetSlot("actions");
        set => SetSlot("actions", value);
    }

    /// <summary>Optional secondary toolbar slot rendered beneath the title bar.</summary>
    public WowSlot? ToolbarSlot
    {
        get => GetSlot("toolbar");
        set => SetSlot("toolbar", value);
    }

    /// <summary>Optional status bar slot rendered along the bottom edge of the window.</summary>
    public WowSlot? StatusBarSlot
    {
        get => GetSlot("statusbar");
        set => SetSlot("statusbar", value);
    }

    /// <summary>Title bar container node.</summary>
    public NodeId TitleBarNode => _titleBarNode;

    /// <summary>Current effective maximized state.</summary>
    public bool IsMaximized => _localMaximized.Value;

    /// <summary>Resolved platform chrome style (<c>Windows</c>, <c>MacOS</c>, or <c>Linux</c>).</summary>
    public WindowChromeStyle EffectiveChromeStyle
    {
        get
        {
            if (ChromeStyle != WindowChromeStyle.Auto) return ChromeStyle;
            var platform = _windowController?.Platform ?? DetectPlatform();
            return platform switch
            {
                TargetPlatformKind.MacOS => WindowChromeStyle.MacOS,
                TargetPlatformKind.Linux => WindowChromeStyle.Linux,
                _ => WindowChromeStyle.Windows
            };
        }
    }

    internal bool IsWindowsStyle => EffectiveChromeStyle == WindowChromeStyle.Windows;
    internal bool IsMacOsStyle => EffectiveChromeStyle == WindowChromeStyle.MacOS;
    internal bool IsLinuxStyle => EffectiveChromeStyle == WindowChromeStyle.Linux;
    internal bool IsTrafficHovered => _trafficHovered.Value;
    internal bool HasAnyCaptionButton => ShowMinimize || ShowMaximize || ShowClose;
    internal bool HasLeadingSlot => HasSlot("leading");
    internal bool HasCenterSlot => HasSlot("center");
    internal bool HasActionsSlot => HasSlot("actions");
    internal bool HasToolbarSlot => HasSlot("toolbar");
    internal bool HasStatusBarSlot => HasSlot("statusbar");
    internal static ColorRgba TrafficGlyphColor => s_trafficGlyphColor;

    /// <summary>Invokes minimize via <see cref="OnMinimize"/> or attached <see cref="WindowController"/>.</summary>
    public void Minimize()
    {
        if (OnMinimize is not null) OnMinimize();
        else _windowController?.Minimize();
    }

    /// <summary>Toggles maximize state via <see cref="OnMaximizeToggle"/> or attached <see cref="WindowController"/>.</summary>
    public void ToggleMaximize()
    {
        var next = !_localMaximized.Peek();
        _localMaximized.Value = next;
        if (OnMaximizeToggle is not null) OnMaximizeToggle();
        else _windowController?.ToggleMaximize();
    }

    /// <summary>Requests window close via <see cref="OnClose"/> or attached <see cref="WindowController"/>.</summary>
    public void RequestClose()
    {
        if (OnClose is not null) OnClose();
        else _windowController?.RequestClose();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedMaximized = Maximized;
        _localMaximized.Value = _windowController?.IsMaximized ?? Maximized;
        _localMaximized.Attach(ref disposables);
        _trafficHovered.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Maximized;
            if (next != _lastSyncedMaximized)
            {
                _lastSyncedMaximized = next;
                _localMaximized.Value = next;
            }
        }, scheduler));

        AttachController();
        disposables.Add(new ActionDisposable(DetachController));

        ApplyRootSemantics(
            ctx.Arena,
            rootNode,
            role: SemanticsRole.Window,
            name: !string.IsNullOrEmpty(Title) ? Title : "Window");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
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

    private void AttachController()
    {
        if (_windowController is null || _controllerAttached) return;
        _controllerAttached = true;
        _localMaximized.Value = _windowController.IsMaximized;
        _windowController.WindowStateChanged += OnControllerStateChanged;
    }

    private void DetachController()
    {
        if (_windowController is null || !_controllerAttached) return;
        _controllerAttached = false;
        _windowController.WindowStateChanged -= OnControllerStateChanged;
    }

    private void OnControllerStateChanged(WindowVisualState state)
        => _localMaximized.Value = state == WindowVisualState.Maximized;

    private void HandleMinimizeClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Minimize();
    }

    private void HandleMaximizeClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        ToggleMaximize();
    }

    private void HandleCloseClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        RequestClose();
    }

    private void HandleTrafficEnter() => _trafficHovered.Value = true;
    private void HandleTrafficLeave() => _trafficHovered.Value = false;

    private void HandleTitleBarPointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0 || MountedArena is not { } arena || IsInteractiveChild(arena, evt.Target))
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var elapsedMs = _lastClickTs != 0
            ? (now - _lastClickTs) * 1000.0 / Stopwatch.Frequency
            : double.MaxValue;
        var dx = MathF.Abs(evt.PointerX - _lastClickX);
        var dy = MathF.Abs(evt.PointerY - _lastClickY);

        if (elapsedMs <= DoubleClickMaxMs && dx <= DragThresholdPx && dy <= DragThresholdPx)
        {
            _lastClickTs = 0;
            _pendingMaximizedDrag = false;
            ToggleMaximize();
            return;
        }

        _lastClickTs = now;
        _lastClickX = evt.PointerX;
        _lastClickY = evt.PointerY;

        if (_windowController is null) return;
        if (_windowController.IsMaximized)
        {
            _pendingMaximizedDrag = true;
            _dragStartX = evt.PointerX;
            _dragStartY = evt.PointerY;
            return;
        }
        _windowController.BeginMoveDrag();
    }

    private void HandleTitleBarPointerMove(RoutedEvent evt)
    {
        if (!_pendingMaximizedDrag || _windowController is null) return;
        if (MathF.Abs(evt.PointerX - _dragStartX) < DragThresholdPx
            && MathF.Abs(evt.PointerY - _dragStartY) < DragThresholdPx)
        {
            return;
        }
        _pendingMaximizedDrag = false;
        _windowController.Restore();
        _windowController.BeginMoveDrag();
    }

    private void HandleTitleBarPointerUp(RoutedEvent _) => _pendingMaximizedDrag = false;

    private bool IsInteractiveChild(NodeArena arena, NodeId target)
    {
        var cur = target;
        while (!cur.IsNone && arena.IsAlive(cur) && cur != _titleBarNode)
        {
            var tag = arena.GetTag(cur);
            if (tag is ElementTag.Button or ElementTag.Input || arena.IsFocusable(cur))
            {
                return true;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private static TargetPlatformKind DetectPlatform()
    {
        if (OperatingSystem.IsMacOS()) return TargetPlatformKind.MacOS;
        if (OperatingSystem.IsLinux()) return TargetPlatformKind.Linux;
        return TargetPlatformKind.Windows;
    }
}
