using System.Globalization;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Resource and quota usage meter (<c>ArcUsageMeter.wowui</c> + <c>ArcUsageMeter.wowui.cs</c>)
/// with configurable warning and danger thresholds, formatted unit readout, and optional remaining capacity footer.
/// </summary>
public partial class ArcUsageMeter
{
    private NodeId _fillNode = NodeId.None;

    /// <summary>Normalized usage ratio in <c>[0, 1]</c>.</summary>
    public double Ratio => Limit > 0.0 && double.IsFinite(Used) && double.IsFinite(Limit)
        ? Math.Clamp(Used / Limit, 0.0, 1.0)
        : 0.0;

    /// <summary>Usage percentage in <c>[0, 100]</c>.</summary>
    public float Percent => (float)(Ratio * 100.0);

    /// <summary>Remaining available quota (<c>max(0, Limit - Used)</c>).</summary>
    public double Remaining => double.IsFinite(Limit) && double.IsFinite(Used)
        ? Math.Max(0.0, Limit - Used)
        : 0.0;

    /// <summary>Threshold-derived semantic status (<see cref="ArcStatus.Danger"/>, <see cref="ArcStatus.Warning"/>, or <see cref="ArcStatus.Default"/>).</summary>
    public ArcStatus EffectiveStatus
    {
        get
        {
            var r = Ratio;
            if (r >= DangerRatio) return ArcStatus.Danger;
            if (r >= WarningRatio) return ArcStatus.Warning;
            return ArcStatus.Default;
        }
    }

    /// <summary>Formatted used/limit readout (e.g. <c>75 / 100 GB</c>).</summary>
    public string UsageSummary
    {
        get
        {
            var u = FormatNumber(Used);
            var l = FormatNumber(Limit);
            return string.IsNullOrWhiteSpace(Unit)
                ? $"{u} / {l}"
                : $"{u} / {l} {Unit.Trim()}";
        }
    }

    /// <summary>Formatted remaining quota string (e.g. <c>25 GB remaining</c>).</summary>
    public string RemainingSummary
    {
        get
        {
            var rem = FormatNumber(Remaining);
            return string.IsNullOrWhiteSpace(Unit)
                ? $"{rem} remaining"
                : $"{rem} {Unit.Trim()} remaining";
        }
    }

    private string PercentSummary =>
        string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(Percent):0}% used");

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
            _ = Used;
            _ = Limit;
            _ = WarningRatio;
            _ = DangerRatio;
            _ = Unit;
            _ = Label;
            SyncFillBar(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() => _fillNode = NodeId.None));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcProgressToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncFillBar(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Label) ? Label : "Usage meter",
            value: UsageSummary);
    }

    private void SyncFillBar(NodeArena arena)
    {
        if (_fillNode.IsNone || !arena.IsAlive(_fillNode)) return;
        LayoutStyleTable.Edit(arena, _fillNode).Width = LayoutLength.Percent(Percent);
        arena.MarkDirty(_fillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private static string FormatNumber(double value)
    {
        if (!double.IsFinite(value)) return "0";
        return Math.Abs(value - Math.Round(value)) < 1e-6
            ? Math.Round(value).ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
