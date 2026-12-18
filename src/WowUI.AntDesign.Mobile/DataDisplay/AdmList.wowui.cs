using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Presentation mode for <see cref="AdmList"/>.</summary>
public enum AdmListMode : byte
{
    /// <summary>Edge-to-edge full-width list with hairline top/bottom borders.</summary>
    Default = 0,

    /// <summary>Inset rounded card list.</summary>
    Card = 1
}

/// <summary>
/// Ant Design Mobile v5 ListItem row supporting title, description, prefix/extra slots, disclosure arrow, and click handling.
/// </summary>
public sealed class AdmListItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmListItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmListItem");

    private string? _title;
    private Signal<string?>? _titleSig;

    private string? _description;
    private Signal<string?>? _descriptionSig;

    private string? _prefix;
    private Signal<string?>? _prefixSig;

    private string? _extra;
    private Signal<string?>? _extraSig;

    private AdmIconName? _prefixIcon;
    private Signal<AdmIconName?>? _prefixIconSig;

    private bool? _arrow;
    private Signal<bool?>? _arrowSig;

    private bool _clickable;
    private Signal<bool>? _clickableSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Primary list row title text.</summary>
    public string? Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Secondary subtitle text below <see cref="Title"/>.</summary>
    public string? Description
    {
        get => _descriptionSig is not null ? _descriptionSig.Value : _description;
        set
        {
            if (_descriptionSig is not null) _descriptionSig.Value = value;
            _description = value;
        }
    }

    /// <summary>Optional leading text prefix (or supply a <c>prefix</c> named slot).</summary>
    public string? Prefix
    {
        get => _prefixSig is not null ? _prefixSig.Value : _prefix;
        set
        {
            if (_prefixSig is not null) _prefixSig.Value = value;
            _prefix = value;
        }
    }

    /// <summary>Optional leading built-in vector icon.</summary>
    public AdmIconName? PrefixIcon
    {
        get => _prefixIconSig is not null ? _prefixIconSig.Value : _prefixIcon;
        set
        {
            if (_prefixIconSig is not null) _prefixIconSig.Value = value;
            _prefixIcon = value;
        }
    }

    /// <summary>Optional trailing value/status text (or supply an <c>extra</c> named slot).</summary>
    public string? Extra
    {
        get => _extraSig is not null ? _extraSig.Value : _extra;
        set
        {
            if (_extraSig is not null) _extraSig.Value = value;
            _extra = value;
        }
    }

    /// <summary>Controls whether a right disclosure chevron is shown (defaults to <c>true</c> when clickable or <see cref="OnClick"/> is set).</summary>
    public bool? Arrow
    {
        get => _arrowSig is not null ? _arrowSig.Value : _arrow;
        set
        {
            if (_arrowSig is not null) _arrowSig.Value = value;
            _arrow = value;
        }
    }

    /// <summary>Explicitly enables clickable tap styling.</summary>
    public bool Clickable
    {
        get => _clickableSig is not null ? _clickableSig.Value : _clickable;
        set
        {
            if (_clickableSig is not null) _clickableSig.Value = value;
            _clickable = value;
        }
    }

    /// <summary>Disables interaction and dims row content.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Optional click callback invoked when the row is tapped.</summary>
    public Action? OnClick { get; set; }

    private bool EffectiveClickable => Clickable || OnClick is not null;

    private bool ShowArrow => Arrow ?? EffectiveClickable;

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-list-item")
           .FlexRow()
           .AlignCenter()
           .Gap(12f)
           .Width(CssLength.Percent(100f))
           .Padding(12f)
           .Background(token.ColorBackground)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder)
           .Color(token.ColorText);

        css.Rule(".adm-list-item-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-list-item-prefix")
           .FlexRow()
           .AlignCenter()
           .Color(token.ColorTextSecondary);

        css.Rule(".adm-list-item-main")
           .FlexColumn()
           .FlexGrow(1f)
           .Gap(2f);

        css.Rule(".adm-list-item-title")
           .FontSize(token.FontSizeBase)
           .Color(token.ColorText);

        css.Rule(".adm-list-item-description")
           .FontSize(token.FontSizeMD)
           .Color(token.ColorWeak);

        css.Rule(".adm-list-item-extra")
           .FlexRow()
           .AlignCenter()
           .Gap(4f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _titleSig = new Signal<string?>(_title, scheduler);
        _descriptionSig = new Signal<string?>(_description, scheduler);
        _prefixSig = new Signal<string?>(_prefix, scheduler);
        _prefixIconSig = new Signal<AdmIconName?>(_prefixIcon, scheduler);
        _extraSig = new Signal<string?>(_extra, scheduler);
        _arrowSig = new Signal<bool?>(_arrow, scheduler);
        _clickableSig = new Signal<bool>(_clickable, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-list-item", b =>
        {
            b.If(
                () => PrefixIcon.HasValue || !string.IsNullOrEmpty(Prefix) || HasSlot("prefix"),
                () => Ui.Div("adm-list-item-prefix", pref =>
                {
                    if (PrefixIcon is { } iconName)
                    {
                        pref.Component(() => new AdmIcon { Name = iconName, Size = 20f });
                    }
                    if (!string.IsNullOrEmpty(Prefix))
                    {
                        pref.Text(() => Prefix);
                    }
                    pref.Slot("prefix");
                }));

            b.Div("adm-list-item-main", main =>
            {
                main.If(() => !string.IsNullOrEmpty(Title), () => Ui.Text(() => Title).Class("adm-list-item-title"));
                main.Slot();
                main.If(() => !string.IsNullOrEmpty(Description), () => Ui.Text(() => Description).Class("adm-list-item-description"));
            });

            b.If(
                () => !string.IsNullOrEmpty(Extra) || HasSlot("extra") || ShowArrow,
                () => Ui.Div("adm-list-item-extra", ext =>
                {
                    ext.If(() => !string.IsNullOrEmpty(Extra), () => Ui.Text(() => Extra));
                    ext.Slot("extra");
                    ext.If(() => ShowArrow, () => Ui.Component(() => new AdmIcon { Name = AdmIconName.RightOutline, Size = 16f }));
                }));
        })
        .ClassWhen("adm-list-item-disabled", () => Disabled)
        .StateWhen(ElementStateFlags.Disabled, () => Disabled);

        if (EffectiveClickable)
        {
            root.OnClick(() =>
            {
                if (!Disabled) OnClick?.Invoke();
            });
        }

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.ListItem,
            defaultNameGetter: () => Title,
            enabledGetter: () => !Disabled);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _titleSig = null;
        _descriptionSig = null;
        _prefixSig = null;
        _prefixIconSig = null;
        _extraSig = null;
        _arrowSig = null;
        _clickableSig = null;
        _disabledSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 List container (C+D <c>@component</c>) with optional header and <see cref="AdmListMode.Card"/> styling.
/// </summary>
public partial class AdmList
{
    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    /// <inheritdoc />
    public override void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ResolveThemeToken(in theme, out var patchHash);
        var sheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (sheet is not null)
        {
            ActiveStyleSheet = sheet;
            var root = ActiveRootNode;
            if (!root.IsNone && arena.IsAlive(root))
            {
                StyleResolver.ResolveTree(arena, root);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        InitializeAdmRoot(
            ctx.Arena,
            rootNode,
            ref disposables,
            defaultRole: SemanticsRole.List,
            defaultNameGetter: () => Header ?? "List");
    }
}
