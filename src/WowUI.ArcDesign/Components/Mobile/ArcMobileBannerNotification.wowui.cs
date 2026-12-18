using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Top floating push-style mobile notification banner (<c>ArcMobileBannerNotification.wowui</c> +
/// <c>ArcMobileBannerNotification.wowui.cs</c>) featuring semantic status icon badge, title,
/// message, timestamp, tap action, dismiss button, and swipe-up-to-dismiss gesture.
/// </summary>
public partial class ArcMobileBannerNotification
{
    private const float SwipeDismissUpThresholdPx = 28f;

    private NodeId _dismissButtonNode = NodeId.None;
    private bool _dragging;
    private float _dragStartY;
    private float _lastDragY;

    private ArcIconName EffectiveIcon => Icon != ArcIconName.None
        ? Icon
        : Status switch
        {
            ArcStatus.Success => ArcIconName.CircleCheck,
            ArcStatus.Warning => ArcIconName.TriangleAlert,
            ArcStatus.Danger => ArcIconName.CircleAlert,
            ArcStatus.Info => ArcIconName.Info,
            _ => ArcIconName.Bell
        };

    /// <summary>Invokes <see cref="OnTap"/> when the notification banner is visible.</summary>
    public void Tap()
    {
        if (!Visible) return;
        OnTap?.Invoke();
    }

    /// <summary>Hides the notification banner and invokes <see cref="OnDismiss"/>.</summary>
    public void Dismiss()
    {
        Visible = false;
        OnDismiss?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            _ = Title;
            _ = Message;
            _ = Status;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Notification",
            value: Visible ? "Visible" : "Hidden",
            helpText: Message,
            isEnabled: true,
            isHidden: !Visible);

        if (!_dismissButtonNode.IsNone && arena.IsAlive(_dismissButtonNode))
        {
            SemanticsTree.SetSemantics(
                arena,
                _dismissButtonNode,
                role: SemanticsRole.Button,
                name: AmbientLocale.CloseText,
                isEnabled: true,
                isFocusable: true);
        }
    }

    private void HandleTap() => Tap();

    private void HandleDismissClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Dismiss();
    }

    private void HandleDismissKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            Dismiss();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            Tap();
        }
        else if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            Dismiss();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        _dragging = true;
        _dragStartY = evt.PointerY;
        _lastDragY = evt.PointerY;
    }

    private void HandlePointerMove(RoutedEvent evt)
    {
        if (!_dragging) return;
        _lastDragY = evt.PointerY;
    }

    private void HandlePointerUp(RoutedEvent evt)
    {
        if (!_dragging) return;
        _dragging = false;
        var endY = evt.PointerY != 0f || _lastDragY == 0f ? evt.PointerY : _lastDragY;
        if (_dragStartY - endY >= SwipeDismissUpThresholdPx)
        {
            Dismiss();
        }
    }

    private void HandlePointerCancel() => _dragging = false;
}
