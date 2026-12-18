using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 ProgressBar linear progress indicator with rounded ends and optional percentage label.
/// </summary>
public sealed class AdmProgressBar : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmProgressBar"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmProgressBar");

    private float _percent;
    private Signal<float>? _percentSig;

    private string? _text;
    private Signal<string?>? _textSig;

    private bool _showText;
    private Signal<bool>? _showTextSig;

    private bool _rounded = true;
    private Signal<bool>? _roundedSig;

    private ColorRgba? _fillColor;
    private Signal<ColorRgba?>? _fillColorSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Completion percentage clamped to <c>[0, 100]</c>.</summary>
    public float Percent
    {
        get => _percentSig is not null ? _percentSig.Value : _percent;
        set
        {
            var clamped = float.IsFinite(value) ? Math.Clamp(value, 0f, 100f) : 0f;
            if (_percentSig is not null) _percentSig.Value = clamped;
            _percent = clamped;
        }
    }

    /// <summary>Optional custom trailing label text (automatically displays the text when non-null).</summary>
    public string? Text
    {
        get => _textSig is not null ? _textSig.Value : _text;
        set
        {
            if (_textSig is not null) _textSig.Value = value;
            _text = value;
        }
    }

    /// <summary>When true and <see cref="Text"/> is null, renders the formatted percentage (e.g. <c>"75%"</c>).</summary>
    public bool ShowText
    {
        get => _showTextSig is not null ? _showTextSig.Value : _showText;
        set
        {
            if (_showTextSig is not null) _showTextSig.Value = value;
            _showText = value;
        }
    }

    /// <summary>Applies pill-rounded ends when true (default <c>true</c>).</summary>
    public bool Rounded
    {
        get => _roundedSig is not null ? _roundedSig.Value : _rounded;
        set
        {
            if (_roundedSig is not null) _roundedSig.Value = value;
            _rounded = value;
        }
    }

    /// <summary>Optional custom fill bar color overriding <see cref="AdmThemeToken.ColorPrimary"/>.</summary>
    public ColorRgba? FillColor
    {
        get => _fillColorSig is not null ? _fillColorSig.Value : _fillColor;
        set
        {
            if (_fillColorSig is not null) _fillColorSig.Value = value;
            _fillColor = value;
        }
    }

    /// <summary>Resolved label text shown beside the track.</summary>
    public string ResolvedText => Text ?? string.Create(CultureInfo.InvariantCulture, $"{Percent:0}%");

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-progress-bar")
           .FlexRow()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Gap(8f);

        css.Rule(".adm-progress-bar-track")
           .FlexRow()
           .FlexGrow(1f)
           .Height(4f)
           .Background(token.ColorBorder);

        css.Rule(".adm-progress-bar-rounded")
           .BorderRadius(token.RadiusPill);

        css.Rule(".adm-progress-bar-fill")
           .Height(4f)
           .Background(token.ColorPrimary);

        css.Rule(".adm-progress-bar-text")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _percentSig = new Signal<float>(Math.Clamp(_percent, 0f, 100f), scheduler);
        _textSig = new Signal<string?>(_text, scheduler);
        _showTextSig = new Signal<bool>(_showText, scheduler);
        _roundedSig = new Signal<bool>(_rounded, scheduler);
        _fillColorSig = new Signal<ColorRgba?>(_fillColor, scheduler);

        var root = Ui.Div("adm-progress-bar", b =>
        {
            b.Div("adm-progress-bar-track")
             .ClassWhen("adm-progress-bar-rounded", () => Rounded)
             .Child(Ui.Div("adm-progress-bar-fill")
                 .ClassWhen("adm-progress-bar-rounded", () => Rounded)
                 .StyleWhen(s =>
                 {
                     s.Width(CssLength.Percent(Percent));
                     if (FillColor is { } c) s.Background(c);
                 }));

            b.If(
                () => ShowText || !string.IsNullOrEmpty(Text),
                () => Ui.Text(() => ResolvedText).Class("adm-progress-bar-text"));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Text,
            defaultNameGetter: () => "ProgressBar",
            valueGetter: () => ResolvedText);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _percentSig = null;
        _textSig = null;
        _showTextSig = null;
        _roundedSig = null;
        _fillColorSig = null;
    }
}
