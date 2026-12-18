using WowUI.Core;

namespace WowUI.Controls;

/// <summary>
/// Virtualized viewport range calculator enabling O(visible) rendering for 100k+ item lists.
/// </summary>
public readonly record struct VirtualRange(int StartIndex, int EndIndexExclusive, float TopSpacerHeight, float BottomSpacerHeight);

public static class VirtualListEngine
{
    public static VirtualRange ComputeRange(int totalItems, float itemHeight, float scrollOffsetY, float viewportHeight, int overscan = 3)
    {
        if (totalItems <= 0 || !float.IsFinite(itemHeight) || itemHeight <= 0f)
            return new VirtualRange(0, 0, 0f, 0f);

        var safeOverscan = Math.Max(0, overscan);
        var safeScroll = float.IsFinite(scrollOffsetY) ? MathF.Max(0f, scrollOffsetY) : 0f;
        var safeViewport = float.IsFinite(viewportHeight) ? MathF.Max(0f, viewportHeight) : 0f;

        var rawFirst = MathF.Floor(safeScroll / itemHeight) - safeOverscan;
        var firstVisible = rawFirst <= 0f
            ? 0
            : (rawFirst >= totalItems ? totalItems : (int)rawFirst);

        var visibleCountDouble = Math.Ceiling((double)safeViewport / itemHeight) + safeOverscan * 2.0 + 1.0;
        var visibleCount = visibleCountDouble >= totalItems ? totalItems : Math.Max(0, (int)visibleCountDouble);
        var endExclusive = Math.Min(totalItems, firstVisible + visibleCount);
        if (endExclusive < firstVisible) endExclusive = firstVisible;

        var topSpacer = firstVisible * itemHeight;
        var bottomSpacer = Math.Max(0, totalItems - endExclusive) * itemHeight;
        return new VirtualRange(firstVisible, endExclusive, topSpacer, bottomSpacer);
    }
}

/// <summary>
/// Overlay/Portal anchor registry supporting Modals, Drawers, Tooltips, Popovers, and AntD Select dropdowns.
/// </summary>
public sealed class PortalHost(NodeArena arena, NodeId overlayLayerRoot)
{
    public NodeId MountPortal(ElementTag tag, string debugName)
    {
        var node = arena.CreateNode(tag, debugName);
        arena.SetBoundaries(node, NodeBoundaryFlags.RepaintBoundary);
        arena.AppendChild(overlayLayerRoot, node);
        return node;
    }

    public void UnmountPortal(NodeId portalNode) => arena.DestroySubtree(portalNode);
}
