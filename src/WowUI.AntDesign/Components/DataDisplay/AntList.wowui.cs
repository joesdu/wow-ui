using System.Collections.Specialized;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Row density variant for <see cref="AntList{TItem, TKey}"/>.</summary>
public enum AntListSize : byte
{
    /// <summary>Compact list row spacing.</summary>
    Small = 0,
    /// <summary>Standard Ant Design list row spacing.</summary>
    Default = 1,
    /// <summary>Generous list row spacing.</summary>
    Large = 2
}

/// <summary>
/// Zero-reflection custom item content mount delegate for <see cref="AntList{TItem, TKey}"/>.
/// </summary>
public delegate void AntListItemRenderer<in TItem>(
    TItem item,
    int index,
    ref ComponentMountContext ctx,
    NodeId itemContainer,
    ref DisposableBag disposables);

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntList{TItem, TKey}"/>.
/// </summary>
public static class ListStyles
{
    /// <summary>Registered component style scope key for <see cref="AntList{TItem, TKey}"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntList");

    public static readonly ushort ClassList = CssAtomRegistry.Intern("ant-list");
    public static readonly ushort ClassBordered = CssAtomRegistry.Intern("ant-list-bordered");
    public static readonly ushort ClassSplit = CssAtomRegistry.Intern("ant-list-split");
    public static readonly ushort ClassSmall = CssAtomRegistry.Intern("ant-list-sm");
    public static readonly ushort ClassLarge = CssAtomRegistry.Intern("ant-list-lg");
    public static readonly ushort ClassHeader = CssAtomRegistry.Intern("ant-list-header");
    public static readonly ushort ClassFooter = CssAtomRegistry.Intern("ant-list-footer");
    public static readonly ushort ClassItems = CssAtomRegistry.Intern("ant-list-items");
    public static readonly ushort ClassItemWrap = CssAtomRegistry.Intern("ant-list-item-wrap");
    public static readonly ushort ClassItem = CssAtomRegistry.Intern("ant-list-item");
    public static readonly ushort ClassDivider = CssAtomRegistry.Intern("ant-list-item-divider");
    public static readonly ushort ClassDividerHidden = CssAtomRegistry.Intern("ant-list-item-divider-hidden");
    public static readonly ushort ClassEmpty = CssAtomRegistry.Intern("ant-list-empty-text");

