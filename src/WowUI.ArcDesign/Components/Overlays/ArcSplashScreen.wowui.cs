using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design full-viewport launch/loading splash screen (<c>ArcSplashScreen.wowui</c> + <c>ArcSplashScreen.wowui.cs</c>)
/// featuring brand icon badge, title/subtitle, progress indicator bar, and custom slot area.
/// </summary>
public partial class ArcSplashScreen
{
    private const float ProgressTrackWidthPx = 220f;

    /// <summary>Progress clamped to <c>[0, 100]</c>.</summary>
    public float ClampedProgress => float.IsFinite(Progress) ? Math.Clamp(Progress, 0f, 100f) : 0f;

    private float ProgressWidthPx => ClampedProgress * 0.01f * ProgressTrackWidthPx;

    private string ProgressLabel => string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(ClampedProgress):0}%");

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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Dialog,
                name: !string.IsNullOrEmpty(Title) ? Title : "Splash screen",
                value: ShowProgress ? ProgressLabel : null,
                helpText: Subtitle,
                isHidden: !Visible);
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
        var token = ArcOverlayToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
