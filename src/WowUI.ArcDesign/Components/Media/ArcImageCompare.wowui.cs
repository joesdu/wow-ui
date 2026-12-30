using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Split axis orientation for <see cref="ArcImageCompare"/>.</summary>
public enum ArcImageCompareOrientation : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>
/// Before/after split comparison frame (<c>ArcImageCompare.wowui</c> + <c>ArcImageCompare.wowui.cs</c>)
/// supporting draggable pointer divider control, arrow/Home/End keyboard adjustments,
/// horizontal/vertical orientations, and named <c>before</c> / <c>after</c> slots.
/// </summary>
public partial class ArcImageCompare
{
    private NodeId _afterNode = NodeId.None;
    private NodeId _beforeSlotNode = NodeId.None;
    private int _capturedPointerId = -1;

    /// <summary>Outer frame <see cref="NodeId"/>.</summary>
    public NodeId FrameNode { get; private set; } = NodeId.None;

    /// <summary>Clipped before-pane <see cref="NodeId"/>.</summary>
    public NodeId BeforeClipNode { get; private set; } = NodeId.None;

    /// <summary>Split divider bar <see cref="NodeId"/>.</summary>
    public NodeId DividerNode { get; private set; } = NodeId.None;

    /// <summary>True while a pointer drag gesture is actively adjusting the divider.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>Normalized split ratio clamped to <c>[0, 1]</c>.</summary>
    public float ClampedSplitRatio => float.IsFinite(SplitRatio) ? Math.Clamp(SplitRatio, 0f, 1f) : 0.5f;

    private float SafeHeightPx => float.IsFinite(HeightPx) && HeightPx >= 60f ? HeightPx : 240f;
    private string OrientationAttr => Orientation == ArcImageCompareOrientation.Vertical ? "vertical" : "horizontal";
    private ArcIconName HandleIcon => Orientation == ArcImageCompareOrientation.Vertical
        ? ArcIconName.GripHorizontal
        : ArcIconName.GripVertical;

    private void SyncLayerColors(NodeArena arena)
    {
        if (!BeforeClipNode.IsNone && arena.IsAlive(BeforeClipNode))
        {
            var decl = new StyleDeclaration();
            if (BeforeColor.HasValue) decl.Background = BeforeColor.Value;
            StyleResolver.SetInlineStyle(arena, BeforeClipNode, decl);
        }
        if (!_afterNode.IsNone && arena.IsAlive(_afterNode))
        {
            var decl = new StyleDeclaration();
            if (AfterColor.HasValue) decl.Background = AfterColor.Value;
            StyleResolver.SetInlineStyle(arena, _afterNode, decl);
        }
    }

    /// <summary>Sets <see cref="SplitRatio"/> clamped to <c>[0, 1]</c> and raises <see cref="OnSplitChange"/> when changed.</summary>
    public void SetSplitRatio(float ratio)
    {
        var clamped = float.IsFinite(ratio) ? Math.Clamp(ratio, 0f, 1f) : 0.5f;
        var prev = ClampedSplitRatio;
        SplitRatio = clamped;
        if (MathF.Abs(clamped - prev) > 0.0001f)
        {
            OnSplitChange?.Invoke(clamped);
        }
    }

    private void HandlePointerDown(RoutedEvent e)
    {
        if (e.PointerButton != 0) return;
        IsDragging = true;
        if (MountedArena is { } arena && !FrameNode.IsNone && arena.IsAlive(FrameNode))
        {
            _capturedPointerId = e.PointerId;
            arena.SetPointerCapture(FrameNode, e.PointerId);
        }
        UpdateRatioFromPointer(e.PointerX, e.PointerY);
    }

    private void HandlePointerMove(RoutedEvent e)
    {
        if (!IsDragging) return;
        UpdateRatioFromPointer(e.PointerX, e.PointerY);
    }

    private void HandlePointerUp(RoutedEvent _) => EndDrag();

    private void HandlePointerCancel(RoutedEvent _) => EndDrag();

