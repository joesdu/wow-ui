using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Frosted translucent elevated card (<c>ArcGlassCard.wowui</c> + <c>ArcGlassCard.wowui.cs</c>)
/// featuring configurable <see cref="TintStrength"/> translucency, top specular sheen edge,
/// AntD-calibrated <c>RadiusPanel</c> corners, hover elevation, and <c>header</c> / default / <c>footer</c> slots.
/// </summary>
public partial class ArcGlassCard
{
    private static readonly ColorRgba LightGlassBase = ColorRgba.FromHex("#FFFFFF");

    private readonly ArcScopedState<int> _themeRev = new(0);

    /// <summary>Normalized frost tint strength clamped to <c>[0, 1]</c>.</summary>
    public float NormalizedTintStrength => ArcSpecialVectorHelper.Clamp01(TintStrength);

    private bool HasHeader =>
        !string.IsNullOrEmpty(Title)
        || !string.IsNullOrEmpty(Subtitle)
        || HasSlot("header");

    private ColorRgba EffectiveBackground
    {
        get
        {
            _ = _themeRev.Value;
            var g = CurrentArcToken;
            var tint = NormalizedTintStrength;
            var alpha = g.IsDark
                ? 0.42 + tint * 0.46
                : 0.46 + tint * 0.46;
            var baseColor = g.IsDark ? g.SurfaceRaised : LightGlassBase;
            var tinted = ArcOklch.MixOklab(baseColor, g.Accent, tint * (g.IsDark ? 0.12 : 0.06));
            return ArcOklch.WithAlpha(tinted, alpha);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _themeRev.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = Subtitle;
            _ = TintStrength;
            _ = Hoverable;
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
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Glass Card",
            helpText: Subtitle,
            isEnabled: true);
    }
}
