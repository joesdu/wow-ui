using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Screen edge protected by <see cref="AdmSafeArea"/>.</summary>
public enum AdmSafeAreaPosition : byte
{
    /// <summary>Top status bar / notch / Dynamic Island inset.</summary>
    Top = 0,

    /// <summary>Bottom home indicator / gesture bar inset.</summary>
    Bottom = 1
}

/// <summary>
/// Ant Design Mobile v5 SafeArea spacer component (C+D <c>@component</c>).
/// Reads <see cref="AdmConfigContext.SafeAreaTop"/> or <see cref="AdmConfigContext.SafeAreaBottom"/>
/// reactively unless an explicit <see cref="InsetPx"/> override is provided.
/// </summary>
public partial class AdmSafeArea
{
    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    /// <summary>Computes the effective safe-area spacer height in logical pixels.</summary>
    public float ResolveHeightPx()
    {
        if (InsetPx is { } explicitPx && float.IsFinite(explicitPx))
        {
            return MathF.Max(0f, explicitPx);
        }

        var cfg = ResolvedConfig;
        return Position == AdmSafeAreaPosition.Bottom
            ? cfg.SafeAreaBottomSignal.Value
            : cfg.SafeAreaTopSignal.Value;
    }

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
        InitializeAdmRoot(ctx.Arena, rootNode, ref disposables, defaultRole: SemanticsRole.None);
        if (ctx.Arena.IsAlive(rootNode))
        {
            SemanticsTree.SetSemantics(ctx.Arena, rootNode, isHidden: true);
        }
    }
}
