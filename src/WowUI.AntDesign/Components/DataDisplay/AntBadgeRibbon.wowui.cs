using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Corner placement of <see cref="AntBadgeRibbon"/>.</summary>
public enum AntBadgeRibbonPlacement : byte
{
    End = 0,
    Start = 1
}

/// <summary>Ant Design v5 Badge.Ribbon (<c>AntBadgeRibbon.wowui</c> + <c>AntBadgeRibbon.wowui.cs</c>).</summary>
public partial class AntBadgeRibbon
{
    private NodeId _ribbonNode = NodeId.None;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var custom = Color;
            if (_ribbonNode.IsNone || !arena.IsAlive(_ribbonNode)) return;
            StyleResolver.SetInlineStyle(arena, _ribbonNode, custom.HasValue
                ? new StyleDeclaration { Background = custom.Value }
                : default);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = BadgeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
