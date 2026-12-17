using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Main-axis orientation of <see cref="AntSpace"/>.</summary>
public enum AntSpaceDirection : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>Gap sizing mode for <see cref="AntSpaceSize"/>.</summary>
public enum AntSpaceSizeKind : byte
{
    Small = 0,
    Middle = 1,
    Large = 2,
    Custom = 3
}

/// <summary>Cross-axis alignment for <see cref="AntSpace"/> items.</summary>
public enum AntSpaceAlign : byte
{
    Start = 0,
    End = 1,
    Center = 2,
    Stretch = 3
}

/// <summary>Zero-boxing gap size value supporting AntD presets or pixel values.</summary>
public readonly record struct AntSpaceSize(AntSpaceSizeKind Kind, float CustomPx = 0f)
{
    public static readonly AntSpaceSize Small = new(AntSpaceSizeKind.Small, 0f);
    public static readonly AntSpaceSize Middle = new(AntSpaceSizeKind.Middle, 0f);
    public static readonly AntSpaceSize Large = new(AntSpaceSizeKind.Large, 0f);

    public static AntSpaceSize FromPixels(float pixels) => new(AntSpaceSizeKind.Custom, MathF.Max(0f, pixels));
    public static AntSpaceSize Custom(float pixels) => FromPixels(pixels);

    public static implicit operator AntSpaceSize(float pixels) => FromPixels(pixels);
    public static implicit operator AntSpaceSize(int pixels) => FromPixels(pixels);

    public float Resolve(in SpaceToken token) => Kind switch
    {
        AntSpaceSizeKind.Small => token.GapSmall,
        AntSpaceSizeKind.Middle => token.GapMiddle,
        AntSpaceSizeKind.Large => token.GapLarge,
        _ => MathF.Max(0f, CustomPx)
    };
}

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntSpace"/> backed by <c>AntSpace.wowui</c>.</summary>
public static class AntSpaceStyles
{
    public static readonly ComponentStyleKey StyleKey = AntSpace.StyleKey;
    public static readonly ushort ClassSpace = CssAtomRegistry.Intern("ant-space");
    public static readonly ushort ClassHorizontal = CssAtomRegistry.Intern("ant-space-horizontal");
    public static readonly ushort ClassVertical = CssAtomRegistry.Intern("ant-space-vertical");
    public static readonly ushort ClassWrap = CssAtomRegistry.Intern("ant-space-wrap");

    public static ResolvedStyleSheet Generate(in SpaceToken token) => AntSpace.GenerateStyles(in token);
}

/// <summary>Ant Design v5 Space component (<c>AntSpace.wowui</c> + <c>AntSpace.wowui.cs</c>).</summary>
public sealed partial class AntSpace
{
    private AntSpaceDirection _direction = AntSpaceDirection.Horizontal;
    private AntSpaceSize _size = AntSpaceSize.Small;
    private AntSpaceSize? _rowSize;
    private bool _wrap;
    private AntSpaceAlign? _align;
    private SpaceToken _activeToken;
    private bool _hasToken;

    public AntSpaceDirection Direction
    {
        get => _direction;
        set { if (_direction == value) return; _direction = value; SyncLayoutAndClasses(); }
    }

    public AntSpaceSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncLayoutAndClasses(); }
    }

    public AntSpaceSize? RowSize
    {
        get => _rowSize;
        set { if (_rowSize == value) return; _rowSize = value; SyncLayoutAndClasses(); }
    }

    public bool Wrap
    {
        get => _wrap;
        set { if (_wrap == value) return; _wrap = value; SyncLayoutAndClasses(); }
    }

    public AntSpaceAlign? Align
    {
        get => _align;
        set { if (_align == value) return; _align = value; SyncLayoutAndClasses(); }
    }

    public IReadOnlyList<WowComponent>? Children { get; set; }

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

        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, componentTokenHash);
        ApplyLayout(arena, RootNode, in token);
        StyleResolver.ResolveTree(arena, RootNode);
    }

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
