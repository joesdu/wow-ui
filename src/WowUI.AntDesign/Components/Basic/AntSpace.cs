using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Main-axis orientation of <see cref="AntSpace"/>.</summary>
public enum AntSpaceDirection : byte
{
    /// <summary>Lay out children horizontally in a row.</summary>
    Horizontal = 0,
    /// <summary>Lay out children vertically in a column.</summary>
    Vertical = 1
}

/// <summary>Gap sizing mode for <see cref="AntSpaceSize"/>.</summary>
public enum AntSpaceSizeKind : byte
{
    /// <summary>AntD Small preset (<c>SpaceToken.GapSmall</c>: 8px default / 4px compact).</summary>
    Small = 0,
    /// <summary>AntD Middle preset (<c>SpaceToken.GapMiddle</c>: 16px default / 12px compact).</summary>
    Middle = 1,
    /// <summary>AntD Large preset (<c>SpaceToken.GapLarge</c>: 24px default / 20px compact).</summary>
    Large = 2,
    /// <summary>Explicit pixel gap.</summary>
    Custom = 3
}

/// <summary>Cross-axis alignment for <see cref="AntSpace"/> items.</summary>
public enum AntSpaceAlign : byte
{
    /// <summary>Align items to the cross-start edge.</summary>
    Start = 0,
    /// <summary>Align items to the cross-end edge.</summary>
    End = 1,
    /// <summary>Center items along the cross axis.</summary>
    Center = 2,
    /// <summary>Stretch items to fill the cross axis.</summary>
    Stretch = 3
}

/// <summary>
/// Zero-boxing gap size value supporting AntD presets (<see cref="Small"/>, <see cref="Middle"/>, <see cref="Large"/>)
/// as well as arbitrary pixel values (<see cref="FromPixels"/>).
/// </summary>
public readonly record struct AntSpaceSize(AntSpaceSizeKind Kind, float CustomPx = 0f)
{
    /// <summary>AntD Small gap preset (8px in default theme, 4px in compact theme).</summary>
    public static readonly AntSpaceSize Small = new(AntSpaceSizeKind.Small, 0f);

    /// <summary>AntD Middle gap preset (16px in default theme, 12px in compact theme).</summary>
    public static readonly AntSpaceSize Middle = new(AntSpaceSizeKind.Middle, 0f);

    /// <summary>AntD Large gap preset (24px in default theme, 20px in compact theme).</summary>
    public static readonly AntSpaceSize Large = new(AntSpaceSizeKind.Large, 0f);

    /// <summary>Creates a custom pixel gap size.</summary>
    public static AntSpaceSize FromPixels(float pixels) => new(AntSpaceSizeKind.Custom, MathF.Max(0f, pixels));

    /// <summary>Alias for <see cref="FromPixels(float)"/>.</summary>
    public static AntSpaceSize Custom(float pixels) => FromPixels(pixels);

    public static implicit operator AntSpaceSize(float pixels) => FromPixels(pixels);
    public static implicit operator AntSpaceSize(int pixels) => FromPixels(pixels);

    /// <summary>Resolves this size into logical pixels against <paramref name="token"/>.</summary>
    public float Resolve(in SpaceToken token) => Kind switch
    {
        AntSpaceSizeKind.Small => token.GapSmall,
        AntSpaceSizeKind.Middle => token.GapMiddle,
        AntSpaceSizeKind.Large => token.GapLarge,
        _ => MathF.Max(0f, CustomPx)
    };
}

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntSpace"/>.</summary>
public static class AntSpaceStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntSpace");
    public static readonly ushort ClassSpace = CssAtomRegistry.Intern("ant-space");
    public static readonly ushort ClassHorizontal = CssAtomRegistry.Intern("ant-space-horizontal");
    public static readonly ushort ClassVertical = CssAtomRegistry.Intern("ant-space-vertical");
    public static readonly ushort ClassWrap = CssAtomRegistry.Intern("ant-space-wrap");

    public static ResolvedStyleSheet Generate(in SpaceToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);
        css.Rule(ClassSpace)
            .FlexRow()
            .AlignCenter()
            .Gap(t.GapSmall);
        css.Rule(ClassSpace, ClassVertical)
            .FlexColumn();
        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Space component spacing child items horizontally or vertically with preset
