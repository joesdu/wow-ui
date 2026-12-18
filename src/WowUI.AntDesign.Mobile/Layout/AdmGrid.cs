using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Grid container powered by WowUI's native CSS Grid layout engine
/// (<see cref="LayoutDisplayMode.Grid"/>).
/// </summary>
public sealed class AdmGrid : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmGrid"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmGrid");

    private int _columns = 1;
    private Signal<int>? _columnsSig;

    private float _gap;
    private Signal<float>? _gapSig;

    private float? _gapHorizontal;
    private Signal<float?>? _gapHorizontalSig;

    private float? _gapVertical;
    private Signal<float?>? _gapVerticalSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Number of equal-width grid columns (minimum <c>1</c>).</summary>
    public int Columns
    {
        get => _columnsSig is not null ? _columnsSig.Value : _columns;
        set
        {
            var clamped = Math.Max(1, value);
            if (_columnsSig is not null) _columnsSig.Value = clamped;
            _columns = clamped;
        }
    }

    /// <summary>Uniform row and column gap in logical pixels.</summary>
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

    /// <summary>Optional horizontal (column) gap override in logical pixels.</summary>
    public float? GapHorizontal
    {
        get => _gapHorizontalSig is not null ? _gapHorizontalSig.Value : _gapHorizontal;
        set
        {
            if (_gapHorizontalSig is not null) _gapHorizontalSig.Value = value;
            _gapHorizontal = value;
        }
    }

    /// <summary>Optional vertical (row) gap override in logical pixels.</summary>
    public float? GapVertical
    {
        get => _gapVerticalSig is not null ? _gapVerticalSig.Value : _gapVertical;
        set
        {
            if (_gapVerticalSig is not null) _gapVerticalSig.Value = value;
            _gapVertical = value;
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-grid")
           .Width(CssLength.Percent(100f));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _columnsSig = new Signal<int>(Math.Max(1, _columns), scheduler);
        _gapSig = new Signal<float>(_gap, scheduler);
        _gapHorizontalSig = new Signal<float?>(_gapHorizontal, scheduler);
        _gapVerticalSig = new Signal<float?>(_gapVertical, scheduler);

        var root = Ui.Div("adm-grid", b =>
        {
            b.Slot();
        });

        return ConfigureRoot(root);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Columns;
            _ = Gap;
            _ = GapHorizontal;
            _ = GapVertical;
            if (arena.IsAlive(rootNode))
            {
                ApplyGridLayout(arena, rootNode);
            }
        }, ReactiveScheduler.Current));
    }

    private void ApplyGridLayout(NodeArena arena, NodeId node)
    {
        var cols = Math.Max(1, Columns);
        var rowGap = GapVertical ?? Gap;
        var colGap = GapHorizontal ?? Gap;
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.Display = LayoutDisplayMode.Grid;
        ext.GridTemplateColumns = GridTemplateTracks.Repeat(cols, GridTrackSize.Fr(1f));
        ext.SetGap(MathF.Max(0f, rowGap), MathF.Max(0f, colGap));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _columnsSig = null;
        _gapSig = null;
        _gapHorizontalSig = null;
        _gapVerticalSig = null;
    }
}

/// <summary>
/// Child cell inside <see cref="AdmGrid"/> supporting multi-column <see cref="Span"/> and tap callbacks.
/// </summary>
public sealed class AdmGridItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmGridItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmGridItem");

    private int _span = 1;
    private Signal<int>? _spanSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Number of grid columns spanned by this item (minimum <c>1</c>).</summary>
    public int Span
    {
        get => _spanSig is not null ? _spanSig.Value : _span;
        set
        {
            var clamped = Math.Max(1, value);
            if (_spanSig is not null) _spanSig.Value = clamped;
            _span = clamped;
        }
    }

    /// <summary>Optional click callback invoked when this grid cell is tapped.</summary>
    public Action? OnClick { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-grid-item")
           .FlexColumn();
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        _spanSig = new Signal<int>(Math.Max(1, _span), ReactiveScheduler.Current);

        var root = Ui.Div("adm-grid-item", b =>
        {
            b.Slot();
        });

        if (OnClick is not null)
        {
            root.OnClick(() => OnClick?.Invoke());
        }

        return ConfigureRoot(root);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Span;
            if (arena.IsAlive(rootNode))
            {
                ApplySpan(arena, rootNode);
            }
        }, ReactiveScheduler.Current));
    }

    private void ApplySpan(NodeArena arena, NodeId node)
    {
        var span = Math.Max(1, Span);
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.SetGridColumn($"span {span}");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _spanSig = null;
    }
}
