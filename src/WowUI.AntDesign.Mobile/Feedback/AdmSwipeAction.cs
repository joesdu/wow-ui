using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Semantic button tint for <see cref="AdmSwipeActionItem"/>.</summary>
public enum AdmSwipeActionColor : byte
{
    /// <summary>Neutral gray action.</summary>
    Default = 0,

    /// <summary>Brand primary blue action.</summary>
    Primary = 1,

    /// <summary>Warning orange action.</summary>
    Warning = 2,

    /// <summary>Destructive danger red action.</summary>
    Danger = 3
}

/// <summary>Revealed tray side for <see cref="AdmSwipeAction"/>.</summary>
public enum AdmSwipeSide : byte
{
    /// <summary>Closed resting position.</summary>
    None = 0,

    /// <summary>Left action tray revealed.</summary>
    Left = 1,

    /// <summary>Right action tray revealed.</summary>
    Right = 2
}

/// <summary>Action descriptor displayed inside a revealed <see cref="AdmSwipeAction"/> tray.</summary>
public sealed record AdmSwipeActionItem(
    string Key,
    string Text,
    AdmSwipeActionColor Color = AdmSwipeActionColor.Default,
    Action? OnClick = null);

/// <summary>
/// Ant Design Mobile v5 SwipeAction swipeable list row exposing left and right contextual action trays.
/// </summary>
public sealed class AdmSwipeAction : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSwipeAction"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSwipeAction");

    private static readonly AdmSwipeActionItem[] EmptyActions = [];

    private IReadOnlyList<AdmSwipeActionItem> _leftActions = EmptyActions;
    private Signal<IReadOnlyList<AdmSwipeActionItem>>? _leftActionsSig;

    private IReadOnlyList<AdmSwipeActionItem> _rightActions = EmptyActions;
    private Signal<IReadOnlyList<AdmSwipeActionItem>>? _rightActionsSig;

    private AdmSwipeSide _revealedSide = AdmSwipeSide.None;
    private Signal<AdmSwipeSide>? _revealedSideSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Contextual actions revealed by swiping right.</summary>
    public IReadOnlyList<AdmSwipeActionItem> LeftActions
    {
        get => _leftActionsSig is not null ? _leftActionsSig.Value : _leftActions;
        set
        {
            var next = value ?? EmptyActions;
            if (_leftActionsSig is not null) _leftActionsSig.Value = next;
            _leftActions = next;
        }
    }

    /// <summary>Contextual actions revealed by swiping left.</summary>
    public IReadOnlyList<AdmSwipeActionItem> RightActions
    {
        get => _rightActionsSig is not null ? _rightActionsSig.Value : _rightActions;
        set
        {
            var next = value ?? EmptyActions;
            if (_rightActionsSig is not null) _rightActionsSig.Value = next;
            _rightActions = next;
        }
    }

    /// <summary>Currently revealed action tray side.</summary>
    public AdmSwipeSide RevealedSide
    {
        get => _revealedSideSig is not null ? _revealedSideSig.Value : _revealedSide;
        private set
        {
            if (_revealedSideSig is not null) _revealedSideSig.Value = value;
            _revealedSide = value;
        }
    }

    /// <summary>Closes the revealed tray after an action button is tapped (default <c>true</c>).</summary>
    public bool CloseOnAction { get; set; } = true;

    /// <summary>Raised when any left or right action button is tapped.</summary>
    public Action<AdmSwipeActionItem>? OnAction { get; set; }

    /// <summary>Reveals the specified action tray side if actions exist on that side.</summary>
    public void Reveal(AdmSwipeSide side)
    {
        if (side == AdmSwipeSide.Left && LeftActions.Count == 0) return;
        if (side == AdmSwipeSide.Right && RightActions.Count == 0) return;
        RevealedSide = side;
    }

    /// <summary>Closes any open action tray back to <see cref="AdmSwipeSide.None"/>.</summary>
    public void Close() => RevealedSide = AdmSwipeSide.None;

    private void InvokeAction(AdmSwipeActionItem item)
    {
        item.OnClick?.Invoke();
        OnAction?.Invoke(item);
        if (CloseOnAction)
        {
            Close();
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-swipe-action")
           .FlexRow()
           .AlignItems(0)
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-swipe-action-content")
           .FlexColumn()
           .FlexGrow(1f);

        css.Rule(".adm-swipe-action-tray")
           .FlexRow()
           .AlignItems(0);

        css.Rule(".adm-swipe-action-btn")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Padding(0f, 16f)
           .Height(48f)
           .BorderWidth(0f)
           .Background(token.ColorLight)
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeBase);

        css.Rule(".adm-swipe-action-btn-primary").Background(token.ColorPrimary);
        css.Rule(".adm-swipe-action-btn-warning").Background(token.ColorWarning);
        css.Rule(".adm-swipe-action-btn-danger").Background(token.ColorDanger);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _leftActionsSig = new Signal<IReadOnlyList<AdmSwipeActionItem>>(_leftActions, scheduler);
        _rightActionsSig = new Signal<IReadOnlyList<AdmSwipeActionItem>>(_rightActions, scheduler);
        _revealedSideSig = new Signal<AdmSwipeSide>(_revealedSide, scheduler);

        var root = Ui.Div("adm-swipe-action", b =>
        {
            b.If(() => RevealedSide == AdmSwipeSide.Left && LeftActions.Count > 0, () => RenderTray(LeftActions));
            b.Div("adm-swipe-action-content", content => content.Slot());
            b.If(() => RevealedSide == AdmSwipeSide.Right && RightActions.Count > 0, () => RenderTray(RightActions));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "SwipeAction");
    }

    private UiElement RenderTray(IReadOnlyList<AdmSwipeActionItem> actions)
    {
        return Ui.Div("adm-swipe-action-tray", tray =>
        {
            for (var i = 0; i < actions.Count; i++)
            {
                var item = actions[i];
                var cls = item.Color switch
                {
                    AdmSwipeActionColor.Primary => "adm-swipe-action-btn adm-swipe-action-btn-primary",
                    AdmSwipeActionColor.Warning => "adm-swipe-action-btn adm-swipe-action-btn-warning",
                    AdmSwipeActionColor.Danger => "adm-swipe-action-btn adm-swipe-action-btn-danger",
                    _ => "adm-swipe-action-btn"
                };
                tray.Button(item.Text).Class(cls).OnClick(() => InvokeAction(item));
            }
        });
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _leftActionsSig = null;
        _rightActionsSig = null;
        _revealedSideSig = null;
    }
}
