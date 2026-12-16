using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntFlex"/>.</summary>
public static class AntFlexStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntFlex");
    public static readonly ushort ClassFlex = CssAtomRegistry.Intern("ant-flex");
    public static readonly ushort ClassVertical = CssAtomRegistry.Intern("ant-flex-vertical");
    public static readonly ushort ClassWrap = CssAtomRegistry.Intern("ant-flex-wrap");

    public static ResolvedStyleSheet Generate(in SpaceToken token)
    {
        _ = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);
        css.Rule(ClassFlex).FlexRow();
        css.Rule(ClassFlex, ClassVertical).FlexColumn();
        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Flex layout container supporting <see cref="Vertical"/>, <see cref="Wrap"/>,
/// <see cref="Justify"/>, <see cref="Align"/>, and preset or pixel <see cref="Gap"/>.
/// </summary>
public sealed class AntFlex : AntComponentBase
{
    private bool _vertical;
    private FlexWrap _wrap = FlexWrap.NoWrap;
    private JustifyContent _justify = JustifyContent.Start;
    private AlignItems _align = AlignItems.Stretch;
    private AntSpaceSize _gap = AntSpaceSize.FromPixels(0f);
    private AntSpaceSize? _rowGap;
    private AntSpaceSize? _columnGap;
    private float _flexGrow;
    private SpaceToken _activeToken;
    private bool _hasToken;

    /// <summary>Switches main axis to column (<c>flex-direction: column</c>) when <see langword="true"/>.</summary>
    public bool Vertical
    {
        get => _vertical;
        set { if (_vertical == value) return; _vertical = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Flex wrapping behavior (<c>NoWrap</c>, <c>Wrap</c>, or <c>WrapReverse</c>).</summary>
    public FlexWrap Wrap
    {
        get => _wrap;
        set { if (_wrap == value) return; _wrap = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Main-axis item distribution (<c>Start</c>, <c>Center</c>, <c>End</c>, <c>SpaceBetween</c>, <c>SpaceAround</c>, <c>SpaceEvenly</c>).</summary>
    public JustifyContent Justify
    {
        get => _justify;
        set { if (_justify == value) return; _justify = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Cross-axis item alignment (<c>Stretch</c>, <c>Start</c>, <c>Center</c>, <c>End</c>).</summary>
    public AlignItems Align
    {
        get => _align;
        set { if (_align == value) return; _align = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Gap between flex items (supports <see cref="AntSpaceSize.Small"/>/<see cref="AntSpaceSize.Middle"/>/<see cref="AntSpaceSize.Large"/> or pixel numbers).</summary>
    public AntSpaceSize Gap
    {
        get => _gap;
        set { if (_gap == value) return; _gap = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Optional vertical row-gap override.</summary>
    public AntSpaceSize? RowGap
    {
        get => _rowGap;
        set { if (_rowGap == value) return; _rowGap = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Optional horizontal column-gap override.</summary>
    public AntSpaceSize? ColumnGap
    {
        get => _columnGap;
        set { if (_columnGap == value) return; _columnGap = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Optional <c>flex-grow</c> factor when nested inside another flex container.</summary>
    public float FlexGrow
    {
        get => _flexGrow;
        set { if (_flexGrow == value) return; _flexGrow = MathF.Max(0f, value); SyncLayoutAndClasses(); }
    }

    /// <summary>Optional declarative child components mounted inside this flex container.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var node = ctx.CreateElement(ElementTag.Div, "ant-flex");
        StyleResolver.SetNodeScope(arena, node, AntFlexStyles.StyleKey.ScopeId);
        arena.ToggleClass(node, AntFlexStyles.ClassFlex, true);

        var token = GetEffectiveToken();
        ApplyClasses(arena, node);
        ApplyLayout(arena, node, in token);

        var childCtx = ctx.ForChildContainer();
        MountDeclarativeChildren(Children, ref childCtx, node, ref disposables);
        MountSlot(ref childCtx, node, ref disposables);

        BindConfigThemeIfPresent(arena, node, ref disposables);
        return node;
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Space ?? default;
        var token = SpaceToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntFlexStyles.StyleKey, in token, patch.GetHash(), AntFlexStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            ApplyLayout(arena, RootNode, in token);
        }
    }

    private SpaceToken GetEffectiveToken()
        => _hasToken ? _activeToken : SpaceToken.FromAlias(CurrentTheme.Alias);

    private void SyncLayoutAndClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        var token = GetEffectiveToken();
        ApplyClasses(MountedArena, RootNode);
        ApplyLayout(MountedArena, RootNode, in token);
        StyleResolver.ResolveNode(MountedArena, RootNode);
    }

    private void ApplyClasses(NodeArena arena, NodeId node)
    {
        arena.ToggleClass(node, AntFlexStyles.ClassVertical, _vertical);
        arena.ToggleClass(node, AntFlexStyles.ClassWrap, _wrap != FlexWrap.NoWrap);
    }

    private void ApplyLayout(NodeArena arena, NodeId node, in SpaceToken token)
    {
        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.HasFlexDirection = true;
        ext.FlexDirection = _vertical ? FlexDirection.Column : FlexDirection.Row;
        ext.FlexWrap = _wrap;
        ext.HasJustifyContent = true;
        ext.JustifyContent = _justify;
        ext.HasAlignItems = true;
        ext.AlignItems = _align;

        var rowGap = (_rowGap ?? _gap).Resolve(in token);
        var colGap = (_columnGap ?? _gap).Resolve(in token);
        ext.SetGap(rowGap, colGap);

        if (_flexGrow > 0f)
        {
            StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration { FlexGrow = _flexGrow });
        }
        else
        {
            StyleResolver.ClearInlineStyle(arena, node);
        }
    }
}
