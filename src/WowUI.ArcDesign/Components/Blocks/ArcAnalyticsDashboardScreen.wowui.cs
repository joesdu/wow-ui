using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Executive analytics dashboard screen (<c>ArcAnalyticsDashboardScreen.wowui</c> + <c>ArcAnalyticsDashboardScreen.wowui.cs</c>)
/// composing a 4-column <see cref="ArcKpiOverviewBlock"/>, <see cref="ArcBarChart"/> velocity view,
/// <see cref="ArcDonutChart"/> mix breakdown, and recent activity feed.
/// </summary>
public partial class ArcAnalyticsDashboardScreen
{
    private static readonly ArcDashboardKpi[] DefaultKpis =
    [
        new("rev", "Monthly Revenue", "$148.2K", "+14.2%", ArcMetricTrend.Up, ArcIconName.DollarSign, "vs prior 30 days"),
        new("users", "Active Workspaces", "4,812", "+8.6%", ArcMetricTrend.Up, ArcIconName.Users, "Weekly active"),
        new("conv", "Trial Conversion", "31.4%", "+2.1%", ArcMetricTrend.Up, ArcIconName.TrendingUp, "Self-serve funnel"),
        new("lat", "P95 Latency", "42ms", "-6.4%", ArcMetricTrend.Down, ArcIconName.Gauge, "Edge API gateway")
    ];

    private static readonly ArcChartPoint[] DefaultBarPoints =
    [
        new("Mon", 42),
        new("Tue", 58),
        new("Wed", 51),
        new("Thu", 74),
        new("Fri", 69)
    ];

    private static readonly ArcChartPoint[] DefaultDonutSlices =
    [
        new("Enterprise", 54),
        new("Team", 31),
        new("Starter", 15)
    ];

    private static readonly ArcDashboardActivity[] DefaultActivities =
    [
        new("act-1", "Enterprise Renewal", "Northwind Labs upgraded to Annual Pro", "12m ago", ArcStatus.Success),
        new("act-2", "Deployment Complete", "Edge cluster us-east-2 rolled to v4.8", "48m ago", ArcStatus.Info),
        new("act-3", "Spike Detected", "API throughput rose 28% above rolling baseline", "2h ago", ArcStatus.Warning)
    ];

    private readonly ArcScopedState<int> _refreshCount = new(0);
    private readonly ArcScopedState<string?> _focusedKpiLabel = new(null);

    /// <summary>Number of times <see cref="Refresh"/> has been triggered during this mount.</summary>
    public int RefreshCount => _refreshCount.Value;

    private IReadOnlyList<ArcDashboardKpi> EffectiveKpis => Kpis is { Count: > 0 } ? Kpis : DefaultKpis;
    private IReadOnlyList<ArcChartPoint> EffectiveBarPoints => BarPoints is { Count: > 0 } ? BarPoints : DefaultBarPoints;
    private IReadOnlyList<ArcChartPoint> EffectiveDonutSlices => DonutSlices is { Count: > 0 } ? DonutSlices : DefaultDonutSlices;
    private IReadOnlyList<ArcDashboardActivity> EffectiveActivities => Activities is { Count: > 0 } ? Activities : DefaultActivities;

    private string RefreshStatusText => string.Create(CultureInfo.InvariantCulture, $"Synced #{_refreshCount.Value}");

    /// <summary>Triggers a dashboard refresh and invokes <see cref="OnRefresh"/>.</summary>
    public void Refresh()
    {
        _refreshCount.Value = _refreshCount.Peek() + 1;
        OnRefresh?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _refreshCount.Attach(ref disposables);
        _focusedKpiLabel.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = PeriodLabel;
            _ = _focusedKpiLabel.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(Title) ? "Analytics Dashboard" : Title,
            value: _focusedKpiLabel.Value ?? PeriodLabel);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleSelectKpi(ArcDashboardKpi kpi)
    {
        _focusedKpiLabel.Value = $"{kpi.Label}: {kpi.Value}";
    }
}
