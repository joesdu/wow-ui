using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Indicator dot placement for <see cref="AntCarousel"/>.</summary>
public enum AntCarouselDotPosition : byte
{
    Bottom = 0,
    Top = 1,
    Left = 2,
    Right = 3
}

/// <summary>Slide transition mode for <see cref="AntCarousel"/>.</summary>
public enum AntCarouselEffect : byte
{
    ScrollX = 0,
    Fade = 1
}

/// <summary>Slide data rendered by <see cref="AntCarousel"/>.</summary>
public sealed record AntCarouselSlide(string Key, string Title, string? Subtitle = null, ColorRgba Background = default)
{
    public ColorRgba EffectiveBackground => Background.Packed == 0 ? ColorRgba.FromHex("#364D79") : Background;
}

/// <summary>Ant Design v5 Carousel (<c>AntCarousel.wowui</c> + <c>AntCarousel.wowui.cs</c>).</summary>
public partial class AntCarousel
{
    private readonly ScopedState<IReadOnlyList<AntCarouselSlide>> _slides = new(Array.Empty<AntCarouselSlide>());
    private readonly ScopedState<int> _currentIndex = new(0);
    private WowUI.Reactive.ReactiveScheduler? _mountedScheduler;
    private ITimer? _autoplayTimer;
    private double _autoplayElapsedMs;

    /// <summary>Controllable clock used for automatic slide progression when <see cref="Autoplay"/> is enabled.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Slides displayed in the carousel.</summary>
    public IReadOnlyList<AntCarouselSlide> Slides
    {
        get => _slides.Value;
        set
        {
            _slides.Value = value ?? Array.Empty<AntCarouselSlide>();
            if (_currentIndex.Peek() >= _slides.Peek().Count)
            {
                _currentIndex.Value = 0;
            }
        }
    }

    /// <summary>Active zero-based slide index.</summary>
    public int CurrentIndex => _currentIndex.Value;

    /// <summary>Total number of configured slides.</summary>
    public int SlideCount => _slides.Value.Count;

    internal AntCarouselSlide? ActiveSlide
    {
        get
        {
            var src = _slides.Value;
            if (src.Count == 0) return null;
            var idx = Math.Clamp(_currentIndex.Value, 0, src.Count - 1);
            var s = src[idx];
            return s.Background.Packed == 0 ? s with { Background = s.EffectiveBackground } : s;
        }
    }

    private bool HasActiveSlide => ActiveSlide is not null;
    private string ActiveSlideTitle => ActiveSlide?.Title ?? string.Empty;
    private string? ActiveSlideSubtitle => ActiveSlide?.Subtitle;
    private ColorRgba ActiveSlideBackground => ActiveSlide?.EffectiveBackground ?? ColorRgba.FromHex("#364D79");

    private string DotPositionName => DotPosition switch
    {
        AntCarouselDotPosition.Top => "top",
        AntCarouselDotPosition.Left => "left",
        AntCarouselDotPosition.Right => "right",
        _ => "bottom"
    };

    private IReadOnlyList<int> SlideIndices
    {
        get
        {
            var n = _slides.Value.Count;
            var arr = new int[n];
            for (var i = 0; i < n; i++) arr[i] = i;
            return arr;
        }
    }

    /// <summary>Navigates directly to slide <paramref name="index"/>.</summary>
    public void GoTo(int index) => GoToCore(index, resetTimer: true);

    private void GoToCore(int index, bool resetTimer)
    {
        var count = _slides.Peek().Count;
        if (count == 0) return;

        var target = Infinite
            ? ((index % count) + count) % count
            : Math.Clamp(index, 0, count - 1);
        var from = _currentIndex.Peek();
        if (target == from) return;

        BeforeChange?.Invoke(from, target);
        _currentIndex.Value = target;
        if (resetTimer) _autoplayElapsedMs = 0d;
        AfterChange?.Invoke(target);
    }

    public void Next() => GoToCore(_currentIndex.Peek() + 1, resetTimer: true);
    public void Prev() => GoToCore(_currentIndex.Peek() - 1, resetTimer: true);

    /// <summary>Advances the deterministic autoplay timer by <paramref name="deltaMs"/> milliseconds.</summary>
    public void AdvanceAutoplay(double deltaMs)
    {
        if (!Autoplay || _slides.Peek().Count <= 1 || deltaMs <= 0d) return;
        _autoplayElapsedMs += deltaMs;
        var interval = Math.Max(100, AutoplaySpeedMs);
        while (_autoplayElapsedMs >= interval)
        {
            _autoplayElapsedMs -= interval;
            GoToCore(_currentIndex.Peek() + 1, resetTimer: false);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _slides.Attach(ref disposables);
        _currentIndex.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        _mountedScheduler = WowUI.Reactive.ReactiveScheduler.Current;
        if (Autoplay)
        {
            var interval = TimeSpan.FromMilliseconds(Math.Max(100, AutoplaySpeedMs));
            _autoplayTimer = TimeProvider.CreateTimer(
                static state =>
                {
                    var self = (AntCarousel)state!;
                    if (!self.Autoplay) return;
                    if (self._mountedScheduler is { } sched)
                    {
                        sched.PostToFrame(() => self.AdvanceAutoplay(Math.Max(100, self.AutoplaySpeedMs)));
                    }
                    else
                    {
                        self.AdvanceAutoplay(Math.Max(100, self.AutoplaySpeedMs));
                    }
                },
                this,
                interval,
                interval);
        }

        disposables.Add(new ActionDisposable(() =>
        {
            _autoplayTimer?.Dispose();
            _autoplayTimer = null;
            _mountedScheduler = null;
        }));
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "Carousel");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = CarouselToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
