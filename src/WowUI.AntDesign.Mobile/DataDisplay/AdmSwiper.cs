using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Individual slide panel inside <see cref="AdmSwiper"/>.
/// </summary>
public sealed class AdmSwiperItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSwiperItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSwiperItem");

    /// <summary>Creates an empty <see cref="AdmSwiperItem"/>.</summary>
    public AdmSwiperItem()
    {
    }

    /// <summary>Creates a configured <see cref="AdmSwiperItem"/>.</summary>
    public AdmSwiperItem(string key, Func<UiNode?>? contentFactory = null, Action? onClick = null)
    {
        Key = key ?? string.Empty;
        ContentFactory = contentFactory;
        OnClick = onClick;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique slide key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Optional declarative content factory for this slide.</summary>
    public Func<UiNode?>? ContentFactory { get; set; }

    /// <summary>Optional tap callback on this slide.</summary>
    public Action? OnClick { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-swiper-item")
           .FlexColumn()
           .Width(CssLength.Percent(100f));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-swiper-item", b =>
        {
            if (ContentFactory is not null)
            {
                b.Add(ContentFactory());
            }
            b.Slot();
        });

        if (OnClick is not null)
        {
            root.OnClick(() => OnClick?.Invoke());
        }

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => !string.IsNullOrEmpty(Key) ? Key : "SwiperItem");
    }
}

/// <summary>
/// Ant Design Mobile v5 Swiper touch carousel supporting looping, programmatic navigation
/// (<see cref="SwipeNext"/>, <see cref="SwipePrev"/>, <see cref="SwipeTo"/>), and built-in <see cref="AdmPageIndicator"/>.
/// </summary>
public sealed class AdmSwiper : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSwiper"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSwiper");

    private static readonly AdmSwiperItem[] EmptyItems = [];

    private IReadOnlyList<AdmSwiperItem> _items = EmptyItems;
    private Signal<IReadOnlyList<AdmSwiperItem>>? _itemsSig;

    private int _activeIndex;
    private Signal<int>? _activeIndexSig;

    private bool _loop;
    private Signal<bool>? _loopSig;

    private bool _showIndicator = true;
    private Signal<bool>? _showIndicatorSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Ordered slide items rendered by this swiper.</summary>
    public IReadOnlyList<AdmSwiperItem> Items
    {
        get => _itemsSig is not null ? _itemsSig.Value : _items;
        set
        {
            var next = value ?? EmptyItems;
            if (_itemsSig is not null) _itemsSig.Value = next;
            _items = next;
            if (next.Count > 0 && _activeIndex >= next.Count)
            {
                ActiveIndex = 0;
            }
        }
    }

    /// <summary>Zero-based index of the currently active slide.</summary>
    public int ActiveIndex
    {
        get => _activeIndexSig is not null ? _activeIndexSig.Value : _activeIndex;
        set
        {
            var count = Items.Count;
            var clamped = count > 0 ? Math.Clamp(value, 0, count - 1) : 0;
            if (_activeIndexSig is not null) _activeIndexSig.Value = clamped;
            _activeIndex = clamped;
        }
    }

    /// <summary>When true, swiping past the last/first slide wraps around seamlessly.</summary>
    public bool Loop
    {
        get => _loopSig is not null ? _loopSig.Value : _loop;
        set
        {
            if (_loopSig is not null) _loopSig.Value = value;
            _loop = value;
        }
    }

    /// <summary>When true, displays a bottom <see cref="AdmPageIndicator"/>.</summary>
    public bool ShowIndicator
    {
        get => _showIndicatorSig is not null ? _showIndicatorSig.Value : _showIndicator;
        set
        {
            if (_showIndicatorSig is not null) _showIndicatorSig.Value = value;
            _showIndicator = value;
        }
    }

    /// <summary>Raised whenever the active slide index changes.</summary>
    public Action<int>? OnIndexChange { get; set; }

    /// <summary>Advances to the next slide (wrapping when <see cref="Loop"/> is true).</summary>
    public bool SwipeNext()
    {
        var count = Items.Count;
        if (count <= 1) return false;
        var next = ActiveIndex + 1;
        if (next >= count)
        {
            if (!Loop) return false;
            next = 0;
        }
        return SwipeTo(next);
    }

    /// <summary>Navigates to the previous slide (wrapping when <see cref="Loop"/> is true).</summary>
    public bool SwipePrev()
    {
        var count = Items.Count;
        if (count <= 1) return false;
        var prev = ActiveIndex - 1;
        if (prev < 0)
        {
            if (!Loop) return false;
            prev = count - 1;
        }
        return SwipeTo(prev);
    }

    /// <summary>Navigates directly to slide <paramref name="index"/> and raises <see cref="OnIndexChange"/>.</summary>
    public bool SwipeTo(int index)
    {
        var count = Items.Count;
        if (count == 0) return false;
        var target = Loop ? ((index % count) + count) % count : Math.Clamp(index, 0, count - 1);
        if (target == ActiveIndex) return false;
        ActiveIndex = target;
        OnIndexChange?.Invoke(target);
        return true;
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-swiper")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Gap(8f);

        css.Rule(".adm-swiper-track")
           .FlexColumn()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-swiper-indicator")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Padding(4f, 0f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _itemsSig = new Signal<IReadOnlyList<AdmSwiperItem>>(_items, scheduler);
        _activeIndexSig = new Signal<int>(_activeIndex, scheduler);
        _loopSig = new Signal<bool>(_loop, scheduler);
        _showIndicatorSig = new Signal<bool>(_showIndicator, scheduler);

        var root = Ui.Div("adm-swiper", b =>
        {
            b.Div("adm-swiper-track", track =>
            {
                track.Dynamic(() =>
                {
                    var items = Items;
                    var idx = ActiveIndex;
                    if ((uint)idx < (uint)items.Count)
                    {
                        var slide = items[idx];
                        var node = slide.ContentFactory?.Invoke() ?? Ui.Empty;
                        return slide.OnClick is not null
                            ? Ui.Div("adm-swiper-slide", node).OnClick(() => slide.OnClick?.Invoke())
                            : node;
                    }
                    return Ui.Empty;
                });
                track.Slot();
            });

            b.If(
                () => ShowIndicator && Items.Count > 1,
                () => Ui.Div("adm-swiper-indicator", ind =>
                {
                    ind.Component(() => new AdmPageIndicator())
                       .Bind(pi =>
                       {
                           pi.Total = Items.Count;
                           pi.Current = ActiveIndex;
                       });
                }));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Swiper");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _itemsSig = null;
        _activeIndexSig = null;
        _loopSig = null;
        _showIndicatorSig = null;
    }
}
