using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Color preset for <see cref="AdmPageIndicator"/> dots.</summary>
public enum AdmPageIndicatorColor : byte
{
    /// <summary>Brand primary accent dot.</summary>
    Primary = 0,

    /// <summary>White dot intended for image/dark carousel overlays.</summary>
    White = 1
}

/// <summary>Orientation of <see cref="AdmPageIndicator"/> dot strip.</summary>
public enum AdmPageIndicatorDirection : byte
{
    /// <summary>Horizontal row of indicator dots.</summary>
    Horizontal = 0,

    /// <summary>Vertical column of indicator dots.</summary>
    Vertical = 1
}

/// <summary>
/// Ant Design Mobile v5 PageIndicator pagination dot strip used standalone or inside <see cref="AdmSwiper"/>.
/// </summary>
public sealed class AdmPageIndicator : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmPageIndicator"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmPageIndicator");

    private int _total;
    private Signal<int>? _totalSig;

    private int _current;
    private Signal<int>? _currentSig;

    private AdmPageIndicatorColor _color = AdmPageIndicatorColor.Primary;
    private Signal<AdmPageIndicatorColor>? _colorSig;

    private AdmPageIndicatorDirection _direction = AdmPageIndicatorDirection.Horizontal;
    private Signal<AdmPageIndicatorDirection>? _directionSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Total number of pages.</summary>
    public int Total
    {
        get => _totalSig is not null ? _totalSig.Value : _total;
        set
        {
            var safe = Math.Max(0, value);
            if (_totalSig is not null) _totalSig.Value = safe;
            _total = safe;
        }
    }

    /// <summary>Zero-based index of the active page.</summary>
    public int Current
    {
        get => _currentSig is not null ? _currentSig.Value : _current;
        set
        {
            var safe = Math.Max(0, value);
            if (_currentSig is not null) _currentSig.Value = safe;
            _current = safe;
        }
    }

    /// <summary>Color scheme of the active/inactive dots.</summary>
    public AdmPageIndicatorColor Color
    {
        get => _colorSig is not null ? _colorSig.Value : _color;
        set
        {
            if (_colorSig is not null) _colorSig.Value = value;
            _color = value;
        }
    }

    /// <summary>Horizontal or vertical dot layout.</summary>
    public AdmPageIndicatorDirection Direction
    {
        get => _directionSig is not null ? _directionSig.Value : _direction;
        set
        {
            if (_directionSig is not null) _directionSig.Value = value;
            _direction = value;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-page-indicator")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Gap(4f);

        css.Rule(".adm-page-indicator-vertical")
           .FlexColumn();

        css.Rule(".adm-page-indicator-dot")
           .Width(4f)
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorLight);

        css.Rule(".adm-page-indicator-dot-active")
           .Width(13f)
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorPrimary);

        css.Rule(".adm-page-indicator-dot-active-vertical")
           .Width(4f)
           .Height(13f)
           .BorderRadius(2f)
           .Background(token.ColorPrimary);

        css.Rule(".adm-page-indicator-dot-white")
           .Background(new ColorRgba(255, 255, 255, 128));

        css.Rule(".adm-page-indicator-dot-white-active")
           .Width(13f)
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorWhite);

        css.Rule(".adm-page-indicator-dot-white-active-vertical")
           .Width(4f)
           .Height(13f)
           .BorderRadius(2f)
           .Background(token.ColorWhite);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _totalSig = new Signal<int>(Math.Max(0, _total), scheduler);
        _currentSig = new Signal<int>(Math.Max(0, _current), scheduler);
        _colorSig = new Signal<AdmPageIndicatorColor>(_color, scheduler);
        _directionSig = new Signal<AdmPageIndicatorDirection>(_direction, scheduler);

        var root = Ui.Div("adm-page-indicator")
            .ClassWhen("adm-page-indicator-vertical", () => Direction == AdmPageIndicatorDirection.Vertical)
            .Children(b =>
            {
                b.Dynamic(inner =>
                {
                    var count = Total;
                    var active = Current;
                    var isWhite = Color == AdmPageIndicatorColor.White;
                    var isVertical = Direction == AdmPageIndicatorDirection.Vertical;
                    inner.Repeat(count, i =>
                    {
                        var isActive = i == active;
                        var dotClass = (isWhite, isActive, isVertical) switch
                        {
                            (true, true, true) => "adm-page-indicator-dot adm-page-indicator-dot-white-active-vertical",
                            (true, true, false) => "adm-page-indicator-dot adm-page-indicator-dot-white-active",
                            (true, false, _) => "adm-page-indicator-dot adm-page-indicator-dot-white",
                            (false, true, true) => "adm-page-indicator-dot adm-page-indicator-dot-active-vertical",
                            (false, true, false) => "adm-page-indicator-dot adm-page-indicator-dot-active",
                            _ => "adm-page-indicator-dot"
                        };
                        return Ui.Div(dotClass);
                    });
                });
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.None);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _totalSig = null;
        _currentSig = null;
        _colorSig = null;
        _directionSig = null;
    }
}
