using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Toggleable full-viewport presentation container (<c>ArcFullScreenPanel.wowui</c> + <c>ArcFullScreenPanel.wowui.cs</c>)
/// expanding cleanly into a fixed full-viewport layer via <see cref="LayoutStyleTable"/> when <see cref="IsFullScreen"/>
/// is active, with Escape-to-exit keyboard handling and optional declarative children or <c>&lt;slot /&gt;</c> content.
/// </summary>
public partial class ArcFullScreenPanel
{
    private NodeId _panelNode = NodeId.None;
    private NodeId _bodyNode = NodeId.None;

    /// <summary>Optional declarative child components mounted inside the panel body.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Root container <see cref="NodeId"/> whose positioning switches between relative and fixed full-viewport.</summary>
    public NodeId PanelNode => _panelNode;

    /// <summary>Inner scrollable body <see cref="NodeId"/> hosting slotted and declarative children.</summary>
    public NodeId BodyNode => _bodyNode;

    private bool ShowHeader => ShowToggle || !string.IsNullOrEmpty(Title);
    private ArcIconName ToggleIcon => IsFullScreen ? ArcIconName.Minimize2 : ArcIconName.Maximize2;
    private string ToggleLabel => IsFullScreen ? "Exit" : "Fullscreen";

    /// <summary>Toggles <see cref="IsFullScreen"/> and invokes <see cref="OnFullScreenChange"/>.</summary>
    public void Toggle() => SetFullScreen(!IsFullScreen);

    /// <summary>Enters full-screen presentation mode.</summary>
    public void EnterFullScreen() => SetFullScreen(true);

    /// <summary>Exits full-screen presentation mode.</summary>
    public void ExitFullScreen() => SetFullScreen(false);

    /// <summary>Sets <see cref="IsFullScreen"/> to <paramref name="fullScreen"/> and fires <see cref="OnFullScreenChange"/> if changed.</summary>
    public void SetFullScreen(bool fullScreen)
    {
        if (IsFullScreen == fullScreen) return;
        IsFullScreen = fullScreen;
        OnFullScreenChange?.Invoke(fullScreen);
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        if ((VirtualKey)e.KeyCode == VirtualKey.Escape && IsFullScreen)
        {
            e.PreventDefault();
            ExitFullScreen();
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        var bodyTarget = !_bodyNode.IsNone && arena.IsAlive(_bodyNode) ? _bodyNode : rootNode;
        MountDeclarativeChildren(Children, ref ctx, bodyTarget, ref disposables);

        disposables.Add(new ReactiveEffect(() =>
        {
            var active = IsFullScreen;
            _ = Title;
            ApplyFullScreenLayout(arena, active);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void ApplyFullScreenLayout(NodeArena arena, bool active)
    {
        if (_panelNode.IsNone || !arena.IsAlive(_panelNode)) return;

        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, _panelNode);
        if (active)
        {
            ext.Position = PositionType.Fixed;
            ext.SetInset(LayoutLength.Px(0f));
            ext.Width = LayoutLength.Percent(100f);
            ext.Height = LayoutLength.Percent(100f);
            ext.SetZIndex(1000);
        }
        else
        {
            ext.Position = PositionType.Relative;
            ext.SetInset(LayoutLength.Auto);
            ext.Width = LayoutLength.Auto;
            ext.Height = LayoutLength.Auto;
            ext.HasZIndex = false;
            ext.ZIndex = 0;
        }
        arena.MarkDirty(_panelNode, DirtyFlags.Layout);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcLayoutToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
        ApplyFullScreenLayout(arena, IsFullScreen);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var name = !string.IsNullOrEmpty(Title) ? Title : "Full Screen Panel";
        ApplyRootSemantics(
            arena,
            rootNode,
            role: IsFullScreen ? SemanticsRole.Dialog : SemanticsRole.Group,
            name: name,
            value: IsFullScreen ? "Fullscreen" : "Inline");
    }
}
