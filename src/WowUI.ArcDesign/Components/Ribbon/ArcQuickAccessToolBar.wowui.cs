using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact top-left Quick Access Toolbar strip (<c>ArcQuickAccessToolBar.wowui</c> + <c>ArcQuickAccessToolBar.wowui.cs</c>)
/// rendering quick-action icon buttons from <see cref="Items"/> alongside custom slotted tools.
/// </summary>
public partial class ArcQuickAccessToolBar
{
    private IReadOnlyList<ArcRibbonCommandItem> SafeItems => Items ?? Array.Empty<ArcRibbonCommandItem>();

    /// <summary>Invokes <see cref="OnItemClick"/> for <paramref name="item"/> when not disabled.</summary>
    public void InvokeItem(ArcRibbonCommandItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Disabled) return;
        OnItemClick?.Invoke(item);
    }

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
            _ = Items;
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
        var token = ArcRibbonToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Quick access toolbar");
    }

    private void HandleItemKeyDown(RoutedEvent evt, ArcRibbonCommandItem item)
    {
        if (item.Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            InvokeItem(item);
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }
}