/// (<c>Small=8</c>, <c>Middle=16</c>, <c>Large=24</c>) or custom pixel gaps, wrapping, and cross-axis alignment.
/// </summary>
public sealed class AntSpace : AntComponentBase
{
    private AntSpaceDirection _direction = AntSpaceDirection.Horizontal;
    private AntSpaceSize _size = AntSpaceSize.Small;
    private AntSpaceSize? _rowSize;
    private bool _wrap;
    private AntSpaceAlign? _align;
    private SpaceToken _activeToken;
    private bool _hasToken;

    /// <summary>Main axis flow direction (default <see cref="AntSpaceDirection.Horizontal"/>).</summary>
    public AntSpaceDirection Direction
    {
        get => _direction;
        set { if (_direction == value) return; _direction = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Spacing gap between items (default <see cref="AntSpaceSize.Small"/> = 8px).</summary>
    public AntSpaceSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Optional vertical row gap when <see cref="Wrap"/> is enabled (defaults to <see cref="Size"/>).</summary>
    public AntSpaceSize? RowSize
    {
        get => _rowSize;
        set { if (_rowSize == value) return; _rowSize = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Allows items to wrap onto multiple lines when <see langword="true"/>.</summary>
    public bool Wrap
    {
        get => _wrap;
        set { if (_wrap == value) return; _wrap = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Cross-axis alignment override (defaults to <c>Center</c> for horizontal and <c>Stretch</c> for vertical).</summary>
    public AntSpaceAlign? Align
    {
        get => _align;
        set { if (_align == value) return; _align = value; SyncLayoutAndClasses(); }
    }

    /// <summary>Optional declarative child components mounted inside this space container.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Applies an explicit <see cref="SpaceToken"/> (e.g. from <see cref="SpaceTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in SpaceToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntSpaceStyles.StyleKey, in token, componentTokenHash, AntSpaceStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        ApplyLayout(arena, RootNode, in token);
        StyleResolver.ResolveTree(arena, RootNode);
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var node = ctx.CreateElement(ElementTag.Div, "ant-space");
        StyleResolver.SetNodeScope(arena, node, AntSpaceStyles.StyleKey.ScopeId);
        arena.ToggleClass(node, AntSpaceStyles.ClassSpace, true);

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

        var handle = cache.GetOrCreate(in theme, AntSpaceStyles.StyleKey, in token, patch.GetHash(), AntSpaceStyles.Generate);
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
        arena.ToggleClass(node, AntSpaceStyles.ClassHorizontal, _direction == AntSpaceDirection.Horizontal);
        arena.ToggleClass(node, AntSpaceStyles.ClassVertical, _direction == AntSpaceDirection.Vertical);
        arena.ToggleClass(node, AntSpaceStyles.ClassWrap, _wrap);
    }

    private void ApplyLayout(NodeArena arena, NodeId node, in SpaceToken token)
    {
        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.HasFlexDirection = true;
        ext.FlexDirection = _direction == AntSpaceDirection.Horizontal ? FlexDirection.Row : FlexDirection.Column;
        ext.FlexWrap = _wrap ? FlexWrap.Wrap : FlexWrap.NoWrap;

        ext.HasAlignItems = true;
        ext.AlignItems = ResolveAlignItems();

        var mainGap = _size.Resolve(in token);
        var crossGap = (_rowSize ?? _size).Resolve(in token);
        if (_direction == AntSpaceDirection.Horizontal)
        {
            ext.SetGap(rowGap: crossGap, columnGap: mainGap);
        }
        else
        {
            ext.SetGap(rowGap: mainGap, columnGap: crossGap);
        }
    }

    private AlignItems ResolveAlignItems()
    {
        if (_align is { } explicitAlign)
        {
            return explicitAlign switch
            {
                AntSpaceAlign.Start => AlignItems.Start,
                AntSpaceAlign.End => AlignItems.End,
                AntSpaceAlign.Center => AlignItems.Center,
                _ => AlignItems.Stretch
            };
        }

        return _direction == AntSpaceDirection.Horizontal ? AlignItems.Center : AlignItems.Stretch;
    }
}
