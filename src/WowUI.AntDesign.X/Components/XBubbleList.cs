using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>Role-based visual template configuration applied by <see cref="XBubbleList"/> to each <see cref="XBubble"/>.</summary>
public readonly record struct XBubbleRoleTemplate(
    XBubblePlacement Placement,
    XBubbleVariant Variant = XBubbleVariant.Filled,
    XBubbleShape Shape = XBubbleShape.Default,
    string? Avatar = null,
    string? Header = null);

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> chat feed list rendering <see cref="XChatMessage"/> items
/// via <see cref="Ui.ForReactive{TItem, TKey}(Func{IEnumerable{TItem}?}, Func{TItem, TKey}, Func{IReadOnlySignal{TItem}, UiNode?}, IEqualityComparer{TKey}?)"/>
/// so streaming token deltas update bubbles in place without node churn, alongside role templates,
/// thoughts/sources/attachments attachments, and an auto-scroll anchor node.
/// </summary>
public sealed class XBubbleList : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey ListStyleKey = ComponentStyleKey.Register("XBubbleList");
    private static readonly ushort ClassList = CssAtomRegistry.Intern("x-bubble-list");
    private static readonly ushort ClassItem = CssAtomRegistry.Intern("x-bubble-list-item");
    private static readonly ushort ClassAttachments = CssAtomRegistry.Intern("x-bubble-list-attachments");
    private static readonly ushort ClassAttachmentChip = CssAtomRegistry.Intern("x-bubble-list-attachment-chip");
    private static readonly ushort ClassStatusBadge = CssAtomRegistry.Intern("x-bubble-list-status");
    private static readonly ushort ClassStatusError = CssAtomRegistry.Intern("x-bubble-list-status-error");
    private static readonly ushort ClassStatusAborted = CssAtomRegistry.Intern("x-bubble-list-status-aborted");
    private static readonly ushort ClassAnchor = CssAtomRegistry.Intern("x-bubble-list-scroll-anchor");

    private readonly Signal<IReadOnlyList<XChatMessage>> _itemsSignal;
    private readonly Signal<bool> _autoScrollSignal;
    private readonly NodeRef _anchorRef = new();

    /// <summary>Creates a new <see cref="XBubbleList"/>.</summary>
    public XBubbleList(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _itemsSignal = new Signal<IReadOnlyList<XChatMessage>>([], sched);
        _autoScrollSignal = new Signal<bool>(true, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ListStyleKey;

    /// <summary>Static or imperative message list rendered by this bubble list.</summary>
    public IReadOnlyList<XChatMessage> Items
    {
        get => ItemsSignal is not null ? ItemsSignal.Value : _itemsSignal.Value;
        set
        {
            ItemsSignal = null;
            _itemsSignal.Value = value ?? [];
        }
    }

    /// <summary>Optional reactive signal source (e.g. <see cref="XChatController.Messages"/>) bound directly without copying.</summary>
    public IReadOnlySignal<IReadOnlyList<XChatMessage>>? ItemsSignal { get; set; }

    /// <summary>Optional <see cref="XChatController"/> shortcut binding <see cref="ItemsSignal"/> to <see cref="XChatController.Messages"/>.</summary>
    public XChatController? Controller { get; set
        {
            field = value;
            ItemsSignal = value?.Messages;
        } }

    /// <summary>When <see langword="true"/>, updates the trailing auto-scroll anchor whenever messages append or stream.</summary>
    public bool AutoScroll
    {
        get => _autoScrollSignal.Value;
        set => _autoScrollSignal.Value = value;
    }

    /// <summary>Optional custom role template resolver overriding default placement/variant/avatar per <see cref="XMessageRole"/>.</summary>
    public Func<XMessageRole, XBubbleRoleTemplate>? RoleTemplateResolver { get; set; }

    /// <summary>Optional full custom renderer for each reactive message signal.</summary>
    public Func<IReadOnlySignal<XChatMessage>, UiNode?>? MessageRenderer { get; set; }

    /// <summary>Optional callback invoked when a citation inside a message's <see cref="XSources"/> is clicked.</summary>
    public Action<XSourceItem>? OnSourceClick { get; set; }

    /// <summary>Mounted trailing auto-scroll anchor node, or <see cref="NodeId.None"/> when unmounted.</summary>
    public NodeId AutoScrollAnchorNode => _anchorRef.Current;

    /// <summary>Monotonic counter incremented each time the auto-scroll anchor reacts to message updates.</summary>
    public int ScrollAnchorVersion { get; private set; }

    /// <summary>Default Ant Design X role template mapping for <paramref name="role"/>.</summary>
    public static XBubbleRoleTemplate DefaultRoleTemplate(XMessageRole role) => role switch
    {
        XMessageRole.User => new XBubbleRoleTemplate(
            Placement: XBubblePlacement.End,
            Variant: XBubbleVariant.Filled,
            Shape: XBubbleShape.Default,
            Avatar: "U",
            Header: "You"),
        XMessageRole.System => new XBubbleRoleTemplate(
            Placement: XBubblePlacement.Start,
            Variant: XBubbleVariant.Borderless,
            Shape: XBubbleShape.Default,
            Avatar: null,
            Header: "System"),
        XMessageRole.Tool => new XBubbleRoleTemplate(
            Placement: XBubblePlacement.Start,
            Variant: XBubbleVariant.Shadow,
            Shape: XBubbleShape.Default,
            Avatar: "T",
            Header: "Tool"),
        _ => new XBubbleRoleTemplate(
            Placement: XBubblePlacement.Start,
            Variant: XBubbleVariant.Outlined,
            Shape: XBubbleShape.Default,
            Avatar: "AI",
            Header: "Assistant")
    };

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.ScrollView("x-bubble-list", b =>
        {
            b.ForReactive(
                itemsGetter: ResolveCurrentMessages,
                keySelector: static m => m.Id,
                renderItem: RenderMessageRow,
                keyComparer: StringComparer.Ordinal);

            b.Div("x-bubble-list-scroll-anchor")
                .Ref(_anchorRef)
                .Data("scroll-version", () =>
                {
                    var list = ResolveCurrentMessages();
                    if (_autoScrollSignal.Value && list.Count > 0)
                    {
                        var last = list[list.Count - 1];
                        _ = last.Id;
                        _ = last.Content;
                        _ = last.Status;
                        ScrollAnchorVersion++;
                    }
                    return ScrollAnchorVersion.ToString(CultureInfo.InvariantCulture);
                });
        });

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var messages = ResolveCurrentMessages();
        _ = _autoScrollSignal.Value;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Messages",
            value: messages.Count.ToString(CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassList)
            .FlexColumn()
            .Gap(16f)
            .Padding(12f);

        css.Rule(ClassItem)
            .FlexColumn()
            .Gap(6f);

        css.Rule(ClassAttachments)
            .FlexRow()
            .Gap(6f);

        css.Rule(ClassAttachmentChip)
            .Padding(2f, 8f)
            .BorderRadius(6f)
            .Background(t.SourceChipBg)
            .Color(t.Alias.ColorTextSecondary)
            .FontSize(t.Alias.FontSizeSM);

        css.Rule(ClassStatusBadge)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextTertiary);

        css.Rule(ClassStatusError)
            .Color(t.Alias.ColorError);

        css.Rule(ClassStatusAborted)
            .Color(t.Alias.ColorWarning);

        css.Rule(ClassAnchor)
            .Height(1f);
    }

    private IReadOnlyList<XChatMessage> ResolveCurrentMessages()
        => ItemsSignal is not null ? ItemsSignal.Value : _itemsSignal.Value;

    private UiNode? RenderMessageRow(IReadOnlySignal<XChatMessage> messageSignal)
    {
        if (MessageRenderer is not null)
        {
            return MessageRenderer(messageSignal);
        }

        return Ui.Div("x-bubble-list-item", item =>
        {
            item.If(
                () => messageSignal.Value.Thoughts is { Count: > 0 },
                () => Ui.Component(() => new XThoughtChain())
                    .Bind(tc => tc.Items = messageSignal.Value.Thoughts ?? []));

            item.Component(() => new XBubble())
                .Bind(bubble =>
                {
                    var msg = messageSignal.Value;
                    var tpl = RoleTemplateResolver?.Invoke(msg.Role) ?? DefaultRoleTemplate(msg.Role);
                    bubble.Role = msg.Role;
                    bubble.Placement = tpl.Placement;
                    bubble.Variant = tpl.Variant;
                    bubble.Shape = tpl.Shape;
                    bubble.Avatar = tpl.Avatar;
                    bubble.Header = tpl.Header;
                    bubble.Content = msg.Content;
                    bubble.Loading = msg.Status == XMessageStatus.Loading;
                    bubble.Footer = FormatStatusFooter(msg.Status);
                });

            item.If(
                () => messageSignal.Value.Attachments is { Count: > 0 },
                () => Ui.Div("x-bubble-list-attachments", att =>
                {
                    att.For(
                        () => messageSignal.Value.Attachments,
                        static a => a.Uid,
                        a =>
                        {
                            var uid = a.Uid;
                            return Ui.Text(() =>
                                {
                                    var list = messageSignal.Value.Attachments;
                                    if (list is not null)
                                    {
                                        for (var i = 0; i < list.Count; i++)
                                        {
                                            if (string.Equals(list[i].Uid, uid, StringComparison.Ordinal))
                                            {
                                                return $"{list[i].Name} ({XFileCard.FormatFileSize(list[i].SizeBytes)})";
                                            }
                                        }
                                    }
                                    return $"{a.Name} ({XFileCard.FormatFileSize(a.SizeBytes)})";
                                })
                                .Class("x-bubble-list-attachment-chip");
                        },
                        StringComparer.Ordinal);
                }));

            item.If(
                () => messageSignal.Value.Sources is { Count: > 0 },
                () => Ui.Component(() => new XSources())
                    .Bind(src =>
                    {
                        src.Items = messageSignal.Value.Sources ?? [];
                        src.Inline = true;
                        src.OnClick = OnSourceClick;
                    }));
        })
        .Data("message-id", () => messageSignal.Value.Id)
        .Data("message-role", () => messageSignal.Value.Role.ToString().ToLowerInvariant())
        .Data("message-status", () => messageSignal.Value.Status.ToString().ToLowerInvariant());
    }

    private static string? FormatStatusFooter(XMessageStatus status) => status switch
    {
        XMessageStatus.Streaming => "Streaming...",
        XMessageStatus.Aborted => "Aborted",
        XMessageStatus.Error => "Error",
        _ => null
    };
}
