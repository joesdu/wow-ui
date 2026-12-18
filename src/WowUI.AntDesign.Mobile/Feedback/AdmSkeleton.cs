using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Skeleton loading placeholder featuring optional title bar, configurable paragraph line count,
/// and shimmer pulse styling.
/// </summary>
public sealed class AdmSkeleton : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSkeleton"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSkeleton");

    private bool _animated = true;
    private Signal<bool>? _animatedSig;

    private bool _title = true;
    private Signal<bool>? _titleSig;

    private int _lineCount = 3;
    private Signal<int>? _lineCountSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Enables skeleton pulse animation class when true (default <c>true</c>).</summary>
    public bool Animated
    {
        get => _animatedSig is not null ? _animatedSig.Value : _animated;
        set
        {
            if (_animatedSig is not null) _animatedSig.Value = value;
            _animated = value;
        }
    }

    /// <summary>Displays a wider title placeholder bar above paragraph lines (default <c>true</c>).</summary>
    public bool Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Number of paragraph placeholder lines (default <c>3</c>).</summary>
    public int LineCount
    {
        get => _lineCountSig is not null ? _lineCountSig.Value : _lineCount;
        set
        {
            var clamped = Math.Clamp(value, 0, 20);
            if (_lineCountSig is not null) _lineCountSig.Value = clamped;
            _lineCount = clamped;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-skeleton")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Gap(10f)
           .Padding(8f, 0f);

        css.Rule(".adm-skeleton-title")
           .Width(CssLength.Percent(45f))
           .Height(22f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent);

        css.Rule(".adm-skeleton-line")
           .Width(CssLength.Percent(100f))
           .Height(16f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent);

        css.Rule(".adm-skeleton-line-last")
           .Width(CssLength.Percent(65f));

        css.Rule(".adm-skeleton-animated")
           .Opacity(0.85f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _animatedSig = new Signal<bool>(_animated, scheduler);
        _titleSig = new Signal<bool>(_title, scheduler);
        _lineCountSig = new Signal<int>(_lineCount, scheduler);

        var root = Ui.Div("adm-skeleton")
            .ClassWhen("adm-skeleton-animated", () => Animated)
            .Children(b =>
            {
                b.If(() => Title, () => Ui.Div("adm-skeleton-title"));
                b.Dynamic(inner =>
                {
                    var count = LineCount;
                    inner.Repeat(count, i => Ui.Div(i == count - 1 && count > 1 ? "adm-skeleton-line adm-skeleton-line-last" : "adm-skeleton-line"));
                });
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => ResolvedConfig.Strings.Loading);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _animatedSig = null;
        _titleSig = null;
        _lineCountSig = null;
    }
}