    private static readonly StyleSelector SelBorderedHeader = StyleSelector.Parse(".ant-list-bordered .ant-list-header");
    private static readonly StyleSelector SelBorderedFooter = StyleSelector.Parse(".ant-list-bordered .ant-list-footer");
    private static readonly StyleSelector SelBorderedItem = StyleSelector.Parse(".ant-list-bordered .ant-list-item");
    private static readonly StyleSelector SelSmallItem = StyleSelector.Parse(".ant-list-sm .ant-list-item");
    private static readonly StyleSelector SelLargeItem = StyleSelector.Parse(".ant-list-lg .ant-list-item");
    private static readonly StyleSelector SelSmallHeader = StyleSelector.Parse(".ant-list-sm .ant-list-header");
    private static readonly StyleSelector SelSmallFooter = StyleSelector.Parse(".ant-list-sm .ant-list-footer");
    private static readonly StyleSelector SelLargeHeader = StyleSelector.Parse(".ant-list-lg .ant-list-header");
    private static readonly StyleSelector SelLargeFooter = StyleSelector.Parse(".ant-list-lg .ant-list-footer");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntList{TItem, TKey}"/>.</summary>
    public static ResolvedStyleSheet Generate(in ListToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassList)
            .FlexColumn()
            .Background(t.Alias.ColorBgContainer)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassList, ClassBordered)
            .Border(t.Alias.LineWidth, t.Alias.ColorBorder)
            .BorderRadius(t.BorderRadiusLG);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Padding(t.ItemPaddingVertical, 0f)
            .Background(t.HeaderBg)
            .Color(t.Alias.ColorTextHeading)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(SelBorderedHeader)
            .Padding(t.ItemPaddingVertical, t.ItemPaddingHorizontal);

        css.Rule(SelSmallHeader)
            .Padding(t.ItemPaddingSMVertical, t.ItemPaddingSMHorizontal);

        css.Rule(SelLargeHeader)
            .Padding(t.ItemPaddingLGVertical, t.ItemPaddingLGHorizontal);

        css.Rule(ClassFooter)
            .FlexRow()
            .AlignCenter()
            .Padding(t.ItemPaddingVertical, 0f)
            .Background(t.FooterBg)
            .Color(t.Alias.ColorText);

        css.Rule(SelBorderedFooter)
            .Padding(t.ItemPaddingVertical, t.ItemPaddingHorizontal);

        css.Rule(SelSmallFooter)
            .Padding(t.ItemPaddingSMVertical, t.ItemPaddingSMHorizontal);

        css.Rule(SelLargeFooter)
            .Padding(t.ItemPaddingLGVertical, t.ItemPaddingLGHorizontal);

        css.Rule(ClassItems)
            .FlexColumn();

        css.Rule(ClassItemWrap)
            .FlexColumn();

        css.Rule(ClassItem)
            .FlexRow()
            .AlignCenter()
            .Padding(t.ItemPaddingVertical, 0f)
            .Color(t.Alias.ColorText);

        css.Rule(SelBorderedItem)
            .Padding(t.ItemPaddingVertical, t.ItemPaddingHorizontal);

        css.Rule(SelSmallItem)
            .Padding(t.ItemPaddingSMVertical, t.ItemPaddingSMHorizontal);

        css.Rule(SelLargeItem)
            .Padding(t.ItemPaddingLGVertical, t.ItemPaddingLGHorizontal);

        css.Rule(ClassDivider)
            .Height(t.Alias.LineWidth)
            .Background(t.Alias.ColorSplit);

        css.Rule(ClassDivider, ClassDividerHidden)
            .Height(0f)
            .Background(ColorRgba.FromPacked(0));

        css.Rule(ClassEmpty)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(t.Alias.PaddingLG, t.Alias.Padding)
            .Color(t.EmptyTextColor);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 List supporting <see cref="Header"/> and <see cref="Footer"/> slots, bordered/split dividers,
