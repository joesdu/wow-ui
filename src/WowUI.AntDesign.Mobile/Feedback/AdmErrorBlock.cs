using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Preset diagnostic status modes for <see cref="AdmErrorBlock"/>.</summary>
public enum AdmErrorBlockStatus : byte
{
    /// <summary>Generic error fallback.</summary>
    Default = 0,

    /// <summary>Network disconnected state.</summary>
    Disconnected = 1,

    /// <summary>No matching results / empty page state.</summary>
    Empty = 2,

    /// <summary>Server busy / rate-limited state.</summary>
    Busy = 3
}

/// <summary>
/// Ant Design Mobile v5 ErrorBlock diagnostic page/section component with localized default titles and descriptions.
/// </summary>
public sealed class AdmErrorBlock : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmErrorBlock"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmErrorBlock");

    private AdmErrorBlockStatus _status = AdmErrorBlockStatus.Default;
    private Signal<AdmErrorBlockStatus>? _statusSig;

    private string? _title;
    private Signal<string?>? _titleSig;

    private string? _description;
    private Signal<string?>? _descriptionSig;

    private bool _fullPage;
    private Signal<bool>? _fullPageSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Semantic error preset determining default icon, title, and description.</summary>
    public AdmErrorBlockStatus Status
    {
        get => _statusSig is not null ? _statusSig.Value : _status;
        set
        {
            if (_statusSig is not null) _statusSig.Value = value;
            _status = value;
        }
    }

    /// <summary>Optional custom headline overriding the localized preset title.</summary>
    public string? Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Optional custom body text overriding the localized preset description.</summary>
    public string? Description
    {
        get => _descriptionSig is not null ? _descriptionSig.Value : _description;
        set
        {
            if (_descriptionSig is not null) _descriptionSig.Value = value;
            _description = value;
        }
    }

    /// <summary>When true, expands to fill the available vertical viewport height.</summary>
    public bool FullPage
    {
        get => _fullPageSig is not null ? _fullPageSig.Value : _fullPage;
        set
        {
            if (_fullPageSig is not null) _fullPageSig.Value = value;
            _fullPage = value;
        }
    }

    /// <summary>Resolves the effective localized title for <see cref="Status"/>.</summary>
    public string ResolvedTitle
    {
        get
        {
            if (!string.IsNullOrEmpty(Title)) return Title!;
            var s = ResolvedConfig.Strings;
            return Status switch
            {
                AdmErrorBlockStatus.Disconnected => s.ErrorDisconnectedTitle,
                AdmErrorBlockStatus.Empty => s.ErrorEmptyTitle,
                AdmErrorBlockStatus.Busy => s.ErrorBusyTitle,
                _ => s.ErrorDefaultTitle
            };
        }
    }

    /// <summary>Resolves the effective localized description for <see cref="Status"/>.</summary>
    public string ResolvedDescription
    {
        get
        {
            if (!string.IsNullOrEmpty(Description)) return Description!;
            var s = ResolvedConfig.Strings;
            return Status switch
            {
                AdmErrorBlockStatus.Disconnected => s.ErrorDisconnectedDescription,
                AdmErrorBlockStatus.Empty => s.ErrorEmptyDescription,
                AdmErrorBlockStatus.Busy => s.ErrorBusyDescription,
                _ => s.ErrorDefaultDescription
            };
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-error-block")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Padding(24f, 16f)
           .Gap(8f)
           .Color(token.ColorWeak);

        css.Rule(".adm-error-block-full")
           .Height(CssLength.Percent(100f));

        css.Rule(".adm-error-block-icon-empty").Color(token.ColorLight);
        css.Rule(".adm-error-block-icon-busy").Color(token.ColorWarning);
        css.Rule(".adm-error-block-icon-disconnected").Color(token.ColorDanger);
        css.Rule(".adm-error-block-icon-default").Color(token.ColorPrimary);

        css.Rule(".adm-error-block-title")
           .FontSize(token.FontSizeLG)
           .FontWeight(500)
           .Color(token.ColorText);

        css.Rule(".adm-error-block-desc")
           .FontSize(token.FontSizeMD)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _statusSig = new Signal<AdmErrorBlockStatus>(_status, scheduler);
        _titleSig = new Signal<string?>(_title, scheduler);
        _descriptionSig = new Signal<string?>(_description, scheduler);
        _fullPageSig = new Signal<bool>(_fullPage, scheduler);

        var root = Ui.Div("adm-error-block")
            .ClassWhen("adm-error-block-full", () => FullPage)
            .Children(b =>
            {
                b.Div()
                 .ClassWhen("adm-error-block-icon-empty", () => Status == AdmErrorBlockStatus.Empty)
                 .ClassWhen("adm-error-block-icon-busy", () => Status == AdmErrorBlockStatus.Busy)
                 .ClassWhen("adm-error-block-icon-disconnected", () => Status == AdmErrorBlockStatus.Disconnected)
                 .ClassWhen("adm-error-block-icon-default", () => Status == AdmErrorBlockStatus.Default)
                 .Child(Ui.Component(() => new AdmIcon { Size = 56f })
                     .Bind(icon => icon.Name = Status switch
                     {
                         AdmErrorBlockStatus.Empty => AdmIconName.PictureOutline,
                         AdmErrorBlockStatus.Busy => AdmIconName.ExclamationCircleFill,
                         AdmErrorBlockStatus.Disconnected => AdmIconName.CloseCircleFill,
                         _ => AdmIconName.InformationCircleFill
                     }));
                b.Text(() => ResolvedTitle).Class("adm-error-block-title");
                b.Text(() => ResolvedDescription).Class("adm-error-block-desc");
                b.Slot();
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => ResolvedTitle,
            helpTextGetter: () => ResolvedDescription);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _statusSig = null;
        _titleSig = null;
        _descriptionSig = null;
        _fullPageSig = null;
    }
}
