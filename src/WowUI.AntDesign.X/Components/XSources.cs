using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> RAG citation strip and expandable source reference popover
/// mirroring Ant Design X's <c>Sources</c>.
/// </summary>
public sealed class XSources : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey SourcesStyleKey = ComponentStyleKey.Register("XSources");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-sources");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("x-sources-header");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("x-sources-title");
    private static readonly ushort ClassStrip = CssAtomRegistry.Intern("x-sources-strip");
    private static readonly ushort ClassChip = CssAtomRegistry.Intern("x-sources-chip");
    private static readonly ushort ClassChipActive = CssAtomRegistry.Intern("x-sources-chip-active");
    private static readonly ushort ClassChipBadge = CssAtomRegistry.Intern("x-sources-chip-badge");
    private static readonly ushort ClassChipTitle = CssAtomRegistry.Intern("x-sources-chip-title");
    private static readonly ushort ClassPopover = CssAtomRegistry.Intern("x-sources-popover");
    private static readonly ushort ClassPopoverTitle = CssAtomRegistry.Intern("x-sources-popover-title");
    private static readonly ushort ClassPopoverUrl = CssAtomRegistry.Intern("x-sources-popover-url");
    private static readonly ushort ClassPopoverDesc = CssAtomRegistry.Intern("x-sources-popover-desc");

    private readonly Signal<IReadOnlyList<XSourceItem>> _items;
    private readonly Signal<string?> _title;
    private readonly Signal<bool> _inline;
    private readonly Signal<string?> _controlledActiveKey;
    private readonly Signal<string?> _uncontrolledActiveKey;
    private readonly Signal<bool> _expanded;

    /// <summary>Creates a new <see cref="XSources"/> component.</summary>
    public XSources(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _items = new Signal<IReadOnlyList<XSourceItem>>(Array.Empty<XSourceItem>(), sched);
        _title = new Signal<string?>(null, sched);
        _inline = new Signal<bool>(false, sched);
        _controlledActiveKey = new Signal<string?>(null, sched);
        _uncontrolledActiveKey = new Signal<string?>(null, sched);
        _expanded = new Signal<bool>(false, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => SourcesStyleKey;

    /// <summary>Citation source items displayed in the strip and expandable reference card.</summary>
    public IReadOnlyList<XSourceItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<XSourceItem>();
    }

    /// <summary>Optional custom header title (defaults to localized <see cref="XLocale.SourcesTitle"/>).</summary>
    public string? Title
    {
        get => _title.Value;
        set => _title.Value = value;
    }

    /// <summary>When <see langword="true"/>, renders compact inline citation badges without a separate header row.</summary>
    public bool Inline
    {
        get => _inline.Value;
        set => _inline.Value = value;
    }

    /// <summary>Controlled active citation key whose details appear in the reference popover.</summary>
    public string? ActiveKey
    {
        get => _controlledActiveKey.Value;
        set => _controlledActiveKey.Value = value;
    }

    /// <summary>Effective currently active citation key.</summary>
    public string? CurrentActiveKey => _controlledActiveKey.Value ?? _uncontrolledActiveKey.Value;

    /// <summary>Whether the source reference popover is currently expanded.</summary>
    public bool Expanded
    {
        get => _expanded.Value;
        set => _expanded.Value = value;
    }

    /// <summary>Currently active <see cref="XSourceItem"/> matching <see cref="CurrentActiveKey"/>, if any.</summary>
    public XSourceItem? ActiveSource
    {
        get
        {
            var key = CurrentActiveKey;
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            var list = _items.Value;
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
                {
                    return list[i];
                }
            }
            return null;
        }
    }

    /// <summary>Callback invoked when the user clicks a citation chip.</summary>
    public Action<XSourceItem>? OnClick { get; set; }

    /// <summary>Callback invoked when the active citation key changes.</summary>
    public Action<string?>? OnActiveChange { get; set; }

    /// <summary>Toggles selection of the citation matching <paramref name="key"/> and expands its reference popover.</summary>
    public void SelectSource(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var list = _items.Peek();
        XSourceItem? found = null;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
            {
                found = list[i];
                break;
            }
        }
        if (found is null)
        {
            return;
        }

        var nextKey = string.Equals(CurrentActiveKey, key, StringComparison.Ordinal) ? null : key;
        if (_controlledActiveKey.Peek() is null)
        {
            _uncontrolledActiveKey.Value = nextKey;
        }
        _expanded.Value = nextKey is not null;
        OnActiveChange?.Invoke(nextKey);
        OnClick?.Invoke(found);
    }

    /// <summary>Toggles whether the source reference panel is expanded.</summary>
    public void ToggleExpanded()
    {
        _expanded.Value = !_expanded.Peek();
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-sources", b =>
        {
            b.If(
                () => !_inline.Value,
                () => Ui.Button(() =>
                {
                    var label = _title.Value ?? AmbientLocale.SourcesTitle;
                    var count = _items.Value.Count;
                    return string.Create(CultureInfo.InvariantCulture, $"{label} ({count})");
                })
                .Class("x-sources-header")
                .Data("action", "toggle-sources")
                .TabIndex(0)
                .OnClick(ToggleExpanded));

            b.Div("x-sources-strip", strip =>
            {
                strip.Dynamic(chips =>
                {
                    var items = _items.Value;
                    var activeKey = CurrentActiveKey;
                    for (var i = 0; i < items.Count; i++)
                    {
                        var item = items[i];
                        var badge = !string.IsNullOrEmpty(item.Badge)
                            ? item.Badge!
                            : (i + 1).ToString(CultureInfo.InvariantCulture);
                        var isActive = string.Equals(activeKey, item.Key, StringComparison.Ordinal);

                        var chip = chips.Button(row =>
                        {
                            row.Text($"[{badge}]").Class("x-sources-chip-badge");
                            row.Text(item.Title).Class("x-sources-chip-title");
                        })
                        .Class("x-sources-chip")
                        .Data("source-key", item.Key)
                        .TabIndex(0)
                        .OnClick(() => SelectSource(item.Key));

                        if (isActive)
                        {
                            chip.Class("x-sources-chip-active");
                        }
                    }
                });
            })
            .Layout((table, node) =>
            {
                if (MountedArena is { } arena)
                {
                    ref var ext = ref table.GetMut(arena, node);
                    ext.FlexWrap = FlexWrap.Wrap;
                }
            });

            b.If(
                () => _expanded.Value || ActiveSource is not null,
                () => Ui.Div("x-sources-popover", pop =>
                {
                    pop.Dynamic(details =>
                    {
                        var active = ActiveSource;
                        if (active is not null)
                        {
                            AppendSourceDetail(details, active);
                            return;
                        }

                        var items = _items.Value;
                        for (var i = 0; i < items.Count; i++)
                        {
                            AppendSourceDetail(details, items[i]);
                        }
                    });
                }));
        })
        .Data("inline", () => _inline.Value ? "true" : "false")
        .Data("expanded", () => _expanded.Value ? "true" : "false");

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var title = !string.IsNullOrWhiteSpace(_title.Value) ? _title.Value! : AmbientLocale.SourcesTitle;
        var items = _items.Value;
        var active = ActiveSource;
        var expanded = _expanded.Value;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: title,
            value: active?.Title ?? items.Count.ToString(CultureInfo.InvariantCulture),
            helpText: expanded ? "Expanded" : null);
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .Gap(6f);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Padding(4f, 8f)
            .BorderRadius(6f)
            .Background(new ColorRgba(0, 0, 0, 0))
            .Color(t.Alias.ColorTextSecondary)
            .FontSize(t.Alias.FontSizeSM)
            .FontWeight(600);

        css.Rule(ClassTitle)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary);

        css.Rule(ClassStrip)
            .FlexRow()
            .AlignCenter()
            .Gap(6f);

        css.Rule(ClassChip)
            .FlexRow()
            .AlignCenter()
            .Gap(4f)
            .Padding(4f, 8f)
            .BorderRadius(12f)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.SourceChipBg)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSizeSM);

        css.Rule(ClassChip, ClassChipActive)
            .BorderColor(t.Alias.ColorPrimary)
            .Background(t.Alias.ColorPrimaryBg)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassChipBadge)
            .FontSize(11f)
            .FontWeight(700)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassChipTitle)
            .FontSize(t.Alias.FontSizeSM);

        css.Rule(ClassPopover)
            .FlexColumn()
            .Gap(4f)
            .Padding(10f, 12f)
            .BorderRadius(t.Alias.BorderRadiusLG)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.Alias.ColorBgElevated)
            .BoxShadow(t.Alias.BoxShadowTertiary);

        css.Rule(ClassPopoverTitle)
            .FontSize(t.Alias.FontSize)
            .FontWeight(600)
            .Color(t.Alias.ColorTextHeading);

        css.Rule(ClassPopoverUrl)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorLink);

        css.Rule(ClassPopoverDesc)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary)
            .LineHeight(t.Alias.LineHeight);
    }

    private static void AppendSourceDetail(UiChildrenBuilder details, XSourceItem item)
    {
        details.Text(item.Title).Class("x-sources-popover-title");
        if (!string.IsNullOrEmpty(item.Url))
        {
            details.Text(item.Url).Class("x-sources-popover-url");
        }
        if (!string.IsNullOrEmpty(item.Description))
        {
            details.Text(item.Description).Class("x-sources-popover-desc");
        }
    }
}
