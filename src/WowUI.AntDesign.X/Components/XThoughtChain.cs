using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> multi-step agent reasoning timeline mirroring Ant Design X's
/// <c>ThoughtChain</c>, displaying <see cref="XThoughtStatus"/> step badges, vertical timeline connectors,
/// step click callbacks, and collapsible reasoning content panels.
/// </summary>
public sealed class XThoughtChain : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey ThoughtChainStyleKey = ComponentStyleKey.Register("XThoughtChain");
    private static readonly ushort ClassRoot = CssAtomRegistry.Intern("x-thought-chain");
    private static readonly ushort ClassRootSmall = CssAtomRegistry.Intern("x-thought-chain-sm");
    private static readonly ushort ClassRootLarge = CssAtomRegistry.Intern("x-thought-chain-lg");
    private static readonly ushort ClassItem = CssAtomRegistry.Intern("x-thought-chain-item");
    private static readonly ushort ClassAxis = CssAtomRegistry.Intern("x-thought-chain-axis");
    private static readonly ushort ClassBadge = CssAtomRegistry.Intern("x-thought-chain-badge");
    private static readonly ushort ClassBadgePending = CssAtomRegistry.Intern("x-thought-chain-badge-pending");
    private static readonly ushort ClassBadgeSuccess = CssAtomRegistry.Intern("x-thought-chain-badge-success");
    private static readonly ushort ClassBadgeError = CssAtomRegistry.Intern("x-thought-chain-badge-error");
    private static readonly ushort ClassLine = CssAtomRegistry.Intern("x-thought-chain-line");
    private static readonly ushort ClassMain = CssAtomRegistry.Intern("x-thought-chain-main");
    private static readonly ushort ClassHeader = CssAtomRegistry.Intern("x-thought-chain-header");
    private static readonly ushort ClassTitle = CssAtomRegistry.Intern("x-thought-chain-title");
    private static readonly ushort ClassExtra = CssAtomRegistry.Intern("x-thought-chain-extra");
    private static readonly ushort ClassChevron = CssAtomRegistry.Intern("x-thought-chain-chevron");
    private static readonly ushort ClassDesc = CssAtomRegistry.Intern("x-thought-chain-desc");
    private static readonly ushort ClassContent = CssAtomRegistry.Intern("x-thought-chain-content");

    private readonly Signal<IReadOnlyList<XThoughtChainItem>> _items;
    private readonly Signal<bool> _collapsible;
    private readonly Signal<IReadOnlyCollection<string>?> _controlledExpandedKeys;
    private readonly Signal<string[]> _uncontrolledExpandedKeys;
    private readonly Signal<XThoughtChainSize> _size;

    /// <summary>Creates a new <see cref="XThoughtChain"/> component.</summary>
    public XThoughtChain(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _items = new Signal<IReadOnlyList<XThoughtChainItem>>(Array.Empty<XThoughtChainItem>(), sched);
        _collapsible = new Signal<bool>(true, sched);
        _controlledExpandedKeys = new Signal<IReadOnlyCollection<string>?>(null, sched);
        _uncontrolledExpandedKeys = new Signal<string[]>(Array.Empty<string>(), sched);
        _size = new Signal<XThoughtChainSize>(XThoughtChainSize.Middle, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ThoughtChainStyleKey;

    /// <summary>Ordered reasoning steps displayed along the vertical timeline.</summary>
    public IReadOnlyList<XThoughtChainItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<XThoughtChainItem>();
    }

    /// <summary>When <see langword="true"/> (default), step <see cref="XThoughtChainItem.Content"/> panels collapse/expand on header click.</summary>
    public bool Collapsible
    {
        get => _collapsible.Value;
        set => _collapsible.Value = value;
    }

    /// <summary>Optional controlled set of expanded step keys; when <see langword="null"/>, internal uncontrolled state is used.</summary>
    public IReadOnlyCollection<string>? ExpandedKeys
    {
        get => _controlledExpandedKeys.Value;
        set => _controlledExpandedKeys.Value = value;
    }

    /// <summary>Visual density preset (<see cref="XThoughtChainSize.Small"/>, <see cref="XThoughtChainSize.Middle"/>, <see cref="XThoughtChainSize.Large"/>).</summary>
    public XThoughtChainSize Size
    {
        get => _size.Value;
        set => _size.Value = value;
    }

    /// <summary>Callback raised when expanded step keys change via user interaction.</summary>
    public Action<IReadOnlyList<string>>? OnExpandedKeysChange { get; set; }

    /// <summary>Callback raised whenever a step header is clicked.</summary>
    public Action<XThoughtChainItem>? OnItemClick { get; set; }

    /// <summary>Snapshot of currently expanded step keys.</summary>
    public IReadOnlyList<string> CurrentExpandedKeys
    {
        get
        {
            var controlled = _controlledExpandedKeys.Value;
            if (controlled is not null)
            {
                return controlled as IReadOnlyList<string> ?? [.. controlled];
            }
            return _uncontrolledExpandedKeys.Value;
        }
    }

    /// <summary>Returns <see langword="true"/> if step <paramref name="key"/> is currently expanded.</summary>
    public bool IsExpanded(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_collapsible.Value)
        {
            return true;
        }
        var active = CurrentExpandedKeys;
        for (var i = 0; i < active.Count; i++)
        {
            if (string.Equals(active[i], key, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Toggles expansion state for step <paramref name="key"/> and invokes <see cref="OnExpandedKeysChange"/>.</summary>
    public bool ToggleExpanded(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_collapsible.Peek())
        {
            return true;
        }

        var current = CurrentExpandedKeys;
        var next = new List<string>(current.Count + 1);
        var wasExpanded = false;
        for (var i = 0; i < current.Count; i++)
        {
            if (string.Equals(current[i], key, StringComparison.Ordinal))
            {
                wasExpanded = true;
            }
            else
            {
                next.Add(current[i]);
            }
        }

        if (!wasExpanded)
        {
            next.Add(key);
        }

        var nextArr = next.ToArray();
        if (_controlledExpandedKeys.Peek() is null)
        {
            _uncontrolledExpandedKeys.Value = nextArr;
        }
        OnExpandedKeysChange?.Invoke(nextArr);
        return !wasExpanded;
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-thought-chain", b =>
        {
            b.Dynamic(list =>
            {
                var items = _items.Value;
                var collapsible = _collapsible.Value;
                _ = _controlledExpandedKeys.Value;
                _ = _uncontrolledExpandedKeys.Value;

                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    var isLast = i == items.Count - 1;
                    var expanded = IsExpanded(item.Key);
                    var hasContent = !string.IsNullOrEmpty(item.Content);

                    list.Div("x-thought-chain-item", row =>
                    {
                        row.Div("x-thought-chain-axis", axis =>
                        {
                            var badgeClass = item.Status switch
                            {
                                XThoughtStatus.Success => "x-thought-chain-badge x-thought-chain-badge-success",
                                XThoughtStatus.Error => "x-thought-chain-badge x-thought-chain-badge-error",
                                _ => "x-thought-chain-badge x-thought-chain-badge-pending"
                            };
                            var glyph = item.Status switch
                            {
                                XThoughtStatus.Success => "v",
                                XThoughtStatus.Error => "!",
                                _ => "*"
                            };
                            axis.Text(glyph).Class(badgeClass);
                            if (!isLast)
                            {
                                axis.Div("x-thought-chain-line");
                            }
                        });

                        row.Div("x-thought-chain-main", main =>
                        {
                            main.Button(hdr =>
                            {
                                hdr.Text(item.Title).Class("x-thought-chain-title");
                                if (!string.IsNullOrEmpty(item.Extra))
                                {
                                    hdr.Text(item.Extra).Class("x-thought-chain-extra");
                                }
                                if (collapsible && hasContent)
                                {
                                    hdr.Text(expanded ? "v" : ">").Class("x-thought-chain-chevron");
                                }
                            })
                            .Class("x-thought-chain-header")
                            .Data("thought-key", item.Key)
                            .TabIndex(0)
                            .OnClick(() =>
                            {
                                if (collapsible && hasContent)
                                {
                                    _ = ToggleExpanded(item.Key);
                                }
                                OnItemClick?.Invoke(item);
                            });

                            if (!string.IsNullOrEmpty(item.Description))
                            {
                                main.Text(item.Description).Class("x-thought-chain-desc");
                            }

                            if (hasContent && (!collapsible || expanded))
                            {
                                main.Div("x-thought-chain-content", body =>
                                {
                                    body.Text(item.Content);
                                });
                            }
                        });
                    })
                    .Data("thought-key", item.Key)
                    .Data("status", item.Status.ToString().ToLowerInvariant())
                    .Data("expanded", expanded ? "true" : "false");
                }
            });
        })
        .ClassWhen("x-thought-chain-sm", () => _size.Value == XThoughtChainSize.Small)
        .ClassWhen("x-thought-chain-lg", () => _size.Value == XThoughtChainSize.Large)
        .Data("size", () => _size.Value.ToString().ToLowerInvariant());

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var items = _items.Value;
        var expanded = CurrentExpandedKeys;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Thought Chain",
            value: items.Count.ToString(CultureInfo.InvariantCulture),
            helpText: expanded.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{expanded.Count} expanded")
                : null);
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassRoot)
            .FlexColumn()
            .Gap(4f);

        css.Rule(ClassRoot, ClassRootSmall)
            .Gap(2f);

        css.Rule(ClassRoot, ClassRootLarge)
            .Gap(8f);

        css.Rule(ClassItem)
            .FlexRow()
            .Gap(10f);

        css.Rule(ClassAxis)
            .FlexColumn()
            .AlignCenter()
            .Width(22f);

        css.Rule(ClassBadge)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(20f)
            .Height(20f)
            .BorderRadius(10f)
            .FontSize(11f)
            .FontWeight(700);

        css.Rule(ClassBadge, ClassBadgePending)
            .Background(t.Alias.ColorPrimaryBg)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassBadge, ClassBadgeSuccess)
            .Background(t.Alias.ColorSuccessBg)
            .Color(t.Alias.ColorSuccess);

        css.Rule(ClassBadge, ClassBadgeError)
            .Background(t.Alias.ColorErrorBg)
            .Color(t.Alias.ColorError);

        css.Rule(ClassLine)
            .Width(2f)
            .FlexGrow(1f)
            .Background(t.ThoughtChainLineColor);

        css.Rule(ClassMain)
            .FlexColumn()
            .FlexGrow(1f)
            .Gap(4f)
            .Padding(0f, 0f);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Gap(8f)
            .Padding(2f, 4f)
            .BorderRadius(4f)
            .Background(new ColorRgba(0, 0, 0, 0))
            .Color(t.Alias.ColorTextHeading);

        css.Rule(ClassTitle)
            .FlexGrow(1f)
            .FontSize(t.Alias.FontSize)
            .FontWeight(600)
            .Color(t.Alias.ColorTextHeading);

        css.Rule(ClassExtra)
            .Padding(1f, 6f)
            .BorderRadius(4f)
            .Background(t.SourceChipBg)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary);

        css.Rule(ClassChevron)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextTertiary);

        css.Rule(ClassDesc)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextSecondary);

        css.Rule(ClassContent)
            .FlexColumn()
            .Padding(8f, 10f)
            .BorderRadius(6f)
            .Background(t.BubbleBgSystem)
            .Border(1f, t.BubbleBorderColor)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSizeSM);
    }
}
