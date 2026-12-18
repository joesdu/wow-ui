using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Main-axis direction for <see cref="AdmSpace"/>.</summary>
public enum AdmSpaceDirection : byte
{
    /// <summary>Arrange children horizontally.</summary>
    Horizontal = 0,

    /// <summary>Arrange children vertically.</summary>
    Vertical = 1
}

/// <summary>Cross-axis alignment for <see cref="AdmSpace"/>.</summary>
public enum AdmSpaceAlign : byte
{
    /// <summary>Align to cross-start.</summary>
    Start = 0,

    /// <summary>Align to cross-end.</summary>
    End = 1,

    /// <summary>Center along cross axis.</summary>
    Center = 2,

    /// <summary>Stretch across cross axis.</summary>
    Stretch = 3
}

/// <summary>Main-axis distribution for <see cref="AdmSpace"/>.</summary>
public enum AdmSpaceJustify : byte
{
    /// <summary>Pack toward main-start.</summary>
    Start = 0,

    /// <summary>Pack toward main-end.</summary>
    End = 1,

    /// <summary>Center along main axis.</summary>
    Center = 2,

    /// <summary>Distribute with space between items.</summary>
    Between = 3,

    /// <summary>Distribute with space around items.</summary>
    Around = 4,

    /// <summary>Distribute evenly across container.</summary>
    Evenly = 5
}

/// <summary>
/// Ant Design Mobile v5 Space flex spacing container supporting direction, wrapping,
/// cross/main alignment, block width, and reactive gap sizing.
/// </summary>
public sealed class AdmSpace : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSpace"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSpace");

    private AdmSpaceDirection _direction = AdmSpaceDirection.Horizontal;
    private Signal<AdmSpaceDirection>? _directionSig;

    private bool _wrap;
    private Signal<bool>? _wrapSig;

    private AdmSpaceAlign _align = AdmSpaceAlign.Start;
    private Signal<AdmSpaceAlign>? _alignSig;

    private AdmSpaceJustify _justify = AdmSpaceJustify.Start;
    private Signal<AdmSpaceJustify>? _justifySig;

    private bool _block;
    private Signal<bool>? _blockSig;

    private float _gap = 8f;
    private Signal<float>? _gapSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Horizontal or vertical arrangement direction.</summary>
    public AdmSpaceDirection Direction
    {
        get => _directionSig is not null ? _directionSig.Value : _direction;
        set
        {
            if (_directionSig is not null) _directionSig.Value = value;
            _direction = value;
        }
    }

    /// <summary>When true, children wrap onto additional lines.</summary>
    public bool Wrap
    {
        get => _wrapSig is not null ? _wrapSig.Value : _wrap;
        set
        {
            if (_wrapSig is not null) _wrapSig.Value = value;
            _wrap = value;
        }
    }

    /// <summary>Cross-axis alignment of children.</summary>
    public AdmSpaceAlign Align
    {
        get => _alignSig is not null ? _alignSig.Value : _align;
        set
        {
            if (_alignSig is not null) _alignSig.Value = value;
            _align = value;
        }
    }

    /// <summary>Main-axis justification of children.</summary>
    public AdmSpaceJustify Justify
    {
        get => _justifySig is not null ? _justifySig.Value : _justify;
        set
        {
            if (_justifySig is not null) _justifySig.Value = value;
            _justify = value;
        }
    }

    /// <summary>When true, stretches to 100% container width.</summary>
    public bool Block
    {
        get => _blockSig is not null ? _blockSig.Value : _block;
        set
        {
            if (_blockSig is not null) _blockSig.Value = value;
            _block = value;
        }
    }

    /// <summary>Spacing gap between children in logical pixels (default <c>8</c>).</summary>
    public float Gap
    {
        get => _gapSig is not null ? _gapSig.Value : _gap;
        set
        {
            var safe = float.IsFinite(value) && value >= 0f ? value : 0f;
            if (_gapSig is not null) _gapSig.Value = safe;
            _gap = safe;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-space")
           .FlexRow();
        css.Rule(".adm-space-block")
           .Width(CssLength.Percent(100f));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _directionSig = new Signal<AdmSpaceDirection>(_direction, scheduler);
        _wrapSig = new Signal<bool>(_wrap, scheduler);
        _alignSig = new Signal<AdmSpaceAlign>(_align, scheduler);
        _justifySig = new Signal<AdmSpaceJustify>(_justify, scheduler);
        _blockSig = new Signal<bool>(_block, scheduler);
        _gapSig = new Signal<float>(_gap, scheduler);

        var root = Ui.Div("adm-space", b =>
        {
            b.Slot();
        })
        .ClassWhen("adm-space-block", () => Block)
        .StyleWhen(s =>
        {
            if (Direction == AdmSpaceDirection.Horizontal) s.FlexRow();
            else s.FlexColumn();
            s.Gap(Gap);
            if (Block) s.Width(CssLength.Percent(100f));
        });

        return ConfigureRoot(root);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Direction;
            _ = Wrap;
            _ = Align;
            _ = Justify;
            _ = Gap;
            if (arena.IsAlive(rootNode))
            {
                ApplySpaceLayout(arena, rootNode);
            }
        }, ReactiveScheduler.Current));
    }

    private void ApplySpaceLayout(NodeArena arena, NodeId node)
    {
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.HasFlexDirection = true;
        ext.FlexDirection = Direction == AdmSpaceDirection.Horizontal ? FlexDirection.Row : FlexDirection.Column;
        ext.FlexWrap = Wrap ? FlexWrap.Wrap : FlexWrap.NoWrap;
        ext.HasAlignItems = true;
        ext.AlignItems = Align switch
        {
            AdmSpaceAlign.Start => AlignItems.Start,
            AdmSpaceAlign.End => AlignItems.End,
            AdmSpaceAlign.Center => AlignItems.Center,
            _ => AlignItems.Stretch
        };
        ext.HasJustifyContent = true;
        ext.JustifyContent = Justify switch
        {
            AdmSpaceJustify.Center => JustifyContent.Center,
            AdmSpaceJustify.End => JustifyContent.End,
            AdmSpaceJustify.Between => JustifyContent.SpaceBetween,
            AdmSpaceJustify.Around => JustifyContent.SpaceAround,
            AdmSpaceJustify.Evenly => JustifyContent.SpaceEvenly,
            _ => JustifyContent.Start
        };
        ext.SetGap(MathF.Max(0f, Gap));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _directionSig = null;
        _wrapSig = null;
        _alignSig = null;
        _justifySig = null;
        _blockSig = null;
        _gapSig = null;
    }
}
