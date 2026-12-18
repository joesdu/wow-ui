using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Badge notification indicator (C+D <c>@component</c>) supporting text labels,
/// numeric overflow counts (<c>99+</c>), compact red dots, custom color tints, borders, and wrapped default slot content.
/// </summary>
public partial class AdmBadge
{
    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    private bool ShouldShowBadge()
        => Dot || !string.IsNullOrEmpty(Content) || (Count.HasValue && Count.Value > 0);

    /// <summary>Computes the formatted badge label (or empty string when in dot mode).</summary>
    public string ResolveDisplayText()
    {
        if (Dot) return string.Empty;
        if (!string.IsNullOrEmpty(Content)) return Content!;
        if (Count is int c && c > 0)
        {
            var max = Math.Max(1, MaxCount);
            return c > max
                ? string.Create(CultureInfo.InvariantCulture, $"{max}+")
                : c.ToString(CultureInfo.InvariantCulture);
        }
        return string.Empty;
    }

    private ColorRgba ResolveBackgroundColor()
        => Color ?? CurrentToken.ColorDanger;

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
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: ResolveDisplayText);
    }
}
