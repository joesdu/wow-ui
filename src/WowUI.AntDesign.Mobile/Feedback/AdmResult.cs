using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Semantic outcome preset for <see cref="AdmResult"/>.</summary>
public enum AdmResultStatus : byte
{
    /// <summary>Operation succeeded.</summary>
    Success = 0,

    /// <summary>Operation failed with error.</summary>
    Error = 1,

    /// <summary>Informational result.</summary>
    Info = 2,

    /// <summary>Pending/processing outcome.</summary>
    Waiting = 3,

    /// <summary>Warning/attention outcome.</summary>
    Warning = 4
}

/// <summary>
/// Ant Design Mobile v5 Result feedback card communicating operation outcomes (Success, Error, Info, Waiting, Warning).
/// </summary>
public sealed class AdmResult : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmResult"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmResult");

    private AdmResultStatus _status = AdmResultStatus.Info;
    private Signal<AdmResultStatus>? _statusSig;

    private string? _title;
    private Signal<string?>? _titleSig;

    private string? _description;
    private Signal<string?>? _descriptionSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Semantic status preset controlling icon and accent tint.</summary>
    public AdmResultStatus Status
    {
        get => _statusSig is not null ? _statusSig.Value : _status;
        set
        {
            if (_statusSig is not null) _statusSig.Value = value;
            _status = value;
        }
    }

    /// <summary>Primary result headline.</summary>
    public string? Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Optional detail text beneath the headline.</summary>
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
        css.Rule(".adm-result")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Padding(32f, 16f)
           .Gap(10f)
           .Background(token.ColorBackground);

        css.Rule(".adm-result-icon-success").Color(token.ColorSuccess);
        css.Rule(".adm-result-icon-error").Color(token.ColorDanger);
        css.Rule(".adm-result-icon-info").Color(token.ColorPrimary);
        css.Rule(".adm-result-icon-waiting").Color(token.ColorPrimary);
        css.Rule(".adm-result-icon-warning").Color(token.ColorWarning);

        css.Rule(".adm-result-title")
           .FontSize(token.FontSizeXL)
           .FontWeight(600)
           .Color(token.ColorText);

        css.Rule(".adm-result-desc")
           .FontSize(token.FontSizeMD)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _statusSig = new Signal<AdmResultStatus>(_status, scheduler);
        _titleSig = new Signal<string?>(_title, scheduler);
        _descriptionSig = new Signal<string?>(_description, scheduler);

        var root = Ui.Div("adm-result", b =>
        {
            b.Div("adm-result-icon")
             .ClassWhen("adm-result-icon-success", () => Status == AdmResultStatus.Success)
             .ClassWhen("adm-result-icon-error", () => Status == AdmResultStatus.Error)
             .ClassWhen("adm-result-icon-info", () => Status == AdmResultStatus.Info)
             .ClassWhen("adm-result-icon-waiting", () => Status == AdmResultStatus.Waiting)
             .ClassWhen("adm-result-icon-warning", () => Status == AdmResultStatus.Warning)
             .Child(Ui.Component(() => new AdmIcon { Size = 56f })
                 .Bind(icon => icon.Name = Status switch
                 {
                     AdmResultStatus.Success => AdmIconName.CheckCircleFill,
                     AdmResultStatus.Error => AdmIconName.CloseCircleFill,
                     AdmResultStatus.Warning => AdmIconName.ExclamationCircleFill,
                     AdmResultStatus.Waiting => AdmIconName.RedoOutline,
                     _ => AdmIconName.InformationCircleFill
                 }));

            b.If(() => !string.IsNullOrEmpty(Title), () => Ui.Text(() => Title).Class("adm-result-title"));
            b.If(() => !string.IsNullOrEmpty(Description), () => Ui.Text(() => Description).Class("adm-result-desc"));
            b.Slot();
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => Title ?? Status.ToString(),
            helpTextGetter: () => Description);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _statusSig = null;
        _titleSig = null;
        _descriptionSig = null;
    }
}
