using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Modal centered dialog with optional close icon button, stacked/pill actions,
/// mask click dismissal, and <see cref="SemanticsRole.Dialog"/> accessibility.
/// </summary>
public sealed class AdmModal : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmModal"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmModal");

    private static readonly AdmDialogAction[] EmptyActions = [];

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private string? _title;
    private Signal<string?>? _titleSig;

    private string? _content;
    private Signal<string?>? _contentSig;

    private bool _showCloseButton;
    private Signal<bool>? _showCloseButtonSig;

    private IReadOnlyList<AdmDialogAction> _actions = EmptyActions;
    private Signal<IReadOnlyList<AdmDialogAction>>? _actionsSig;

    private readonly NodeRef _overlayRef = new();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Controls visibility of the modal.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
        }
    }

    /// <summary>Optional modal title.</summary>
    public string? Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Optional body message text.</summary>
    public string? Content
    {
        get => _contentSig is not null ? _contentSig.Value : _content;
        set
        {
            if (_contentSig is not null) _contentSig.Value = value;
            _content = value;
        }
    }

    /// <summary>Displays a top-right close button when true.</summary>
    public bool ShowCloseButton
    {
        get => _showCloseButtonSig is not null ? _showCloseButtonSig.Value : _showCloseButton;
        set
        {
            if (_showCloseButtonSig is not null) _showCloseButtonSig.Value = value;
            _showCloseButton = value;
        }
    }

    /// <summary>Action buttons rendered in the modal footer.</summary>
    public IReadOnlyList<AdmDialogAction> Actions
    {
        get => _actionsSig is not null ? _actionsSig.Value : _actions;
        set
        {
            var next = value ?? EmptyActions;
            if (_actionsSig is not null) _actionsSig.Value = next;
            _actions = next;
        }
    }

    /// <summary>When true, tapping outside the modal closes it.</summary>
    public bool CloseOnMaskClick { get; set; }

    /// <summary>When true, tapping any action button closes the modal automatically.</summary>
    public bool CloseOnAction { get; set; } = true;

    /// <summary>Raised when an action button is tapped.</summary>
    public Action<AdmDialogAction, int>? OnAction { get; set; }

    /// <summary>Raised when the modal closes.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Invokes an action button on this modal.</summary>
    public void InvokeAction(AdmDialogAction action, int index)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Disabled) return;
        action.OnClick?.Invoke();
        OnAction?.Invoke(action, index);
        if (CloseOnAction)
        {
            Close();
        }
    }

    /// <summary>Closes the modal and invokes <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-modal-overlay")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(CssLength.Percent(100f))
           .Background(token.ColorMask)
           .Padding(24f);

        css.Rule(".adm-modal-body")
           .FlexColumn()
           .Width(300f)
           .Padding(16f)
           .Gap(12f)
           .Background(token.ColorBackground)
           .BorderRadius(token.RadiusM);

        css.Rule(".adm-modal-top")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-modal-title")
           .FlexGrow(1f)
           .FontSize(token.FontSizeLG)
           .FontWeight(600)
           .Color(token.ColorText);

        css.Rule(".adm-modal-close")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(4f)
           .Color(token.ColorWeak);

        css.Rule(".adm-modal-content")
           .FlexColumn()
           .Gap(8f)
           .FontSize(token.FontSizeBase)
           .Color(token.ColorTextSecondary);

        css.Rule(".adm-modal-actions")
           .FlexColumn()
           .Gap(8f)
           .Width(CssLength.Percent(100f));
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _titleSig = new Signal<string?>(_title, scheduler);
        _contentSig = new Signal<string?>(_content, scheduler);
        _showCloseButtonSig = new Signal<bool>(_showCloseButton, scheduler);
        _actionsSig = new Signal<IReadOnlyList<AdmDialogAction>>(_actions, scheduler);

        var root = Ui.Div("adm-modal-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-modal-overlay", ov =>
            {
                ov.Div("adm-modal-body", body =>
                {
                    body.If(
                        () => !string.IsNullOrEmpty(Title) || ShowCloseButton,
                        () => Ui.Div("adm-modal-top", top =>
                        {
                            top.Text(() => Title ?? string.Empty).Class("adm-modal-title");
                            top.If(
                                () => ShowCloseButton,
                                () => Ui.Button()
                                    .Class("adm-modal-close")
                                    .OnClick(Close)
                                    .Child(Ui.Component(() => new AdmIcon { Name = AdmIconName.CloseOutline, Size = 18f })));
                        }));

                    body.Div("adm-modal-content", content =>
                    {
                        content.If(() => !string.IsNullOrEmpty(Content), () => Ui.Text(() => Content));
                        content.Slot();
                    });

                    body.If(() => Actions.Count > 0, () => Ui.Div("adm-modal-actions", acts =>
                    {
                        acts.Dynamic(inner =>
                        {
                            var list = Actions;
                            for (var i = 0; i < list.Count; i++)
                            {
                                var act = list[i];
                                var idx = i;
                                inner.Component(() => new AdmButton
                                {
                                    Text = act.Text,
                                    Block = true,
                                    Shape = AdmButtonShape.Rounded,
                                    Color = act.Danger
                                        ? AdmButtonColor.Danger
                                        : (act.Primary ? AdmButtonColor.Primary : AdmButtonColor.Default),
                                    Fill = act.Primary ? AdmButtonFill.Solid : AdmButtonFill.None,
                                    Disabled = act.Disabled,
                                    OnClick = () => InvokeAction(act, idx)
                                });
                            }
                        });
                    }));
                }).OnClick((RoutedEvent e) => e.StopPropagation());
            })
            .Ref(_overlayRef)
            .OnClick(() =>
            {
                if (CloseOnMaskClick) Close();
            }));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => Title ?? "Modal",
            helpTextGetter: () => Content,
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
        _titleSig = null;
        _contentSig = null;
        _showCloseButtonSig = null;
        _actionsSig = null;
    }
}
