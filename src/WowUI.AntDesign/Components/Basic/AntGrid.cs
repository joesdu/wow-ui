using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>CSS-in-C# stylesheet factory for Ant Design 24-column Grid (<see cref="AntRow"/> and <see cref="AntCol"/>).</summary>
public static class AntGridStyles
{
    /// <summary>Standard Ant Design grid column count (24 columns).</summary>
    public const int TotalColumns = 24;

    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntGrid");
    public static readonly ushort ClassRow = CssAtomRegistry.Intern("ant-row");
    public static readonly ushort ClassCol = CssAtomRegistry.Intern("ant-col");
    public static readonly ushort ClassColInner = CssAtomRegistry.Intern("ant-col-inner");

    public static ResolvedStyleSheet Generate(in AliasToken token)
    {
        _ = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);
        css.Rule(ClassRow).FlexRow();
        css.Rule(ClassCol).FlexRow();
        css.Rule(ClassColInner).FlexColumn();
        return css.Build();
    }
}

/// <summary>Per-arena gutter table allowing <see cref="AntCol"/> instances to auto-inherit horizontal gutter from their parent <see cref="AntRow"/>.</summary>
internal static class AntRowGutterRegistry
{
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<uint, float>> Tables = new();

    public static void Set(NodeArena arena, NodeId rowNode, float gutterHorizontal)
    {
        var map = Tables.GetOrCreateValue(arena);
        map[rowNode.RawValue] = gutterHorizontal;
    }

    public static bool TryGet(NodeArena arena, NodeId rowNode, out float gutterHorizontal)
    {
        if (Tables.TryGetValue(arena, out var map) && map.TryGetValue(rowNode.RawValue, out gutterHorizontal))
        {
            return true;
        }
        gutterHorizontal = 0f;
        return false;
    }

    public static void Remove(NodeArena arena, NodeId rowNode)
    {
        if (Tables.TryGetValue(arena, out var map))
        {
            map.Remove(rowNode.RawValue);
        }
    }
}

/// <summary>
/// Ant Design v5 24-column Grid Row container (<c>Row</c>) supporting horizontal and vertical <see cref="Gutter"/>,
/// <see cref="Wrap"/>, <see cref="Justify"/>, and <see cref="Align"/>.
/// </summary>
public sealed partial class AntRow
{
    private float _gutterHorizontal;
    private float _gutterVertical;
    private bool _wrap = true;
    private JustifyContent _justify = JustifyContent.Start;
    private AlignItems _align = AlignItems.Stretch;

    /// <summary>Horizontal spacing between columns in logical pixels (distributed symmetrically as <c>gutter/2</c> column padding).</summary>
    public float GutterHorizontal
    {
        get => _gutterHorizontal;
        set
        {
            var next = MathF.Max(0f, value);
            if (_gutterHorizontal == next) return;
            _gutterHorizontal = next;
            SyncLayoutAndPropagateGutter();
        }
    }

    /// <summary>Vertical spacing between wrapped grid rows in logical pixels (<c>row-gap</c>).</summary>
    public float GutterVertical
    {
        get => _gutterVertical;
        set
        {
            var next = MathF.Max(0f, value);
            if (_gutterVertical == next) return;
            _gutterVertical = next;
            SyncLayoutAndPropagateGutter();
        }
    }

    /// <summary>Convenience tuple setting both <see cref="GutterHorizontal"/> and <see cref="GutterVertical"/>.</summary>
    public (float Horizontal, float Vertical) Gutter
    {
        get => (_gutterHorizontal, _gutterVertical);
        set
        {
            var nextH = MathF.Max(0f, value.Horizontal);
            var nextV = MathF.Max(0f, value.Vertical);
            if (_gutterHorizontal == nextH && _gutterVertical == nextV) return;
            _gutterHorizontal = nextH;
            _gutterVertical = nextV;
            SyncLayoutAndPropagateGutter();
        }
    }

    /// <summary>Allows columns exceeding 24 total span to wrap onto subsequent rows (default <see langword="true"/>).</summary>
    public bool Wrap
    {
        get => _wrap;
        set { if (_wrap == value) return; _wrap = value; SyncLayoutAndPropagateGutter(); }
    }

    /// <summary>Horizontal distribution of columns within the row.</summary>
    public JustifyContent Justify
    {
        get => _justify;
        set { if (_justify == value) return; _justify = value; SyncLayoutAndPropagateGutter(); }
    }

