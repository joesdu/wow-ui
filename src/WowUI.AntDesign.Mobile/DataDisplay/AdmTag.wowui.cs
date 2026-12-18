using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Semantic color presets for <see cref="AdmTag"/>.</summary>
public enum AdmTagColor : byte
{
    /// <summary>Neutral gray tag.</summary>
    Default = 0,

    /// <summary>Brand primary accent tag.</summary>
    Primary = 1,

    /// <summary>Positive/success tag.</summary>
    Success = 2,

    /// <summary>Caution/warning tag.</summary>
    Warning = 3,

    /// <summary>Destructive/danger tag.</summary>
    Danger = 4
}

/// <summary>Fill style variant for <see cref="AdmTag"/>.</summary>
public enum AdmTagFill : byte
{
    /// <summary>Filled background tag.</summary>
    Solid = 0,

    /// <summary>Outlined tag with transparent background.</summary>
    Outline = 1
}

/// <summary>
/// Ant Design Mobile v5 Tag label component (C+D <c>@component</c>) with solid/outline fills, semantic colors, and pill rounding.
/// </summary>
public partial class AdmTag
{
    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    /// <inheritdoc />
    public override void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ResolveThemeToken(in theme, out var patchHash);
        var sheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (sheet is not null)
        {
            ActiveStyleSheet = sheet;
            var root = ActiveRootNode;
            if (!root.IsNone && arena.IsAlive(root))
            {
                StyleResolver.ResolveTree(arena, root);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        InitializeAdmRoot(
            ctx.Arena,
            rootNode,
            ref disposables,
            defaultRole: SemanticsRole.Text,
            defaultNameGetter: () => Text);
    }
}
