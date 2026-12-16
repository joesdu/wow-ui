using WowUI.Core;

namespace WowUI.Layout;

public readonly record struct LayoutPassStats(int NodesLaidOut, int RelayoutBoundariesHit);

/// <summary>
/// Pure C# zero-FFI Flexbox layout engine operating directly on NodeArena's contiguous SoA arrays.
/// Compiles cleanly across all 6 platforms (Win/Mac/Linux/Android/iOS/WebAssembly) without native FFI ping-pong.
/// </summary>
public sealed class FlexLayoutEngine
{
    public LayoutPassStats ComputeLayout(NodeArena arena, NodeId root, float viewportWidth, float viewportHeight)
    {
        var laidOut = 0;
        var boundariesHit = 0;
        LayoutNode(arena, root, 0, 0, viewportWidth, viewportHeight, ref laidOut, ref boundariesHit);
        return new LayoutPassStats(laidOut, boundariesHit);
    }

    private static void LayoutNode(
        NodeArena arena,
        NodeId node,
        float originX,
        float originY,
        float availWidth,
        float availHeight,
        ref int laidOut,
        ref int boundariesHit)
    {
        ref var spec = ref arena.GetLayoutSpec(node);
        ref var box = ref arena.GetBoxModel(node);

        var width = spec.HasExplicitWidth ? spec.Width : MathF.Max(spec.MinWidth, availWidth - spec.Margin.Horizontal);
        var height = spec.HasExplicitHeight ? spec.Height : MathF.Max(spec.MinHeight, availHeight - spec.Margin.Vertical);
        var nextBorderBox = new LayoutRect(
            originX + spec.Margin.Left,
            originY + spec.Margin.Top,
            MathF.Max(0, width),
            MathF.Max(0, height));

        var dirty = arena.GetDirty(node);
        var boxChanged = box.BorderBox != nextBorderBox
            || box.Margin != spec.Margin
            || box.Border != spec.Border
            || box.Padding != spec.Padding;

        if ((dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeDirty)) == 0 && !boxChanged)
        {
            return;
        }

        if ((arena.GetBoundaries(node) & NodeBoundaryFlags.RelayoutBoundary) != 0)
        {
            boundariesHit++;
        }

        box.Margin = spec.Margin;
        box.Border = spec.Border;
        box.Padding = spec.Padding;
        box.BorderBox = nextBorderBox;
        laidOut++;

        var topology = arena.GetTopology(node);
        if (topology.ChildCount > 0)
        {
            var content = box.ContentBox;
            var isRow = spec.IsFlexRow;
            var gapTotal = spec.Gap * Math.Max(0, topology.ChildCount - 1);

            // First pass: measure fixed children and sum flex-grow weights
            float fixedMain = 0f;
            float totalGrow = 0f;
            var child = topology.FirstChild;
            while (!child.IsNone)
            {
                ref var cs = ref arena.GetLayoutSpec(child);
                if (isRow)
                {
                    if (cs.HasExplicitWidth) fixedMain += cs.Width + cs.Margin.Horizontal;
                    else if (cs.FlexGrow > 0f) totalGrow += cs.FlexGrow;
                    else fixedMain += MeasureIntrinsicWidth(arena, child) + cs.Margin.Horizontal;
                }
                else
                {
                    if (cs.HasExplicitHeight) fixedMain += cs.Height + cs.Margin.Vertical;
                    else if (cs.FlexGrow > 0f) totalGrow += cs.FlexGrow;
                    else fixedMain += MeasureIntrinsicHeight(arena, child) + cs.Margin.Vertical;
                }
                child = arena.GetTopology(child).NextSibling;
            }

            var mainAvail = MathF.Max(0f, (isRow ? content.Width : content.Height) - fixedMain - gapTotal);
            float cursorMain = 0f;

            // Justify-content offset (Center = 1, End = 2)
            if (totalGrow == 0f)
            {
                if (spec.JustifyContent == 1) cursorMain = mainAvail * 0.5f;
                else if (spec.JustifyContent == 2) cursorMain = mainAvail;
            }

            // Second pass: place children along main/cross axis
            child = topology.FirstChild;
            while (!child.IsNone)
            {
                ref var cs = ref arena.GetLayoutSpec(child);
                float childW, childH;
                if (isRow)
                {
                    childW = cs.HasExplicitWidth
                        ? cs.Width
                        : (cs.FlexGrow > 0f && totalGrow > 0f
                            ? MathF.Max(0, mainAvail * (cs.FlexGrow / totalGrow) - cs.Margin.Horizontal)
                            : MeasureIntrinsicWidth(arena, child));
                    childH = cs.HasExplicitHeight ? cs.Height : MathF.Max(0, content.Height - cs.Margin.Vertical);

                    var crossOffset = spec.AlignItems == 2 ? (content.Height - childH) * 0.5f
                        : spec.AlignItems == 3 ? (content.Height - childH)
                        : 0f;

                    LayoutNode(arena, child, content.X + cursorMain, content.Y + crossOffset, childW + cs.Margin.Horizontal, childH + cs.Margin.Vertical, ref laidOut, ref boundariesHit);
                    cursorMain += childW + cs.Margin.Horizontal + spec.Gap;
                }
                else
                {
                    childH = cs.HasExplicitHeight
                        ? cs.Height
                        : (cs.FlexGrow > 0f && totalGrow > 0f
                            ? MathF.Max(0, mainAvail * (cs.FlexGrow / totalGrow) - cs.Margin.Vertical)
                            : MeasureIntrinsicHeight(arena, child));
                    childW = cs.HasExplicitWidth ? cs.Width : MathF.Max(0, content.Width - cs.Margin.Horizontal);

                    var crossOffset = spec.AlignItems == 2 ? (content.Width - childW) * 0.5f
                        : spec.AlignItems == 3 ? (content.Width - childW)
                        : 0f;

                    LayoutNode(arena, child, content.X + crossOffset, content.Y + cursorMain, childW + cs.Margin.Horizontal, childH + cs.Margin.Vertical, ref laidOut, ref boundariesHit);
                    cursorMain += childH + cs.Margin.Vertical + spec.Gap;
                }

                child = arena.GetTopology(child).NextSibling;
            }
        }

