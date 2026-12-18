using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Flow axis orientation shared across Arc Design button groups, radio groups, and toggle groups.</summary>
public enum ArcOrientation : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>
/// Horizontal or vertical joined button container (<c>ArcButtonGroup.wowui</c> + <c>ArcButtonGroup.wowui.cs</c>)
/// supporting attached segmented frames, compact spacing, <c>&lt;slot /&gt;</c> content, and declarative <see cref="Children"/>.
/// </summary>
public partial class ArcButtonGroup
{
    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        MountDeclarativeChildren(Children, ref ctx, rootNode, ref disposables);
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Button Group", isEnabled: !AmbientDisabled);
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
