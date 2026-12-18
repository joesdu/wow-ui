using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Empty state placeholder displaying an icon/illustration and localized description.
/// </summary>
public sealed class AdmEmpty : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmEmpty"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmEmpty");

    private AdmIconName? _image = AdmIconName.PictureOutline;
    private Signal<AdmIconName?>? _imageSig;

    private string? _description;
    private Signal<string?>? _descriptionSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Icon illustration displayed above the description.</summary>
    public AdmIconName? Image
    {
        get => _imageSig is not null ? _imageSig.Value : _image;
        set
        {
            if (_imageSig is not null) _imageSig.Value = value;
            _image = value;
        }
    }

    /// <summary>Optional description message (defaults to localized empty description).</summary>
    public string? Description
    {
        get => _descriptionSig is not null ? _descriptionSig.Value : _description;
        set
        {
            if (_descriptionSig is not null) _descriptionSig.Value = value;
            _description = value;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-empty")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Padding(24f, 12f)
           .Gap(8f)
           .Color(token.ColorLight);

        css.Rule(".adm-empty-desc")
           .FontSize(token.FontSizeMD)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _imageSig = new Signal<AdmIconName?>(_image, scheduler);
        _descriptionSig = new Signal<string?>(_description, scheduler);

        var root = Ui.Div("adm-empty", b =>
        {
            b.If(
                () => Image.HasValue,
                () => Ui.Component(() => new AdmIcon { Size = 48f })
                    .Bind(i => i.Name = Image));
            b.Text(() => Description ?? ResolvedConfig.Strings.EmptyDescription).Class("adm-empty-desc");
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Description ?? ResolvedConfig.Strings.EmptyDescription);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _imageSig = null;
        _descriptionSig = null;
    }
}
