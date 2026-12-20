using WowUI.Core;
using WowUI.Layout;

namespace WowUI.Controls;

/// <summary>
/// Twelve canonical anchor-relative popup placements matching Ant Design v5 placement semantics.
/// </summary>
public enum OverlayPlacement : byte
{
    /// <summary>Above the anchor, aligned to the anchor's left edge.</summary>
    TopLeft = 0,

    /// <summary>Above the anchor, horizontally centered.</summary>
    Top = 1,

    /// <summary>Above the anchor, aligned to the anchor's right edge.</summary>
    TopRight = 2,

    /// <summary>Below the anchor, aligned to the anchor's left edge.</summary>
    BottomLeft = 3,

    /// <summary>Below the anchor, horizontally centered.</summary>
    Bottom = 4,

    /// <summary>Below the anchor, aligned to the anchor's right edge.</summary>
    BottomRight = 5,

    /// <summary>To the left of the anchor, aligned to the anchor's top edge.</summary>
    LeftTop = 6,

    /// <summary>To the left of the anchor, vertically centered.</summary>
    Left = 7,

    /// <summary>To the left of the anchor, aligned to the anchor's bottom edge.</summary>
    LeftBottom = 8,

    /// <summary>To the right of the anchor, aligned to the anchor's top edge.</summary>
    RightTop = 9,

    /// <summary>To the right of the anchor, vertically centered.</summary>
    Right = 10,

    /// <summary>To the right of the anchor, aligned to the anchor's bottom edge.</summary>
    RightBottom = 11
}

/// <summary>
/// Zero-allocation input parameters for <see cref="OverlayPositioner.Compute"/>.
/// </summary>
public readonly record struct OverlayPlacementRequest(
    LayoutRect AnchorRect,
    float PopupWidth,
    float PopupHeight,
    LayoutRect ViewportRect,
    OverlayPlacement Placement = OverlayPlacement.BottomLeft,
    float Offset = 4f,
    float ViewportPadding = 8f,
    bool AutoFlip = true,
    bool AutoShift = true,
    float ArrowSize = 0f,
    float ArrowPadding = 8f);

/// <summary>
/// Zero-allocation output computed by <see cref="OverlayPositioner.Compute"/>.
/// </summary>
public readonly record struct OverlayPlacementResult(
    LayoutRect PopupRect,
    OverlayPlacement ResolvedPlacement,
    float ArrowOffsetX,
    float ArrowOffsetY,
    bool WasFlipped,
    bool WasShifted)
{
    /// <summary>
    /// Cross-axis arrow offset relative to <see cref="PopupRect"/>'s top-left corner:
    /// horizontal offset (<see cref="ArrowOffsetX"/>) for <c>Top*</c>/<c>Bottom*</c> placements,
    /// vertical offset (<see cref="ArrowOffsetY"/>) for <c>Left*</c>/<c>Right*</c> placements.
    /// </summary>
    public float ArrowOffset => OverlayPositioner.IsVerticalSide(ResolvedPlacement) ? ArrowOffsetX : ArrowOffsetY;
}

/// <summary>
/// Pure C#, zero-allocation 12-placement floating overlay positioning engine supporting
/// gap offset, viewport padding, primary-axis <c>AutoFlip</c>, cross-axis <c>AutoShift</c>,
/// and anchor-aligned arrow offset calculation.
/// </summary>
public static class OverlayPositioner
{
    private const float ShiftEpsilon = 0.0001f;

