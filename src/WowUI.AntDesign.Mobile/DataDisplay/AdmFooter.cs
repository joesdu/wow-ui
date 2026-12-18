using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Hyperlink item displayed in <see cref="AdmFooter"/>.</summary>
public readonly record struct AdmFooterLink(string Text, string Href = "");

/// <summary>Interactive tag/chip item displayed in <see cref="AdmFooter"/>.</summary>
public readonly record struct AdmFooterChip(string Text, bool Clickable = false);

/// <summary>
/// Ant Design Mobile v5 Footer page-end sign-off component supporting divider label, copyright content,
/// link strip, and bottom chips.
/// </summary>
public sealed class AdmFooter : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmFooter"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmFooter");

    private static readonly AdmFooterLink[] EmptyLinks = [];
    private static readonly AdmFooterChip[] EmptyChips = [];

    private string? _label;
    private Signal<string?>? _labelSig;

    private string? _content;
    private Signal<string?>? _contentSig;

    private IReadOnlyList<AdmFooterLink> _links = EmptyLinks;
    private Signal<IReadOnlyList<AdmFooterLink>>? _linksSig;

    private IReadOnlyList<AdmFooterChip> _chips = EmptyChips;
    private Signal<IReadOnlyList<AdmFooterChip>>? _chipsSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Optional divider headline text (e.g. "No more data").</summary>
    public string? Label
    {
        get => _labelSig is not null ? _labelSig.Value : _label;
        set
        {
            if (_labelSig is not null) _labelSig.Value = value;
            _label = value;
        }
    }

    /// <summary>Optional copyright or informational body line.</summary>
    public string? Content
    {
        get => _contentSig is not null ? _contentSig.Value : _content;
        set
        {
            if (_contentSig is not null) _contentSig.Value = value;
            _content = value;
        }
    }

    /// <summary>Optional horizontal list of footer links.</summary>
    public IReadOnlyList<AdmFooterLink> Links
    {
        get => _linksSig is not null ? _linksSig.Value : _links;
        set
        {
            var next = value ?? EmptyLinks;
            if (_linksSig is not null) _linksSig.Value = next;
            _links = next;
        }
    }

    /// <summary>Optional horizontal list of footer tag chips.</summary>
    public IReadOnlyList<AdmFooterChip> Chips
    {
        get => _chipsSig is not null ? _chipsSig.Value : _chips;
        set
        {
            var next = value ?? EmptyChips;
            if (_chipsSig is not null) _chipsSig.Value = next;
            _chips = next;
        }
    }

    /// <summary>Raised when a footer link is tapped.</summary>
    public Action<AdmFooterLink, int>? OnLinkClick { get; set; }

    /// <summary>Raised when a clickable footer chip is tapped.</summary>
    public Action<AdmFooterChip, int>? OnChipClick { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-footer")
           .FlexColumn()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Padding(16f, 12f)
           .Gap(8f);

        css.Rule(".adm-footer-content")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorLight);

        css.Rule(".adm-footer-links")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Gap(12f);

        css.Rule(".adm-footer-link")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(2f, 4f)
           .Color(token.ColorPrimary)
           .FontSize(token.FontSizeSM);

        css.Rule(".adm-footer-chips")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Gap(8f);

        css.Rule(".adm-footer-chip")
           .Padding(4f, 10f)
           .BorderRadius(token.RadiusPill)
           .Background(token.ColorFillContent)
           .BorderWidth(0f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeSM);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _labelSig = new Signal<string?>(_label, scheduler);
        _contentSig = new Signal<string?>(_content, scheduler);
        _linksSig = new Signal<IReadOnlyList<AdmFooterLink>>(_links, scheduler);
        _chipsSig = new Signal<IReadOnlyList<AdmFooterChip>>(_chips, scheduler);

        var root = Ui.Div("adm-footer", b =>
        {
            b.If(() => !string.IsNullOrEmpty(Label), () => Ui.Component(() => new AdmDivider()).Bind(d => d.Text = Label));

            b.If(() => Links.Count > 0, () => Ui.Div("adm-footer-links", row =>
            {
                row.Dynamic(inner =>
                {
                    var links = Links;
                    for (var i = 0; i < links.Count; i++)
                    {
                        var item = links[i];
                        var idx = i;
                        inner.Button(item.Text)
                             .Class("adm-footer-link")
                             .OnClick(() => OnLinkClick?.Invoke(item, idx));
                    }
                });
            }));

            b.If(() => !string.IsNullOrEmpty(Content), () => Ui.Text(() => Content).Class("adm-footer-content"));

            b.If(() => Chips.Count > 0, () => Ui.Div("adm-footer-chips", row =>
            {
                row.Dynamic(inner =>
                {
                    var chips = Chips;
                    for (var i = 0; i < chips.Count; i++)
                    {
                        var chip = chips[i];
                        var idx = i;
                        var btn = inner.Button(chip.Text).Class("adm-footer-chip");
                        if (chip.Clickable)
                        {
                            btn.OnClick(() => OnChipClick?.Invoke(chip, idx));
                        }
                    }
                });
            }));

            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Label ?? Content ?? "Footer");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _labelSig = null;
        _contentSig = null;
        _linksSig = null;
        _chipsSig = null;
    }
}
