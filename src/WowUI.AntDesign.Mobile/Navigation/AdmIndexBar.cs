using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Section panel within <see cref="AdmIndexBar"/> representing an alphabetical or categorical anchor group.
/// </summary>
public sealed class AdmIndexBarPanel : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmIndexBarPanel"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmIndexBarPanel");

    /// <summary>Creates an empty <see cref="AdmIndexBarPanel"/>.</summary>
    public AdmIndexBarPanel()
    {
    }

    /// <summary>Creates a configured <see cref="AdmIndexBarPanel"/>.</summary>
    public AdmIndexBarPanel(string index, string? title = null, string? brief = null, Func<UiNode?>? contentFactory = null)
    {
        Index = index ?? string.Empty;
        Title = title ?? index ?? string.Empty;
        Brief = brief ?? index ?? string.Empty;
        ContentFactory = contentFactory;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique index anchor key (e.g. <c>"A"</c>, <c>"B"</c>).</summary>
    public string Index { get; set; } = string.Empty;

    /// <summary>Full section header title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Short single-character label displayed in the right-hand sidebar strip.</summary>
    public string Brief { get; set; } = string.Empty;

    /// <summary>Optional declarative body content factory for this section.</summary>
    public Func<UiNode?>? ContentFactory { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-index-bar-panel")
           .FlexColumn()
           .Width(CssLength.Percent(100f));
        css.Rule(".adm-index-bar-panel-header")
           .Padding(6f, 12f)
           .Background(token.ColorBox)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeSM)
           .FontWeight(600);
        css.Rule(".adm-index-bar-panel-body")
           .FlexColumn()
           .Background(token.ColorBackground);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-index-bar-panel", b =>
        {
            b.Div("adm-index-bar-panel-header", h => h.Text(Title));
            b.Div("adm-index-bar-panel-body", body =>
            {
                if (ContentFactory is not null)
                {
                    body.Add(ContentFactory());
                }
                body.Slot();
            });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Title);
    }
}

/// <summary>
/// Ant Design Mobile v5 IndexBar component pairing scrollable anchored sections with a quick-jump
/// right-hand alphabetical index strip and active section tracking.
/// </summary>
public sealed class AdmIndexBar : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmIndexBar"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmIndexBar");

    private static readonly AdmIndexBarPanel[] EmptyPanels = [];

    private IReadOnlyList<AdmIndexBarPanel> _panels = EmptyPanels;
    private Signal<IReadOnlyList<AdmIndexBarPanel>>? _panelsSig;

    private string _activeIndex = string.Empty;
    private Signal<string>? _activeIndexSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Anchored section panels displayed in the index bar.</summary>
    public IReadOnlyList<AdmIndexBarPanel> Panels
    {
        get => _panelsSig is not null ? _panelsSig.Value : _panels;
        set
        {
            var next = value ?? EmptyPanels;
            if (_panelsSig is not null) _panelsSig.Value = next;
            _panels = next;
        }
    }

    /// <summary>Currently selected section anchor key.</summary>
    public string ActiveIndex
    {
        get => _activeIndexSig is not null ? _activeIndexSig.Value : _activeIndex;
        set
        {
            var next = value ?? string.Empty;
            if (_activeIndexSig is not null) _activeIndexSig.Value = next;
            _activeIndex = next;
        }
    }

    /// <summary>Raised when the active section index changes.</summary>
    public Action<string>? OnIndexChange { get; set; }

    /// <summary>Jumps to the section identified by <paramref name="index"/> and fires <see cref="OnIndexChange"/>.</summary>
    public bool ScrollTo(string index)
    {
        var list = Panels;
        var found = false;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Index, index, StringComparison.Ordinal))
            {
                found = true;
                break;
            }
        }

        if (!found)
        {
            return false;
        }

        if (!string.Equals(ActiveIndex, index, StringComparison.Ordinal))
        {
            ActiveIndex = index;
            OnIndexChange?.Invoke(index);
        }
        return true;
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-index-bar")
           .FlexRow()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-index-bar-body")
           .FlexColumn()
           .FlexGrow(1f);

        css.Rule(".adm-index-bar-section-title")
           .Padding(6f, 12f)
           .Background(token.ColorBox)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeSM)
           .FontWeight(600);

        css.Rule(".adm-index-bar-section-title-active")
           .Color(token.ColorPrimary);

        css.Rule(".adm-index-bar-sidebar")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Width(24f)
           .Gap(2f)
           .Padding(4f, 0f);

        css.Rule(".adm-index-bar-sidebar-item")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(18f)
           .Height(18f)
           .BorderRadius(9f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeXS);

        css.Rule(".adm-index-bar-sidebar-item-active")
           .Background(token.ColorPrimary)
           .Color(token.ColorWhite)
           .FontWeight(600);
    }

    private readonly NodeRef _bodyRef = new();

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var initial = !string.IsNullOrEmpty(_activeIndex)
            ? _activeIndex
            : (_panels.Count > 0 ? _panels[0].Index : string.Empty);
        _activeIndex = initial;
        _activeIndexSig = new Signal<string>(initial, scheduler);
        _panelsSig = new Signal<IReadOnlyList<AdmIndexBarPanel>>(_panels, scheduler);

        var root = Ui.Div("adm-index-bar", b =>
        {
            b.ScrollView("adm-index-bar-body", body =>
            {
                body.ForReactive(
                    () => Panels,
                    p => p.Index,
                    panelSig => Ui.Div("adm-index-bar-section", sec =>
                    {
                        sec.Div("adm-index-bar-section-title")
                           .ClassWhen("adm-index-bar-section-title-active", () => string.Equals(ActiveIndex, panelSig.Value.Index, StringComparison.Ordinal))
                           .Child(Ui.Text(() => panelSig.Value.Title));
                        sec.Dynamic(() => panelSig.Value.ContentFactory?.Invoke() ?? Ui.Empty);
                    }));
                body.Slot();
            }).Ref(_bodyRef);

            b.Div("adm-index-bar-sidebar", sidebar =>
            {
                sidebar.ForReactive(
                    () => Panels,
                    p => p.Index,
                    panelSig => Ui.Button(() => string.IsNullOrEmpty(panelSig.Value.Brief) ? panelSig.Value.Index : panelSig.Value.Brief)
                        .Class("adm-index-bar-sidebar-item")
                        .ClassWhen("adm-index-bar-sidebar-item-active", () => string.Equals(ActiveIndex, panelSig.Value.Index, StringComparison.Ordinal))
                        .OnClick(() => _ = ScrollTo(panelSig.Value.Index)));
            });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.List, defaultNameGetter: () => "IndexBar");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        var body = _bodyRef.Current;
        if (!body.IsNone && arena.IsAlive(body))
        {
            LayoutStyleTable.Edit(arena, body).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _panelsSig = null;
        _activeIndexSig = null;
    }
}
