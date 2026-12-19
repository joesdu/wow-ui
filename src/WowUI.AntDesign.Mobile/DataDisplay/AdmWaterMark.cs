using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 WaterMark decorative overlay. Always excludes itself from pointer hit-testing
/// (<see cref="NodeBoundaryFlags.IgnoreHitTest"/>) and hides itself from <see cref="SemanticsTree"/> snapshots
/// so assistive technologies never read repetitive watermark text.
/// </summary>
public sealed class AdmWaterMark : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmWaterMark"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmWaterMark");

    private string _content = string.Empty;
    private Signal<string>? _contentSig;

    private float _gapX = 24f;
    private Signal<float>? _gapXSig;

    private float _gapY = 48f;
    private Signal<float>? _gapYSig;

    private float _opacity = 0.15f;
    private Signal<float>? _opacitySig;

    private float _rotate = -22f;
    private Signal<float>? _rotateSig;

    private int _rows = 4;
    private Signal<int>? _rowsSig;

    private int _columns = 3;
    private Signal<int>? _columnsSig;

    /// <summary>Initializes a new <see cref="AdmWaterMark"/> hidden from accessibility by default.</summary>
    public AdmWaterMark()
    {
        AriaHidden = true;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Watermark text string repeated across the overlay grid.</summary>
    public string Content
    {
        get => _contentSig is not null ? _contentSig.Value : _content;
        set
        {
            var next = value ?? string.Empty;
            if (_contentSig is not null) _contentSig.Value = next;
            _content = next;
        }
    }

    /// <summary>Horizontal spacing between watermark tiles in logical pixels.</summary>
    public float GapX
    {
        get => _gapXSig is not null ? _gapXSig.Value : _gapX;
        set
        {
            var safe = float.IsFinite(value) && value >= 0f ? value : 24f;
            if (_gapXSig is not null) _gapXSig.Value = safe;
            _gapX = safe;
        }
    }

    /// <summary>Vertical spacing between watermark rows in logical pixels.</summary>
    public float GapY
    {
        get => _gapYSig is not null ? _gapYSig.Value : _gapY;
        set
        {
            var safe = float.IsFinite(value) && value >= 0f ? value : 48f;
            if (_gapYSig is not null) _gapYSig.Value = safe;
            _gapY = safe;
        }
    }

    /// <summary>Watermark opacity in <c>[0, 1]</c> (default <c>0.15</c>).</summary>
    public float Opacity
    {
        get => _opacitySig is not null ? _opacitySig.Value : _opacity;
        set
        {
            var safe = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0.15f;
            if (_opacitySig is not null) _opacitySig.Value = safe;
            _opacity = safe;
        }
    }

    /// <summary>Watermark label rotation in degrees (default <c>-22</c>).</summary>
    public float Rotate
    {
        get => _rotateSig is not null ? _rotateSig.Value : _rotate;
        set
        {
            var safe = float.IsFinite(value) ? value : -22f;
            if (_rotateSig is not null) _rotateSig.Value = safe;
            _rotate = safe;
        }
    }

    /// <summary>Number of watermark tile rows.</summary>
    public int Rows
    {
        get => _rowsSig is not null ? _rowsSig.Value : _rows;
        set
        {
            var safe = Math.Clamp(value, 1, 20);
            if (_rowsSig is not null) _rowsSig.Value = safe;
            _rows = safe;
        }
    }

    /// <summary>Number of watermark tile columns.</summary>
    public int Columns
    {
        get => _columnsSig is not null ? _columnsSig.Value : _columns;
        set
        {
            var safe = Math.Clamp(value, 1, 12);
            if (_columnsSig is not null) _columnsSig.Value = safe;
            _columns = safe;
        }
    }

    /// <summary>When true, pins the watermark across the full viewport (<see cref="PositionType.Fixed"/>).</summary>
    public bool FullPage { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-watermark")
           .FlexColumn()
           .JustifyContent((byte)JustifyContent.SpaceAround)
           .Width(CssLength.Percent(100f))
           .Padding(12f, 8f);

        css.Rule(".adm-watermark-row")
           .FlexRow()
           .JustifyContent((byte)JustifyContent.SpaceAround)
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-watermark-text")
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _contentSig = new Signal<string>(_content, scheduler);
        _gapXSig = new Signal<float>(_gapX, scheduler);
        _gapYSig = new Signal<float>(_gapY, scheduler);
        _opacitySig = new Signal<float>(_opacity, scheduler);
        _rotateSig = new Signal<float>(_rotate, scheduler);
        _rowsSig = new Signal<int>(_rows, scheduler);
        _columnsSig = new Signal<int>(_columns, scheduler);

        var root = Ui.Div("adm-watermark")
            .Boundary(NodeBoundaryFlags.IgnoreHitTest)
            .StyleWhen(s =>
            {
                s.Opacity(Opacity);
                s.Gap(GapY);
            })
            .Children(b =>
            {
                b.Dynamic(inner =>
                {
                    var text = Content;
                    var rows = Rows;
                    var cols = Columns;
                    var gapX = GapX;
                    var rot = Rotate;
                    if (string.IsNullOrEmpty(text))
                    {
                        return;
                    }

                    inner.Repeat(rows, _ =>
                        Ui.Div("adm-watermark-row")
                          .Style(s => s.Gap(gapX))
                          .Children(row =>
                          {
                              row.Repeat(cols, _ =>
                                  Ui.Text(text)
                                    .Class("adm-watermark-text")
                                    .Style(s => s.Declaration.RotationDeg = rot));
                          }));
                });
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.None);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            SemanticsTree.SetSemantics(arena, rootNode, isHidden: true);
            ref var ext = ref LayoutStyleTable.Edit(arena, rootNode);
            if (FullPage)
            {
                ext.Position = PositionType.Fixed;
                ext.SetInset(LayoutLength.Px(0f));
                ext.SetZIndex(800);
            }
            else
            {
                ext.Position = PositionType.Relative;
                ext.MinHeight = LayoutLength.Px(140f);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _contentSig = null;
        _gapXSig = null;
        _gapYSig = null;
        _opacitySig = null;
        _rotateSig = null;
        _rowsSig = null;
        _columnsSig = null;
    }
}
