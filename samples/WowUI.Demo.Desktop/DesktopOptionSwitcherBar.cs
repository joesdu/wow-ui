using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Demo.Desktop;

/// <summary>
/// Compact, theme-aware, zero-reflection top control bar for interactive <c>WowUI.Demo.Desktop</c> runs.
/// Allows switching all desktop CLI scenes and runtime parameters (scene mode, theme preset, frame pace,
/// execution thread mode, deferred font loading, F12 / layout / RepaintBoundary overlays, notification, screenshot)
/// directly in the live UI without restarting.
/// </summary>
public sealed class DesktopOptionSwitcherBar
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("DesktopOptionSwitcherBar");

    private static readonly ushort ClsBar = CssAtomRegistry.Intern("dos-bar");
    private static readonly ushort ClsRow = CssAtomRegistry.Intern("dos-row");
    private static readonly ushort ClsHeading = CssAtomRegistry.Intern("dos-heading");
    private static readonly ushort ClsDivider = CssAtomRegistry.Intern("dos-divider");
    private static readonly ushort ClsBtn = CssAtomRegistry.Intern("dos-btn");
    private static readonly ushort ClsActive = CssAtomRegistry.Intern("dos-active");
    private static readonly ushort ClsStatus = CssAtomRegistry.Intern("dos-status");

    private readonly NodeId[] _sceneButtons = new NodeId[DesktopSceneModeInfo.AllModes.Length];
    private readonly NodeId[] _themeButtons = new NodeId[3];
    private readonly NodeId[] _paceButtons = new NodeId[4];

    private NodeArena? _arena;
    private RenderFramePipeline? _pipeline;
    private NodeId _rootNode = NodeId.None;
    private NodeId _execButton = NodeId.None;
    private NodeId _fontsButton = NodeId.None;
    private NodeId _f12Button = NodeId.None;
    private NodeId _boundsButton = NodeId.None;
    private NodeId _rbButton = NodeId.None;
    private NodeId _notifyButton = NodeId.None;
    private NodeId _shotButton = NodeId.None;
    private NodeId _statusText = NodeId.None;

    private DesktopSceneMode _activeScene = DesktopSceneMode.PerfLab;
    private DesktopThemePreset _activeTheme = DesktopThemePreset.Dark;
    private FramePaceMode _activePace = FramePaceMode.Fps120;
    private RenderExecutionMode _executionMode = RenderExecutionMode.DualThreadPipelined;
    private bool _fontsAllLoaded;
    private int _registeredFonts;
    private bool _f12Active;
    private bool _boundsActive;
    private bool _rbOverlayActive;

    public NodeId RootNode => _rootNode;

    public Action<DesktopSceneMode>? OnSelectScene { get; set; }
    public Action<DesktopThemePreset>? OnSelectTheme { get; set; }
    public Action<FramePaceMode>? OnSelectPace { get; set; }
    public Action? OnToggleExecutionMode { get; set; }
    public Action? OnLoadEagerFonts { get; set; }
    public Action? OnToggleF12 { get; set; }
    public Action? OnToggleBounds { get; set; }
    public Action? OnToggleRepaintBoundaries { get; set; }
    public Action? OnSendNotification { get; set; }
    public Action? OnCaptureScreenshot { get; set; }

    public NodeId GetSceneButtonNode(DesktopSceneMode mode) => _sceneButtons[(int)mode];
    public NodeId GetThemeButtonNode(DesktopThemePreset preset) => _themeButtons[(int)preset];
    public NodeId GetPaceButtonNode(FramePaceMode pace) => _paceButtons[PaceToIndex(pace)];
    public NodeId ExecutionModeButtonNode => _execButton;
    public NodeId FontsButtonNode => _fontsButton;
    public NodeId F12ButtonNode => _f12Button;
    public NodeId BoundsButtonNode => _boundsButton;
    public NodeId RepaintOverlayButtonNode => _rbButton;
    public NodeId NotifyButtonNode => _notifyButton;
    public NodeId ScreenshotButtonNode => _shotButton;

    public void Mount(NodeArena arena, NodeId parent, RenderFramePipeline? pipeline = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!_rootNode.IsNone && _arena is not null && _arena.IsAlive(_rootNode))
        {
            return;
        }

        _arena = arena;
        _pipeline = pipeline;

        _rootNode = CreateScopedNode(arena, ElementTag.Div, "DesktopSwitcherBar", ClsBar);
        SetNoShrink(arena, _rootNode);
        arena.AppendChild(parent, _rootNode);

        // Row 1: Scene / View switcher + live status readout
        var row1 = CreateScopedNode(arena, ElementTag.Div, "SwitcherRowScenes", ClsRow);
        SetNoShrink(arena, row1);
        arena.AppendChild(_rootNode, row1);

        AppendHeading(arena, row1, "SCENE", 44f);
        for (var i = 0; i < DesktopSceneModeInfo.AllModes.Length; i++)
        {
            var mode = DesktopSceneModeInfo.AllModes[i];
            var btn = CreateButton(arena, row1, $"SceneBtn_{mode}", DesktopSceneModeInfo.GetShortLabel(mode), () => OnSelectScene?.Invoke(mode));
            _sceneButtons[i] = btn;
        }

        var spacer = arena.CreateNode(ElementTag.Div, "SwitcherRow1Spacer");
        StyleResolver.SetInlineStyle(arena, spacer, new StyleDeclaration { FlexGrow = 1f });
        arena.AppendChild(row1, spacer);

        _statusText = CreateScopedNode(arena, ElementTag.Text, "SwitcherStatus", ClsStatus);
        SetNoShrink(arena, _statusText);
        arena.SetText(_statusText, "Interactive Mode");
        pipeline?.SetNodeTextStyle(_statusText, new TextParagraphStyle { MaxLines = 1, Ellipsis = "…" });
        arena.AppendChild(row1, _statusText);

        // Row 2: Runtime parameters & tools
        var row2 = CreateScopedNode(arena, ElementTag.Div, "SwitcherRowOptions", ClsRow);
        SetNoShrink(arena, row2);
        arena.AppendChild(_rootNode, row2);

        AppendHeading(arena, row2, "THEME", 44f);
        _themeButtons[(int)DesktopThemePreset.Light] = CreateButton(arena, row2, "ThemeBtn_Light", "Light", () => OnSelectTheme?.Invoke(DesktopThemePreset.Light));
        _themeButtons[(int)DesktopThemePreset.Dark] = CreateButton(arena, row2, "ThemeBtn_Dark", "Dark", () => OnSelectTheme?.Invoke(DesktopThemePreset.Dark));
        _themeButtons[(int)DesktopThemePreset.DarkCompact] = CreateButton(arena, row2, "ThemeBtn_Compact", "Compact", () => OnSelectTheme?.Invoke(DesktopThemePreset.DarkCompact));

        AppendDivider(arena, row2);

        AppendHeading(arena, row2, "PACE", 38f);
        _paceButtons[0] = CreateButton(arena, row2, "PaceBtn_VSync", "VSync", () => OnSelectPace?.Invoke(FramePaceMode.VSync));
        _paceButtons[1] = CreateButton(arena, row2, "PaceBtn_120", "120Hz", () => OnSelectPace?.Invoke(FramePaceMode.Fps120));
        _paceButtons[2] = CreateButton(arena, row2, "PaceBtn_240", "240Hz", () => OnSelectPace?.Invoke(FramePaceMode.Fps240));
        _paceButtons[3] = CreateButton(arena, row2, "PaceBtn_Max", "Max", () => OnSelectPace?.Invoke(FramePaceMode.Uncapped));

        AppendDivider(arena, row2);

        AppendHeading(arena, row2, "ENGINE", 48f);
        _execButton = CreateButton(arena, row2, "ExecModeBtn", "DualThread", () => OnToggleExecutionMode?.Invoke());
        _fontsButton = CreateButton(arena, row2, "FontsBtn", "Fonts: Lazy", () => OnLoadEagerFonts?.Invoke());

        AppendDivider(arena, row2);

        AppendHeading(arena, row2, "TOOLS", 44f);
        _f12Button = CreateButton(arena, row2, "ToolBtn_F12", "F12", () => OnToggleF12?.Invoke());
        _boundsButton = CreateButton(arena, row2, "ToolBtn_Bounds", "Bounds", () => OnToggleBounds?.Invoke());
        _rbButton = CreateButton(arena, row2, "ToolBtn_RB", "RB", () => OnToggleRepaintBoundaries?.Invoke());
        _notifyButton = CreateButton(arena, row2, "ToolBtn_Notify", "Notify", () => OnSendNotification?.Invoke());
        _shotButton = CreateButton(arena, row2, "ToolBtn_Shot", "Shot", () => OnCaptureScreenshot?.Invoke());

        SyncAllButtonStates();
    }

    public void Unmount(NodeArena arena)
    {
        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            arena.DestroySubtree(_rootNode);
        }
        _rootNode = NodeId.None;
        _arena = null;
        _pipeline = null;
        Array.Clear(_sceneButtons);
        Array.Clear(_themeButtons);
        Array.Clear(_paceButtons);
        _execButton = NodeId.None;
        _fontsButton = NodeId.None;
        _f12Button = NodeId.None;
        _boundsButton = NodeId.None;
        _rbButton = NodeId.None;
        _notifyButton = NodeId.None;
        _shotButton = NodeId.None;
        _statusText = NodeId.None;
    }

    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        var alias = theme.Alias;
        var handle = cache.GetOrCreate(in theme, StyleKey, in alias, 0u, BuildStyleSheet);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
        if (!_rootNode.IsNone && arena.IsAlive(_rootNode))
        {
            StyleResolver.ResolveTree(arena, _rootNode);
            arena.MarkDirty(_rootNode, DirtyFlags.Layout | DirtyFlags.Paint);
        }
    }

    public void SetState(
        DesktopSceneMode scene,
        DesktopThemePreset theme,
        FramePaceMode pace,
        RenderExecutionMode executionMode,
        bool fontsAllLoaded,
        int registeredFonts,
        bool f12Active,
        bool boundsActive,
        bool rbOverlayActive)
    {
        _activeScene = scene;
        _activeTheme = theme;
        _activePace = pace;
        _executionMode = executionMode;
        _fontsAllLoaded = fontsAllLoaded;
        _registeredFonts = registeredFonts;
        _f12Active = f12Active;
        _boundsActive = boundsActive;
        _rbOverlayActive = rbOverlayActive;
        SyncAllButtonStates();
    }

    public void SetStatusText(string text)
    {
        if (_arena is null || _statusText.IsNone || !_arena.IsAlive(_statusText)) return;
        _arena.SetText(_statusText, text);
        _arena.MarkDirty(_statusText, DirtyFlags.Layout | DirtyFlags.Paint);
        _pipeline?.RequestFrame();
    }

    private void SyncAllButtonStates()
    {
        if (_arena is null || _rootNode.IsNone || !_arena.IsAlive(_rootNode)) return;
        var arena = _arena;

        for (var i = 0; i < _sceneButtons.Length; i++)
        {
            SetActiveState(arena, _sceneButtons[i], i == (int)_activeScene);
        }

        for (var i = 0; i < _themeButtons.Length; i++)
        {
            SetActiveState(arena, _themeButtons[i], i == (int)_activeTheme);
        }

        var paceIdx = PaceToIndex(_activePace);
        for (var i = 0; i < _paceButtons.Length; i++)
        {
            SetActiveState(arena, _paceButtons[i], i == paceIdx);
        }

        if (!_execButton.IsNone && arena.IsAlive(_execButton))
        {
            var isSingle = _executionMode == RenderExecutionMode.SingleThreaded;
            arena.SetText(_execButton, isSingle ? "SingleThread" : "DualThread");
            SetActiveState(arena, _execButton, isSingle);
        }

        if (!_fontsButton.IsNone && arena.IsAlive(_fontsButton))
        {
            var label = _fontsAllLoaded
                ? string.Create(CultureInfo.InvariantCulture, $"Fonts: Eager ({_registeredFonts})")
                : string.Create(CultureInfo.InvariantCulture, $"Fonts: Lazy ({_registeredFonts})");
            arena.SetText(_fontsButton, label);
            SetActiveState(arena, _fontsButton, _fontsAllLoaded);
        }

        SetActiveState(arena, _f12Button, _f12Active);
        SetActiveState(arena, _boundsButton, _boundsActive);
        SetActiveState(arena, _rbButton, _rbOverlayActive);
        _pipeline?.RequestFrame();
    }

    private static void SetActiveState(NodeArena arena, NodeId node, bool active)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        arena.ToggleClass(node, ClsActive, active);
        StyleResolver.ResolveNode(arena, node);
    }

    private static int PaceToIndex(FramePaceMode pace) => pace switch
    {
        FramePaceMode.VSync => 0,
        FramePaceMode.Fps120 => 1,
        FramePaceMode.Fps240 => 2,
        FramePaceMode.Uncapped => 3,
        _ => 1
    };

    private static NodeId CreateScopedNode(NodeArena arena, ElementTag tag, string name, ushort cls)
    {
        var node = arena.CreateNode(tag, name);
        StyleResolver.SetNodeScope(arena, node, StyleKey.ScopeId);
        arena.ToggleClass(node, cls, true);
        return node;
    }

    private NodeId CreateButton(NodeArena arena, NodeId parent, string name, string label, Action onClick)
    {
        var btn = CreateScopedNode(arena, ElementTag.Button, name, ClsBtn);
        SetNoShrink(arena, btn);
        arena.SetText(btn, label);
        arena.BindEvent(btn, EventKind.Click, onClick);
        _pipeline?.SetNodeTextStyle(btn, new TextParagraphStyle { FontWeight = 500, MaxLines = 1 });
        arena.AppendChild(parent, btn);
        return btn;
    }

    private void AppendHeading(NodeArena arena, NodeId row, string text, float minWidthPx)
    {
        var lbl = CreateScopedNode(arena, ElementTag.Text, $"Heading_{text}", ClsHeading);
        SetNoShrink(arena, lbl);
        StyleResolver.SetInlineStyle(arena, lbl, new StyleDeclaration { Width = minWidthPx });
        arena.SetText(lbl, text);
        _pipeline?.SetNodeTextStyle(lbl, new TextParagraphStyle { FontWeight = 700, MaxLines = 1 });
        arena.AppendChild(row, lbl);
    }

    private static void AppendDivider(NodeArena arena, NodeId row)
    {
        var div = CreateScopedNode(arena, ElementTag.Div, "SwitcherDivider", ClsDivider);
        SetNoShrink(arena, div);
        arena.AppendChild(row, div);
    }

    private static void SetNoShrink(NodeArena arena, NodeId node)
    {
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.HasFlexShrink = true;
        ext.FlexShrink = 0f;
    }

    private static ResolvedStyleSheet BuildStyleSheet(in AliasToken alias)
    {
        var isDark = alias.Map.IsDark;
        var barBg = isDark ? new ColorRgba(20, 24, 34, 255) : alias.ColorBgContainer;
        var btnBg = isDark ? new ColorRgba(34, 41, 56, 255) : alias.ColorFillQuaternary;
        var btnHoverBg = isDark ? new ColorRgba(48, 62, 88, 255) : alias.ColorPrimaryBg;
        var btnActiveBg = alias.ColorPrimary;
        var btnActiveHoverBg = alias.ColorPrimaryHover;
        var colorPrimary = alias.ColorPrimary;
        var colorPrimaryActive = alias.ColorPrimaryActive;
        var hoverTextColor = isDark ? ColorRgba.FromHex("#FFFFFF") : colorPrimary;

        var css = new StyleSheetBuilder(StyleKey.ScopeId);
        css.Rule(ClsBar)
            .FlexColumn()
            .Padding(5f, 10f)
            .Gap(4f)
            .Background(barBg)
            .BorderWidth(1f)
            .BorderColor(alias.ColorBorderSecondary);

        css.Rule(ClsRow)
            .FlexRow()
            .AlignCenter()
            .Height(24f)
            .Gap(4f);

        css.Rule(ClsHeading)
            .FontSize(9.5f)
            .FontWeight(700)
            .Color(alias.ColorTextTertiary)
            .Padding(0f, 3f);

        css.Rule(ClsDivider)
            .Width(1f)
            .Height(14f)
            .Margin(0f, 3f)
            .Background(alias.ColorBorderSecondary);

        css.Rule(ClsBtn)
            .Height(22f)
            .Padding(3f, 8f)
            .Background(btnBg)
            .Border(1f, alias.ColorBorderSecondary)
            .BorderRadius(4f)
            .Color(alias.ColorText)
            .FontSize(10.5f)
            .When(ElementStateFlags.Hover, r => r
                .Background(btnHoverBg)
                .BorderColor(colorPrimary)
                .Color(hoverTextColor))
            .When(ElementStateFlags.Active, r => r
                .Background(colorPrimaryActive)
                .BorderColor(colorPrimaryActive)
                .Color(ColorRgba.FromHex("#FFFFFF")));

        css.Rule(ClsBtn, extraClassAtom: ClsActive)
            .Background(btnActiveBg)
            .BorderColor(btnActiveBg)
            .Color(ColorRgba.FromHex("#FFFFFF"))
            .When(ElementStateFlags.Hover, r => r
                .Background(btnActiveHoverBg)
                .BorderColor(btnActiveHoverBg)
                .Color(ColorRgba.FromHex("#FFFFFF")));

        css.Rule(ClsStatus)
            .FontSize(10.5f)
            .Color(alias.ColorTextSecondary)
            .Padding(0f, 4f);

        return css.Build();
    }
}
