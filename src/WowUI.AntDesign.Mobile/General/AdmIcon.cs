using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 GPU vector icon component rendering either a built-in <see cref="AdmIconName"/>
/// from <see cref="AdmIconCatalog"/> or custom runtime <see cref="SvgXml"/> via <see cref="SvgIcon"/>.
/// </summary>
public sealed class AdmIcon : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmIcon"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmIcon");

    private AdmIconName? _name = AdmIconName.AppOutline;
    private Signal<AdmIconName?>? _nameSig;

    private string? _svgXml;
    private Signal<string?>? _svgXmlSig;

    private float _size = 24f;
    private Signal<float>? _sizeSig;

    private ColorRgba? _color;
    private Signal<ColorRgba?>? _colorSig;

    private float _rotate;
    private Signal<float>? _rotateSig;

    private Action? _onClick;
    private Signal<Action?>? _onClickSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Built-in mobile icon identifier from <see cref="AdmIconCatalog"/>.</summary>
    public AdmIconName? Name
    {
        get => _nameSig is not null ? _nameSig.Value : _name;
        set
        {
            if (_nameSig is not null) _nameSig.Value = value;
            _name = value;
        }
    }

    /// <summary>Optional raw SVG XML markup rendered when <see cref="Name"/> is <see langword="null"/> or explicitly overridden.</summary>
    public string? SvgXml
    {
        get => _svgXmlSig is not null ? _svgXmlSig.Value : _svgXml;
        set
        {
            if (_svgXmlSig is not null) _svgXmlSig.Value = value;
            _svgXml = value;
        }
    }

    /// <summary>Icon bounding dimension in logical pixels (default <c>24</c>).</summary>
    public float Size
    {
        get => _sizeSig is not null ? _sizeSig.Value : _size;
        set
        {
            if (_sizeSig is not null) _sizeSig.Value = value;
            _size = value;
        }
    }

    /// <summary>Optional icon color override; inherits CSS <c>color</c> when <see langword="null"/>.</summary>
    public ColorRgba? Color
    {
        get => _colorSig is not null ? _colorSig.Value : _color;
        set
        {
            if (_colorSig is not null) _colorSig.Value = value;
            _color = value;
        }
    }

    /// <summary>Optional clockwise rotation angle in degrees.</summary>
    public float Rotate
    {
        get => _rotateSig is not null ? _rotateSig.Value : _rotate;
        set
        {
            if (_rotateSig is not null) _rotateSig.Value = value;
            _rotate = value;
        }
    }

    /// <summary>Optional click callback invoked when the icon is tapped.</summary>
    public Action? OnClick
    {
        get => _onClickSig is not null ? _onClickSig.Value : _onClick;
        set
        {
            if (_onClickSig is not null) _onClickSig.Value = value;
            _onClick = value;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        // Do not override CSS 'color' here so AdmIcon inherits semantic colors from parent
        // controls (AdmRate, AdmToast, AdmResult, AdmNoticeBar, AdmErrorBlock, AdmButton, etc.).
        css.Rule(".adm-icon")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter();
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _nameSig = new Signal<AdmIconName?>(_name, scheduler);
        _svgXmlSig = new Signal<string?>(_svgXml, scheduler);
        _sizeSig = new Signal<float>(_size, scheduler);
        _colorSig = new Signal<ColorRgba?>(_color, scheduler);
        _rotateSig = new Signal<float>(_rotate, scheduler);
        _onClickSig = new Signal<Action?>(_onClick, scheduler);

        var root = Ui.Div("adm-icon", b =>
        {
            b.Component(() => new SvgIcon())
             .Bind(icon =>
             {
                 var xml = SvgXml;
                 if (!string.IsNullOrWhiteSpace(xml))
                 {
                     icon.Spec = null;
                     icon.SvgXml = xml;
                 }
                 else if (Name is { } iconName && AdmIconCatalog.TryGetSpec(iconName, out var spec))
                 {
                     icon.SvgXml = null;
                     icon.Spec = spec;
                 }
                 else
                 {
                     icon.Spec = null;
                     icon.SvgXml = null;
                 }

                 icon.Size = Size;
                 icon.Color = Color;
                 icon.Rotate = Rotate;
                 icon.OnClick = OnClick;
             });
        });

        return ConfigureRoot(
            root,
            defaultRole: OnClick is not null ? SemanticsRole.Button : SemanticsRole.None,
            defaultNameGetter: () => Name?.ToString());
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        ClearSignals();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                ClearSignals();
            }
        }
    }

    private void ClearSignals()
    {
        _nameSig = null;
        _svgXmlSig = null;
        _sizeSig = null;
        _colorSig = null;
        _rotateSig = null;
        _onClickSig = null;
    }
}
