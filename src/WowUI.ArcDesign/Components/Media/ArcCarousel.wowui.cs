using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Slide model rendered inside <see cref="ArcCarousel"/>.</summary>
public sealed record ArcCarouselSlide(
    string Key,
    string Title,
    string? Subtitle = null,
    string? Caption = null,
    ColorRgba BackgroundColor = default);

/// <summary>
/// Slide carousel (<c>ArcCarousel.wowui</c> + <c>ArcCarousel.wowui.cs</c>) featuring previous/next navigation arrows,
/// interactive dot indicators, keyboard support, and optional controllable <see cref="System.TimeProvider"/> autoplay.
/// </summary>
public partial class ArcCarousel
{
    private readonly ArcScopedState<int> _themeRev = new(0);
    private ReactiveScheduler? _mountedScheduler;
    private ITimer? _autoplayTimer;
    private double _autoplayElapsedMs;

    /// <summary>Controllable clock driving <see cref="AutoPlay"/> timer ticks (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Number of configured slides.</summary>
    public int SlideCount => Slides?.Count ?? 0;

    /// <summary>Zero-based active slide index normalized within <c>[0, SlideCount - 1]</c>.</summary>
    public int NormalizedActiveIndex => NormalizeIndex(ActiveIndex, SlideCount, Loop);

    /// <summary>Currently active slide, or <see langword="null"/> when empty.</summary>
    public ArcCarouselSlide? ActiveSlide
    {
        get
        {
            var src = Slides;
            if (src is null || src.Count == 0) return null;
            return src[NormalizeIndex(ActiveIndex, src.Count, Loop)];
        }
    }

    private float SafeHeightPx => float.IsFinite(HeightPx) && HeightPx >= 60f ? HeightPx : 220f;
    private bool HasActiveSlide => ActiveSlide is not null;
    private string ActiveSlideTitle => ActiveSlide?.Title ?? string.Empty;
    private string? ActiveSlideSubtitle => ActiveSlide?.Subtitle;
    private string? ActiveSlideCaption => ActiveSlide?.Caption;
    private ColorRgba ActiveSlideBackground
    {
        get
        {
            _ = _themeRev.Value;
            var slide = ActiveSlide;
            if (slide is not null && slide.BackgroundColor.A > 0)
            {
                return slide.BackgroundColor;
            }
            return CurrentArcToken.SurfaceMuted;
        }
    }

    private IReadOnlyList<int> SlideIndices
    {
        get
        {
            var n = SlideCount;
            if (n == 0) return Array.Empty<int>();
            var arr = new int[n];
            for (var i = 0; i < n; i++) arr[i] = i;
            return arr;
        }
    }

    /// <summary>Advances to the next slide (wrapping when <see cref="Loop"/> is enabled) and invokes <see cref="OnSlideChange"/>.</summary>
    public void Next() => GoToCore(NormalizedActiveIndex + 1, resetAccumulator: true);

    /// <summary>Moves to the previous slide (wrapping when <see cref="Loop"/> is enabled) and invokes <see cref="OnSlideChange"/>.</summary>
    public void Previous() => GoToCore(NormalizedActiveIndex - 1, resetAccumulator: true);

    /// <summary>Navigates directly to zero-based slide <paramref name="index"/> and invokes <see cref="OnSlideChange"/>.</summary>
    public void GoTo(int index) => GoToCore(index, resetAccumulator: true);

    /// <summary>Deterministically advances the autoplay accumulator by <paramref name="deltaMs"/> milliseconds.</summary>
    public void AdvanceAutoPlay(double deltaMs)
    {
        if (!AutoPlay || SlideCount <= 1 || !double.IsFinite(deltaMs) || deltaMs <= 0d)
        {
            return;
        }

        var interval = Math.Max(100, IntervalMs);
        _autoplayElapsedMs += deltaMs;
        while (_autoplayElapsedMs >= interval)
        {
            _autoplayElapsedMs -= interval;
            GoToCore(NormalizedActiveIndex + 1, resetAccumulator: false);
        }
    }

    private void GoToCore(int index, bool resetAccumulator)
    {
        var count = SlideCount;
        if (count == 0) return;

        var previous = NormalizeIndex(ActiveIndex, count, Loop);
        var next = NormalizeIndex(index, count, Loop);
        if (resetAccumulator) _autoplayElapsedMs = 0d;

        ActiveIndex = next;
        if (next != previous)
        {
            OnSlideChange?.Invoke(next);
        }
    }

    private static int NormalizeIndex(int index, int count, bool loop)
    {
        if (count <= 0) return 0;
        if (!loop) return Math.Clamp(index, 0, count - 1);
        var mod = index % count;
        return mod < 0 ? mod + count : mod;
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        var key = (VirtualKey)e.KeyCode;
        if (key == VirtualKey.Right)
        {
            e.PreventDefault();
            Next();
        }
        else if (key == VirtualKey.Left)
        {
            e.PreventDefault();
            Previous();
        }
        else if (key == VirtualKey.Home)
        {
            e.PreventDefault();
            GoTo(0);
        }
        else if (key == VirtualKey.End && SlideCount > 0)
        {
            e.PreventDefault();
            GoTo(SlideCount - 1);
        }
    }

    private void SyncAutoPlayTimer()
    {
        _autoplayTimer?.Dispose();
        _autoplayTimer = null;

        if (!AutoPlay || SlideCount <= 1) return;

        var intervalMs = Math.Max(100, IntervalMs);
        var period = TimeSpan.FromMilliseconds(intervalMs);
        _autoplayTimer = TimeProvider.CreateTimer(
            static state =>
            {
                var self = (ArcCarousel)state!;
                if (!self.AutoPlay) return;
                var step = Math.Max(100, self.IntervalMs);
                if (self._mountedScheduler is { } sched && !sched.CheckAccess())
                {
                    sched.PostToFrame(() => self.AdvanceAutoPlay(step));
                }
                else
                {
                    self.AdvanceAutoPlay(step);
                }
            },
            this,
            period,
            period);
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
        _mountedScheduler = scheduler;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = AutoPlay;
            _ = IntervalMs;
            _ = Slides;
            SyncAutoPlayTimer();
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Slides;
            _ = ActiveIndex;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _autoplayTimer?.Dispose();
            _autoplayTimer = null;
            _mountedScheduler = null;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcMediaToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
        if (IsMountedAlive)
        {
            _themeRev.Value = _themeRev.Peek() + 1;
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var count = SlideCount;
        var val = count > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Slide {NormalizedActiveIndex + 1} of {count}")
            : "Empty";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Carousel", value: val);
    }
}