    /// <summary>
    /// Computes the resolved popup rectangle, final placement (after optional primary-axis flip),
    /// and clamped arrow coordinates pointing toward the anchor center.
    /// </summary>
    public static OverlayPlacementResult Compute(OverlayPlacementRequest request)
    {
        var anchor = request.AnchorRect;
        var viewport = request.ViewportRect;
        var popupW = float.IsFinite(request.PopupWidth) ? MathF.Max(0f, request.PopupWidth) : 0f;
        var popupH = float.IsFinite(request.PopupHeight) ? MathF.Max(0f, request.PopupHeight) : 0f;
        var offset = float.IsFinite(request.Offset) ? request.Offset : 0f;
        var pad = float.IsFinite(request.ViewportPadding) ? MathF.Max(0f, request.ViewportPadding) : 0f;

        var safePadX = MathF.Min(pad, MathF.Max(0f, viewport.Width * 0.5f));
        var safePadY = MathF.Min(pad, MathF.Max(0f, viewport.Height * 0.5f));
        var minX = viewport.X + safePadX;
        var maxX = viewport.Right - safePadX;
        var minY = viewport.Y + safePadY;
        var maxY = viewport.Bottom - safePadY;

        var resolved = request.Placement;
        ComputeRawCoordinates(anchor, popupW, popupH, offset, resolved, out var x, out var y);

        var wasFlipped = false;
        if (request.AutoFlip)
        {
            var originalOverflow = ComputePrimaryAxisOverflow(resolved, x, y, popupW, popupH, minX, maxX, minY, maxY);
            if (originalOverflow > ShiftEpsilon)
            {
                var flipped = Flip(resolved);
                ComputeRawCoordinates(anchor, popupW, popupH, offset, flipped, out var fx, out var fy);
                var flippedOverflow = ComputePrimaryAxisOverflow(flipped, fx, fy, popupW, popupH, minX, maxX, minY, maxY);
                if (flippedOverflow < originalOverflow - ShiftEpsilon)
                {
                    resolved = flipped;
                    x = fx;
                    y = fy;
                    wasFlipped = true;
                }
            }
        }

        var wasShifted = false;
        if (request.AutoShift)
        {
            if (IsVerticalSide(resolved))
            {
                var availableW = maxX - minX;
                var shiftedX = popupW <= availableW
                    ? Math.Clamp(x, minX, maxX - popupW)
                    : minX;

                if (MathF.Abs(shiftedX - x) > ShiftEpsilon)
                {
                    x = shiftedX;
                    wasShifted = true;
                }
            }
            else
            {
                var availableH = maxY - minY;
                var shiftedY = popupH <= availableH
                    ? Math.Clamp(y, minY, maxY - popupH)
                    : minY;

                if (MathF.Abs(shiftedY - y) > ShiftEpsilon)
                {
                    y = shiftedY;
                    wasShifted = true;
                }
            }
        }

        var arrowPad = float.IsFinite(request.ArrowPadding) ? MathF.Max(0f, request.ArrowPadding) : 0f;
        var arrowHalf = float.IsFinite(request.ArrowSize) ? MathF.Max(0f, request.ArrowSize * 0.5f) : 0f;
        var anchorCenterX = anchor.X + anchor.Width * 0.5f;
        var anchorCenterY = anchor.Y + anchor.Height * 0.5f;

        float arrowX;
        float arrowY;
        if (IsVerticalSide(resolved))
        {
            var margin = MathF.Min(arrowPad + arrowHalf, popupW * 0.5f);
            arrowX = Math.Clamp(anchorCenterX - x, margin, popupW - margin);
            arrowY = IsTopSide(resolved) ? popupH : 0f;
        }
        else
        {
            var margin = MathF.Min(arrowPad + arrowHalf, popupH * 0.5f);
            arrowX = IsLeftSide(resolved) ? popupW : 0f;
            arrowY = Math.Clamp(anchorCenterY - y, margin, popupH - margin);
        }

        return new OverlayPlacementResult(
            new LayoutRect(x, y, popupW, popupH),
            resolved,
            arrowX,
            arrowY,
            wasFlipped,
            wasShifted);
    }

    /// <summary>Returns the opposite primary-axis placement (preserving cross-axis alignment).</summary>
    public static OverlayPlacement Flip(OverlayPlacement placement) => placement switch
    {
        OverlayPlacement.TopLeft => OverlayPlacement.BottomLeft,
        OverlayPlacement.Top => OverlayPlacement.Bottom,
        OverlayPlacement.TopRight => OverlayPlacement.BottomRight,
        OverlayPlacement.BottomLeft => OverlayPlacement.TopLeft,
        OverlayPlacement.Bottom => OverlayPlacement.Top,
        OverlayPlacement.BottomRight => OverlayPlacement.TopRight,
        OverlayPlacement.LeftTop => OverlayPlacement.RightTop,
        OverlayPlacement.Left => OverlayPlacement.Right,
        OverlayPlacement.LeftBottom => OverlayPlacement.RightBottom,
        OverlayPlacement.RightTop => OverlayPlacement.LeftTop,
        OverlayPlacement.Right => OverlayPlacement.Left,
        OverlayPlacement.RightBottom => OverlayPlacement.LeftBottom,
        _ => OverlayPlacement.BottomLeft
    };

    /// <summary>True when <paramref name="placement"/> lies on the top or bottom side of the anchor.</summary>
    public static bool IsVerticalSide(OverlayPlacement placement)
        => placement is OverlayPlacement.TopLeft or OverlayPlacement.Top or OverlayPlacement.TopRight
            or OverlayPlacement.BottomLeft or OverlayPlacement.Bottom or OverlayPlacement.BottomRight;

    /// <summary>True when <paramref name="placement"/> lies above the anchor.</summary>
    public static bool IsTopSide(OverlayPlacement placement)
        => placement is OverlayPlacement.TopLeft or OverlayPlacement.Top or OverlayPlacement.TopRight;

    /// <summary>True when <paramref name="placement"/> lies below the anchor.</summary>
    public static bool IsBottomSide(OverlayPlacement placement)
        => placement is OverlayPlacement.BottomLeft or OverlayPlacement.Bottom or OverlayPlacement.BottomRight;

    /// <summary>True when <paramref name="placement"/> lies to the left of the anchor.</summary>
    public static bool IsLeftSide(OverlayPlacement placement)
        => placement is OverlayPlacement.LeftTop or OverlayPlacement.Left or OverlayPlacement.LeftBottom;

