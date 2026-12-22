using R3;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Style;
using DisposableBag = WowUI.Core.DisposableBag;

namespace WowUI.Demo.R3Arc.Components;

/// <summary>
/// Reusable ArcDesign + R3 bridge component wrapping <see cref="ArcRealtimeStream"/> so any R3
/// <see cref="Observable{T}"/> of <see cref="double"/> samples drives a live GPU vector stream chart
/// with automatic unmount unsubscription.
/// </summary>
public sealed class R3LiveStreamChart : ArcComponentBase
{
    private ArcRealtimeStream? _chart;

    /// <summary>Chart card title.</summary>
    public string Title { get; set; } = "Live R3 Stream";

    /// <summary>Unit suffix shown next to the latest value.</summary>
    public string Unit { get; set; } = "";

    /// <summary>Maximum number of rolling samples shown in the chart window.</summary>
    public int MaxPoints { get; set; } = 48;

    /// <summary>Logical canvas width in pixels.</summary>
    public float WidthPx { get; set; } = 560f;

    /// <summary>Logical canvas height in pixels.</summary>
    public float HeightPx { get; set; } = 164f;

    /// <summary>Semantic status accent color.</summary>
    public ArcStatus Status { get; set; } = ArcStatus.Info;

    /// <summary>Optional snapshot of recent samples replayed on mount so switching tabs preserves chart history.</summary>
    public IReadOnlyList<double>? SeedSamples { get; set; }

    /// <summary>Upstream R3 stream pushing live values into the chart.</summary>
    public Observable<double>? Stream { get; set; }

    /// <summary>Mounted inner <see cref="ArcRealtimeStream"/> instance, or <see langword="null"/> when unmounted.</summary>
    public ArcRealtimeStream? InnerChart => _chart;

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var host = ctx.CreateElement(ElementTag.Div, "R3LiveStreamChartHost");

        var chart = new ArcRealtimeStream
        {
            Title = Title,
            Unit = Unit,
            MaxPoints = MaxPoints,
            WidthPx = WidthPx,
            HeightPx = HeightPx,
            Status = Status,
            Config = Config
        };

        if (SeedSamples is { Count: > 0 } seed)
        {
            for (var i = 0; i < seed.Count; i++)
            {
                chart.PushSample(seed[i]);
            }
        }

        _chart = ctx.MountChild(chart, host, ref disposables);
        disposables.Add(new ActionDisposable(() => _chart = null));

        if (Stream is { } stream)
        {
            stream.SubscribeWith(chart, static (sample, target) => target.PushSample(sample), ref disposables);
        }

        BindConfigThemeIfPresent(ctx.Arena, host, ref disposables);
        return host;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        if (_chart is { } chart)
        {
            if (config is not null) chart.ApplyTheme(arena, config);
            else chart.ApplyTheme(arena, in theme, cache);
        }
    }
}
