using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntFlex"/> backed by <c>AntFlex.wowui</c>.</summary>
public static class AntFlexStyles
{
    public static readonly ComponentStyleKey StyleKey = AntFlex.StyleKey;
    public static readonly ushort ClassFlex = CssAtomRegistry.Intern("ant-flex");
    public static readonly ushort ClassVertical = CssAtomRegistry.Intern("ant-flex-vertical");
    public static readonly ushort ClassWrap = CssAtomRegistry.Intern("ant-flex-wrap");

    public static ResolvedStyleSheet Generate(in SpaceToken token) => AntFlex.GenerateStyles(in token);
}

/// <summary>
/// Ant Design v5 Flex layout container (<c>AntFlex.wowui</c> + <c>AntFlex.wowui.cs</c>) supporting
/// <see cref="Vertical"/>, <see cref="Wrap"/>, <see cref="Justify"/>, <see cref="Align"/>, and preset or pixel <see cref="Gap"/>.
/// </summary>
public sealed partial class AntFlex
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

    public bool Vertical
    {
        get => _vertical;
        set { if (_vertical == value) return; _vertical = value; SyncLayoutAndClasses(); }
    }

    public FlexWrap Wrap
    {
        get => _wrap;
        set { if (_wrap == value) return; _wrap = value; SyncLayoutAndClasses(); }
    }

    public JustifyContent Justify
    {
        get => _justify;
        set { if (_justify == value) return; _justify = value; SyncLayoutAndClasses(); }
    }

    public AlignItems Align
    {
        get => _align;
        set { if (_align == value) return; _align = value; SyncLayoutAndClasses(); }
    }

    public AntSpaceSize Gap
    {
        get => _gap;
        set { if (_gap == value) return; _gap = value; SyncLayoutAndClasses(); }
    }

    public AntSpaceSize? RowGap
    {
        get => _rowGap;
        set { if (_rowGap == value) return; _rowGap = value; SyncLayoutAndClasses(); }
    }

    public AntSpaceSize? ColumnGap
    {
        get => _columnGap;
        set { if (_columnGap == value) return; _columnGap = value; SyncLayoutAndClasses(); }
    }

    public float FlexGrow
    {
        get => _flexGrow;
        set { if (_flexGrow == value) return; _flexGrow = MathF.Max(0f, value); SyncLayoutAndClasses(); }
    }

    public IReadOnlyList<WowComponent>? Children { get; set; }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var token = GetEffectiveToken();
        ApplyClasses(arena, rootNode);
        ApplyLayout(arena, rootNode, in token);

        var childCtx = ctx.ForChildContainer();
        MountDeclarativeChildren(Children, ref childCtx, rootNode, ref disposables);
        MountSlot(ref childCtx, rootNode, ref disposables);

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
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

        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());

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
