using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Edge dock position for <see cref="AdmPopup"/>.</summary>
public enum AdmPopupPosition : byte
{
    /// <summary>Anchored to the bottom edge (mobile bottom sheet).</summary>
    Bottom = 0,

    /// <summary>Anchored to the top edge.</summary>
    Top = 1,

    /// <summary>Anchored to the left edge (drawer).</summary>
    Left = 2,

    /// <summary>Anchored to the right edge (drawer).</summary>
    Right = 3
}

/// <summary>
/// Ant Design Mobile v5 Popup edge-anchored drawer/sheet overlay supporting Bottom, Top, Left, and Right positions,
/// dimmed backdrop, optional close icon button, and mask click dismissal.
/// </summary>
public sealed class AdmPopup : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmPopup"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmPopup");

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private AdmPopupPosition _position = AdmPopupPosition.Bottom;
    private Signal<AdmPopupPosition>? _positionSig;

    private bool _showCloseButton;
    private Signal<bool>? _showCloseButtonSig;

    private bool _mask = true;
    private Signal<bool>? _maskSig;

    private readonly NodeRef _overlayRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Controls visibility of the popup overlay.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
        }
    }

    /// <summary>Viewport edge where the popup body docks.</summary>
    public AdmPopupPosition Position
    {
        get => _positionSig is not null ? _positionSig.Value : _position;
        set
        {
            if (_positionSig is not null) _positionSig.Value = value;
            _position = value;
        }
    }

    /// <summary>Displays a close button inside the popup body when true.</summary>
    public bool ShowCloseButton
    {
        get => _showCloseButtonSig is not null ? _showCloseButtonSig.Value : _showCloseButton;
        set
        {
            if (_showCloseButtonSig is not null) _showCloseButtonSig.Value = value;
            _showCloseButton = value;
        }
    }

    /// <summary>Displays a dimmed backdrop behind the popup body (default <c>true</c>).</summary>
    public bool Mask
    {
        get => _maskSig is not null ? _maskSig.Value : _mask;
        set
        {
            if (_maskSig is not null) _maskSig.Value = value;
            _mask = value;
        }
    }

    /// <summary>Closes the popup automatically when tapping the mask (default <c>true</c>).</summary>
    public bool CloseOnMaskClick { get; set; } = true;

    /// <summary>Raised when the mask backdrop is tapped.</summary>
    public Action? OnMaskClick { get; set; }

    /// <summary>Raised when the popup closes.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Closes the popup and invokes <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OnClose?.Invoke();
    }

    private void HandleMaskTap()
    {
        OnMaskClick?.Invoke();
        if (CloseOnMaskClick)
        {
            Close();
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-popup-overlay")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Height(CssLength.Percent(100f));

        css.Rule(".adm-popup-overlay-mask")
           .Background(token.ColorMask);

        css.Rule(".adm-popup-overlay-bottom")
           .FlexColumn()
           .JustifyContent(2);

        css.Rule(".adm-popup-overlay-top")
           .FlexColumn()
           .JustifyContent(0);

        css.Rule(".adm-popup-overlay-left")
           .FlexRow()
           .JustifyContent(0);

        css.Rule(".adm-popup-overlay-right")
           .FlexRow()
           .JustifyContent(2);

        css.Rule(".adm-popup-body")
           .FlexColumn()
           .Background(token.ColorBackground)
           .Padding(12f)
           .BorderRadius(token.RadiusL);

        css.Rule(".adm-popup-body-horizontal")
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-popup-body-vertical")
           .Height(CssLength.Percent(100f))
           .Width(280f);

        css.Rule(".adm-popup-close-row")
           .FlexRow()
           .JustifyContent(2)
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-popup-close")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(4f)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _positionSig = new Signal<AdmPopupPosition>(_position, scheduler);
        _showCloseButtonSig = new Signal<bool>(_showCloseButton, scheduler);
        _maskSig = new Signal<bool>(_mask, scheduler);

        var root = Ui.Div("adm-popup-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-popup-overlay")
                .ClassWhen("adm-popup-overlay-mask", () => Mask)
                .ClassWhen("adm-popup-overlay-bottom", () => Position == AdmPopupPosition.Bottom)
                .ClassWhen("adm-popup-overlay-top", () => Position == AdmPopupPosition.Top)
                .ClassWhen("adm-popup-overlay-left", () => Position == AdmPopupPosition.Left)
                .ClassWhen("adm-popup-overlay-right", () => Position == AdmPopupPosition.Right)
                .Ref(_overlayRef)
                .OnClick(HandleMaskTap)
                .Child(Ui.Div("adm-popup-body")
                    .ClassWhen("adm-popup-body-horizontal", () => Position is AdmPopupPosition.Bottom or AdmPopupPosition.Top)
                    .ClassWhen("adm-popup-body-vertical", () => Position is AdmPopupPosition.Left or AdmPopupPosition.Right)
                    .OnClick((RoutedEvent e) => e.StopPropagation())
                    .Children(body =>
                    {
                        body.If(
                            () => ShowCloseButton,
                            () => Ui.Div("adm-popup-close-row", row =>
                                row.Button()
                                   .Class("adm-popup-close")
                                   .OnClick(Close)
                                   .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.CloseOutline, Size = 18f }))));
                        body.Slot();
                    })));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => "Popup",
            hiddenGetter: () => !Visible);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            var ov = _overlayRef.Current;
            if (!ov.IsNone && arena.IsAlive(ov))
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, ov);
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
        _positionSig = null;
        _showCloseButtonSig = null;
        _maskSig = null;
    }
}
