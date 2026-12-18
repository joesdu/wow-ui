using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Expandable panel item inside <see cref="AdmCollapse"/>.
/// </summary>
public sealed class AdmCollapsePanel : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCollapsePanel"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCollapsePanel");

    /// <summary>Creates an empty <see cref="AdmCollapsePanel"/>.</summary>
    public AdmCollapsePanel()
    {
    }

    /// <summary>Creates a configured <see cref="AdmCollapsePanel"/>.</summary>
    public AdmCollapsePanel(string key, string title, Func<UiNode?>? contentFactory = null, bool disabled = false)
    {
        Key = key ?? string.Empty;
        Title = title ?? string.Empty;
        ContentFactory = contentFactory;
        Disabled = disabled;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique panel identifier.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Header title displayed on the collapse row.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>When true, disables toggling this panel.</summary>
    public bool Disabled { get; set; }

    /// <summary>Optional declarative body content factory.</summary>
    public Func<UiNode?>? ContentFactory { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-collapse-panel")
           .FlexColumn()
           .Background(token.ColorBackground);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-collapse-panel", b =>
        {
            if (ContentFactory is not null)
            {
                b.Add(ContentFactory());
            }
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Title);
    }
}

/// <summary>
/// Ant Design Mobile v5 Collapse accordion/multi-expand panel group.
/// </summary>
public sealed class AdmCollapse : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCollapse"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCollapse");

    private static readonly AdmCollapsePanel[] EmptyPanels = [];

    private bool _accordion;
    private Signal<bool>? _accordionSig;

    private IReadOnlyList<AdmCollapsePanel> _panels = EmptyPanels;
    private Signal<IReadOnlyList<AdmCollapsePanel>>? _panelsSig;

    private IReadOnlyList<string> _activeKeys = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _activeKeysSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>When true, at most one panel may remain expanded at a time.</summary>
    public bool Accordion
    {
        get => _accordionSig is not null ? _accordionSig.Value : _accordion;
        set
        {
            if (_accordionSig is not null) _accordionSig.Value = value;
            _accordion = value;
        }
    }

    /// <summary>Panel definitions rendered by this collapse group.</summary>
    public IReadOnlyList<AdmCollapsePanel> Panels
    {
        get => _panelsSig is not null ? _panelsSig.Value : _panels;
        set
        {
            var next = value ?? EmptyPanels;
            if (_panelsSig is not null) _panelsSig.Value = next;
            _panels = next;
        }
    }

    /// <summary>Keys of currently expanded panels.</summary>
    public IReadOnlyList<string> ActiveKeys
    {
        get => _activeKeysSig is not null ? _activeKeysSig.Value : _activeKeys;
        set
        {
            var next = value ?? Array.Empty<string>();
            if (_activeKeysSig is not null) _activeKeysSig.Value = next;
            _activeKeys = next;
        }
    }

    /// <summary>Raised whenever <see cref="ActiveKeys"/> changes.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; set; }

    /// <summary>Returns true when <paramref name="key"/> is currently expanded.</summary>
    public bool IsExpanded(string key)
    {
        var keys = ActiveKeys;
        for (var i = 0; i < keys.Count; i++)
        {
            if (string.Equals(keys[i], key, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Toggles expansion state of the panel identified by <paramref name="key"/>.</summary>
    public void Toggle(string key)
    {
        var panels = Panels;
        for (var i = 0; i < panels.Count; i++)
        {
            if (string.Equals(panels[i].Key, key, StringComparison.Ordinal) && panels[i].Disabled)
            {
                return;
            }
        }

        var current = ActiveKeys;
        var expanded = IsExpanded(key);
        List<string> next;
        if (Accordion)
        {
            next = expanded ? [] : [key];
        }
        else
        {
            next = new List<string>(current.Count + 1);
            for (var i = 0; i < current.Count; i++)
            {
                if (!string.Equals(current[i], key, StringComparison.Ordinal))
                {
                    next.Add(current[i]);
                }
            }
            if (!expanded)
            {
                next.Add(key);
            }
        }

        ActiveKeys = next;
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-collapse")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-collapse-item")
           .FlexColumn()
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-collapse-header")
           .FlexRow()
           .AlignCenter()
           .JustifyContent(3)
           .Height(48f)
           .Padding(0f, 12f)
           .Background(token.ColorBackground)
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeBase);

        css.Rule(".adm-collapse-header-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-collapse-body")
           .FlexColumn()
           .Padding(12f)
           .Color(token.ColorTextSecondary)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _accordionSig = new Signal<bool>(_accordion, scheduler);
        _panelsSig = new Signal<IReadOnlyList<AdmCollapsePanel>>(_panels, scheduler);
        _activeKeysSig = new Signal<IReadOnlyList<string>>(_activeKeys, scheduler);

        var root = Ui.Div("adm-collapse", b =>
        {
            b.ForReactive(
                () => Panels,
                p => p.Key,
                panelSig => Ui.Div("adm-collapse-item", item =>
                {
                    item.Button()
                        .Class("adm-collapse-header")
                        .ClassWhen("adm-collapse-header-disabled", () => panelSig.Value.Disabled)
                        .StateWhen(ElementStateFlags.Disabled, () => panelSig.Value.Disabled)
                        .OnClick(() => Toggle(panelSig.Value.Key))
                        .Children(hdr =>
                        {
                            hdr.Text(() => panelSig.Value.Title).Style(s => s.FlexGrow(1f));
                            hdr.Component(() => new AdmIcon { Size = 16f })
                               .Bind(icon => icon.Name = IsExpanded(panelSig.Value.Key) ? AdmIconName.UpOutline : AdmIconName.DownOutline);
                        });

                    item.If(
                        () => IsExpanded(panelSig.Value.Key),
                        () => Ui.Div("adm-collapse-body", body =>
                        {
                            body.Add(panelSig.Value.ContentFactory?.Invoke());
                        }));
                }));
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Collapse");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _accordionSig = null;
        _panelsSig = null;
        _activeKeysSig = null;
    }
}