    /// <summary>Vertical cross-axis alignment of columns within each wrapped line.</summary>
    public AlignItems Align
    {
        get => _align;
        set { if (_align == value) return; _align = value; SyncLayoutAndPropagateGutter(); }
    }

    /// <summary>Optional declarative child components (typically <see cref="AntCol"/> instances).</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Mounts an <see cref="AntCol"/> child inside this row and propagates <see cref="GutterHorizontal"/>.</summary>
    public AntCol MountCol(AntCol col, NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(col);
        ArgumentNullException.ThrowIfNull(arena);
        col.SetInheritedGutter(_gutterHorizontal);
        return MountChild(col, arena, RootNode);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var node = rootNode;
        var arena = ctx.Arena;
        AntRowGutterRegistry.Set(arena, node, _gutterHorizontal);
        ApplyLayout(arena, node);

        if (Children is not null)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                if (Children[i] is AntCol col)
                {
                    col.SetInheritedGutter(_gutterHorizontal);
                }
            }
        }

        var childCtx = ctx.ForChildContainer();
        MountDeclarativeChildren(Children, ref childCtx, node, ref disposables);
        MountSlot(ref childCtx, node, ref disposables);

        BindConfigThemeIfPresent(arena, node, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        var handle = cache.GetOrCreate(in theme, AntGridStyles.StyleKey, in alias, 0u, AntGridStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    protected override void OnUnmounting()
    {
        if (MountedArena is not null && !RootNode.IsNone)
        {
            AntRowGutterRegistry.Remove(MountedArena, RootNode);
        }
        base.OnUnmounting();
    }

    private void SyncLayoutAndPropagateGutter()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        AntRowGutterRegistry.Set(MountedArena, RootNode, _gutterHorizontal);
        ApplyLayout(MountedArena, RootNode);

        if (Children is not null)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                if (Children[i] is AntCol col) col.SetInheritedGutter(_gutterHorizontal);
            }
        }
        var owned = MountedChildren;
        for (var i = 0; i < owned.Count; i++)
        {
            if (owned[i] is AntCol col) col.SetInheritedGutter(_gutterHorizontal);
        }
    }

    private void ApplyLayout(NodeArena arena, NodeId node)
    {
        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.HasFlexDirection = true;
        ext.FlexDirection = FlexDirection.Row;
        ext.FlexWrap = _wrap ? FlexWrap.Wrap : FlexWrap.NoWrap;
        ext.HasJustifyContent = true;
        ext.JustifyContent = _justify;
        ext.HasAlignItems = true;
        ext.AlignItems = _align;
        ext.HasRowGap = true;
        ext.RowGap = _gutterVertical;
        ext.HasColumnGap = true;
        ext.ColumnGap = 0f;

        if (_gutterHorizontal > 0f)
        {
            var half = _gutterHorizontal * 0.5f;
            ext.Width = LayoutLength.Auto;
            StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration
            {
                Margin = new EdgeInsets(0f, -half, 0f, -half)
            });
        }
        else
        {
            ext.Width = LayoutLength.Percent(100f);
            StyleResolver.ClearInlineStyle(arena, node);
        }
    }
}

/// <summary>
/// Ant Design v5 24-column Grid Column (<c>Col</c>) supporting exact percentage widths via
/// <see cref="LayoutStyleTable"/> for <see cref="Span"/> (1..24), <see cref="Offset"/>,
/// <see cref="Order"/>, <see cref="Push"/>, <see cref="Pull"/>, and symmetric horizontal gutter padding.
/// </summary>
public sealed partial class AntCol
{
    private int _span = AntGridStyles.TotalColumns;
    private int _offset;
    private int _order;
    private int _push;
    private int _pull;
    private float _flexGrow;
    private float? _explicitGutterHorizontal;
    private float _inheritedGutterHorizontal;
    private NodeId _offsetSpacerNode = NodeId.None;
    private NodeId _contentNode = NodeId.None;

    /// <summary>Number of 24-grid columns to span (<c>0..24</c>, default <c>24</c>).</summary>
    public int Span
    {
        get => _span;
        set
        {
            var clamped = Math.Clamp(value, 0, AntGridStyles.TotalColumns);
            if (_span == clamped) return;
            _span = clamped;
            SyncLayout();
        }
    }

    /// <summary>Number of grid columns to offset from the left (<c>0..23</c>).</summary>
    public int Offset
    {
        get => _offset;
        set
        {
            var clamped = Math.Clamp(value, 0, AntGridStyles.TotalColumns - 1);
            if (_offset == clamped) return;
            _offset = clamped;
            SyncLayout();
        }
    }

