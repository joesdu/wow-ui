using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Typography.Link (<c>AntLink.wowui</c> + <c>AntLink.wowui.cs</c>).</summary>
public partial class AntLink
{
    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);
    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Typography ?? default;
        var token = TypographyToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleClick(RoutedEvent evt)
    {
        if (Disabled) { evt.StopImmediatePropagation(); return; }
        OnClick?.Invoke();
    }
}