/// <see cref="Size"/> density variants, empty state, and keyed incremental rendering backed by
/// <see cref="KeyedListReconciler{TItem, TKey}"/>.
/// </summary>
public sealed partial class AntList<TItem, TKey> : IAntdThemedComponent
    where TKey : notnull
{
    private IEnumerable<TItem>? _items;
    private Func<TItem, TKey>? _keySelector;
    private bool _bordered;
    private bool _split = true;
    private AntListSize _size = AntListSize.Default;
    private string _emptyText = "No Data";
    private bool _hasExplicitEmptyText;
    private string? _headerText;
    private string? _footerText;
    private NodeArena? _mountedArena;
    private IDisposable? _themeSubscription;

    private Signal<IEnumerable<TItem>?>? _itemsSignal;
    private Signal<int>? _collectionVersionSignal;
    private Signal<bool>? _borderedSignal;
    private Signal<bool>? _splitSignal;
    private Signal<AntListSize>? _sizeSignal;
    private Signal<string>? _emptyTextSignal;
    private Signal<string?>? _headerTextSignal;
    private Signal<string?>? _footerTextSignal;
    private Signal<int>? _slotVersionSignal;

    private Dictionary<TKey, NodeId>? _itemNodes;
    private Dictionary<TKey, Signal<TItem>>? _itemValueSignals;
    private Dictionary<TKey, Signal<int>>? _itemIndexSignals;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Header container node, or <see cref="NodeId.None"/> if absent.</summary>
    public NodeId HeaderNode { get; private set; } = NodeId.None;

    /// <summary>Items list container node.</summary>
    public NodeId ItemsContainerNode { get; private set; } = NodeId.None;

    /// <summary>Footer container node, or <see cref="NodeId.None"/> if absent.</summary>
    public NodeId FooterNode { get; private set; } = NodeId.None;

    /// <summary>Empty state text node when the list has zero items, or <see cref="NodeId.None"/>.</summary>
    public NodeId EmptyNode { get; private set; } = NodeId.None;

    /// <summary>Data source sequence (supports <see cref="System.Collections.ObjectModel.ObservableCollection{T}"/> incremental updates).</summary>
    public IEnumerable<TItem>? Items
    {
        get => _itemsSignal is not null ? _itemsSignal.Value : _items;
        set
        {
            _items = value;
            if (_itemsSignal is not null)
            {
                _itemsSignal.Value = value;
            }
        }
    }

    /// <summary>Key extractor for keyed LIS reconciliation.</summary>
    public required Func<TItem, TKey> KeySelector
    {
        get => _keySelector!;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _keySelector = value;
        }
    }

    /// <summary>Optional equality comparer for item keys.</summary>
    public IEqualityComparer<TKey>? KeyComparer { get; init; }

    /// <summary>Convenience text selector used when <see cref="RenderItem"/> is not provided.</summary>
    public Func<TItem, string>? TextSelector { get; set; }

    /// <summary>Optional custom zero-reflection item renderer delegate.</summary>
    public AntListItemRenderer<TItem>? RenderItem { get; set; }

    /// <summary>Optional header slot (synchronized with named slot <c>"header"</c>).</summary>
    public WowSlot? Header
    {
        get => GetSlot("header");
        set
        {
            SetSlot("header", value);
            if (_slotVersionSignal is not null)
            {
                _slotVersionSignal.Value = _slotVersionSignal.Peek() + 1;
            }
        }
    }

    /// <summary>Optional plain text header used when <see cref="Header"/> slot is not supplied.</summary>
    public string? HeaderText
    {
        get => _headerTextSignal is not null ? _headerTextSignal.Value : _headerText;
        set
        {
            _headerText = value;
            if (_headerTextSignal is not null)
            {
                _headerTextSignal.Value = value;
            }
        }
    }

    /// <summary>Optional footer slot (synchronized with named slot <c>"footer"</c>).</summary>
    public WowSlot? Footer
    {
        get => GetSlot("footer");
        set
        {
            SetSlot("footer", value);
            if (_slotVersionSignal is not null)
            {
                _slotVersionSignal.Value = _slotVersionSignal.Peek() + 1;
            }
        }
    }

    /// <summary>Optional plain text footer used when <see cref="Footer"/> slot is not supplied.</summary>
    public string? FooterText
    {
        get => _footerTextSignal is not null ? _footerTextSignal.Value : _footerText;
        set
        {
            _footerText = value;
            if (_footerTextSignal is not null)
            {
                _footerTextSignal.Value = value;
            }
        }
    }

    /// <summary>Whether the list renders an outer border and rounded frame.</summary>
    public bool Bordered
    {
        get => _borderedSignal is not null ? _borderedSignal.Value : _bordered;
        set
        {
            _bordered = value;
            if (_borderedSignal is not null)
            {
                _borderedSignal.Value = value;
            }
        }
    }

    /// <summary>Whether to render split hairline dividers between items (default <see langword="true"/>).</summary>
    public bool Split
    {
        get => _splitSignal is not null ? _splitSignal.Value : _split;
        set
        {
            _split = value;
            if (_splitSignal is not null)
            {
                _splitSignal.Value = value;
            }
        }
    }

    /// <summary>Row density variant (<see cref="AntListSize.Small"/>, <see cref="AntListSize.Default"/>, or <see cref="AntListSize.Large"/>).</summary>
    public AntListSize Size
    {
        get => _sizeSignal is not null ? _sizeSignal.Value : _size;
        set
        {
            _size = value;
            if (_sizeSignal is not null)
            {
                _sizeSignal.Value = value;
            }
        }
    }

    /// <summary>Placeholder message shown when the data source has no items (default <c>"No Data"</c>).</summary>
    public string EmptyText
    {
        get => _emptyTextSignal is not null ? _emptyTextSignal.Value : _emptyText;
        set
        {
            var replacesLocaleDefault = !_hasExplicitEmptyText;
            _hasExplicitEmptyText = true;
            _emptyText = value ?? string.Empty;
            if (_emptyTextSignal is not null)
            {
                _emptyTextSignal.Value = _emptyText;
            }
            if (replacesLocaleDefault && _mountedArena is { } arena && !EmptyNode.IsNone && arena.IsAlive(EmptyNode))
            {
                // The signal already holds this text when it equals the built-in default, so no effect would run.
                arena.SetText(EmptyNode, _emptyText);
            }
        }
    }

    /// <summary>Returns the mounted item container <see cref="NodeId"/> for <paramref name="key"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetItemNode(TKey key)
        => _itemNodes is not null && _itemNodes.TryGetValue(key, out var node) ? node : NodeId.None;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = AntComponentBase.PeekConfigTheme(config);
        ApplyTheme(arena, in theme, config.StyleCache, default);
    }

    /// <summary>Resolves and applies the <see cref="ListToken"/> stylesheet to this list's subtree.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in ListTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ListToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, ListStyles.StyleKey, in token, patch.GetHash(), ListStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var root = rootNode;
        var arena = ctx.Arena;
        _mountedArena = arena;
        var scheduler = ReactiveScheduler.Current;
        var scopeId = ListStyles.StyleKey.ScopeId;
        var keySelector = _keySelector ?? throw new InvalidOperationException("AntList.KeySelector must be set before mounting.");

        var itemNodes = new Dictionary<TKey, NodeId>(KeyComparer);
        var itemValueSignals = new Dictionary<TKey, Signal<TItem>>(KeyComparer);
        var itemIndexSignals = new Dictionary<TKey, Signal<int>>(KeyComparer);
        _itemNodes = itemNodes;
        _itemValueSignals = itemValueSignals;
        _itemIndexSignals = itemIndexSignals;

        _itemsSignal = new Signal<IEnumerable<TItem>?>(_items, scheduler);
        _collectionVersionSignal = new Signal<int>(0, scheduler);
        _borderedSignal = new Signal<bool>(_bordered, scheduler);
        _splitSignal = new Signal<bool>(_split, scheduler);
        _sizeSignal = new Signal<AntListSize>(_size, scheduler);
        _emptyTextSignal = new Signal<string>(_emptyText, scheduler);
        _headerTextSignal = new Signal<string?>(_headerText, scheduler);
        _footerTextSignal = new Signal<string?>(_footerText, scheduler);
        _slotVersionSignal = new Signal<int>(0, scheduler);

        // Track ObservableCollection mutations so empty state and divider visibility react automatically.
        INotifyCollectionChanged? trackedNotify = null;
        NotifyCollectionChangedEventHandler onChanged = (_, _) =>
        {
            if (scheduler.CheckAccess())
            {
                if (_collectionVersionSignal is not null)
                {
                    _collectionVersionSignal.Value = _collectionVersionSignal.Peek() + 1;
                }
            }
            else
            {
                scheduler.PostToFrame(() =>
                {
                    if (_collectionVersionSignal is not null)
                    {
                        _collectionVersionSignal.Value = _collectionVersionSignal.Peek() + 1;
                    }
                });
            }
        };

        disposables.Add(new ActionDisposable(() =>
        {
            if (trackedNotify is not null)
            {
                trackedNotify.CollectionChanged -= onChanged;
                trackedNotify = null;
            }
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            var next = _itemsSignal.Value as INotifyCollectionChanged;
            if (!ReferenceEquals(trackedNotify, next))
            {
                if (trackedNotify is not null)
                {
                    trackedNotify.CollectionChanged -= onChanged;
                }
                trackedNotify = next;
                if (trackedNotify is not null)
                {
                    trackedNotify.CollectionChanged += onChanged;
                }
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(root))
            {
                return;
            }
            arena.ToggleClass(root, ListStyles.ClassBordered, _borderedSignal.Value);
            arena.ToggleClass(root, ListStyles.ClassSplit, _splitSignal.Value);
            var size = _sizeSignal.Value;
            arena.ToggleClass(root, ListStyles.ClassSmall, size == AntListSize.Small);
            arena.ToggleClass(root, ListStyles.ClassLarge, size == AntListSize.Large);
        }, scheduler));

        var itemsHost = ctx.CreateElement(ElementTag.Div, "AntListItems");
        StyleResolver.SetNodeScope(arena, itemsHost, scopeId);
        arena.ToggleClass(itemsHost, ListStyles.ClassItems, true);
        ctx.AttachChild(root, itemsHost);
        ItemsContainerNode = itemsHost;

        // Header slot (anchored before itemsHost)
        _ = ReactiveSlotBindings.BindConditional(
            arena,
            root,
            ref disposables,
            branchSelector: () =>
            {
                _ = _slotVersionSignal.Value;
                if (HasSlot("header"))
                {
                    return 2 + (_slotVersionSignal.Peek() & 0x3FFF);
                }
                return !string.IsNullOrEmpty(_headerTextSignal.Value) ? 1 : ConditionalSlot.NoBranch;
            },
            branchFactory: _ => (ref ComponentMountContext hctx, NodeId parent, NodeId insertBefore, ref DisposableBag hdisp) =>
            {
                var header = hctx.CreateElement(ElementTag.Div, "AntListHeader");
                StyleResolver.SetNodeScope(arena, header, scopeId);
                arena.ToggleClass(header, ListStyles.ClassHeader, true);
                hctx.AttachChild(parent, header, insertBefore);
                HeaderNode = header;

                if (HasSlot("header"))
                {
                    var anchor = new AnchorSlot(arena, header);
                    anchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                    {
                        MountSlot("header", ref sctx, sparent, ref sdisp, sbefore);
                    });
                    hdisp.Add(anchor);
                }
                else
                {
                    var textNode = hctx.CreateElement(ElementTag.Text, "AntListHeaderText");
                    StyleResolver.SetNodeScope(arena, textNode, scopeId);
                    hctx.AttachChild(header, textNode);
                    hdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(textNode))
                        {
                            arena.SetText(textNode, _headerTextSignal.Value ?? string.Empty);
                        }
                    }, scheduler));
                }

                var divider = hctx.CreateElement(ElementTag.Div, "AntListHeaderDivider");
                StyleResolver.SetNodeScope(arena, divider, scopeId);
                arena.ToggleClass(divider, ListStyles.ClassDivider, true);
                hctx.AttachChild(parent, divider, insertBefore);

                hdisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(divider))
                    {
                        arena.ToggleClass(divider, ListStyles.ClassDividerHidden, !_splitSignal.Value);
                    }
                }, scheduler));

                hdisp.Add(new ActionDisposable(() => HeaderNode = NodeId.None));
            },
            trailingAnchor: SlotAnchor.BeforeNode(itemsHost),
            scheduler: scheduler);

        // Keyed item rows inside itemsHost
        _ = ReactiveSlotBindings.BindKeyedList<TItem, TKey>(
            arena,
            itemsHost,
            ref disposables,
            itemsGetter: () => _itemsSignal.Value,
            keySelector: keySelector,
            mountItem: (item, index, ref ictx, parent, insertBefore, ref idisp) =>
            {
                var key = keySelector(item);
                var valSig = new Signal<TItem>(item, scheduler);
                var idxSig = new Signal<int>(index, scheduler);
                itemValueSignals[key] = valSig;
                itemIndexSignals[key] = idxSig;

                var wrap = ictx.CreateElement(ElementTag.Div, $"AntListItemWrap:{key}");
                StyleResolver.SetNodeScope(arena, wrap, scopeId);
                arena.ToggleClass(wrap, ListStyles.ClassItemWrap, true);
                ictx.AttachChild(parent, wrap, insertBefore);

                // Leading divider hidden on index 0 or when Split == false.
                var divider = ictx.CreateElement(ElementTag.Div, $"AntListDivider:{key}");
                StyleResolver.SetNodeScope(arena, divider, scopeId);
                arena.ToggleClass(divider, ListStyles.ClassDivider, true);
                ictx.AttachChild(wrap, divider);

                idisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(divider))
                    {
                        arena.ToggleClass(divider, ListStyles.ClassDividerHidden, !_splitSignal.Value || idxSig.Value == 0);
                    }
                }, scheduler));

                var row = ictx.CreateElement(ElementTag.Div, $"AntListItem:{key}");
                StyleResolver.SetNodeScope(arena, row, scopeId);
                arena.ToggleClass(row, ListStyles.ClassItem, true);
                ictx.AttachChild(wrap, row);
                itemNodes[key] = row;

                if (RenderItem is { } renderer)
                {
                    AnchorSlot? customItemSlot = null;
                    idisp.Add(new ReactiveEffect(() =>
                    {
                        var currentVal = valSig.Value;
                        var currentIdx = idxSig.Value;
                        if (!arena.IsAlive(row)) return;

                        customItemSlot?.Dispose();
                        customItemSlot = null;

                        _ = ReactiveScheduler.RunUntracked(() =>
                        {
                            var anchor = new AnchorSlot(arena, row);
                            anchor.Mount((ref ComponentMountContext slotCtx, NodeId slotParent, NodeId _, ref DisposableBag slotDisp) =>
                            {
                                var childCtx = slotCtx.ForChildContainer();
                                renderer(currentVal, currentIdx, ref childCtx, slotParent, ref slotDisp);
                            });
                            customItemSlot = anchor;
                            StyleResolver.ResolveTree(arena, row);
                            return (byte)0;
                        });
                    }, scheduler));

                    idisp.Add(new ActionDisposable(() =>
                    {
                        customItemSlot?.Dispose();
                        customItemSlot = null;
                    }));
                }
                else
                {
                    var textNode = ictx.CreateElement(ElementTag.Text, $"AntListItemText:{key}");
                    StyleResolver.SetNodeScope(arena, textNode, scopeId);
                    ictx.AttachChild(row, textNode);

                    idisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(textNode))
                        {
                            var current = valSig.Value;
                            var text = TextSelector is not null
                                ? TextSelector(current)
                                : current?.ToString() ?? string.Empty;
                            arena.SetText(textNode, text);
                        }
                    }, scheduler));
                }

                idisp.Add(new ActionDisposable(() =>
                {
                    if (itemNodes.TryGetValue(key, out var cur) && cur == row)
                    {
                        itemNodes.Remove(key);
                    }
                    itemValueSignals.Remove(key);
                    itemIndexSignals.Remove(key);
                }));
            },
            updateItem: (item, index, _) =>
            {
                var key = keySelector(item);
                if (itemValueSignals.TryGetValue(key, out var vs))
                {
                    vs.Value = item;
                }
                if (itemIndexSignals.TryGetValue(key, out var isig))
                {
                    isig.Value = index;
                }
            },
            keyComparer: KeyComparer,
            scheduler: scheduler);

        // Empty state inside itemsHost when count == 0
        _ = ReactiveSlotBindings.BindConditional(
            arena,
            itemsHost,
            ref disposables,
            branchSelector: () =>
            {
                _ = _collectionVersionSignal.Value;
                return IsEmptySequence(_itemsSignal.Value) ? 0 : ConditionalSlot.NoBranch;
            },
            branchFactory: _ => (ref ComponentMountContext ectx, NodeId parent, NodeId insertBefore, ref DisposableBag edisp) =>
            {
                var empty = ectx.CreateElement(ElementTag.Text, "AntListEmpty");
                StyleResolver.SetNodeScope(arena, empty, scopeId);
                arena.ToggleClass(empty, ListStyles.ClassEmpty, true);
                ectx.AttachChild(parent, empty, insertBefore);
                EmptyNode = empty;

                edisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(empty))
                    {
                        // Read unconditionally: the dependency must exist while the locale default is showing, or a later EmptyText is ignored.
                        var explicitText = _emptyTextSignal.Value;
                        var text = _hasExplicitEmptyText
                            ? explicitText
                            : AntConfigContext.GetLocale(arena, root).EmptyDescription;
                        arena.SetText(empty, text);
                    }
                }, scheduler));

                edisp.Add(new ActionDisposable(() => EmptyNode = NodeId.None));
            },
            scheduler: scheduler);

        // Footer slot (appended after itemsHost)
        _ = ReactiveSlotBindings.BindConditional(
            arena,
            root,
            ref disposables,
            branchSelector: () =>
            {
                _ = _slotVersionSignal.Value;
                if (HasSlot("footer"))
                {
                    return 2 + (_slotVersionSignal.Peek() & 0x3FFF);
                }
                return !string.IsNullOrEmpty(_footerTextSignal.Value) ? 1 : ConditionalSlot.NoBranch;
            },
            branchFactory: _ => (ref ComponentMountContext fctx, NodeId parent, NodeId insertBefore, ref DisposableBag fdisp) =>
            {
                var divider = fctx.CreateElement(ElementTag.Div, "AntListFooterDivider");
                StyleResolver.SetNodeScope(arena, divider, scopeId);
                arena.ToggleClass(divider, ListStyles.ClassDivider, true);
                fctx.AttachChild(parent, divider, insertBefore);

                fdisp.Add(new ReactiveEffect(() =>
                {
                    if (arena.IsAlive(divider))
                    {
                        arena.ToggleClass(divider, ListStyles.ClassDividerHidden, !_splitSignal.Value);
                    }
                }, scheduler));

                var footer = fctx.CreateElement(ElementTag.Div, "AntListFooter");
                StyleResolver.SetNodeScope(arena, footer, scopeId);
                arena.ToggleClass(footer, ListStyles.ClassFooter, true);
                fctx.AttachChild(parent, footer, insertBefore);
                FooterNode = footer;

                if (HasSlot("footer"))
                {
                    var anchor = new AnchorSlot(arena, footer);
                    anchor.Mount((ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                    {
                        MountSlot("footer", ref sctx, sparent, ref sdisp, sbefore);
                    });
                    fdisp.Add(anchor);
                }
                else
                {
                    var textNode = fctx.CreateElement(ElementTag.Text, "AntListFooterText");
                    StyleResolver.SetNodeScope(arena, textNode, scopeId);
                    fctx.AttachChild(footer, textNode);
                    fdisp.Add(new ReactiveEffect(() =>
                    {
                        if (arena.IsAlive(textNode))
                        {
                            arena.SetText(textNode, _footerTextSignal.Value ?? string.Empty);
                        }
                    }, scheduler));
                }

                fdisp.Add(new ActionDisposable(() => FooterNode = NodeId.None));
            },
            scheduler: scheduler);
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _themeSubscription?.Dispose();
            _themeSubscription = AntComponentBase.BindStandaloneTheme(arena, RootNode, this, ActiveStyleSheet is not null);
            if (!EmptyNode.IsNone && arena.IsAlive(EmptyNode) && !_hasExplicitEmptyText)
            {
                arena.SetText(EmptyNode, AntConfigContext.GetLocale(arena, RootNode).EmptyDescription);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _themeSubscription?.Dispose();
        _themeSubscription = null;
        _mountedArena = null;
        HeaderNode = NodeId.None;
        ItemsContainerNode = NodeId.None;
        FooterNode = NodeId.None;
        EmptyNode = NodeId.None;
        _itemNodes?.Clear();
        _itemValueSignals?.Clear();
        _itemIndexSignals?.Clear();
        _itemNodes = null;
        _itemValueSignals = null;
        _itemIndexSignals = null;
        _itemsSignal = null;
        _collectionVersionSignal = null;
        _borderedSignal = null;
        _splitSignal = null;
        _sizeSignal = null;
        _emptyTextSignal = null;
        _headerTextSignal = null;
        _footerTextSignal = null;
        _slotVersionSignal = null;
        base.OnUnmounting();
    }

    private static bool IsEmptySequence(IEnumerable<TItem>? items)
    {
        if (items is null)
        {
            return true;
        }
        if (items is IReadOnlyCollection<TItem> roc)
        {
            return roc.Count == 0;
        }
        if (items is ICollection<TItem> col)
        {
            return col.Count == 0;
        }
        using var e = items.GetEnumerator();
        return !e.MoveNext();
    }
}
