using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 FloatingPanel bottom draggable sheet snapping smoothly across configurable height <see cref="Anchors"/>.
/// </summary>
public sealed class AdmFloatingPanel : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmFloatingPanel"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmFloatingPanel");

    private static readonly float[] DefaultAnchors = [100f, 320f, 540f];

    private IReadOnlyList<float> _anchors = DefaultAnchors;
    private Signal<IReadOnlyList<float>>? _anchorsSig;

    private int _activeAnchorIndex;
    private Signal<int>? _activeAnchorIndexSig;

    private float _currentHeight = 100f;
    private Signal<float>? _heightSig;

    private readonly NodeRef _bodyRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Ordered snap height stops in logical pixels (defaults to <c>[100, 320, 540]</c>).</summary>
    public IReadOnlyList<float> Anchors
    {
        get => _anchorsSig is not null ? _anchorsSig.Value : _anchors;
        set
        {
            var next = value is { Count: > 0 } ? value : DefaultAnchors;
            if (_anchorsSig is not null) _anchorsSig.Value = next;
            _anchors = next;
            var clampedIdx = Math.Clamp(_activeAnchorIndex, 0, next.Count - 1);
            ActiveAnchorIndex = clampedIdx;
            _currentHeight = next[clampedIdx];
            if (_heightSig is not null) _heightSig.Value = _currentHeight;
        }
    }

    /// <summary>Index of the currently active anchor stop in <see cref="Anchors"/>.</summary>
    public int ActiveAnchorIndex
    {
        get => _activeAnchorIndexSig is not null ? _activeAnchorIndexSig.Value : _activeAnchorIndex;
        set
        {
            var anchors = Anchors;
            var clamped = Math.Clamp(value, 0, anchors.Count - 1);
            if (_activeAnchorIndexSig is not null) _activeAnchorIndexSig.Value = clamped;
            _activeAnchorIndex = clamped;
            var targetH = anchors[clamped];
            if (_heightSig is not null) _heightSig.Value = targetH;
            _currentHeight = targetH;
        }
    }

    /// <summary>Current panel height in logical pixels.</summary>
    public float CurrentHeight => _heightSig is not null ? _heightSig.Value : _currentHeight;

    /// <summary>Raised whenever the panel height changes via <see cref="SetHeight"/> or handle snap.</summary>
    public Action<float, bool>? OnHeightChange { get; set; }

    /// <summary>Programmatically updates the panel height, clamped to the min/max of <see cref="Anchors"/>, and updates <see cref="ActiveAnchorIndex"/> to the nearest stop.</summary>
    public void SetHeight(float height, bool immediate = false)
    {
        var anchors = Anchors;
        var minH = anchors[0];
        var maxH = anchors[^1];
        for (var i = 0; i < anchors.Count; i++)
        {
            if (anchors[i] < minH) minH = anchors[i];
            if (anchors[i] > maxH) maxH = anchors[i];
        }

        var clamped = float.IsFinite(height) ? Math.Clamp(height, minH, maxH) : minH;
        _currentHeight = clamped;
        if (_heightSig is not null) _heightSig.Value = clamped;

        var nearestIdx = 0;
        var bestDist = float.MaxValue;
        for (var i = 0; i < anchors.Count; i++)
        {
            var dist = MathF.Abs(anchors[i] - clamped);
            if (dist < bestDist)
            {
                bestDist = dist;
                nearestIdx = i;
            }
        }

        _activeAnchorIndex = nearestIdx;
        if (_activeAnchorIndexSig is not null) _activeAnchorIndexSig.Value = nearestIdx;
        OnHeightChange?.Invoke(clamped, immediate);
    }

    /// <summary>Cycles to the next anchor stop (wrapping back to anchor 0 from the highest stop).</summary>
    public void CycleAnchor()
    {
        var anchors = Anchors;
        var next = (ActiveAnchorIndex + 1) % anchors.Count;
        SetHeight(anchors[next], immediate: false);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-floating-panel")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground)
           .BorderRadius(token.RadiusL)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-floating-panel-header")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(28f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f);

        css.Rule(".adm-floating-panel-bar")
           .Width(32f)
           .Height(4f)
           .BorderRadius(2f)
           .Background(token.ColorLight);

        css.Rule(".adm-floating-panel-body")
           .FlexColumn()
           .FlexGrow(1f)
           .Padding(0f, 12f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var anchors = _anchors.Count > 0 ? _anchors : DefaultAnchors;
        _activeAnchorIndex = Math.Clamp(_activeAnchorIndex, 0, anchors.Count - 1);
        _currentHeight = anchors[_activeAnchorIndex];

        _anchorsSig = new Signal<IReadOnlyList<float>>(anchors, scheduler);
        _activeAnchorIndexSig = new Signal<int>(_activeAnchorIndex, scheduler);
        _heightSig = new Signal<float>(_currentHeight, scheduler);

        var root = Ui.Div("adm-floating-panel", b =>
        {
            b.Button()
             .Class("adm-floating-panel-header")
             .OnClick(CycleAnchor)
             .Child(Ui.Div("adm-floating-panel-bar"));

            b.ScrollView("adm-floating-panel-body", body => body.Slot())
             .Ref(_bodyRef);
        })
        .StyleWhen(s => s.Height(CurrentHeight));

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "FloatingPanel");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            ref var rootExt = ref LayoutStyleTable.Edit(arena, rootNode);
            rootExt.Position = PositionType.Fixed;
            rootExt.InsetLeft = LayoutLength.Px(0f);
            rootExt.InsetRight = LayoutLength.Px(0f);
            rootExt.InsetBottom = LayoutLength.Px(0f);
            rootExt.SetZIndex(900);
        }

        var body = _bodyRef.Current;
        if (!body.IsNone && arena.IsAlive(body))
        {
            LayoutStyleTable.Edit(arena, body).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _anchorsSig = null;
        _activeAnchorIndexSig = null;
        _heightSig = null;
    }
}