    /// <summary>Flex visual ordering key (<c>order</c>).</summary>
    public int Order
    {
        get => _order;
        set { if (_order == value) return; _order = value; SyncLayout(); }
    }

    /// <summary>Relative rightward column shift (<c>position: relative; left: push/24</c>).</summary>
    public int Push
    {
        get => _push;
        set
        {
            var clamped = Math.Clamp(value, 0, AntGridStyles.TotalColumns);
            if (_push == clamped) return;
            _push = clamped;
            SyncLayout();
        }
    }

    /// <summary>Relative leftward column shift (<c>position: relative; right: pull/24</c>).</summary>
    public int Pull
    {
        get => _pull;
        set
        {
            var clamped = Math.Clamp(value, 0, AntGridStyles.TotalColumns);
            if (_pull == clamped) return;
            _pull = clamped;
            SyncLayout();
        }
    }

    /// <summary>Optional <c>flex-grow</c> used when <see cref="Span"/> is <c>0</c> for auto-fill columns.</summary>
    public float FlexGrow
    {
        get => _flexGrow;
        set { if (_flexGrow == value) return; _flexGrow = MathF.Max(0f, value); SyncLayout(); }
    }

    /// <summary>Optional explicit horizontal gutter override; when <see langword="null"/>, auto-inherits from parent <see cref="AntRow"/>.</summary>
    public float? GutterHorizontal
    {
        get => _explicitGutterHorizontal;
        set
        {
            var next = value.HasValue ? MathF.Max(0f, value.Value) : (float?)null;
            if (_explicitGutterHorizontal == next) return;
            _explicitGutterHorizontal = next;
            SyncLayout();
        }
    }

    /// <summary>Inner content container node holding this column's exact <c>Span/24</c> box and gutter padding.</summary>
    public NodeId ContentNode => _contentNode;

    /// <summary>Optional declarative child components mounted inside <see cref="ContentNode"/>.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    internal void SetInheritedGutter(float gutterHorizontal)
    {
        var next = MathF.Max(0f, gutterHorizontal);
        if (_inheritedGutterHorizontal == next) return;
        _inheritedGutterHorizontal = next;
        SyncLayout();
    }

    /// <summary>Optional responsive span overrides matching Ant Design breakpoints (Xs/Sm/Md/Lg/Xl/Xxl).</summary>
    public int? Xs { get; set; }
    public int? Sm { get; set; }
    public int? Md { get; set; }
    public int? Lg { get; set; }
    public int? Xl { get; set; }
    public int? Xxl { get; set; }

    /// <summary>Applies the matching responsive breakpoint span for <paramref name="viewportWidth"/> if configured.</summary>
    public void ApplyResponsiveBreakpoint(float viewportWidth)
    {
        int? matched = viewportWidth switch
        {
            >= 1600f => Xxl ?? Xl ?? Lg ?? Md ?? Sm ?? Xs,
            >= 1200f => Xl ?? Lg ?? Md ?? Sm ?? Xs,
            >= 992f => Lg ?? Md ?? Sm ?? Xs,
            >= 768f => Md ?? Sm ?? Xs,
            >= 576f => Sm ?? Xs,
            _ => Xs
        };
        if (matched.HasValue) Span = matched.Value;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var outerNode = rootNode;
        var arena = ctx.Arena;
        _offsetSpacerNode = ctx.CreateElement(ElementTag.Div, "ant-col-offset");
        StyleResolver.SetNodeScope(arena, _offsetSpacerNode, AntGridStyles.StyleKey.ScopeId);
        arena.AppendChild(outerNode, _offsetSpacerNode);

        _contentNode = ctx.CreateElement(ElementTag.Div, "ant-col-inner");
        StyleResolver.SetNodeScope(arena, _contentNode, AntGridStyles.StyleKey.ScopeId);
        arena.ToggleClass(_contentNode, AntGridStyles.ClassColInner, true);
        arena.AppendChild(outerNode, _contentNode);

        ApplyLayout(arena, outerNode);

        var childCtx = ctx.ForChildContainer();
        MountDeclarativeChildren(Children, ref childCtx, _contentNode, ref disposables);
        MountSlot(ref childCtx, _contentNode, ref disposables);

        BindConfigThemeIfPresent(arena, outerNode, ref disposables);
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        // Auto-inherit horizontal gutter when mounted directly under an AntRow via col.Mount(arena, row.RootNode).
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var parent = arena.GetTopology(RootNode).Parent;
            if (!parent.IsNone && AntRowGutterRegistry.TryGet(arena, parent, out var parentGutter))
            {
                if (_inheritedGutterHorizontal != parentGutter)
                {
                    _inheritedGutterHorizontal = parentGutter;
                    ApplyLayout(arena, RootNode);
                }
            }
        }
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        var handle = cache.GetOrCreate(in theme, AntGridStyles.StyleKey, in alias, 0u, AntGridStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    protected override void OnUnmounting()
    {
        _offsetSpacerNode = NodeId.None;
        _contentNode = NodeId.None;
        base.OnUnmounting();
    }

    private void SyncLayout()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyLayout(MountedArena, RootNode);
    }