    private void EndDrag()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena && !FrameNode.IsNone && arena.IsAlive(FrameNode))
        {
            arena.ReleasePointerCapture(FrameNode, _capturedPointerId);
        }
        _capturedPointerId = -1;
        IsDragging = false;
    }

    private void UpdateRatioFromPointer(float pointerX, float pointerY)
    {
        if (MountedArena is not { } arena || FrameNode.IsNone || !arena.IsAlive(FrameNode))
        {
            return;
        }

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, FrameNode);
        if (Orientation == ArcImageCompareOrientation.Vertical)
        {
            var h = box.Height > 0f ? box.Height : SafeHeightPx;
            if (h <= 0f) return;
            SetSplitRatio((pointerY - box.Y) / h);
        }
        else
        {
            if (box.Width <= 0f) return;
            SetSplitRatio((pointerX - box.X) / box.Width);
        }
    }

    private void HandleKeyDown(RoutedEvent e)
    {
        var step = float.IsFinite(KeyboardStep) && KeyboardStep > 0f ? Math.Clamp(KeyboardStep, 0.01f, 0.5f) : 0.05f;
        var key = (VirtualKey)e.KeyCode;
        var vertical = Orientation == ArcImageCompareOrientation.Vertical;

        if ((!vertical && key == VirtualKey.Left) || (vertical && key == VirtualKey.Up))
        {
            e.PreventDefault();
            SetSplitRatio(ClampedSplitRatio - step);
        }
        else if ((!vertical && key == VirtualKey.Right) || (vertical && key == VirtualKey.Down))
        {
            e.PreventDefault();
            SetSplitRatio(ClampedSplitRatio + step);
        }
        else if (key == VirtualKey.Home)
        {
            e.PreventDefault();
            SetSplitRatio(0f);
        }
        else if (key == VirtualKey.End)
        {
            e.PreventDefault();
            SetSplitRatio(1f);
        }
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
            _ = SplitRatio;
            _ = Orientation;
            _ = BeforeColor;
            _ = AfterColor;
            SyncCompareGeometry(arena);
            SyncLayerColors(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void SyncCompareGeometry(NodeArena arena)
    {
        var ratio = ClampedSplitRatio;
        var pct = ratio * 100f;
        var vertical = Orientation == ArcImageCompareOrientation.Vertical;
        var table = LayoutStyleTable.For(arena);

        if (!BeforeClipNode.IsNone && arena.IsAlive(BeforeClipNode))
        {
            ref var clip = ref table.GetMut(arena, BeforeClipNode);
            clip.Position = PositionType.Absolute;
            clip.SetOverflow(OverflowMode.Hidden);
            clip.InsetTop = LayoutLength.Px(0f);
            clip.InsetLeft = LayoutLength.Px(0f);
            if (vertical)
            {
                clip.InsetRight = LayoutLength.Px(0f);
                clip.InsetBottom = LayoutLength.Auto;
                clip.Width = LayoutLength.Percent(100f);
                clip.Height = LayoutLength.Percent(pct);
            }
            else
            {
                clip.InsetBottom = LayoutLength.Px(0f);
                clip.InsetRight = LayoutLength.Auto;
                clip.Width = LayoutLength.Percent(pct);
                clip.Height = LayoutLength.Percent(100f);
            }
            arena.MarkDirty(BeforeClipNode, DirtyFlags.Layout);
        }

        if (!_beforeSlotNode.IsNone && arena.IsAlive(_beforeSlotNode))
        {
            ref var slot = ref table.GetMut(arena, _beforeSlotNode);
            slot.Position = PositionType.Absolute;
            slot.InsetTop = LayoutLength.Px(0f);
            slot.InsetLeft = LayoutLength.Px(0f);
            slot.InsetRight = LayoutLength.Auto;
            slot.InsetBottom = LayoutLength.Auto;
            var inversePct = ratio > 0.001f ? LayoutLength.Percent(100f / ratio) : LayoutLength.Px(0f);
            if (vertical)
            {
                slot.Width = LayoutLength.Percent(100f);
                slot.Height = inversePct;
            }
            else
            {
                slot.Width = inversePct;
                slot.Height = LayoutLength.Percent(100f);
            }
            arena.MarkDirty(_beforeSlotNode, DirtyFlags.Layout);
        }

        if (!DividerNode.IsNone && arena.IsAlive(DividerNode))
        {
            ref var div = ref table.GetMut(arena, DividerNode);
            div.Position = PositionType.Absolute;
            div.SetZIndex(5);
            if (vertical)
            {
                div.InsetTop = LayoutLength.Percent(pct);
                div.InsetLeft = LayoutLength.Px(0f);
                div.InsetRight = LayoutLength.Px(0f);
                div.InsetBottom = LayoutLength.Auto;
                div.Width = LayoutLength.Percent(100f);
                div.Height = LayoutLength.Px(2f);
            }
            else
            {
                div.InsetLeft = LayoutLength.Percent(pct);
                div.InsetTop = LayoutLength.Px(0f);
                div.InsetBottom = LayoutLength.Px(0f);
                div.InsetRight = LayoutLength.Auto;
                div.Width = LayoutLength.Px(2f);
                div.Height = LayoutLength.Percent(100f);
            }
            arena.MarkDirty(DividerNode, DirtyFlags.Layout);
        }
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var alias = theme.Alias;
        var globalPatch = config?.GlobalTokenOverride ?? default;
        var token = ArcMediaToken.FromAlias(in alias, in globalPatch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, globalPatch.GetHash());
        SyncCompareGeometry(arena);
        SyncLayerColors(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        var pct = MathF.Round(ClampedSplitRatio * 100f);
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Image Compare",
            value: string.Create(CultureInfo.InvariantCulture, $"{pct:0}%"));
    }
}
