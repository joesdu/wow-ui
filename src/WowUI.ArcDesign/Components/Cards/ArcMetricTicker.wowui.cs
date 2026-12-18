using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single KPI ticker item rendered inside <see cref="ArcMetricTicker"/>.</summary>
public sealed record ArcTickerMetric(
    string Key,
    string Label,
    string Value,
    string? Delta = null,
    ArcMetricTrend Trend = ArcMetricTrend.Flat,
    ArcIconName Icon = ArcIconName.None);

/// <summary>
/// Multi-item KPI metric ticker strip (<c>ArcMetricTicker.wowui</c> + <c>ArcMetricTicker.wowui.cs</c>)
/// presenting compact selectable KPI tiles with directional trend delta pills.
/// </summary>
public partial class ArcMetricTicker
{
    private readonly ArcScopedState<IReadOnlyList<ArcTickerMetric>> _items = new(Array.Empty<ArcTickerMetric>());
    private readonly ArcScopedState<string?> _selectedKey = new(null);

    /// <summary>Metrics displayed in the ticker strip.</summary>
    public IReadOnlyList<ArcTickerMetric> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<ArcTickerMetric>();
    }

    /// <summary>Key of the most recently clicked metric tile, or <see langword="null"/>.</summary>
    public string? SelectedKey
    {
        get => _selectedKey.Value;
        set => _selectedKey.Value = value;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _selectedKey.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _items.Value;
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
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcCardToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = _items.Peek().Count;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Metric ticker",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} metrics"));
    }

    private void HandleItemClick(ArcTickerMetric item)
    {
        _selectedKey.Value = item.Key;
        OnItemClick?.Invoke(item);
    }

    private void HandleItemKeyDown(RoutedEvent evt, ArcTickerMetric item)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            HandleItemClick(item);
        }
    }
}