        arena.ClearDirty(node, DirtyFlags.Layout | DirtyFlags.SubtreeDirty);
    }

    private static float MeasureIntrinsicWidth(NodeArena arena, NodeId node)
    {
        if (arena.GetTag(node) == ElementTag.Text)
        {
            var text = arena.GetText(node);
            var fontSize = arena.GetVisualStyle(node).FontSize;
            return string.IsNullOrEmpty(text) ? 0f : text.Length * fontSize * 0.6f;
        }

        ref var spec = ref arena.GetLayoutSpec(node);
        if (spec.HasExplicitWidth) return spec.Width;

        var top = arena.GetTopology(node);
        if (top.ChildCount > 0)
        {
            float contentW = 0f;
            var child = top.FirstChild;
            while (!child.IsNone)
            {
                ref var cs = ref arena.GetLayoutSpec(child);
                var cw = MeasureIntrinsicWidth(arena, child) + cs.Margin.Horizontal;
                contentW = spec.IsFlexRow ? (contentW + cw) : MathF.Max(contentW, cw);
                child = arena.GetTopology(child).NextSibling;
            }
            if (spec.IsFlexRow) contentW += spec.Gap * Math.Max(0, top.ChildCount - 1);
            return MathF.Max(spec.MinWidth, contentW + spec.Padding.Horizontal + spec.Border.Horizontal);
        }

        return spec.MinWidth > 0 ? spec.MinWidth : 100f;
    }

    private static float MeasureIntrinsicHeight(NodeArena arena, NodeId node)
    {
        if (arena.GetTag(node) == ElementTag.Text)
        {
            var fontSize = arena.GetVisualStyle(node).FontSize;
            return fontSize * 1.6f;
        }

        ref var spec = ref arena.GetLayoutSpec(node);
        if (spec.HasExplicitHeight) return spec.Height;

        var top = arena.GetTopology(node);
        if (top.ChildCount > 0)
        {
            float contentH = 0f;
            var child = top.FirstChild;
            while (!child.IsNone)
            {
                ref var cs = ref arena.GetLayoutSpec(child);
                var ch = MeasureIntrinsicHeight(arena, child) + cs.Margin.Vertical;
                contentH = spec.IsFlexRow ? MathF.Max(contentH, ch) : (contentH + ch);
                child = arena.GetTopology(child).NextSibling;
            }
            if (!spec.IsFlexRow) contentH += spec.Gap * Math.Max(0, top.ChildCount - 1);
            return MathF.Max(spec.MinHeight, contentH + spec.Padding.Vertical + spec.Border.Vertical);
        }

        return spec.MinHeight > 0 ? spec.MinHeight : 32f;
    }
}