    private void ApplyLayout(NodeArena arena, NodeId outerNode)
    {
        var table = LayoutStyleTable.For(arena);
        var gutterH = _explicitGutterHorizontal ?? _inheritedGutterHorizontal;
        var halfGutter = gutterH * 0.5f;

        ref var outerExt = ref table.GetMut(arena, outerNode);
        outerExt.HasFlexDirection = true;
        outerExt.FlexDirection = FlexDirection.Row;
        outerExt.FlexWrap = FlexWrap.NoWrap;
        outerExt.HasAlignItems = true;
        outerExt.AlignItems = AlignItems.Stretch;
        outerExt.Order = _order;

        ref var spacerExt = ref table.GetMut(arena, _offsetSpacerNode);
        ref var contentExt = ref table.GetMut(arena, _contentNode);
        contentExt.HasFlexDirection = true;
        contentExt.FlexDirection = FlexDirection.Column;

        if (_span > 0)
        {
            var totalCols = _span + _offset;
            var outerPercent = totalCols * 100f / AntGridStyles.TotalColumns;
            outerExt.Width = LayoutLength.Percent(outerPercent);
            outerExt.HasFlexShrink = true;
            outerExt.FlexShrink = 0f;

            if (_offset > 0)
            {
                var offsetShare = _offset * 100f / totalCols;
                var spanShare = _span * 100f / totalCols;
                spacerExt.Width = LayoutLength.Percent(offsetShare);
                spacerExt.HasFlexShrink = true;
                spacerExt.FlexShrink = 0f;

                contentExt.Width = LayoutLength.Percent(spanShare);
                contentExt.HasFlexShrink = true;
                contentExt.FlexShrink = 0f;
            }
            else
            {
                spacerExt.Width = LayoutLength.Px(0f);
                spacerExt.HasFlexShrink = true;
                spacerExt.FlexShrink = 0f;

                contentExt.Width = LayoutLength.Percent(100f);
                contentExt.HasFlexShrink = true;
                contentExt.FlexShrink = 0f;
            }

            StyleResolver.ClearInlineStyle(arena, outerNode);
        }
        else if (_flexGrow > 0f)
        {
            outerExt.Width = LayoutLength.Auto;
            outerExt.HasFlexShrink = false;
            spacerExt.Width = LayoutLength.Px(0f);
            contentExt.Width = LayoutLength.Percent(100f);
            StyleResolver.SetInlineStyle(arena, outerNode, new StyleDeclaration { FlexGrow = _flexGrow });
        }
        else
        {
            outerExt.Width = LayoutLength.Px(0f);
            outerExt.HasFlexShrink = true;
            outerExt.FlexShrink = 0f;
            spacerExt.Width = LayoutLength.Px(0f);
            contentExt.Width = LayoutLength.Px(0f);
            StyleResolver.ClearInlineStyle(arena, outerNode);
        }

        // Push / Pull relative offsets on outerNode (whose containing block is AntRow) so percentage shifts match the 24-col grid
        if (_push > 0 || _pull > 0)
        {
            outerExt.Position = PositionType.Relative;
            outerExt.InsetLeft = _push > 0 ? LayoutLength.Percent(_push * 100f / AntGridStyles.TotalColumns) : LayoutLength.Auto;
            outerExt.InsetRight = _pull > 0 ? LayoutLength.Percent(_pull * 100f / AntGridStyles.TotalColumns) : LayoutLength.Auto;
        }
        else
        {
            outerExt.Position = PositionType.Static;
            outerExt.InsetLeft = LayoutLength.Auto;
            outerExt.InsetRight = LayoutLength.Auto;
        }

        if (halfGutter > 0f)
        {
            StyleResolver.SetInlineStyle(arena, _contentNode, new StyleDeclaration
            {
                Padding = EdgeInsets.Symmetric(0f, halfGutter)
            });
        }
        else
        {
            StyleResolver.ClearInlineStyle(arena, _contentNode);
        }
    }
}
