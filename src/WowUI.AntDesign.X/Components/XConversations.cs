using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> multi-session conversation sidebar mirroring Ant Design X's
/// <c>Conversations</c> with optional grouping (<see cref="Groupable"/>), pinned items, active key selection,
/// pin/delete item actions, and a <c>+ New Conversation</c> action button.
/// </summary>
public sealed class XConversations : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey ConversationsStyleKey = ComponentStyleKey.Register("XConversations");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-conversations");
    private static readonly ushort ClassNewBtn = CssAtomRegistry.Intern("x-conversations-new-btn");
    private static readonly ushort ClassGroup = CssAtomRegistry.Intern("x-conversations-group");
    private static readonly ushort ClassGroupTitle = CssAtomRegistry.Intern("x-conversations-group-title");
    private static readonly ushort ClassItem = CssAtomRegistry.Intern("x-conversations-item");
    private static readonly ushort ClassItemActive = CssAtomRegistry.Intern("x-conversations-item-active");
    private static readonly ushort ClassItemLabel = CssAtomRegistry.Intern("x-conversations-item-label");
    private static readonly ushort ClassItemTime = CssAtomRegistry.Intern("x-conversations-item-time");
    private static readonly ushort ClassItemActions = CssAtomRegistry.Intern("x-conversations-item-actions");
    private static readonly ushort ClassMiniBtn = CssAtomRegistry.Intern("x-conversations-mini-btn");
    private static readonly ushort ClassMiniBtnPinned = CssAtomRegistry.Intern("x-conversations-mini-btn-pinned");
    private static readonly ushort ClassMiniBtnDanger = CssAtomRegistry.Intern("x-conversations-mini-btn-danger");

    private readonly Signal<IReadOnlyList<XConversationItem>> _items;
    private readonly Signal<string?> _controlledActiveKey;
    private readonly Signal<string?> _uncontrolledActiveKey;
    private readonly Signal<bool> _groupable;
    private readonly Signal<bool> _showNewButton;
    private readonly Signal<string?> _newButtonLabel;
    private readonly NodeRef _newButtonRef = new();

    /// <summary>Creates a new <see cref="XConversations"/> sidebar component.</summary>
    public XConversations(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _items = new Signal<IReadOnlyList<XConversationItem>>(Array.Empty<XConversationItem>(), sched);
        _controlledActiveKey = new Signal<string?>(null, sched);
        _uncontrolledActiveKey = new Signal<string?>(null, sched);
        _groupable = new Signal<bool>(false, sched);
        _showNewButton = new Signal<bool>(true, sched);
        _newButtonLabel = new Signal<string?>(null, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ConversationsStyleKey;

    /// <summary>Conversation entries rendered in the sidebar.</summary>
    public IReadOnlyList<XConversationItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<XConversationItem>();
    }

    /// <summary>Controlled active conversation key; when <see langword="null"/>, selection uses uncontrolled state.</summary>
    public string? ActiveKey
    {
        get => _controlledActiveKey.Value;
        set => _controlledActiveKey.Value = value;
    }

    /// <summary>Initial uncontrolled active key.</summary>
    public string? DefaultActiveKey
    {
        get => _uncontrolledActiveKey.Peek();
        set => _uncontrolledActiveKey.Value = value;
    }

    /// <summary>Effective currently selected conversation key.</summary>
    public string? CurrentActiveKey => _controlledActiveKey.Value ?? _uncontrolledActiveKey.Value;

    /// <summary>When <see langword="true"/>, groups conversations by pinned status and <see cref="XConversationItem.Group"/>.</summary>
    public bool Groupable
    {
        get => _groupable.Value;
        set => _groupable.Value = value;
    }

    /// <summary>Whether to render the <c>+ New Conversation</c> header button (default <see langword="true"/>).</summary>
    public bool ShowNewButton
    {
        get => _showNewButton.Value;
        set => _showNewButton.Value = value;
    }

    /// <summary>Optional custom label overriding the localized <c>+ New Conversation</c> button text.</summary>
    public string? NewButtonLabel
    {
        get => _newButtonLabel.Value;
        set => _newButtonLabel.Value = value;
    }

    /// <summary>Callback raised when the user selects an enabled conversation.</summary>
    public Action<string>? OnActiveChange { get; set; }

    /// <summary>Callback raised when the user clicks the <c>+ New Conversation</c> button.</summary>
    public Action? OnNewConversation { get; set; }

    /// <summary>Callback raised when the user clicks the pin toggle button on a conversation item.</summary>
    public Action<string>? OnPinToggle { get; set; }

    /// <summary>Callback raised when the user clicks the delete button on a conversation item.</summary>
    public Action<string>? OnDelete { get; set; }

    /// <summary>Mounted <c>+ New Conversation</c> button node, or <see cref="NodeId.None"/>.</summary>
    public NodeId NewButtonNode => _newButtonRef.Current;

    /// <summary>Selects the conversation matching <paramref name="key"/> if enabled and raises <see cref="OnActiveChange"/>.</summary>
    public bool Select(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var list = _items.Peek();
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
            {
                if (list[i].Disabled)
                {
                    return false;
                }
                if (_controlledActiveKey.Peek() is null)
                {
                    _uncontrolledActiveKey.Value = key;
                }
                OnActiveChange?.Invoke(key);
                return true;
            }
        }
        return false;
    }

    /// <summary>Triggers <see cref="OnPinToggle"/> for <paramref name="key"/>.</summary>
    public void TogglePin(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        OnPinToggle?.Invoke(key);
    }

    /// <summary>Triggers <see cref="OnDelete"/> for <paramref name="key"/>.</summary>
    public void Delete(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        OnDelete?.Invoke(key);
    }

    /// <summary>Triggers <see cref="OnNewConversation"/>.</summary>
    public void CreateNew() => OnNewConversation?.Invoke();

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-conversations", b =>
        {
            b.If(
                () => _showNewButton.Value,
                () => Ui.Button(() => _newButtonLabel.Value ?? AmbientLocale.NewConversationText)
                    .Class("x-conversations-new-btn")
                    .Data("action", "new-conversation")
                    .TabIndex(0)
                    .Ref(_newButtonRef)
                    .OnClick(CreateNew));

            b.Dynamic(body =>
            {
                var items = _items.Value;
                var groupable = _groupable.Value;
                if (!groupable)
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        body.Add(BuildItemNode(items[i]));
                    }
                    return;
                }

                var groups = BuildGroups(items);
                for (var g = 0; g < groups.Count; g++)
                {
                    var group = groups[g];
                    body.Div("x-conversations-group", grp =>
                    {
                        grp.Text(group.Name).Class("x-conversations-group-title");
                        for (var j = 0; j < group.Items.Count; j++)
                        {
                            grp.Add(BuildItemNode(group.Items[j]));
                        }
                    }).Data("group", group.Name);
                }
            });
        });

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var items = _items.Value;
        var activeKey = CurrentActiveKey;

        string? activeLabel = null;
        if (!string.IsNullOrEmpty(activeKey))
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, activeKey, StringComparison.Ordinal))
                {
                    activeLabel = items[i].Label;
                    break;
                }
            }
        }

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Conversations",
            value: activeLabel ?? items.Count.ToString(CultureInfo.InvariantCulture));
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .Gap(8f)
            .Padding(10f)
            .Background(t.Alias.ColorBgContainer)
            .Border(1f, t.BubbleBorderColor)
            .BorderRadius(t.BubbleRadius);

        css.Rule(ClassNewBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(36f)
            .Padding(0f, 12f)
            .BorderRadius(t.Alias.BorderRadius)
            .Background(t.Alias.ColorPrimaryBg)
            .Border(1f, t.Alias.ColorPrimaryBorder)
            .Color(t.Alias.ColorPrimary)
            .FontSize(t.Alias.FontSize)
            .FontWeight(600);

        css.Rule(ClassGroup)
            .FlexColumn()
            .Gap(4f);

        css.Rule(ClassGroupTitle)
            .Padding(4f, 8f)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextTertiary)
            .FontWeight(600);

        css.Rule(ClassItem)
            .FlexRow()
            .AlignCenter()
            .Gap(8f)
            .Padding(8f, 10f)
            .BorderRadius(t.Alias.BorderRadius)
            .Background(new ColorRgba(0, 0, 0, 0))
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r.Background(t.Alias.ControlItemBgHover))
            .When(ElementStateFlags.Disabled, r => r.Opacity(0.45f));

        css.Rule(ClassItem, ClassItemActive)
            .Background(t.Alias.ControlItemBgActive)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassItemLabel)
            .FlexGrow(1f)
            .FontSize(t.Alias.FontSize);

        css.Rule(ClassItemTime)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextTertiary);

        css.Rule(ClassItemActions)
            .FlexRow()
            .AlignCenter()
            .Gap(4f);

        css.Rule(ClassMiniBtn)
            .Padding(2f, 6f)
            .BorderRadius(4f)
            .Background(new ColorRgba(0, 0, 0, 0))
            .Color(t.Alias.ColorTextTertiary)
            .FontSize(t.Alias.FontSizeSM);

        css.Rule(ClassMiniBtn, ClassMiniBtnPinned)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassMiniBtn, ClassMiniBtnDanger)
            .Color(t.Alias.ColorError);
    }

    private UiElement BuildItemNode(XConversationItem item)
    {
        return Ui.Div("x-conversations-item", row =>
        {
            row.Text(item.Label).Class("x-conversations-item-label");

            if (!string.IsNullOrEmpty(item.Timestamp))
            {
                row.Text(item.Timestamp).Class("x-conversations-item-time");
            }

            if (OnPinToggle is not null || OnDelete is not null)
            {
                row.Div("x-conversations-item-actions", acts =>
                {
                    if (OnPinToggle is not null)
                    {
                        var pinBtn = acts.Button(item.Pinned ? "Unpin" : "Pin")
                            .Class("x-conversations-mini-btn")
                            .Data("action", "pin")
                            .Data("conversation-key", item.Key)
                            .TabIndex(item.Disabled ? -1 : 0)
                            .OnClick(evt =>
                            {
                                evt.StopPropagation();
                                if (!item.Disabled)
                                {
                                    TogglePin(item.Key);
                                }
                            });
                        if (item.Pinned)
                        {
                            pinBtn.Class("x-conversations-mini-btn-pinned");
                        }
                    }

                    if (OnDelete is not null)
                    {
                        acts.Button("Del")
                            .Class("x-conversations-mini-btn x-conversations-mini-btn-danger")
                            .Data("action", "delete")
                            .Data("conversation-key", item.Key)
                            .TabIndex(item.Disabled ? -1 : 0)
                            .OnClick(evt =>
                            {
                                evt.StopPropagation();
                                if (!item.Disabled)
                                {
                                    Delete(item.Key);
                                }
                            });
                    }
                });
            }
        })
        .Data("conversation-key", item.Key)
        .Data("pinned", item.Pinned ? "true" : "false")
        .ClassWhen("x-conversations-item-active", () => string.Equals(CurrentActiveKey, item.Key, StringComparison.Ordinal))
        .State(ElementStateFlags.Disabled, item.Disabled)
        .TabIndex(item.Disabled ? -1 : 0)
        .OnClick(() => _ = Select(item.Key));
    }

    private List<(string Name, List<XConversationItem> Items)> BuildGroups(IReadOnlyList<XConversationItem> items)
    {
        var result = new List<(string Name, List<XConversationItem> Items)>(4);
        var indexByGroup = new Dictionary<string, int>(StringComparer.Ordinal);
        var locale = AmbientLocale;

        var pinned = new List<XConversationItem>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Pinned)
            {
                pinned.Add(items[i]);
            }
        }
        if (pinned.Count > 0)
        {
            result.Add((locale.PinnedGroupText, pinned));
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Pinned)
            {
                continue;
            }
            var groupName = !string.IsNullOrWhiteSpace(item.Group) ? item.Group! : locale.DefaultGroupText;
            if (!indexByGroup.TryGetValue(groupName, out var idx))
            {
                idx = result.Count;
                indexByGroup[groupName] = idx;
                result.Add((groupName, new List<XConversationItem>(4)));
            }
            result[idx].Items.Add(item);
        }

        return result;
    }
}
