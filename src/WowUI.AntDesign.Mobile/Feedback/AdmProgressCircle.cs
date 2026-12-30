using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 ProgressCircle native GPU vector ring rendered via <see cref="VectorPath.CreateCircleArc"/>
/// and <see cref="VectorPathTable"/> with zero polygon faceting and centered content slot.
/// </summary>
public sealed class AdmProgressCircle : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmProgressCircle"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmProgressCircle");

    private const float ViewBox = 100f;

    private float _percent;
    private Signal<float>? _percentSig;

    private float _size = 60f;
    private Signal<float>? _sizeSig;

    private float _trackWidth = 4f;
    private Signal<float>? _trackWidthSig;

    private ColorRgba? _fillColor;
    private Signal<ColorRgba?>? _fillColorSig;

    private ColorRgba? _trackColor;
    private Signal<ColorRgba?>? _trackColorSig;

    private readonly NodeRef _ringRef = new();
    private readonly NodeRef _centerRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Completion percentage in <c>[0, 100]</c>.</summary>
    public float Percent
    {
        get => _percentSig is not null ? _percentSig.Value : _percent;
        set
        {
            var clamped = float.IsFinite(value) ? Math.Clamp(value, 0f, 100f) : 0f;
            if (_percentSig is not null) _percentSig.Value = clamped;
            _percent = clamped;
        }
    }

    /// <summary>Outer diameter in logical pixels (default <c>60</c>).</summary>
    public float Size
    {
        get => _sizeSig is not null ? _sizeSig.Value : _size;
        set
        {
            var safe = float.IsFinite(value) && value > 0f ? value : 60f;
            if (_sizeSig is not null) _sizeSig.Value = safe;
            _size = safe;
        }
    }

    /// <summary>Stroke thickness in logical pixels (default <c>4</c>).</summary>
    public float TrackWidth
    {
        get => _trackWidthSig is not null ? _trackWidthSig.Value : _trackWidth;
        set
        {
            var safe = float.IsFinite(value) && value > 0f ? value : 4f;
            if (_trackWidthSig is not null) _trackWidthSig.Value = safe;
            _trackWidth = safe;
        }
    }

    /// <summary>Optional custom active arc color overriding <see cref="AdmThemeToken.ColorPrimary"/>.</summary>
    public ColorRgba? FillColor
    {
        get => _fillColorSig is not null ? _fillColorSig.Value : _fillColor;
        set
        {
            if (_fillColorSig is not null) _fillColorSig.Value = value;
            _fillColor = value;
        }
    }

    /// <summary>Optional custom background track ring color overriding <see cref="AdmThemeToken.ColorBorder"/>.</summary>
    public ColorRgba? TrackColor
    {
        get => _trackColorSig is not null ? _trackColorSig.Value : _trackColor;
        set
        {
            if (_trackColorSig is not null) _trackColorSig.Value = value;
            _trackColor = value;
        }
    }

    /// <summary>Builds the GPU <see cref="NodeVectorPathSpec"/> (background ring + cubic-Bezier progress arc) for current settings.</summary>
    public NodeVectorPathSpec BuildVectorSpec(in AdmThemeToken token)
    {
        var size = MathF.Max(1f, Size);
        var strokeInViewBox = Math.Clamp((TrackWidth / size) * ViewBox, 1f, 30f);
        var radius = MathF.Max(1f, (ViewBox - strokeInViewBox) * 0.5f);
        var trackColor = TrackColor ?? token.ColorBorder;
        var fillColor = FillColor ?? token.ColorPrimary;

        var trackPath = VectorPath.CreateCircleArc(50f, 50f, radius, -90f, 360f);
        var trackLayer = VectorPathLayer.Stroked(
            trackPath,
            ViewBox,
            trackColor.Packed,
            strokeInViewBox,
            VectorStrokeCap.Round,
            VectorStrokeJoin.Round);

        var sweep = Math.Clamp(Percent, 0f, 100f) * 3.6f;
        if (sweep < 0.01f)
        {
            return new NodeVectorPathSpec(trackLayer);
        }

        var arcPath = VectorPath.CreateCircleArc(50f, 50f, radius, -90f, sweep);
        var arcLayer = VectorPathLayer.Stroked(
            arcPath,
            ViewBox,
            fillColor.Packed,
            strokeInViewBox,
            VectorStrokeCap.Round,
            VectorStrokeJoin.Round);

        return new NodeVectorPathSpec(trackLayer, arcLayer);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-progress-circle")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter();

        css.Rule(".adm-progress-circle-center")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Color(token.ColorText)
           .FontSize(token.FontSizeSM);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _percentSig = new Signal<float>(Math.Clamp(_percent, 0f, 100f), scheduler);
        _sizeSig = new Signal<float>(_size, scheduler);
        _trackWidthSig = new Signal<float>(_trackWidth, scheduler);
        _fillColorSig = new Signal<ColorRgba?>(_fillColor, scheduler);
        _trackColorSig = new Signal<ColorRgba?>(_trackColor, scheduler);

        var root = Ui.Div("adm-progress-circle", b =>
        {
            b.Element(ElementTag.Path, "AdmProgressCircleArc")
             .Ref(_ringRef)
             .StyleWhen(s => s.Width(Size).Height(Size));

            b.Div("adm-progress-circle-center", center =>
            {
                center.Slot(Ui.Text(() => string.Create(CultureInfo.InvariantCulture, $"{Percent:0}%")));
            }).Ref(_centerRef);
        })
        .StyleWhen(s => s.Width(Size).Height(Size));

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Text,
            defaultNameGetter: () => "ProgressCircle",
            valueGetter: () => string.Create(CultureInfo.InvariantCulture, $"{Percent:0}%"));
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            LayoutStyleTable.Edit(arena, rootNode).Position = PositionType.Relative;
        }

        var center = _centerRef.Current;
        if (!center.IsNone && arena.IsAlive(center))
        {
            ref var cExt = ref LayoutStyleTable.Edit(arena, center);
            cExt.Position = PositionType.Absolute;
            cExt.SetInset(LayoutLength.Px(0f));
        }

        var ring = _ringRef.Current;
        if (ring.IsNone || !arena.IsAlive(ring))
        {
            return;
        }

        var cfg = ResolvedConfig;
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(ring))
            {
                VectorPathTable.TryGetFor(arena)?.Clear(arena, ring);
            }
        }));

        var scheduler = ReactiveScheduler.Current;
        var sameThemeScheduler = ReferenceEquals(cfg.ThemeSignal.Scheduler, scheduler);
        if (!sameThemeScheduler && cfg.ThemeSignal.Scheduler.CheckAccess())
        {
            disposables.Add(new ReactiveEffect(() =>
            {
                var nextTheme = cfg.ThemeSignal.Value;
                var nextPatch = cfg.TokenPatchSignal.Value;
                scheduler.PostToFrame(() =>
                {
                    using var scope = scheduler.EnterScope();
                    if (!arena.IsAlive(ring)) return;
                    var effectivePatch = TokenPatch.HasAnyOverride ? TokenPatch : nextPatch;
                    var alias = nextTheme.Alias;
                    var token = AdmThemeToken.FromAlias(in alias, in effectivePatch);
                    VectorPathTable.For(arena).Set(arena, ring, BuildVectorSpec(in token));
                });
            }, cfg.ThemeSignal.Scheduler));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Percent;
            _ = Size;
            _ = TrackWidth;
            _ = FillColor;
            _ = TrackColor;
            var theme = sameThemeScheduler ? cfg.ThemeSignal.Value : cfg.ThemeSignal.Peek();
            var patch = TokenPatch.HasAnyOverride
                ? TokenPatch
                : (sameThemeScheduler ? cfg.TokenPatchSignal.Value : cfg.TokenPatchSignal.Peek());
            if (!arena.IsAlive(ring)) return;

            var alias = theme.Alias;
            var token = AdmThemeToken.FromAlias(in alias, in patch);
            VectorPathTable.For(arena).Set(arena, ring, BuildVectorSpec(in token));
        }, scheduler));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _percentSig = null;
        _sizeSig = null;
        _trackWidthSig = null;
        _fillColorSig = null;
        _trackColorSig = null;
    }
}
