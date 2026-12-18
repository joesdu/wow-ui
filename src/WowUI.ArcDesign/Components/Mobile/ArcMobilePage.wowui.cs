using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Touch-first mobile screen container (<c>ArcMobilePage.wowui</c> + <c>ArcMobilePage.wowui.cs</c>)
/// providing optional top/bottom safe-area inset spacers, a header slot (with automatic title fallback),
/// an iOS rubber-band scrollable body slot, and a sticky footer slot.
/// </summary>
public partial class ArcMobilePage
{
    private NodeId _bodyNode = NodeId.None;
    private ScrollViewController? _scroller;

    /// <summary>Scrollable body <see cref="ElementTag.ScrollView"/> node while mounted, or <see cref="NodeId.None"/>.</summary>
    public NodeId BodyNode => _bodyNode;

    /// <summary>Active <see cref="ScrollViewController"/> driving the scrollable body, or <see langword="null"/> when unmounted.</summary>
    public ScrollViewController? ScrollController => _scroller;

    private bool HasHeader => HasSlot("header") || !string.IsNullOrEmpty(Title);

    /// <summary>Applies platform <see cref="SafeAreaInsets"/> to <see cref="SafeAreaTop"/> and <see cref="SafeAreaBottom"/>.</summary>
    public void ApplySafeArea(SafeAreaInsets insets)
    {
        SafeAreaTop = MathF.Max(0f, insets.Top);
        SafeAreaBottom = MathF.Max(0f, insets.Bottom + insets.KeyboardHeight);
    }

    /// <summary>Scrolls the page body back to the top.</summary>
    public void ScrollToTop(bool animated = false)
    {
        _scroller?.ScrollTo(0f, 0f, animated);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var bodyNode = _bodyNode;
        var scheduler = ReactiveScheduler.Current;

        if (!bodyNode.IsNone && arena.IsAlive(bodyNode))
        {
            var scroller = new ScrollViewController(
                arena,
                bodyNode,
                ScrollPhysicsProfile.IosRubberBand,
                OverflowMode.Hidden,
                OverflowMode.Scroll,
                attachWheelListener: false);
            _scroller = scroller;
            disposables.Add(scroller);

            void OnBodyScroll(RoutedEvent evt)
            {
                if (evt.DeltaY == 0f) return;
                scroller.ScrollTo(0f, scroller.ScrollOffsetY + evt.DeltaY, animated: false);
                evt.StopPropagation();
            }

            arena.AddEventListener(bodyNode, EventKind.Scroll, OnBodyScroll);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(bodyNode))
                {
                    arena.RemoveEventListener(bodyNode, EventKind.Scroll, OnBodyScroll);
                }
                if (ReferenceEquals(_scroller, scroller))
                {
                    _scroller = null;
                }
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Title;
            _ = SafeAreaTop;
            _ = SafeAreaBottom;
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
            name: !string.IsNullOrEmpty(Title) ? Title : "Mobile page",
            isEnabled: true);
    }
}
