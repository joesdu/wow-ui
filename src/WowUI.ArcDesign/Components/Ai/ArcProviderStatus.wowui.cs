using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-provider AI health &amp; latency matrix (<c>ArcProviderStatus.wowui</c> + <c>ArcProviderStatus.wowui.cs</c>)
/// displaying operational status dots, latency readouts, uptime percentages, and selectable provider rows.
/// </summary>
public partial class ArcProviderStatus
{
    internal readonly record struct ProviderHealthRow(
        string RowKey,
        ArcProviderHealth Item,
        bool IsSelected,
        string StatusLabel,
        string LatencyLabel,
        string UptimeLabel,
        string? Subtitle);

    /// <summary>Count of providers currently in <see cref="ArcProviderHealthStatus.Operational"/>.</summary>
    public int OperationalCount
    {
        get
        {
            var src = Providers;
            if (src is null || src.Count == 0) return 0;
            var count = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].Status == ArcProviderHealthStatus.Operational) count++;
            }
            return count;
        }
    }

    /// <summary>Mean reported latency in milliseconds across providers with positive latency.</summary>
    public int AverageLatencyMs
    {
        get
        {
            var src = Providers;
            if (src is null || src.Count == 0) return 0;
            long sum = 0;
            var samples = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].LatencyMs > 0)
                {
                    sum += src[i].LatencyMs;
                    samples++;
                }
            }
            return samples > 0 ? (int)(sum / samples) : 0;
        }
    }

    private bool AllOperational => Providers is { Count: > 0 } src && OperationalCount == src.Count;

    private bool HasIssues => Providers is { Count: > 0 } src && OperationalCount < src.Count;

    private string SummaryLabel
    {
        get
        {
            var total = Providers?.Count ?? 0;
            var avg = AverageLatencyMs;
            return avg > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{OperationalCount}/{total} ok · {avg}ms avg")
                : string.Create(CultureInfo.InvariantCulture, $"{OperationalCount}/{total} ok");
        }
    }

    internal ProviderHealthRow[] ProviderRows
    {
        get
        {
            var src = Providers;
            if (src is null || src.Count == 0) return Array.Empty<ProviderHealthRow>();
            var sel = SelectedProviderId;
            var rows = new ProviderHealthRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var isSelected = !string.IsNullOrEmpty(sel) && string.Equals(item.Id, sel, StringComparison.Ordinal);
                var latency = item.LatencyMs > 0 ? ArcAiHelper.FormatDurationMs(item.LatencyMs) : "--";
                var uptime = double.IsFinite(item.UptimePercent)
                    ? string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(item.UptimePercent, 0.0, 100.0):0.##}%")
                    : "--";
                var sub = BuildSubtitle(item.Region, item.ActiveModel);
                rows[i] = new ProviderHealthRow(
                    $"{i}:{item.Id}",
                    item,
                    isSelected,
                    ArcAiHelper.HealthStatusLabel(item.Status),
                    latency,
                    uptime,
                    sub);
            }
            return rows;
        }
    }

    /// <summary>Selects <paramref name="provider"/>, updates <see cref="SelectedProviderId"/>, and raises <see cref="OnSelectProvider"/>.</summary>
    public void SelectProvider(ArcProviderHealth provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        SelectedProviderId = provider.Id;
        OnSelectProvider?.Invoke(provider);
    }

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
            _ = Providers;
            _ = SelectedProviderId;
            _ = Compact;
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
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "Provider status",
            value: SummaryLabel);
    }

    private void HandleRowKeyDown(RoutedEvent evt, ArcProviderHealth provider)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            SelectProvider(provider);
        }
    }

    private static string? BuildSubtitle(string? region, string? activeModel)
    {
        var hasRegion = !string.IsNullOrWhiteSpace(region);
        var hasModel = !string.IsNullOrWhiteSpace(activeModel);
        if (hasRegion && hasModel) return $"{region} · {activeModel}";
        if (hasModel) return activeModel;
        if (hasRegion) return region;
        return null;
    }
}
