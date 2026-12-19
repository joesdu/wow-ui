using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> starter prompt card grid/list mirroring Ant Design X's <c>Prompts</c>
/// with horizontal wrapping or vertical stacking and optional nested child prompt groups.
/// </summary>
public sealed class XPrompts : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey PromptsStyleKey = ComponentStyleKey.Register("XPrompts");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-prompts");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("x-prompts-title");
    private static readonly ushort ClassList = CssAtomRegistry.Intern("x-prompts-list");
    private static readonly ushort ClassListVertical = CssAtomRegistry.Intern("x-prompts-list-vertical");
    private static readonly ushort ClassCard = CssAtomRegistry.Intern("x-prompts-card");
    private static readonly ushort ClassCardHeader = CssAtomRegistry.Intern("x-prompts-card-header");
    private static readonly ushort ClassCardIcon = CssAtomRegistry.Intern("x-prompts-card-icon");
    private static readonly ushort ClassCardLabel = CssAtomRegistry.Intern("x-prompts-card-label");
    private static readonly ushort ClassCardDesc = CssAtomRegistry.Intern("x-prompts-card-desc");
    private static readonly ushort ClassChildren = CssAtomRegistry.Intern("x-prompts-children");
    private static readonly ushort ClassChildBtn = CssAtomRegistry.Intern("x-prompts-child-btn");

    private readonly Signal<string?> _title;
    private readonly Signal<IReadOnlyList<XPromptItem>> _items;
    private readonly Signal<bool> _vertical;
    private readonly Signal<bool> _wrap;

    /// <summary>Creates a new <see cref="XPrompts"/> component.</summary>
    public XPrompts(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _title = new Signal<string?>(null, sched);
        _items = new Signal<IReadOnlyList<XPromptItem>>(Array.Empty<XPromptItem>(), sched);
        _vertical = new Signal<bool>(false, sched);
        _wrap = new Signal<bool>(true, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => PromptsStyleKey;

    /// <summary>Optional section title rendered above the prompt cards.</summary>
    public string? Title
    {
        get => _title.Value;
        set => _title.Value = value;
    }

    /// <summary>Starter prompt items rendered as clickable cards.</summary>
    public IReadOnlyList<XPromptItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<XPromptItem>();
    }

    /// <summary>When <see langword="true"/>, stacks prompt cards vertically instead of horizontally.</summary>
    public bool Vertical
    {
        get => _vertical.Value;
        set => _vertical.Value = value;
    }

    /// <summary>When <see langword="true"/> (default) and not <see cref="Vertical"/>, allows prompt cards to wrap across lines.</summary>
    public bool Wrap
    {
        get => _wrap.Value;
        set => _wrap.Value = value;
    }

    /// <summary>Callback invoked when the user clicks an enabled prompt card or nested child prompt.</summary>
    public Action<XPromptItem>? OnItemClick { get; set; }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-prompts", b =>
        {
            b.If(
                () => !string.IsNullOrEmpty(_title.Value),
                () => Ui.Text(() => _title.Value).Class("x-prompts-title"));

            b.Dynamic(() =>
            {
                var vertical = _vertical.Value;
                var wrap = _wrap.Value;
                var items = _items.Value;

                var container = Ui.Div("x-prompts-list", list =>
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        list.Add(BuildPromptCard(items[i]));
                    }
                })
                .Data("layout", vertical ? "vertical" : (wrap ? "wrap" : "row"))
                .Layout((table, node) =>
                {
                    if (!vertical && wrap && MountedArena is { } arena)
                    {
                        ref var ext = ref table.GetMut(arena, node);
                        ext.FlexWrap = FlexWrap.Wrap;
                    }
                });

                if (vertical)
                {
                    container.Class("x-prompts-list-vertical");
                }

                return container;
            });
        });

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var title = !string.IsNullOrWhiteSpace(_title.Value) ? _title.Value! : "Prompts";
        var items = _items.Value;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: title,
            value: items.Count.ToString(CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .Gap(10f);

        css.Rule(ClassTitle)
            .FontSize(t.Alias.FontSize)
            .FontWeight(600)
            .Color(t.Alias.ColorTextSecondary);

        css.Rule(ClassList)
            .FlexRow()
            .Gap(12f);

        css.Rule(ClassList, ClassListVertical)
            .FlexColumn();

        css.Rule(ClassCard)
            .FlexColumn()
            .Gap(6f)
            .Padding(12f, 16f)
            .BorderRadius(t.BubbleRadius)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.Alias.ColorBgContainer)
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r
                .BorderColor(t.Alias.ColorPrimaryBorder)
                .Background(t.Alias.ColorPrimaryBg))
            .When(ElementStateFlags.Disabled, r => r.Opacity(0.45f));

        css.Rule(ClassCardHeader)
            .FlexRow()
            .AlignCenter()
            .Gap(8f);

        css.Rule(ClassCardIcon)
            .FontSize(t.Alias.FontSizeLG)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassCardLabel)
            .FontSize(t.Alias.FontSize)
            .FontWeight(600)
            .Color(t.Alias.ColorTextHeading);

        css.Rule(ClassCardDesc)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassChildren)
            .FlexColumn()
            .Gap(4f)
            .Padding(4f, 0f);

        css.Rule(ClassChildBtn)
            .FlexRow()
            .AlignCenter()
            .Padding(6f, 10f)
            .BorderRadius(6f)
            .Background(t.SourceChipBg)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSizeSM);
    }

    private UiElement BuildPromptCard(XPromptItem item)
    {
        return Ui.Div("x-prompts-card", card =>
        {
            card.Div("x-prompts-card-header", hdr =>
            {
                if (!string.IsNullOrEmpty(item.IconGlyph))
                {
                    hdr.Text(item.IconGlyph).Class("x-prompts-card-icon");
                }
                hdr.Text(item.Label).Class("x-prompts-card-label");
            });

            if (!string.IsNullOrEmpty(item.Description))
            {
                card.Text(item.Description).Class("x-prompts-card-desc");
            }

            if (item.Children is { Count: > 0 })
            {
                card.Div("x-prompts-children", sub =>
                {
                    for (var i = 0; i < item.Children.Count; i++)
                    {
                        var child = item.Children[i];
                        sub.Button(child.Label)
                            .Class("x-prompts-child-btn")
                            .Data("prompt-key", child.Key)
                            .State(ElementStateFlags.Disabled, child.Disabled || item.Disabled)
                            .TabIndex(child.Disabled || item.Disabled ? -1 : 0)
                            .OnClick(evt =>
                            {
                                evt.StopPropagation();
                                if (!child.Disabled && !item.Disabled)
                                {
                                    OnItemClick?.Invoke(child);
                                }
                            });
                    }
                });
            }
        })
        .Data("prompt-key", item.Key)
        .State(ElementStateFlags.Disabled, item.Disabled)
        .TabIndex(item.Disabled ? -1 : 0)
        .OnClick(() =>
        {
            if (!item.Disabled)
            {
                OnItemClick?.Invoke(item);
            }
        });
    }
}
