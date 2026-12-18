using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Mobile top navigation bar (<c>ArcMobileNavbar.wowui</c> + <c>ArcMobileNavbar.wowui.cs</c>)
/// with 44px touch-friendly back button, centered title and subtitle, trailing icon button,
/// and custom <c>right</c> slot.
/// </summary>
public partial class ArcMobileNavbar
{
    private NodeId _backButtonNode = NodeId.None;
    private NodeId _trailingButtonNode = NodeId.None;

    /// <summary>Back navigation button node when <see cref="ShowBack"/> is true, or <see cref="NodeId.None"/>.</summary>
    public NodeId BackButtonNode => _backButtonNode;

    /// <summary>Trailing action button node when <see cref="TrailingIcon"/> is set, or <see cref="NodeId.None"/>.</summary>
    public NodeId TrailingButtonNode => _trailingButtonNode;

    /// <summary>Programmatically triggers <see cref="OnBack"/>.</summary>
    public void GoBack() => OnBack?.Invoke();

    /// <summary>Programmatically triggers <see cref="OnTrailingClick"/>.</summary>
    public void TriggerTrailing() => OnTrailingClick?.Invoke();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Subtitle;
            _ = ShowBack;
            _ = BackLabel;
            _ = TrailingIcon;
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Navigation bar",
            helpText: Subtitle,
            isEnabled: true);

        if (!_backButtonNode.IsNone && arena.IsAlive(_backButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _backButtonNode,
                role: SemanticsRole.Button,
                name: !string.IsNullOrEmpty(BackLabel) ? BackLabel : "Back",
                isEnabled: true,
                isFocusable: true);
        }

        if (!_trailingButtonNode.IsNone && arena.IsAlive(_trailingButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _trailingButtonNode,
                role: SemanticsRole.Button,
                name: "Action",
                isEnabled: true,
                isFocusable: true);
        }
    }

    private void HandleBackClick() => GoBack();

    private void HandleBackKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            GoBack();
        }
    }

    private void HandleTrailingClick() => TriggerTrailing();

    private void HandleTrailingKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            TriggerTrailing();
        }
    }
}
