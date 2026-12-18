using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Responsive 4-column KPI summary strip (<c>ArcKpiOverviewBlock.wowui</c> + <c>ArcKpiOverviewBlock.wowui.cs</c>)
/// composing clickable <see cref="ArcMetricCard"/> tiles with selection highlighting and Compact spacing.
/// </summary>
public partial class ArcKpiOverviewBlock
{
    internal sealed record IndexedKpi(ArcDashboardKpi Kpi, bool IsSelected);

    private readonly ArcScopedState<string?> _selectedId = new(null);

    /// <summary>Identifier of the currently selected KPI tile, if any.</summary>
    public string? SelectedKpiId => _selectedId.Value;

    private IReadOnlyList<ArcDashboardKpi> SafeItems => Items ?? Array.Empty<ArcDashboardKpi>();

    internal IndexedKpi[] IndexedItems
    {
        get
        {
            var src = SafeItems;
            var sel = _selectedId.Value;
            var result = new IndexedKpi[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                result[i] = new IndexedKpi(item, string.Equals(item.Id, sel, StringComparison.Ordinal));
            }
            return result;
        }
    }

    /// <summary>Selects <paramref name="kpi"/> and invokes <see cref="OnSelectKpi"/>.</summary>
    public void SelectKpi(ArcDashboardKpi kpi)
    {
        ArgumentNullException.ThrowIfNull(kpi);
        _selectedId.Value = kpi.Id;
        OnSelectKpi?.Invoke(kpi);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _selectedId.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = SafeItems.Count;
            _ = _selectedId.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var countText = string.Create(CultureInfo.InvariantCulture, $"{SafeItems.Count} KPIs");
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "KPI Overview",
            value: countText);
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
}