    /// <summary>True when <paramref name="placement"/> lies to the right of the anchor.</summary>
    public static bool IsRightSide(OverlayPlacement placement)
        => placement is OverlayPlacement.RightTop or OverlayPlacement.Right or OverlayPlacement.RightBottom;

    /// <summary>
    /// Computes the viewport-space bounding rectangle of <paramref name="node"/> by adjusting its layout
    /// <see cref="NodeBoxModel.BorderBox"/> for any scrollable ancestor offsets (stopping at <c>position: fixed</c>).
    /// </summary>
    public static LayoutRect ComputeNodeViewportRect(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!arena.IsAlive(node))
        {
            return default;
        }

        var rect = arena.GetBoxModel(node).BorderBox;
        ref var selfVis = ref arena.GetVisualStyle(node);
        var x = rect.X + selfVis.TranslateX;
        var y = rect.Y + selfVis.TranslateY;

        LayoutStyleTable.TryGetTable(arena, out var extTable);
        if (extTable is not null
            && extTable.TryGetOverflowAndScroll(node, out _, out _, out _, out _, out var selfPos)
            && selfPos == PositionType.Fixed)
        {
            return new LayoutRect(x, y, rect.Width, rect.Height);
        }

        var parent = arena.GetTopology(node).Parent;
        while (!parent.IsNone && arena.IsAlive(parent))
        {
            ref var parentVis = ref arena.GetVisualStyle(parent);
            x += parentVis.TranslateX;
            y += parentVis.TranslateY;

            if (extTable is not null
                && extTable.TryGetOverflowAndScroll(parent, out _, out _, out var scrollX, out var scrollY, out var parentPos))
            {
                x -= scrollX;
                y -= scrollY;
                if (parentPos == PositionType.Fixed)
                {
                    break;
                }
            }
            parent = arena.GetTopology(parent).Parent;
        }

        return new LayoutRect(x, y, rect.Width, rect.Height);
    }

    private static void ComputeRawCoordinates(
        LayoutRect anchor,
        float popupW,
        float popupH,
        float offset,
        OverlayPlacement placement,
        out float x,
        out float y)
    {
        switch (placement)
        {
            case OverlayPlacement.TopLeft:
                x = anchor.X;
                y = anchor.Y - offset - popupH;
                break;
            case OverlayPlacement.Top:
                x = anchor.X + (anchor.Width - popupW) * 0.5f;
                y = anchor.Y - offset - popupH;
                break;
            case OverlayPlacement.TopRight:
                x = anchor.Right - popupW;
                y = anchor.Y - offset - popupH;
                break;

            case OverlayPlacement.BottomLeft:
                x = anchor.X;
                y = anchor.Bottom + offset;
                break;
            case OverlayPlacement.Bottom:
                x = anchor.X + (anchor.Width - popupW) * 0.5f;
                y = anchor.Bottom + offset;
                break;
            case OverlayPlacement.BottomRight:
                x = anchor.Right - popupW;
                y = anchor.Bottom + offset;
                break;

            case OverlayPlacement.LeftTop:
                x = anchor.X - offset - popupW;
                y = anchor.Y;
                break;
            case OverlayPlacement.Left:
                x = anchor.X - offset - popupW;
                y = anchor.Y + (anchor.Height - popupH) * 0.5f;
                break;
            case OverlayPlacement.LeftBottom:
                x = anchor.X - offset - popupW;
                y = anchor.Bottom - popupH;
                break;

            case OverlayPlacement.RightTop:
                x = anchor.Right + offset;
                y = anchor.Y;
                break;
            case OverlayPlacement.Right:
                x = anchor.Right + offset;
                y = anchor.Y + (anchor.Height - popupH) * 0.5f;
                break;
            case OverlayPlacement.RightBottom:
                x = anchor.Right + offset;
                y = anchor.Bottom - popupH;
                break;

            default:
                x = anchor.X;
                y = anchor.Bottom + offset;
                break;
        }
    }

    private static float ComputePrimaryAxisOverflow(
        OverlayPlacement placement,
        float x,
        float y,
        float popupW,
        float popupH,
        float minX,
        float maxX,
        float minY,
        float maxY) => placement switch
    {
        OverlayPlacement.TopLeft or OverlayPlacement.Top or OverlayPlacement.TopRight
            => MathF.Max(0f, minY - y),
        OverlayPlacement.BottomLeft or OverlayPlacement.Bottom or OverlayPlacement.BottomRight
            => MathF.Max(0f, (y + popupH) - maxY),
        OverlayPlacement.LeftTop or OverlayPlacement.Left or OverlayPlacement.LeftBottom
            => MathF.Max(0f, minX - x),
        OverlayPlacement.RightTop or OverlayPlacement.Right or OverlayPlacement.RightBottom
            => MathF.Max(0f, (x + popupW) - maxX),
        _ => 0f
    };
}
