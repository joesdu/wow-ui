using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Surface theme mode for <see cref="AdmPopover"/> bubbles.</summary>
public enum AdmPopoverMode : byte
{
    /// <summary>Light card bubble.</summary>
    Light = 0,

    /// <summary>High-contrast dark bubble.</summary>
    Dark = 1
}

/// <summary>
/// Ant Design Mobile v5 Popover anchor-positioned floating bubble using WowUI's zero-allocation
/// <see cref="OverlayPositioner"/> and optional <see cref="PortalOverlayManager"/>.
/// </summary>
public sealed class AdmPopover : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmPopover"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmPopover");

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private string? _content;
    private Signal<string?>? _contentSig;

    private OverlayPlacement _placement = OverlayPlacement.Top;
    private Signal<OverlayPlacement>? _placementSig;

    private AdmPopoverMode _mode = AdmPopoverMode.Light;
    private Signal<AdmPopoverMode>? _modeSig;

    private readonly NodeRef _anchorRef = new();
    private readonly NodeRef _bubbleRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Controls visibility of the floating popover bubble.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
        }
    }

    /// <summary>Text content displayed inside the popover bubble (or use the <c>content</c> named slot).</summary>
    public string? Content
    {
        get => _contentSig is not null ? _contentSig.Value : _content;
        set
        {
            if (_contentSig is not null) _contentSig.Value = value;
            _content = value;
        }
    }

    /// <summary>Preferred anchor-relative <see cref="OverlayPlacement"/> (auto-flips/shifts inside viewport).</summary>
    public OverlayPlacement Placement
    {
        get => _placementSig is not null ? _placementSig.Value : _placement;
        set
        {
            if (_placementSig is not null) _placementSig.Value = value;
            _placement = value;
        }
    }

    /// <summary>Light or dark bubble color scheme.</summary>
    public AdmPopoverMode Mode
    {
        get => _modeSig is not null ? _modeSig.Value : _mode;
        set
        {
            if (_modeSig is not null) _modeSig.Value = value;
            _mode = value;
        }
    }

    /// <summary>Raised whenever <see cref="Visible"/> changes interactively.</summary>
    public Action<bool>? OnVisibleChange { get; set; }

    /// <summary>Toggles popover visibility and raises <see cref="OnVisibleChange"/>.</summary>
    public void Toggle() => SetVisible(!Visible);

    /// <summary>Opens the popover.</summary>
    public void Show() => SetVisible(true);

    /// <summary>Closes the popover.</summary>
    public void Hide() => SetVisible(false);

    /// <summary>Computes the viewport-clamped popover placement rectangle using <see cref="OverlayPositioner.Compute"/>.</summary>
    public OverlayPlacementResult ComputePlacement(LayoutRect anchorRect, LayoutRect viewportRect, float popupWidth = 180f, float popupHeight = 44f)
        => OverlayPositioner.Compute(new OverlayPlacementRequest(
            anchorRect,
            popupWidth,
            popupHeight,
            viewportRect,
            Placement,
            Offset: 8f,
            ViewportPadding: 8f,
            AutoFlip: true,
            AutoShift: true,
            ArrowSize: 8f));

    private void SetVisible(bool next)
    {
        if (Visible == next) return;
        Visible = next;
        OnVisibleChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-popover")
           .FlexColumn();

        css.Rule(".adm-popover-trigger")
           .FlexRow()
           .AlignCenter();

        css.Rule(".adm-popover-bubble")
           .Padding(8f, 12f)
           .BorderRadius(token.RadiusM)
           .Background(token.ColorBackground)
           .Border(token.HairlineWidth, token.ColorBorder)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD)
           .BoxShadow(token.Alias.BoxShadowSecondary);

        css.Rule(".adm-popover-bubble-dark")
           .Background(ColorRgba.FromHex("#222222"))
           .BorderColor(ColorRgba.FromHex("#222222"))
           .Color(token.ColorWhite);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _contentSig = new Signal<string?>(_content, scheduler);
        _placementSig = new Signal<OverlayPlacement>(_placement, scheduler);
        _modeSig = new Signal<AdmPopoverMode>(_mode, scheduler);

        var root = Ui.Div("adm-popover", b =>
        {
            b.Div("adm-popover-trigger", trig => trig.Slot())
             .Ref(_anchorRef)
             .OnClick(Toggle);

            b.If(() => Visible, () => Ui.Div("adm-popover-bubble")
                .ClassWhen("adm-popover-bubble-dark", () => Mode == AdmPopoverMode.Dark)
                .Ref(_bubbleRef)
                .Children(bub =>
                {
                    bub.If(() => !string.IsNullOrEmpty(Content), () => Ui.Text(() => Content));
                    bub.Slot("content");
                }));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => Content ?? "Popover");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            LayoutStyleTable.Edit(arena, rootNode).Position = PositionType.Relative;
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _visibleSig = null;
        _contentSig = null;
        _placementSig = null;
        _modeSig = null;
    }
}
