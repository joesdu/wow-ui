using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Opacity presets for <see cref="AdmMask"/>.</summary>
public enum AdmMaskOpacity : byte
{
    /// <summary>Standard dimming backdrop (<c>0.55</c>).</summary>
    Default = 0,

    /// <summary>Light dimming backdrop (<c>0.35</c>).</summary>
    Thin = 1,

    /// <summary>Dense dimming backdrop (<c>0.75</c>).</summary>
    Thick = 2
}

/// <summary>
/// Ant Design Mobile v5 Mask full-viewport backdrop scrim with configurable opacity and tap dismissal.
/// </summary>
public sealed class AdmMask : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmMask"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmMask");

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private AdmMaskOpacity _opacity = AdmMaskOpacity.Default;
    private Signal<AdmMaskOpacity>? _opacitySig;

    private float? _customOpacity;
    private Signal<float?>? _customOpacitySig;

    private readonly NodeRef _maskRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Controls visibility of the backdrop overlay.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
        }
    }

    /// <summary>Preset backdrop darkness level.</summary>
    public AdmMaskOpacity Opacity
    {
        get => _opacitySig is not null ? _opacitySig.Value : _opacity;
        set
        {
            if (_opacitySig is not null) _opacitySig.Value = value;
            _opacity = value;
        }
    }

    /// <summary>Optional explicit opacity in <c>[0, 1]</c> overriding <see cref="Opacity"/>.</summary>
    public float? CustomOpacity
    {
        get => _customOpacitySig is not null ? _customOpacitySig.Value : _customOpacity;
        set
        {
            if (_customOpacitySig is not null) _customOpacitySig.Value = value;
            _customOpacity = value;
        }
    }

    /// <summary>Raised when the user taps the backdrop scrim.</summary>
    public Action? OnMaskClick { get; set; }

    /// <summary>Resolved effective alpha in <c>[0, 1]</c>.</summary>
    public float EffectiveAlpha => CustomOpacity is { } custom && float.IsFinite(custom)
        ? Math.Clamp(custom, 0f, 1f)
        : Opacity switch
        {
            AdmMaskOpacity.Thin => 0.35f,
            AdmMaskOpacity.Thick => 0.75f,
            _ => 0.55f
        };

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-mask")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(CssLength.Percent(100f));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _opacitySig = new Signal<AdmMaskOpacity>(_opacity, scheduler);
        _customOpacitySig = new Signal<float?>(_customOpacity, scheduler);

        var root = Ui.Div("adm-mask-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-mask", inner => inner.Slot())
                .Ref(_maskRef)
                .StyleWhen(s => s.Background(new ColorRgba(0, 0, 0).WithAlpha(EffectiveAlpha)))
                .OnClick(() => OnMaskClick?.Invoke()));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => "Mask",
            hiddenGetter: () => !Visible);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            var mask = _maskRef.Current;
            if (!mask.IsNone && arena.IsAlive(mask))
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, mask);
                ext.Position = PositionType.Fixed;
                ext.SetInset(LayoutLength.Px(0f));
                ext.SetZIndex(1000);
            }
        }, ReactiveScheduler.Current));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _visibleSig = null;
        _opacitySig = null;
        _customOpacitySig = null;
    }
}
