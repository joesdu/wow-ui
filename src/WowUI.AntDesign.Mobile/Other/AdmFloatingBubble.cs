using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Allowed drag movement axes for <see cref="AdmFloatingBubble"/>.</summary>
public enum AdmFloatingBubbleAxis : byte
{
    /// <summary>Free 2D movement along both X and Y axes.</summary>
    XY = 0,

    /// <summary>Horizontal movement only.</summary>
    X = 1,

    /// <summary>Vertical movement only.</summary>
    Y = 2,

    /// <summary>Fixed position (dragging locked).</summary>
    Lock = 3
}

/// <summary>
/// Ant Design Mobile v5 FloatingBubble draggable floating action button with axis constraints and offset tracking.
/// </summary>
public sealed class AdmFloatingBubble : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmFloatingBubble"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmFloatingBubble");

    private float _offsetX;
    private Signal<float>? _offsetXSig;

    private float _offsetY;
    private Signal<float>? _offsetYSig;

    private AdmFloatingBubbleAxis _axis = AdmFloatingBubbleAxis.Y;
    private Signal<AdmFloatingBubbleAxis>? _axisSig;

    private float _size = 48f;
    private Signal<float>? _sizeSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Horizontal translation offset in logical pixels.</summary>
    public float OffsetX
    {
        get => _offsetXSig is not null ? _offsetXSig.Value : _offsetX;
        set
        {
            var safe = float.IsFinite(value) ? value : 0f;
            if (_offsetXSig is not null) _offsetXSig.Value = safe;
            _offsetX = safe;
        }
    }

    /// <summary>Vertical translation offset in logical pixels.</summary>
    public float OffsetY
    {
        get => _offsetYSig is not null ? _offsetYSig.Value : _offsetY;
        set
        {
            var safe = float.IsFinite(value) ? value : 0f;
            if (_offsetYSig is not null) _offsetYSig.Value = safe;
            _offsetY = safe;
        }
    }

    /// <summary>Permitted movement axis constraint (default <see cref="AdmFloatingBubbleAxis.Y"/>).</summary>
    public AdmFloatingBubbleAxis Axis
    {
        get => _axisSig is not null ? _axisSig.Value : _axis;
        set
        {
            if (_axisSig is not null) _axisSig.Value = value;
            _axis = value;
        }
    }

    /// <summary>Circular bubble diameter in logical pixels (default <c>48</c>).</summary>
    public float Size
    {
        get => _sizeSig is not null ? _sizeSig.Value : _size;
        set
        {
            var safe = float.IsFinite(value) && value > 0f ? value : 48f;
            if (_sizeSig is not null) _sizeSig.Value = safe;
            _size = safe;
        }
    }

    /// <summary>Raised when the bubble offset changes via <see cref="MoveTo"/>.</summary>
    public Action<(float X, float Y)>? OnOffsetChange { get; set; }

    /// <summary>Raised when the floating bubble is tapped.</summary>
    public Action? OnClick { get; set; }

    /// <summary>Moves the bubble to <c>(x, y)</c> honoring <see cref="Axis"/> and fires <see cref="OnOffsetChange"/>.</summary>
    public void MoveTo(float x, float y)
    {
        var nextX = OffsetX;
        var nextY = OffsetY;
        switch (Axis)
        {
            case AdmFloatingBubbleAxis.XY:
                nextX = float.IsFinite(x) ? x : nextX;
                nextY = float.IsFinite(y) ? y : nextY;
                break;
            case AdmFloatingBubbleAxis.X:
                nextX = float.IsFinite(x) ? x : nextX;
                break;
            case AdmFloatingBubbleAxis.Y:
                nextY = float.IsFinite(y) ? y : nextY;
                break;
            case AdmFloatingBubbleAxis.Lock:
                return;
        }

        if (MathF.Abs(nextX - OffsetX) < 0.0001f && MathF.Abs(nextY - OffsetY) < 0.0001f)
        {
            return;
        }

        OffsetX = nextX;
        OffsetY = nextY;
        OnOffsetChange?.Invoke((nextX, nextY));
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-floating-bubble")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Background(token.ColorPrimary)
           .BorderWidth(0f)
           .Color(token.ColorWhite)
           .BoxShadow(token.Alias.BoxShadowSecondary);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _offsetXSig = new Signal<float>(_offsetX, scheduler);
        _offsetYSig = new Signal<float>(_offsetY, scheduler);
        _axisSig = new Signal<AdmFloatingBubbleAxis>(_axis, scheduler);
        _sizeSig = new Signal<float>(_size, scheduler);

        var root = Ui.Button()
            .Class("adm-floating-bubble")
            .StyleWhen(s => s.Width(Size).Height(Size).BorderRadius(Size * 0.5f))
            .Transform(() => (OffsetX, OffsetY, 1f))
            .OnClick(() => OnClick?.Invoke())
            .Children(b =>
            {
                b.Slot(Ui.Component(() => new AdmIcon { Name = AdmIconName.MessageOutline, Size = 24f, Color = ColorRgba.FromHex("#FFFFFF") }));
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Button, defaultNameGetter: () => "FloatingBubble");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, rootNode);
            ext.Position = PositionType.Fixed;
            ext.InsetRight = LayoutLength.Px(20f);
            ext.InsetBottom = LayoutLength.Px(72f);
            ext.SetZIndex(990);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _offsetXSig = null;
        _offsetYSig = null;
        _axisSig = null;
        _sizeSig = null;
    }
}
