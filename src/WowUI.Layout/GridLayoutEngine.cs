using System.Buffers;
using WowUI.Core;

namespace WowUI.Layout;

/// <summary>
/// Pure C# zero-LINQ, <see cref="ArrayPool{T}"/>-backed W3C CSS Grid Layout Level 1 subset engine.
/// Invoked cleanly from <see cref="FlexLayoutEngine"/> when a container specifies
/// <see cref="LayoutDisplayMode.Grid"/>, supporting seamless Flex-in-Grid, Grid-in-Flex, and Grid-in-Grid nesting,
/// <see cref="NodeBoundaryFlags.RelayoutBoundary"/>, 9-slot measurement caching, <c>overflow: hidden | scroll</c>,
/// and <c>position: relative | absolute | fixed</c>.
/// </summary>
internal static class GridLayoutEngine
{
    private const float FloatEpsilon = 0.001f;

    private struct GridItem
    {
        public NodeId Node;
        public int SourceIndex;
        public int Order;
        public PositionType Position;

        public bool HasDefiniteRow;
        public bool HasDefiniteCol;
        public int RowStart;
        public int RowSpan;
        public int ColStart;
        public int ColSpan;

        public float MarginTop;
        public float MarginRight;
        public float MarginBottom;
        public float MarginLeft;

        public AutoMarginEdges AutoMargins;
        public AlignItems EffectiveAlign;
        public AlignItems EffectiveJustify;

        public float ResolvedAreaWidth;
        public float MeasuredWidthForRow;
        public bool HasMeasuredWidthForRow;

        public readonly float MarginHorizontal => MarginLeft + MarginRight;
        public readonly float MarginVertical => MarginTop + MarginBottom;
    }

    private struct GridTrack
    {
        public float BaseSize;
        public float GrowthLimit;
        public float PlannedIncrease;
        public float FlexMaxContent;
        public float Position;
        public float FlexFactor;
        public bool IsIntrinsicMin;
        public bool IsIntrinsicMax;
        public bool IsFlex;
        public bool Frozen;
        public bool HasFiniteGrowthProposal;
    }

    private readonly struct GridItemOrderComparer : IComparer<GridItem>
    {
        public int Compare(GridItem x, GridItem y)
        {
            var cmp = x.Order.CompareTo(y.Order);
            return cmp != 0 ? cmp : x.SourceIndex.CompareTo(y.SourceIndex);
        }
    }

    /// <summary>Pooled 2D occupancy bitset for W3C CSS Grid L1 §8.5 auto-placement (zero steady-state GC allocation).</summary>
    private struct OccupancyGrid : IDisposable
    {
        private byte[]? _cells;
        private int _capCols;
        private int _capRows;

        public OccupancyGrid(int initialCols, int initialRows)
        {
            _capCols = Math.Max(4, initialCols);
            _capRows = Math.Max(4, initialRows);
            var len = _capCols * _capRows;
            _cells = ArrayPool<byte>.Shared.Rent(len);
            _cells.AsSpan(0, len).Clear();
        }

        public readonly bool IsAreaFree(int row, int col, int rowSpan, int colSpan)
        {
            if (_cells is null) return true;
            var rEnd = Math.Min(row + rowSpan, _capRows);
            var cEnd = Math.Min(col + colSpan, _capCols);
            for (var r = row; r < rEnd; r++)
            {
                var rowBase = r * _capCols;
                for (var c = col; c < cEnd; c++)
                {
                    if (_cells[rowBase + c] != 0)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        public void Occupy(int row, int col, int rowSpan, int colSpan)
        {
            EnsureCapacity(col + colSpan, row + rowSpan);
            var cells = _cells!;
            var rEnd = row + rowSpan;
            var cEnd = col + colSpan;
            for (var r = row; r < rEnd; r++)
            {
                var rowBase = r * _capCols;
                for (var c = col; c < cEnd; c++)
                {
                    cells[rowBase + c] = 1;
                }
            }
        }

        private void EnsureCapacity(int minCols, int minRows)
        {
            if (minCols <= _capCols && minRows <= _capRows) return;

            var nextCols = _capCols;
            while (nextCols < minCols) nextCols *= 2;
            var nextRows = _capRows;
            while (nextRows < minRows) nextRows *= 2;

            var nextLen = nextCols * nextRows;
            var next = ArrayPool<byte>.Shared.Rent(nextLen);
            next.AsSpan(0, nextLen).Clear();

            if (_cells is not null)
            {
                for (var r = 0; r < _capRows; r++)
                {
                    _cells.AsSpan(r * _capCols, _capCols).CopyTo(next.AsSpan(r * nextCols, _capCols));
                }
                ArrayPool<byte>.Shared.Return(_cells, clearArray: false);
            }

            _cells = next;
            _capCols = nextCols;
            _capRows = nextRows;
        }

        public void Dispose()
        {
            if (_cells is not null)
            {
                ArrayPool<byte>.Shared.Return(_cells, clearArray: false);
                _cells = null;
                _capCols = 0;
                _capRows = 0;
            }
        }
    }

    internal static FlexLayoutEngine.Size2F ComputeGridContainer(
        FlexLayoutEngine engine,
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        NodeId node,
        in NodeLayoutSpec spec,
        in ExtendedLayoutStyle ext,
        FlexLayoutEngine.RunMode mode,
        float knownWidth,
        float knownHeight,
        bool hasDefiniteWidthForPercent,
        bool hasDefiniteHeightForPercent,
        FlexLayoutEngine.AvailableSpace availWidth,
        FlexLayoutEngine.AvailableSpace availHeight,
        float minWidth,
        float maxWidth,
        float minHeight,
        float maxHeight,
        float originX,
        float originY,
        LayoutRect viewportRect,
        LayoutRect absContainingBlock,
        ref int laidOut,
        ref int boundariesHit,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        var isRtl = spec.Direction == LayoutDirection.Rtl;
        var justifyContent = ext.HasJustifyContent ? ext.JustifyContent : (JustifyContent)spec.JustifyContent;
        var alignItems = ext.HasAlignItems ? ext.AlignItems : (AlignItems)spec.AlignItems;
        var justifyItems = ext.JustifyItems;
        var alignContent = ext.AlignContent;

        var colGap = MathF.Max(0f, ext.HasColumnGap ? ext.ColumnGap : spec.Gap);
        var rowGap = MathF.Max(0f, ext.HasRowGap ? ext.RowGap : spec.Gap);

        var padBorderL = spec.Padding.Left + spec.Border.Left;
        var padBorderR = spec.Padding.Right + spec.Border.Right;
        var padBorderT = spec.Padding.Top + spec.Border.Top;
        var padBorderB = spec.Padding.Bottom + spec.Border.Bottom;
        var insetsH = padBorderL + padBorderR;
        var insetsV = padBorderT + padBorderB;

        var containerContentW = float.IsFinite(knownWidth) ? MathF.Max(0f, knownWidth - insetsH) : float.NaN;
        var containerContentH = float.IsFinite(knownHeight) ? MathF.Max(0f, knownHeight - insetsV) : float.NaN;
        var percentBasisW = hasDefiniteWidthForPercent ? containerContentW : float.NaN;
        var percentBasisH = hasDefiniteHeightForPercent ? containerContentH : float.NaN;

        var innerAvailW = FlexLayoutEngine.ComputeInnerAvailableSpace(knownWidth, availWidth, maxWidth, insetsH);
        var innerAvailH = FlexLayoutEngine.ComputeInnerAvailableSpace(knownHeight, availHeight, maxHeight, insetsV);

        var rawExplicitCols = ext.GridTemplateColumns;
        var rawExplicitRows = ext.GridTemplateRows;
        var colAutoFit = rawExplicitCols.AutoRepeatMode == GridAutoRepeatMode.AutoFit;
        var rowAutoFit = rawExplicitRows.AutoRepeatMode == GridAutoRepeatMode.AutoFit;
        var colBasisForAutoRepeat = float.IsFinite(containerContentW) ? containerContentW : (innerAvailW.IsDefinite ? innerAvailW.Value : 0f);
        var rowBasisForAutoRepeat = float.IsFinite(containerContentH) ? containerContentH : (innerAvailH.IsDefinite ? innerAvailH.Value : 0f);
        var explicitCols = rawExplicitCols.ResolveForContainer(colBasisForAutoRepeat, colGap, out var colAutoRepeatStart, out var colAutoRepeatEnd);
        var explicitRows = rawExplicitRows.ResolveForContainer(rowBasisForAutoRepeat, rowGap, out var rowAutoRepeatStart, out var rowAutoRepeatEnd);
        var gridAreas = ext.GridTemplateAreas;
        var autoColTrack = ext.GridAutoColumns;
        var autoRowTrack = ext.GridAutoRows;

        var topology = arena.GetTopology(node);
        var childCount = topology.ChildCount;

        GridItem[]? items = childCount > 0 ? ArrayPool<GridItem>.Shared.Rent(childCount) : null;
        NodeId[]? outOfFlow = null;
        var outOfFlowCount = 0;
        GridTrack[]? colTracks = null;
        GridTrack[]? rowTracks = null;

        try
        {
            // Step 1: Collect in-flow grid items & separate out-of-flow (absolute/fixed) children.
            var collected = 0;
            var needsSort = false;
            var prevOrder = int.MinValue;
            var child = topology.FirstChild;
            while (!child.IsNone)
            {
                var ce = extTable is not null ? extTable.GetUnchecked(child) : default;
                if (ce.Display == LayoutDisplayMode.None)
                {
                    if (mode == FlexLayoutEngine.RunMode.PerformLayout)
                    {
                        ref var hiddenBox = ref arena.GetBoxModel(child);
                        hiddenBox.Margin = default;
                        hiddenBox.Border = default;
                        hiddenBox.Padding = default;
                        hiddenBox.BorderBox = default;
                        arena.ClearDirty(child, DirtyFlags.Layout | DirtyFlags.SubtreeDirty);
                    }
                    child = arena.GetTopology(child).NextSibling;
                    continue;
                }
                if (ce.Position is PositionType.Absolute or PositionType.Fixed)
                {
                    if (mode == FlexLayoutEngine.RunMode.PerformLayout)
                    {
                        outOfFlow ??= ArrayPool<NodeId>.Shared.Rent(childCount);
                        outOfFlow[outOfFlowCount++] = child;
                    }
                    child = arena.GetTopology(child).NextSibling;
                    continue;
                }

                ref var cs = ref arena.GetLayoutSpec(child);
                var order = ce.Order;
                if (collected > 0 && order < prevOrder)
                {
                    needsSort = true;
                }
                prevOrder = order;

                ref var item = ref items![collected];
                item = default;
                item.Node = child;
                item.SourceIndex = collected;
                item.Order = order;
                item.Position = ce.Position;
                item.AutoMargins = ce.AutoMargins;
                item.EffectiveAlign = FlexLayoutEngine.ResolveAlignSelf(ce.AlignSelf, alignItems);
                item.EffectiveJustify = FlexLayoutEngine.ResolveAlignSelf(ce.JustifySelf, justifyItems);

                item.MarginTop = (ce.AutoMargins & AutoMarginEdges.Top) != 0 ? 0f : cs.Margin.Top;
                item.MarginRight = (ce.AutoMargins & AutoMarginEdges.Right) != 0 ? 0f : cs.Margin.Right;
                item.MarginBottom = (ce.AutoMargins & AutoMarginEdges.Bottom) != 0 ? 0f : cs.Margin.Bottom;
                item.MarginLeft = (ce.AutoMargins & AutoMarginEdges.Left) != 0 ? 0f : cs.Margin.Left;

                var effectivePlacement = ce.GridPlacement;
                if (gridAreas is not null && !string.IsNullOrEmpty(ce.GridAreaName) && gridAreas.TryGetArea(ce.GridAreaName, out var namedPlacement))
                {
                    effectivePlacement = namedPlacement;
                }

                var effectiveExplicitColCount = Math.Max(explicitCols.Count, gridAreas?.ColumnCount ?? 0);
                var effectiveExplicitRowCount = Math.Max(explicitRows.Count, gridAreas?.RowCount ?? 0);

                ResolveAxisPlacement(
                    effectivePlacement.RowStart,
                    effectivePlacement.RowEnd,
                    effectiveExplicitRowCount,
                    out item.HasDefiniteRow,
                    out item.RowStart,
                    out item.RowSpan);
                ResolveAxisPlacement(
                    effectivePlacement.ColumnStart,
                    effectivePlacement.ColumnEnd,
                    effectiveExplicitColCount,
                    out item.HasDefiniteCol,
                    out item.ColStart,
                    out item.ColSpan);

                collected++;
                child = arena.GetTopology(child).NextSibling;
            }

            if (needsSort && items is not null)
            {
                items.AsSpan(0, collected).Sort(default(GridItemOrderComparer));
            }

            // Step 2: Place all in-flow items onto the explicit/implicit grid (W3C CSS Grid L1 §8.5).
            var effectiveMinCols = Math.Max(explicitCols.Count, gridAreas?.ColumnCount ?? 0);
            var effectiveMinRows = Math.Max(explicitRows.Count, gridAreas?.RowCount ?? 0);
            int totalCols;
            int totalRows;
            if (collected == 0)
            {
                totalCols = effectiveMinCols;
                totalRows = effectiveMinRows;
            }
            else
            {
                PlaceGridItems(
                    items!,
                    collected,
                    effectiveMinCols,
                    effectiveMinRows,
                    ext.GridAutoFlow,
                    out totalCols,
                    out totalRows);
            }

            // Step 3a: Initialize & resolve column tracks (collapsing empty auto-fit tracks to 0px per CSS Grid L1 §7.2.3.2).
            if (totalCols > 0)
            {
                colTracks = ArrayPool<GridTrack>.Shared.Rent(totalCols);
                InitializeTracks(colTracks, totalCols, explicitCols, autoColTrack, percentBasisW);
                if (colAutoFit && colAutoRepeatEnd > colAutoRepeatStart)
                {
                    CollapseEmptyAutoFitTracks(colTracks, totalCols, colAutoRepeatStart, colAutoRepeatEnd, items, collected, isCol: true);
                }
                ResolveColumnTracks(
                    engine,
                    arena,
                    extTable,
                    cache,
                    items,
                    collected,
                    colTracks,
                    totalCols,
                    explicitRows,
                    autoRowTrack,
                    percentBasisW,
                    percentBasisH,
                    containerContentW,
                    innerAvailW,
                    innerAvailH,
                    colGap,
                    ref cacheStats);
            }

            var totalColGaps = colGap * Math.Max(0, totalCols - 1);
            var usedColsW = SumTrackBaseSizes(colTracks, totalCols) + totalColGaps;
            var extraColGap = 0f;
            var colStartCursorX = 0f;
            if (totalCols > 0 && colTracks is not null)
            {
                var freeCols = float.IsFinite(containerContentW) ? (containerContentW - usedColsW) : 0f;
                FlexLayoutEngine.ComputeDistribution(justifyContent, freeCols, totalCols, out colStartCursorX, out extraColGap);
            }
            var effectiveColGapForRows = colGap + extraColGap;

            // Step 3b: Initialize & resolve row tracks using finalized column area widths (including extraColGap for spanning items).
            if (totalRows > 0)
            {
                rowTracks = ArrayPool<GridTrack>.Shared.Rent(totalRows);
                InitializeTracks(rowTracks, totalRows, explicitRows, autoRowTrack, percentBasisH);
                if (rowAutoFit && rowAutoRepeatEnd > rowAutoRepeatStart)
                {
                    CollapseEmptyAutoFitTracks(rowTracks, totalRows, rowAutoRepeatStart, rowAutoRepeatEnd, items, collected, isCol: false);
                }
                ResolveRowTracks(
                    engine,
                    arena,
                    extTable,
                    cache,
                    items,
                    collected,
                    colTracks,
                    rowTracks,
                    totalRows,
                    percentBasisH,
                    containerContentH,
                    innerAvailH,
                    effectiveColGapForRows,
                    rowGap,
                    ref cacheStats);
            }

            var totalRowGaps = rowGap * Math.Max(0, totalRows - 1);
            var usedRowsH = SumTrackBaseSizes(rowTracks, totalRows) + totalRowGaps;

            // Short-circuit for ComputeSize mode.
            if (mode == FlexLayoutEngine.RunMode.ComputeSize)
            {
                var finalW = float.IsFinite(knownWidth)
                    ? knownWidth
                    : FlexLayoutEngine.ClampMinMax(usedColsW + insetsH, minWidth, maxWidth);
                var finalH = float.IsFinite(knownHeight)
                    ? knownHeight
                    : FlexLayoutEngine.ClampMinMax(usedRowsH + insetsV, minHeight, maxHeight);
                return new FlexLayoutEngine.Size2F(MathF.Max(0f, finalW), MathF.Max(0f, finalH));
            }

            // Step 4: Compute finalized track positions (justify-content / align-content + gaps + direction).
            if (totalCols > 0 && colTracks is not null)
            {
                var inlineContainerW = float.IsFinite(containerContentW) ? containerContentW : usedColsW;
                var cursorX = colStartCursorX;
                for (var c = 0; c < totalCols; c++)
                {
                    colTracks[c].Position = isRtl
                        ? (inlineContainerW - (cursorX + colTracks[c].BaseSize))
                        : cursorX;
                    cursorX += colTracks[c].BaseSize + colGap + extraColGap;
                }
            }

            if (totalRows > 0 && rowTracks is not null)
            {
                var freeRows = float.IsFinite(containerContentH) ? (containerContentH - usedRowsH) : 0f;
                float cursorY;
                float extraRowGap;
                if (alignContent == AlignContent.Stretch)
                {
                    cursorY = 0f;
                    extraRowGap = 0f;
                }
                else
                {
                    FlexLayoutEngine.ComputeAlignContentDistribution(alignContent, freeRows, totalRows, out cursorY, out extraRowGap);
                }

                for (var r = 0; r < totalRows; r++)
                {
                    rowTracks[r].Position = cursorY;
                    cursorY += rowTracks[r].BaseSize + rowGap + extraRowGap;
                }
            }

            // Step 5: Size, align, and recursively lay out every in-flow grid item inside its grid area.
            var contentX = originX + padBorderL;
            var contentY = originY + padBorderT;
            var nextAbsContainingBlock = FlexLayoutEngine.ComputeNextAbsContainingBlock(
                in spec,
                in ext,
                originX,
                originY,
                knownWidth,
                knownHeight,
                absContainingBlock);

            for (var i = 0; i < collected; i++)
            {
                ref var item = ref items![i];
                var lastCol = item.ColStart + item.ColSpan - 1;
                float areaX;
                float areaW;
                if (isRtl)
                {
                    areaX = colTracks![lastCol].Position;
                    areaW = MathF.Max(0f, (colTracks[item.ColStart].Position + colTracks[item.ColStart].BaseSize) - areaX);
                }
                else
                {
                    areaX = colTracks![item.ColStart].Position;
                    areaW = MathF.Max(0f, (colTracks[lastCol].Position + colTracks[lastCol].BaseSize) - areaX);
                }

                var areaY = rowTracks![item.RowStart].Position;
                var lastRow = item.RowStart + item.RowSpan - 1;
                var areaH = MathF.Max(0f, (rowTracks[lastRow].Position + rowTracks[lastRow].BaseSize) - areaY);

                ref var cs = ref arena.GetLayoutSpec(item.Node);
                var ce = extTable is not null ? extTable.GetUnchecked(item.Node) : default;

                var itemInsetsH = cs.Padding.Horizontal + cs.Border.Horizontal;
                var itemInsetsV = cs.Padding.Vertical + cs.Border.Vertical;
                var prevGridItemFs = LayoutLength.SetElementFontSize(arena.GetVisualStyle(item.Node).FontSize);
                float itemMinW, itemMaxW, itemMinH, itemMaxH, explicitW, explicitH;
                try
                {
                    itemMinW = MathF.Max(itemInsetsH, FlexLayoutEngine.ResolveMin(ce.MinWidth, cs.MinWidth, areaW));
                    itemMaxW = FlexLayoutEngine.ResolveMax(ce.MaxWidth, areaW);
                    itemMinH = MathF.Max(itemInsetsV, FlexLayoutEngine.ResolveMin(ce.MinHeight, cs.MinHeight, areaH));
                    itemMaxH = FlexLayoutEngine.ResolveMax(ce.MaxHeight, areaH);

                    var itemPct = engine.GetStylePercentDims(item.Node);
                    explicitW = FlexLayoutEngine.ResolveWidthDimension(ce.Width, cs.HasExplicitWidth, cs.Width, areaW, in itemPct);
                    explicitH = FlexLayoutEngine.ResolveHeightDimension(ce.Height, cs.HasExplicitHeight, cs.Height, areaH, in itemPct);
                }
                finally
                {
                    LayoutLength.SetElementFontSize(prevGridItemFs);
                }

                var autoL = (item.AutoMargins & AutoMarginEdges.Left) != 0;
                var autoR = (item.AutoMargins & AutoMarginEdges.Right) != 0;
                var autoT = (item.AutoMargins & AutoMarginEdges.Top) != 0;
                var autoB = (item.AutoMargins & AutoMarginEdges.Bottom) != 0;

                var mL = item.MarginLeft;
                var mR = item.MarginRight;
                var mT = item.MarginTop;
                var mB = item.MarginBottom;

                var isCb = ce.BoxSizing == LayoutBoxSizing.ContentBox;
                if (isCb)
                {
                    if (float.IsFinite(explicitW)) explicitW += cs.Padding.Horizontal + cs.Border.Horizontal;
                    if (float.IsFinite(explicitH)) explicitH += cs.Padding.Vertical + cs.Border.Vertical;
                }
                if (ce.AspectRatio > 0f && float.IsFinite(ce.AspectRatio))
                {
                    if (float.IsFinite(explicitW) && !float.IsFinite(explicitH))
                    {
                        var cw = FlexLayoutEngine.ClampMinMax(explicitW, itemMinW, itemMaxW);
                        explicitH = isCb
                            ? MathF.Max(0f, cw - (cs.Padding.Horizontal + cs.Border.Horizontal)) / ce.AspectRatio + (cs.Padding.Vertical + cs.Border.Vertical)
                            : cw / ce.AspectRatio;
                    }
                    else if (float.IsFinite(explicitH) && !float.IsFinite(explicitW))
                    {
                        var ch = FlexLayoutEngine.ClampMinMax(explicitH, itemMinH, itemMaxH);
                        explicitW = isCb
                            ? MathF.Max(0f, ch - (cs.Padding.Vertical + cs.Border.Vertical)) * ce.AspectRatio + (cs.Padding.Horizontal + cs.Border.Horizontal)
                            : ch * ce.AspectRatio;
                    }
                }

                float childW;
                bool childDefiniteW;
                if (float.IsFinite(explicitW))
                {
                    childW = FlexLayoutEngine.ClampMinMax(explicitW, itemMinW, itemMaxW);
                    childDefiniteW = true;
                }
                else if (item.EffectiveJustify == AlignItems.Stretch && !autoL && !autoR)
                {
                    childW = FlexLayoutEngine.ClampMinMax(MathF.Max(0f, areaW - mL - mR), itemMinW, itemMaxW);
                    childDefiniteW = true;
                }
                else
                {
                    var measuredW = engine.ComputeNodeSize(
                        arena,
                        extTable,
                        cache,
                        item.Node,
                        knownWidth: float.NaN,
                        knownHeight: float.IsFinite(explicitH) ? FlexLayoutEngine.ClampMinMax(explicitH, itemMinH, itemMaxH) : float.NaN,
                        parentContentWidth: areaW,
                        parentContentHeight: areaH,
                        availWidth: FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, areaW - mL - mR)),
                        availHeight: FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, areaH - mT - mB)),
                        ref cacheStats);
                    childW = FlexLayoutEngine.ClampMinMax(measuredW.Width, itemMinW, itemMaxW);
                    childDefiniteW = false;
                }

                float childH;
                bool childDefiniteH;
                if (float.IsFinite(explicitH))
                {
                    childH = FlexLayoutEngine.ClampMinMax(explicitH, itemMinH, itemMaxH);
                    childDefiniteH = true;
                }
                else if (item.EffectiveAlign == AlignItems.Stretch && !autoT && !autoB)
                {
                    childH = FlexLayoutEngine.ClampMinMax(MathF.Max(0f, areaH - mT - mB), itemMinH, itemMaxH);
                    childDefiniteH = true;
                }
                else
                {
                    var measuredH = engine.ComputeNodeSize(
                        arena,
                        extTable,
                        cache,
                        item.Node,
                        knownWidth: childW,
                        knownHeight: float.NaN,
                        parentContentWidth: areaW,
                        parentContentHeight: areaH,
                        availWidth: FlexLayoutEngine.AvailableSpace.Definite(childW),
                        availHeight: FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, areaH - mT - mB)),
                        ref cacheStats);
                    childH = FlexLayoutEngine.ClampMinMax(measuredH.Height, itemMinH, itemMaxH);
                    childDefiniteH = false;
                }

                // Inline (horizontal) alignment inside grid area (auto margins override justify-self/justify-items).
                var freeX = areaW - childW - mL - mR;
                float offsetX;
                if (autoL && autoR)
                {
                    if (freeX > 0f)
                    {
                        var half = freeX * 0.5f;
                        mL = half;
                        mR = half;
                        offsetX = half;
                    }
                    else
                    {
                        offsetX = isRtl ? freeX : 0f;
                    }
                }
                else if (autoL)
                {
                    mL = MathF.Max(0f, freeX);
                    offsetX = mL;
                }
                else if (autoR)
                {
                    mR = MathF.Max(0f, freeX);
                    offsetX = mL;
                }
                else
                {
                    offsetX = item.EffectiveJustify switch
                    {
                        AlignItems.Center => mL + freeX * 0.5f,
                        AlignItems.End => isRtl ? mL : (areaW - mR - childW),
                        _ => isRtl ? (areaW - mR - childW) : mL
                    };
                }

                // Block (vertical) alignment inside grid area (auto margins override align-self/align-items).
                var freeY = areaH - childH - mT - mB;
                float offsetY;
                if (autoT && autoB)
                {
                    if (freeY > 0f)
                    {
                        var half = freeY * 0.5f;
                        mT = half;
                        mB = half;
                        offsetY = half;
                    }
                    else
                    {
                        offsetY = 0f;
                    }
                }
                else if (autoT)
                {
                    mT = MathF.Max(0f, freeY);
                    offsetY = mT;
                }
                else if (autoB)
                {
                    mB = MathF.Max(0f, freeY);
                    offsetY = mT;
                }
                else
                {
                    if (item.EffectiveAlign == AlignItems.Baseline)
                    {
                        // Compute row-group baseline across baseline-aligned items sharing the same starting row
                        var selfBl = engine.ComputeFirstBaselineFromBorderTop(arena, extTable, item.Node, childW, childH, mB);
                        var maxRowAscent = mT + selfBl;
                        for (var k = 0; k < collected; k++)
                        {
                            if (k == i) continue;
                            ref var peer = ref items![k];
                            if (peer.RowStart != item.RowStart || peer.EffectiveAlign != AlignItems.Baseline) continue;
                            var peerAreaW = peer.ResolvedAreaWidth > 0f ? peer.ResolvedAreaWidth : areaW;
                            var peerLastRow = peer.RowStart + peer.RowSpan - 1;
                            var peerAreaH = MathF.Max(0f, (rowTracks![peerLastRow].Position + rowTracks[peerLastRow].BaseSize) - rowTracks[peer.RowStart].Position);
                            var peerSize = engine.ComputeNodeSize(
                                arena, extTable, cache, peer.Node,
                                knownWidth: float.NaN,
                                knownHeight: float.NaN,
                                parentContentWidth: peerAreaW,
                                parentContentHeight: peerAreaH,
                                availWidth: FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, peerAreaW - peer.MarginHorizontal)),
                                availHeight: FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, peerAreaH - peer.MarginVertical)),
                                ref cacheStats);
                            var peerBl = engine.ComputeFirstBaselineFromBorderTop(arena, extTable, peer.Node, peerSize.Width, peerSize.Height, peer.MarginBottom);
                            var peerAsc = peer.MarginTop + peerBl;
                            if (peerAsc > maxRowAscent) maxRowAscent = peerAsc;
                        }
                        offsetY = maxRowAscent - selfBl;
                    }
                    else
                    {
                        offsetY = item.EffectiveAlign switch
                        {
                            AlignItems.Center => mT + freeY * 0.5f,
                            AlignItems.End => areaH - mB - childH,
                            _ => mT
                        };
                    }
                }

                var relOffsetX = 0f;
                var relOffsetY = 0f;
                if (item.Position == PositionType.Relative)
                {
                    FlexLayoutEngine.ComputeRelativeOffset(in ce, areaW, areaH, out relOffsetX, out relOffsetY, isRtl);
                }

                engine.PerformNodeLayout(
                    arena,
                    extTable,
                    cache,
                    item.Node,
                    borderX: contentX + areaX + offsetX + relOffsetX,
                    borderY: contentY + areaY + offsetY + relOffsetY,
                    borderWidth: childW,
                    borderHeight: childH,
                    parentContentWidth: areaW,
                    parentContentHeight: areaH,
                    viewportRect: viewportRect,
                    absContainingBlock: nextAbsContainingBlock,
                    position: item.Position,
                    relativeOffsetX: relOffsetX,
                    relativeOffsetY: relOffsetY,
                    hasDefiniteWidthForPercent: childDefiniteW,
                    hasDefiniteHeightForPercent: childDefiniteH,
                    resolvedMargin: new EdgeInsets(mT, mR, mB, mL),
                    ref laidOut,
                    ref boundariesHit,
                    ref cacheStats);
            }

            // Step 6: Lay out out-of-flow (position: absolute | fixed) children.
            if (outOfFlowCount > 0)
            {
                var parentContentBox = new LayoutRect(contentX, contentY, containerContentW, containerContentH);
                for (var i = 0; i < outOfFlowCount; i++)
                {
                    var absNode = outOfFlow![i];
                    var absCB = nextAbsContainingBlock;

                    // Per W3C CSS Grid L1 §9: when an absolute child specifies explicit grid lines and this grid
                    // container is its containing block, its containing block is that grid area.
                    var absExt = extTable!.GetUnchecked(absNode);
                    if (absExt.Position == PositionType.Absolute
                        && ext.Position != PositionType.Static
                        && !absExt.GridPlacement.IsAllAuto
                        && totalCols > 0
                        && totalRows > 0
                        && colTracks is not null
                        && rowTracks is not null)
                    {
                        absCB = ResolveAbsoluteGridArea(
                            in absExt.GridPlacement,
                            contentX,
                            contentY,
                            nextAbsContainingBlock,
                            colTracks,
                            totalCols,
                            explicitCols.Count,
                            rowTracks,
                            totalRows,
                            explicitRows.Count,
                            isRtl);
                    }

                    engine.LayoutOutOfFlowChild(
                        arena,
                        extTable,
                        cache,
                        absNode,
                        parentContentBox,
                        parentIsRow: true,
                        parentIsMainReverse: isRtl,
                        parentIsCrossReverse: false,
                        parentJustify: justifyContent,
                        parentAlignItems: alignItems,
                        viewportRect: viewportRect,
                        nextAbsContainingBlock: absCB,
                        ref laidOut,
                        ref boundariesHit,
                        ref cacheStats);
                }
            }

            return new FlexLayoutEngine.Size2F(knownWidth, knownHeight);
        }
        finally
        {
            if (items is not null) ArrayPool<GridItem>.Shared.Return(items, clearArray: false);
            if (outOfFlow is not null) ArrayPool<NodeId>.Shared.Return(outOfFlow, clearArray: false);
            if (colTracks is not null) ArrayPool<GridTrack>.Shared.Return(colTracks, clearArray: false);
            if (rowTracks is not null) ArrayPool<GridTrack>.Shared.Return(rowTracks, clearArray: false);
        }
    }

    private static int ResolveLineToZeroBased(int line, int explicitTrackCount)
        => line > 0 ? (line - 1) : (explicitTrackCount + 1 + line);

    private static void ResolveAxisPlacement(
        GridLinePlacement start,
        GridLinePlacement end,
        int explicitCount,
        out bool isDefinite,
        out int startTrack,
        out int span)
    {
        if (start.IsLine && end.IsLine)
        {
            var s = ResolveLineToZeroBased(start.Value, explicitCount);
            var e = ResolveLineToZeroBased(end.Value, explicitCount);
            if (s > e)
            {
                (s, e) = (e, s);
            }
            if (s == e)
            {
                e = s + 1;
            }
            s = Math.Max(0, s);
            e = Math.Max(s + 1, e);
            isDefinite = true;
            startTrack = s;
            span = e - s;
            return;
        }

        if (start.IsLine && end.IsSpan)
        {
            isDefinite = true;
            startTrack = Math.Max(0, ResolveLineToZeroBased(start.Value, explicitCount));
            span = Math.Max(1, end.Value);
            return;
        }

        if (start.IsLine)
        {
            isDefinite = true;
            startTrack = Math.Max(0, ResolveLineToZeroBased(start.Value, explicitCount));
            span = 1;
            return;
        }

        if (start.IsSpan && end.IsLine)
        {
            var e = ResolveLineToZeroBased(end.Value, explicitCount);
            var sp = Math.Max(1, start.Value);
            isDefinite = true;
            startTrack = Math.Max(0, e - sp);
            span = sp;
            return;
        }

        if (end.IsLine)
        {
            var e = ResolveLineToZeroBased(end.Value, explicitCount);
            isDefinite = true;
            startTrack = Math.Max(0, e - 1);
            span = 1;
            return;
        }

        if (start.IsSpan)
        {
            isDefinite = false;
            startTrack = 0;
            span = Math.Max(1, start.Value);
            return;
        }

        if (end.IsSpan)
        {
            isDefinite = false;
            startTrack = 0;
            span = Math.Max(1, end.Value);
            return;
        }

        isDefinite = false;
        startTrack = 0;
        span = 1;
    }

    private static void PlaceGridItems(
        GridItem[] items,
        int count,
        int explicitCols,
        int explicitRows,
        GridAutoFlow autoFlow,
        out int totalCols,
        out int totalRows)
    {
        totalCols = Math.Max(1, explicitCols);
        totalRows = Math.Max(1, explicitRows);

        for (var i = 0; i < count; i++)
        {
            ref var item = ref items[i];
            if (item.HasDefiniteCol)
            {
                if (item.ColStart + item.ColSpan > totalCols) totalCols = item.ColStart + item.ColSpan;
            }
            else if (item.ColSpan > totalCols)
            {
                totalCols = item.ColSpan;
            }

            if (item.HasDefiniteRow)
            {
                if (item.RowStart + item.RowSpan > totalRows) totalRows = item.RowStart + item.RowSpan;
            }
            else if (item.RowSpan > totalRows)
            {
                totalRows = item.RowSpan;
            }
        }

        var occupancy = new OccupancyGrid(totalCols, totalRows);
        try
        {
            // Pass 1: Place items with definite positions on BOTH axes.
            for (var i = 0; i < count; i++)
            {
                ref var item = ref items[i];
                if (item.HasDefiniteRow && item.HasDefiniteCol)
                {
                    occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                }
            }

            var isRowFlow = autoFlow is GridAutoFlow.Row or GridAutoFlow.RowDense;
            var isDense = autoFlow is GridAutoFlow.RowDense or GridAutoFlow.ColumnDense;

            if (isRowFlow)
            {
                // Pass 2 (Row flow): Items locked to a definite row with auto column.
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[i];
                    if (item.HasDefiniteRow && !item.HasDefiniteCol)
                    {
                        var col = 0;
                        while (!occupancy.IsAreaFree(item.RowStart, col, item.RowSpan, item.ColSpan))
                        {
                            col++;
                        }
                        item.ColStart = col;
                        if (col + item.ColSpan > totalCols) totalCols = col + item.ColSpan;
                        occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                    }
                }

                // Pass 3 (Row flow): Remaining auto-placed items (dense resets cursor to (0,0) per item).
                var cursorRow = 0;
                var cursorCol = 0;
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[i];
                    if (item.HasDefiniteRow) continue;
                    if (isDense) { cursorRow = 0; cursorCol = 0; }

                    if (item.HasDefiniteCol)
                    {
                        if (!isDense && item.ColStart < cursorCol)
                        {
                            cursorRow++;
                        }
                        cursorCol = item.ColStart;
                        while (!occupancy.IsAreaFree(cursorRow, cursorCol, item.RowSpan, item.ColSpan))
                        {
                            cursorRow++;
                        }
                        item.RowStart = cursorRow;
                        if (item.RowStart + item.RowSpan > totalRows) totalRows = item.RowStart + item.RowSpan;
                        occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                    }
                    else
                    {
                        while (true)
                        {
                            if (cursorCol + item.ColSpan > totalCols)
                            {
                                cursorRow++;
                                cursorCol = 0;
                            }

                            if (occupancy.IsAreaFree(cursorRow, cursorCol, item.RowSpan, item.ColSpan))
                            {
                                item.RowStart = cursorRow;
                                item.ColStart = cursorCol;
                                if (item.RowStart + item.RowSpan > totalRows) totalRows = item.RowStart + item.RowSpan;
                                occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                                cursorCol += item.ColSpan;
                                break;
                            }

                            cursorCol++;
                        }
                    }
                }
            }
            else
            {
                // Pass 2 (Column flow): Items locked to a definite column with auto row.
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[i];
                    if (item.HasDefiniteCol && !item.HasDefiniteRow)
                    {
                        var row = 0;
                        while (!occupancy.IsAreaFree(row, item.ColStart, item.RowSpan, item.ColSpan))
                        {
                            row++;
                        }
                        item.RowStart = row;
                        if (row + item.RowSpan > totalRows) totalRows = row + item.RowSpan;
                        occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                    }
                }

                // Pass 3 (Column flow): Remaining auto-placed items (dense resets cursor to (0,0) per item).
                var cursorRow = 0;
                var cursorCol = 0;
                for (var i = 0; i < count; i++)
                {
                    ref var item = ref items[i];
                    if (item.HasDefiniteCol) continue;
                    if (isDense) { cursorRow = 0; cursorCol = 0; }

                    if (item.HasDefiniteRow)
                    {
                        if (!isDense && item.RowStart < cursorRow)
                        {
                            cursorCol++;
                        }
                        cursorRow = item.RowStart;
                        while (!occupancy.IsAreaFree(cursorRow, cursorCol, item.RowSpan, item.ColSpan))
                        {
                            cursorCol++;
                        }
                        item.ColStart = cursorCol;
                        if (item.ColStart + item.ColSpan > totalCols) totalCols = item.ColStart + item.ColSpan;
                        occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                    }
                    else
                    {
                        while (true)
                        {
                            if (cursorRow + item.RowSpan > totalRows)
                            {
                                cursorCol++;
                                cursorRow = 0;
                            }

                            if (occupancy.IsAreaFree(cursorRow, cursorCol, item.RowSpan, item.ColSpan))
                            {
                                item.RowStart = cursorRow;
                                item.ColStart = cursorCol;
                                if (item.ColStart + item.ColSpan > totalCols) totalCols = item.ColStart + item.ColSpan;
                                occupancy.Occupy(item.RowStart, item.ColStart, item.RowSpan, item.ColSpan);
                                cursorRow += item.RowSpan;
                                break;
                            }

                            cursorRow++;
                        }
                    }
                }
            }
        }
        finally
        {
            occupancy.Dispose();
        }
    }

    private static void CollapseEmptyAutoFitTracks(
        GridTrack[] tracks,
        int totalTracks,
        int repeatStart,
        int repeatEnd,
        GridItem[]? items,
        int itemCount,
        bool isCol)
    {
        var end = Math.Min(repeatEnd, totalTracks);
        for (var t = Math.Max(0, repeatStart); t < end; t++)
        {
            var occupied = false;
            if (items is not null)
            {
                for (var i = 0; i < itemCount; i++)
                {
                    var start = isCol ? items[i].ColStart : items[i].RowStart;
                    var span = isCol ? items[i].ColSpan : items[i].RowSpan;
                    if (t >= start && t < start + span)
                    {
                        occupied = true;
                        break;
                    }
                }
            }
            if (!occupied)
            {
                tracks[t] = default;
                tracks[t].Frozen = true;
            }
        }
    }

    private static void InitializeTracks(
        GridTrack[] tracks,
        int count,
        GridTemplateTracks explicitTemplate,
        GridTrackSize implicitTrack,
        float containerPercentBasis)
    {
        var definitePercent = float.IsFinite(containerPercentBasis);
        var explicitSpan = explicitTemplate.AsSpan();

        for (var i = 0; i < count; i++)
        {
            var spec = i < explicitSpan.Length ? explicitSpan[i] : implicitTrack;
            ref var t = ref tracks[i];
            t = default;

            GridTrackBreadth minB;
            GridTrackBreadth maxB;
            switch (spec.Kind)
            {
                case GridTrackSizeKind.Px:
                    minB = GridTrackBreadth.Px(spec.Value);
                    maxB = minB;
                    break;
                case GridTrackSizeKind.Percent:
                    minB = GridTrackBreadth.Percent(spec.Value);
                    maxB = minB;
                    break;
                case GridTrackSizeKind.Fr:
                    // Per W3C CSS Grid L1 §7.2.3: Nfr is equivalent to minmax(auto, Nfr) (min-content protection).
                    minB = GridTrackBreadth.Auto;
                    maxB = GridTrackBreadth.Fr(spec.Value);
                    break;
                case GridTrackSizeKind.MinMax:
                    minB = spec.MinBound;
                    maxB = spec.MaxBound;
                    break;
                default:
                    minB = GridTrackBreadth.Auto;
                    maxB = GridTrackBreadth.Auto;
                    break;
            }

            switch (minB.Kind)
            {
                case GridTrackSizeKind.Px:
                    t.BaseSize = MathF.Max(0f, minB.Value);
                    break;
                case GridTrackSizeKind.Percent when definitePercent:
                    t.BaseSize = MathF.Max(0f, containerPercentBasis * (minB.Value * 0.01f));
                    break;
                default:
                    t.BaseSize = 0f;
                    t.IsIntrinsicMin = true;
                    break;
            }

            switch (maxB.Kind)
            {
                case GridTrackSizeKind.Px:
                    t.GrowthLimit = MathF.Max(0f, maxB.Value);
                    break;
                case GridTrackSizeKind.Percent when definitePercent:
                    t.GrowthLimit = MathF.Max(0f, containerPercentBasis * (maxB.Value * 0.01f));
                    break;
                case GridTrackSizeKind.Fr:
                    t.GrowthLimit = t.BaseSize;
                    t.IsFlex = true;
                    t.FlexFactor = MathF.Max(0f, maxB.Value);
                    break;
                default:
                    t.GrowthLimit = float.PositiveInfinity;
                    t.IsIntrinsicMax = true;
                    break;
            }

            if (!t.IsFlex && t.GrowthLimit < t.BaseSize)
            {
                t.GrowthLimit = t.BaseSize;
            }
        }
    }

    private static void ResolveColumnTracks(
        FlexLayoutEngine engine,
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        GridItem[]? items,
        int itemCount,
        GridTrack[] colTracks,
        int colCount,
        GridTemplateTracks explicitRows,
        GridTrackSize autoRowTrack,
        float percentBasisW,
        float percentBasisH,
        float containerContentW,
        FlexLayoutEngine.AvailableSpace innerAvailW,
        FlexLayoutEngine.AvailableSpace innerAvailH,
        float colGap,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        var hasIntrinsic = false;
        var hasFlex = false;
        for (var c = 0; c < colCount; c++)
        {
            if (colTracks[c].IsIntrinsicMin || colTracks[c].IsIntrinsicMax) hasIntrinsic = true;
            if (colTracks[c].IsFlex) hasFlex = true;
        }

        var indefiniteContainer = !float.IsFinite(containerContentW);

        // Step 3.1: Resolve intrinsic column track sizes (single-span first, then multi-span in ascending span order).
        if (itemCount > 0 && items is not null && (hasIntrinsic || (indefiniteContainer && hasFlex)))
        {
            var maxSpan = 1;
            for (var i = 0; i < itemCount; i++)
            {
                ref var item = ref items[i];
                if (item.ColSpan > maxSpan) maxSpan = item.ColSpan;
                if (item.ColSpan != 1) continue;

                ref var track = ref colTracks[item.ColStart];
                var needsMin = track.IsIntrinsicMin;
                var needsMax = track.IsIntrinsicMax || (indefiniteContainer && track.IsFlex);
                if (!needsMin && !needsMax) continue;

                MeasureItemColumnContributions(
                    engine,
                    arena,
                    extTable,
                    cache,
                    in item,
                    explicitRows,
                    autoRowTrack,
                    percentBasisH,
                    innerAvailH,
                    needsMax,
                    ref cacheStats,
                    out var minOuter,
                    out var maxOuter);

                if (needsMin)
                {
                    var boundedMin = !track.IsFlex && float.IsFinite(track.GrowthLimit)
                        ? MathF.Min(minOuter, track.GrowthLimit)
                        : minOuter;
                    if (boundedMin > track.BaseSize) track.BaseSize = boundedMin;
                }

                if (track.IsIntrinsicMax && !track.IsFlex)
                {
                    var proposed = MathF.Max(track.BaseSize, maxOuter);
                    if (!track.HasFiniteGrowthProposal)
                    {
                        track.GrowthLimit = proposed;
                        track.HasFiniteGrowthProposal = true;
                    }
                    else if (proposed > track.GrowthLimit)
                    {
                        track.GrowthLimit = proposed;
                    }
                }
                else if (indefiniteContainer && track.IsFlex && maxOuter > track.FlexMaxContent)
                {
                    track.FlexMaxContent = maxOuter;
                }
            }

            // Multi-span items ordered by ascending span length (CSS Grid L1 §11.5).
            for (var span = 2; span <= maxSpan; span++)
            {
                for (var i = 0; i < itemCount; i++)
                {
                    ref var item = ref items[i];
                    if (item.ColSpan != span) continue;

                    var needsMin = false;
                    var needsMax = false;
                    for (var c = item.ColStart; c < item.ColStart + span; c++)
                    {
                        if (colTracks[c].IsIntrinsicMin) needsMin = true;
                        if (colTracks[c].IsIntrinsicMax || (indefiniteContainer && colTracks[c].IsFlex)) needsMax = true;
                    }
                    if (!needsMin && !needsMax) continue;

                    MeasureItemColumnContributions(
                        engine,
                        arena,
                        extTable,
                        cache,
                        in item,
                        explicitRows,
                        autoRowTrack,
                        percentBasisH,
                        innerAvailH,
                        needsMax,
                        ref cacheStats,
                        out var minOuter,
                        out var maxOuter);

                    var spannedGaps = colGap * (span - 1);
                    if (needsMin)
                    {
                        DistributeMinContribution(colTracks, item.ColStart, span, minOuter, spannedGaps);
                    }
                    if (needsMax)
                    {
                        DistributeMaxContribution(colTracks, item.ColStart, span, maxOuter, spannedGaps, indefiniteContainer);
                    }
                }
            }
        }

        FinalizeUnconstrainedGrowthLimits(colTracks, colCount);

        // Step 3.2: Maximize tracks (CSS Grid L1 §11.6).
        MaximizeTracks(colTracks, colCount, containerContentW, innerAvailW, colGap);

        // Step 3.3: Expand flexible `fr` tracks (CSS Grid L1 §11.7).
        if (hasFlex)
        {
            ExpandFlexibleTracks(colTracks, colCount, containerContentW, colGap);
        }
    }

    private static void ResolveRowTracks(
        FlexLayoutEngine engine,
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        GridItem[]? items,
        int itemCount,
        GridTrack[]? colTracks,
        GridTrack[] rowTracks,
        int rowCount,
        float percentBasisH,
        float containerContentH,
        FlexLayoutEngine.AvailableSpace innerAvailH,
        float colGap,
        float rowGap,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        var hasIntrinsic = false;
        var hasFlex = false;
        for (var r = 0; r < rowCount; r++)
        {
            if (rowTracks[r].IsIntrinsicMin || rowTracks[r].IsIntrinsicMax) hasIntrinsic = true;
            if (rowTracks[r].IsFlex) hasFlex = true;
        }

        var indefiniteContainer = !float.IsFinite(containerContentH);

        if (itemCount > 0 && items is not null && colTracks is not null && (hasIntrinsic || (indefiniteContainer && hasFlex)))
        {
            var maxSpan = 1;
            for (var i = 0; i < itemCount; i++)
            {
                ref var item = ref items[i];
                if (item.RowSpan > maxSpan) maxSpan = item.RowSpan;
                if (item.RowSpan != 1) continue;

                ref var track = ref rowTracks[item.RowStart];
                var needsMin = track.IsIntrinsicMin;
                var needsMax = track.IsIntrinsicMax || (indefiniteContainer && track.IsFlex);
                if (!needsMin && !needsMax) continue;

                var outerH = MeasureItemRowContribution(
                    engine,
                    arena,
                    extTable,
                    cache,
                    ref item,
                    colTracks,
                    colGap,
                    percentBasisH,
                    innerAvailH,
                    ref cacheStats);

                if (needsMin)
                {
                    var boundedMin = !track.IsFlex && float.IsFinite(track.GrowthLimit)
                        ? MathF.Min(outerH, track.GrowthLimit)
                        : outerH;
                    if (boundedMin > track.BaseSize) track.BaseSize = boundedMin;
                }

                if (track.IsIntrinsicMax && !track.IsFlex)
                {
                    var proposed = MathF.Max(track.BaseSize, outerH);
                    if (!track.HasFiniteGrowthProposal)
                    {
                        track.GrowthLimit = proposed;
                        track.HasFiniteGrowthProposal = true;
                    }
                    else if (proposed > track.GrowthLimit)
                    {
                        track.GrowthLimit = proposed;
                    }
                }
                else if (indefiniteContainer && track.IsFlex && outerH > track.FlexMaxContent)
                {
                    track.FlexMaxContent = outerH;
                }
            }

            for (var span = 2; span <= maxSpan; span++)
            {
                for (var i = 0; i < itemCount; i++)
                {
                    ref var item = ref items[i];
                    if (item.RowSpan != span) continue;

                    var needsMin = false;
                    var needsMax = false;
                    for (var r = item.RowStart; r < item.RowStart + span; r++)
                    {
                        if (rowTracks[r].IsIntrinsicMin) needsMin = true;
                        if (rowTracks[r].IsIntrinsicMax || (indefiniteContainer && rowTracks[r].IsFlex)) needsMax = true;
                    }
                    if (!needsMin && !needsMax) continue;

                    var outerH = MeasureItemRowContribution(
                        engine,
                        arena,
                        extTable,
                        cache,
                        ref item,
                        colTracks,
                        colGap,
                        percentBasisH,
                        innerAvailH,
                        ref cacheStats);

                    var spannedGaps = rowGap * (span - 1);
                    if (needsMin)
                    {
                        DistributeMinContribution(rowTracks, item.RowStart, span, outerH, spannedGaps);
                    }
                    if (needsMax)
                    {
                        DistributeMaxContribution(rowTracks, item.RowStart, span, outerH, spannedGaps, indefiniteContainer);
                    }
                }
            }
        }

        FinalizeUnconstrainedGrowthLimits(rowTracks, rowCount);
        MaximizeTracks(rowTracks, rowCount, containerContentH, innerAvailH, rowGap);

        if (hasFlex)
        {
            ExpandFlexibleTracks(rowTracks, rowCount, containerContentH, rowGap);
        }
    }

    private static void MeasureItemColumnContributions(
        FlexLayoutEngine engine,
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        in GridItem item,
        GridTemplateTracks explicitRows,
        GridTrackSize autoRowTrack,
        float percentBasisH,
        FlexLayoutEngine.AvailableSpace innerAvailH,
        bool needMaxContent,
        ref LayoutCacheStatsAccumulator cacheStats,
        out float minOuter,
        out float maxOuter)
    {
        ref var cs = ref arena.GetLayoutSpec(item.Node);
        var ce = extTable is not null ? extTable.GetUnchecked(item.Node) : default;

        var insetsH = cs.Padding.Horizontal + cs.Border.Horizontal;
        var insetsV = cs.Padding.Vertical + cs.Border.Vertical;

        // Percentage widths on grid items resolve against their grid area (not yet known during column sizing).
        var minW = MathF.Max(insetsH, FlexLayoutEngine.ResolveMin(ce.MinWidth, cs.MinWidth, float.NaN));
        var maxW = FlexLayoutEngine.ResolveMax(ce.MaxWidth, float.NaN);
        var itemPct = engine.GetStylePercentDims(item.Node);
        var explicitPxW = FlexLayoutEngine.ResolveWidthDimension(ce.Width, cs.HasExplicitWidth, cs.Width, float.NaN, in itemPct);

        if (float.IsFinite(explicitPxW))
        {
            var fixedOuter = FlexLayoutEngine.ClampMinMax(explicitPxW, minW, maxW) + item.MarginHorizontal;
            minOuter = fixedOuter;
            maxOuter = fixedOuter;
            return;
        }

        // If item sits in a single definite-height row, pass that as known/avail height for accurate measurement.
        var definiteRowH = float.NaN;
        if (item.RowSpan == 1)
        {
            var rowSpec = item.RowStart < explicitRows.Count ? explicitRows[item.RowStart] : autoRowTrack;
            if (rowSpec.IsPx)
            {
                definiteRowH = rowSpec.Value;
            }
            else if (rowSpec.IsPercent && float.IsFinite(percentBasisH))
            {
                definiteRowH = percentBasisH * (rowSpec.Value * 0.01f);
            }
        }

        var minH = MathF.Max(insetsV, FlexLayoutEngine.ResolveMin(ce.MinHeight, cs.MinHeight, definiteRowH));
        var maxH = FlexLayoutEngine.ResolveMax(ce.MaxHeight, definiteRowH);
        var explicitH = FlexLayoutEngine.ResolveHeightDimension(ce.Height, cs.HasExplicitHeight, cs.Height, definiteRowH, in itemPct);
        var knownH = float.IsFinite(explicitH) ? FlexLayoutEngine.ClampMinMax(explicitH, minH, maxH) : float.NaN;
        var childAvailH = float.IsFinite(definiteRowH)
            ? FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, definiteRowH - item.MarginVertical))
            : (innerAvailH.IsDefinite
                ? FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, innerAvailH.Value - item.MarginVertical))
                : innerAvailH);

        var minSize = engine.ComputeNodeSize(
            arena,
            extTable,
            cache,
            item.Node,
            knownWidth: float.NaN,
            knownHeight: knownH,
            parentContentWidth: float.NaN,
            parentContentHeight: definiteRowH,
            availWidth: FlexLayoutEngine.AvailableSpace.MinContent,
            availHeight: childAvailH,
            ref cacheStats);
        minOuter = FlexLayoutEngine.ClampMinMax(minSize.Width, minW, maxW) + item.MarginHorizontal;

        if (needMaxContent)
        {
            var maxSize = engine.ComputeNodeSize(
                arena,
                extTable,
                cache,
                item.Node,
                knownWidth: float.NaN,
                knownHeight: knownH,
                parentContentWidth: float.NaN,
                parentContentHeight: definiteRowH,
                availWidth: FlexLayoutEngine.AvailableSpace.MaxContent,
                availHeight: childAvailH,
                ref cacheStats);
            maxOuter = MathF.Max(minOuter, FlexLayoutEngine.ClampMinMax(maxSize.Width, minW, maxW) + item.MarginHorizontal);
        }
        else
        {
            maxOuter = minOuter;
        }
    }

    private static float MeasureItemRowContribution(
        FlexLayoutEngine engine,
        NodeArena arena,
        LayoutStyleTable? extTable,
        ArenaLayoutCache cache,
        ref GridItem item,
        GridTrack[] colTracks,
        float colGap,
        float percentBasisH,
        FlexLayoutEngine.AvailableSpace innerAvailH,
        ref LayoutCacheStatsAccumulator cacheStats)
    {
        ref var cs = ref arena.GetLayoutSpec(item.Node);
        var ce = extTable is not null ? extTable.GetUnchecked(item.Node) : default;

        var insetsH = cs.Padding.Horizontal + cs.Border.Horizontal;
        var insetsV = cs.Padding.Vertical + cs.Border.Vertical;

        var minH = MathF.Max(insetsV, FlexLayoutEngine.ResolveMin(ce.MinHeight, cs.MinHeight, float.NaN));
        var maxH = FlexLayoutEngine.ResolveMax(ce.MaxHeight, float.NaN);
        var itemPct = engine.GetStylePercentDims(item.Node);
        var explicitPxH = FlexLayoutEngine.ResolveHeightDimension(ce.Height, cs.HasExplicitHeight, cs.Height, float.NaN, in itemPct);
        if (float.IsFinite(explicitPxH))
        {
            return FlexLayoutEngine.ClampMinMax(explicitPxH, minH, maxH) + item.MarginVertical;
        }

        if (!item.HasMeasuredWidthForRow)
        {
            var areaW = colGap * (item.ColSpan - 1);
            for (var c = item.ColStart; c < item.ColStart + item.ColSpan; c++)
            {
                areaW += colTracks[c].BaseSize;
            }
            item.ResolvedAreaWidth = areaW;

            var minW = MathF.Max(insetsH, FlexLayoutEngine.ResolveMin(ce.MinWidth, cs.MinWidth, areaW));
            var maxW = FlexLayoutEngine.ResolveMax(ce.MaxWidth, areaW);
            var explicitW = FlexLayoutEngine.ResolveWidthDimension(ce.Width, cs.HasExplicitWidth, cs.Width, areaW, in itemPct);
            var autoHoriz = (item.AutoMargins & AutoMarginEdges.Horizontal) != 0;

            if (float.IsFinite(explicitW))
            {
                item.MeasuredWidthForRow = FlexLayoutEngine.ClampMinMax(explicitW, minW, maxW);
            }
            else if (item.EffectiveJustify == AlignItems.Stretch && !autoHoriz)
            {
                item.MeasuredWidthForRow = FlexLayoutEngine.ClampMinMax(MathF.Max(0f, areaW - item.MarginHorizontal), minW, maxW);
            }
            else
            {
                var measuredW = engine.ComputeNodeSize(
                    arena,
                    extTable,
                    cache,
                    item.Node,
                    knownWidth: float.NaN,
                    knownHeight: float.NaN,
                    parentContentWidth: areaW,
                    parentContentHeight: percentBasisH,
                    availWidth: FlexLayoutEngine.AvailableSpace.Definite(MathF.Max(0f, areaW - item.MarginHorizontal)),
                    availHeight: innerAvailH,
                    ref cacheStats);
                item.MeasuredWidthForRow = FlexLayoutEngine.ClampMinMax(measuredW.Width, minW, maxW);
            }
            item.HasMeasuredWidthForRow = true;
        }

        var measured = engine.ComputeNodeSize(
            arena,
            extTable,
            cache,
            item.Node,
            knownWidth: item.MeasuredWidthForRow,
            knownHeight: float.NaN,
            parentContentWidth: item.ResolvedAreaWidth,
            parentContentHeight: float.NaN,
            availWidth: FlexLayoutEngine.AvailableSpace.Definite(item.MeasuredWidthForRow),
            availHeight: FlexLayoutEngine.AvailableSpace.MaxContent,
            ref cacheStats);

        return FlexLayoutEngine.ClampMinMax(measured.Height, minH, maxH) + item.MarginVertical;
    }

    private static void DistributeMinContribution(
        GridTrack[] tracks,
        int start,
        int span,
        float contribution,
        float spannedGaps)
    {
        var currentSum = spannedGaps;
        var eligible = 0;
        var end = start + span;
        for (var i = start; i < end; i++)
        {
            tracks[i].PlannedIncrease = 0f;
            currentSum += tracks[i].BaseSize;
            if (tracks[i].IsIntrinsicMin) eligible++;
        }

        var extra = contribution - currentSum;
        if (extra <= FloatEpsilon || eligible == 0) return;

        // Distribute extra equally across all eligible intrinsic-min tracks simultaneously (CSS Grid L1 §11.5.1),
        // freezing finite-limit tracks once they reach their GrowthLimit and continuing on remaining unbounded tracks.
        while (extra > FloatEpsilon)
        {
            var activeEligible = 0;
            var minHeadroom = float.PositiveInfinity;
            for (var i = start; i < end; i++)
            {
                if (!tracks[i].IsIntrinsicMin) continue;
                var isUnbounded = tracks[i].IsFlex || tracks[i].IsIntrinsicMax || float.IsPositiveInfinity(tracks[i].GrowthLimit);
                if (isUnbounded)
                {
                    activeEligible++;
                }
                else
                {
                    var headroom = tracks[i].GrowthLimit - (tracks[i].BaseSize + tracks[i].PlannedIncrease);
                    if (headroom > FloatEpsilon)
                    {
                        activeEligible++;
                        if (headroom < minHeadroom) minHeadroom = headroom;
                    }
                }
            }

            if (activeEligible == 0)
            {
                break;
            }

            var share = extra / activeEligible;
            var step = float.IsFinite(minHeadroom) ? MathF.Min(minHeadroom, share) : share;
            for (var i = start; i < end; i++)
            {
                if (!tracks[i].IsIntrinsicMin) continue;
                var isUnbounded = tracks[i].IsFlex || tracks[i].IsIntrinsicMax || float.IsPositiveInfinity(tracks[i].GrowthLimit);
                if (isUnbounded)
                {
                    tracks[i].PlannedIncrease += step;
                    extra -= step;
                }
                else
                {
                    var headroom = tracks[i].GrowthLimit - (tracks[i].BaseSize + tracks[i].PlannedIncrease);
                    if (headroom > FloatEpsilon)
                    {
                        var add = MathF.Min(step, headroom);
                        tracks[i].PlannedIncrease += add;
                        extra -= add;
                    }
                }
            }
        }

        for (var i = start; i < end; i++)
        {
            if (tracks[i].PlannedIncrease > 0f)
            {
                tracks[i].BaseSize += tracks[i].PlannedIncrease;
                if (!tracks[i].IsFlex && tracks[i].HasFiniteGrowthProposal && tracks[i].BaseSize > tracks[i].GrowthLimit)
                {
                    tracks[i].GrowthLimit = tracks[i].BaseSize;
                }
            }
        }
    }

    private static void DistributeMaxContribution(
        GridTrack[] tracks,
        int start,
        int span,
        float contribution,
        float spannedGaps,
        bool indefiniteContainer)
    {
        var end = start + span;
        var currentSum = spannedGaps;
        var eligible = 0;
        var flexEligible = 0;

        for (var i = start; i < end; i++)
        {
            ref var t = ref tracks[i];
            var effective = !t.IsFlex && t.IsIntrinsicMax
                ? (t.HasFiniteGrowthProposal ? t.GrowthLimit : t.BaseSize)
                : (t.IsFlex ? MathF.Max(t.BaseSize, t.FlexMaxContent) : (float.IsFinite(t.GrowthLimit) ? t.GrowthLimit : t.BaseSize));
            currentSum += effective;

            if (t.IsIntrinsicMax && !t.IsFlex) eligible++;
            else if (indefiniteContainer && t.IsFlex) flexEligible++;
        }

        var extra = contribution - currentSum;
        if (extra <= FloatEpsilon) return;

        if (eligible > 0)
        {
            var share = extra / eligible;
            for (var i = start; i < end; i++)
            {
                ref var t = ref tracks[i];
                if (!t.IsIntrinsicMax || t.IsFlex) continue;
                var current = t.HasFiniteGrowthProposal ? t.GrowthLimit : t.BaseSize;
                t.GrowthLimit = MathF.Max(t.BaseSize, current + share);
                t.HasFiniteGrowthProposal = true;
            }
        }
        else if (flexEligible > 0)
        {
            var share = extra / flexEligible;
            for (var i = start; i < end; i++)
            {
                ref var t = ref tracks[i];
                if (!t.IsFlex) continue;
                t.FlexMaxContent = MathF.Max(t.BaseSize, t.FlexMaxContent) + share;
            }
        }
    }

    private static void FinalizeUnconstrainedGrowthLimits(GridTrack[] tracks, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (float.IsPositiveInfinity(tracks[i].GrowthLimit))
            {
                tracks[i].GrowthLimit = tracks[i].BaseSize;
            }
            else if (!tracks[i].IsFlex && tracks[i].GrowthLimit < tracks[i].BaseSize)
            {
                tracks[i].GrowthLimit = tracks[i].BaseSize;
            }
        }
    }

    private static void MaximizeTracks(
        GridTrack[] tracks,
        int count,
        float containerInnerSize,
        FlexLayoutEngine.AvailableSpace innerAvail,
        float gap)
    {
        var totalGaps = gap * Math.Max(0, count - 1);

        if (!float.IsFinite(containerInnerSize))
        {
            if (innerAvail.Kind == FlexLayoutEngine.AvailableSpaceKind.MinContent)
            {
                return;
            }

            if (!innerAvail.IsDefinite)
            {
                // MaxContent: expand every non-flex track to its GrowthLimit.
                for (var i = 0; i < count; i++)
                {
                    if (!tracks[i].IsFlex && tracks[i].GrowthLimit > tracks[i].BaseSize)
                    {
                        tracks[i].BaseSize = tracks[i].GrowthLimit;
                    }
                }
                return;
            }

            containerInnerSize = innerAvail.Value;
        }

        var usedBase = SumTrackBaseSizes(tracks, count) + totalGaps;
        var freeSpace = containerInnerSize - usedBase;
        if (freeSpace <= FloatEpsilon) return;

        // Water-fill freeSpace equally into non-flex tracks whose BaseSize < GrowthLimit (W3C CSS Grid L1 §11.6).
        for (var pass = 0; pass < count && freeSpace > FloatEpsilon; pass++)
        {
            var growable = 0;
            var minDelta = float.PositiveInfinity;
            for (var i = 0; i < count; i++)
            {
                if (tracks[i].IsFlex) continue;
                var delta = tracks[i].GrowthLimit - tracks[i].BaseSize;
                if (delta > FloatEpsilon)
                {
                    growable++;
                    if (delta < minDelta) minDelta = delta;
                }
            }

            if (growable == 0) break;

            var step = MathF.Min(minDelta, freeSpace / growable);
            for (var i = 0; i < count; i++)
            {
                if (tracks[i].IsFlex) continue;
                var delta = tracks[i].GrowthLimit - tracks[i].BaseSize;
                if (delta > FloatEpsilon)
                {
                    tracks[i].BaseSize += step;
                    freeSpace -= step;
                }
            }
        }
    }

    private static void ExpandFlexibleTracks(
        GridTrack[] tracks,
        int count,
        float containerInnerSize,
        float gap)
    {
        var totalGaps = gap * Math.Max(0, count - 1);

        if (!float.IsFinite(containerInnerSize))
        {
            // Indefinite container size (W3C CSS Grid L1 §11.7): find smallest flex fraction that satisfies all flex tracks.
            var frSize = 0f;
            for (var i = 0; i < count; i++)
            {
                ref var t = ref tracks[i];
                if (!t.IsFlex || t.FlexFactor <= 0f) continue;
                var demand = MathF.Max(t.BaseSize, t.FlexMaxContent);
                var candidate = t.FlexFactor >= 1f ? (demand / t.FlexFactor) : demand;
                if (candidate > frSize) frSize = candidate;
            }

            for (var i = 0; i < count; i++)
            {
                ref var t = ref tracks[i];
                if (!t.IsFlex) continue;
                t.BaseSize = MathF.Max(t.BaseSize, frSize * t.FlexFactor);
                t.GrowthLimit = t.BaseSize;
            }
            return;
        }

        // Definite container size (W3C CSS Grid L1 §11.7.1): iterative freeze to preserve min-content / minmax floors
        // and apply fractional < 1fr rule (effectiveFlexSum = max(1, sumFlex)).
        var flexCount = 0;
        for (var i = 0; i < count; i++)
        {
            tracks[i].Frozen = !tracks[i].IsFlex;
            if (tracks[i].IsFlex) flexCount++;
        }

        for (var pass = 0; pass <= flexCount; pass++)
        {
            var frozenSpace = totalGaps;
            var sumFlex = 0f;
            var unfrozenCount = 0;

            for (var i = 0; i < count; i++)
            {
                if (tracks[i].Frozen)
                {
                    frozenSpace += tracks[i].BaseSize;
                }
                else
                {
                    sumFlex += tracks[i].FlexFactor;
                    unfrozenCount++;
                }
            }

            if (unfrozenCount == 0) break;

            var leftover = MathF.Max(0f, containerInnerSize - frozenSpace);
            var effectiveFlexSum = MathF.Max(1f, sumFlex);
            var hypotheticalFr = sumFlex > 0f ? (leftover / effectiveFlexSum) : 0f;

            var frozeAny = false;
            for (var i = 0; i < count; i++)
            {
                if (tracks[i].Frozen) continue;
                var hypotheticalSize = tracks[i].FlexFactor * hypotheticalFr;
                if (hypotheticalSize < tracks[i].BaseSize - FloatEpsilon)
                {
                    tracks[i].Frozen = true;
                    frozeAny = true;
                }
            }

            if (!frozeAny)
            {
                for (var i = 0; i < count; i++)
                {
                    if (tracks[i].Frozen) continue;
                    var finalSize = MathF.Max(tracks[i].BaseSize, tracks[i].FlexFactor * hypotheticalFr);
                    tracks[i].BaseSize = finalSize;
                    tracks[i].GrowthLimit = finalSize;
                }
                break;
            }
        }
    }

    private static float SumTrackBaseSizes(GridTrack[]? tracks, int count)
    {
        if (tracks is null || count == 0) return 0f;
        var sum = 0f;
        for (var i = 0; i < count; i++)
        {
            sum += tracks[i].BaseSize;
        }
        return sum;
    }

    private static LayoutRect ResolveAbsoluteGridArea(
        in GridPlacement placement,
        float contentX,
        float contentY,
        LayoutRect paddingBox,
        GridTrack[] colTracks,
        int totalCols,
        int explicitCols,
        GridTrack[] rowTracks,
        int totalRows,
        int explicitRows,
        bool isRtl)
    {
        ResolveAbsoluteAxis(
            placement.ColumnStart,
            placement.ColumnEnd,
            contentX,
            paddingBox.X,
            paddingBox.Right,
            colTracks,
            totalCols,
            explicitCols,
            isReverse: isRtl,
            out var x0,
            out var x1);

        ResolveAbsoluteAxis(
            placement.RowStart,
            placement.RowEnd,
            contentY,
            paddingBox.Y,
            paddingBox.Bottom,
            rowTracks,
            totalRows,
            explicitRows,
            isReverse: false,
            out var y0,
            out var y1);

        return new LayoutRect(x0, y0, MathF.Max(0f, x1 - x0), MathF.Max(0f, y1 - y0));
    }

    private static void ResolveAbsoluteAxis(
        GridLinePlacement start,
        GridLinePlacement end,
        float contentOrigin,
        float padStart,
        float padEnd,
        GridTrack[] tracks,
        int totalTracks,
        int explicitTracks,
        bool isReverse,
        out float axisStart,
        out float axisEnd)
    {
        if (start.IsAuto && end.IsAuto)
        {
            axisStart = padStart;
            axisEnd = padEnd;
            return;
        }

        // W3C CSS Grid L1 §9.1: when start is auto and end is an explicit line (e.g. 'auto / 1'),
        // start resolves to the container inline-start padding edge and end resolves directly to that explicit grid line.
        if (start.IsAuto && end.IsLine)
        {
            var lineIdx = ResolveAbsoluteGridLine(end.Value, explicitTracks);
            var lineCoord = ResolveGridLineCoordinate(lineIdx, tracks, totalTracks, contentOrigin, padStart, padEnd, isReverse);
            if (isReverse)
            {
                axisStart = lineCoord;
                axisEnd = padEnd;
            }
            else
            {
                axisStart = padStart;
                axisEnd = lineCoord;
            }
            return;
        }

        ResolveAxisPlacement(start, end, explicitTracks, out var definite, out var startIdx, out var span);
        if (!definite)
        {
            axisStart = padStart;
            axisEnd = padEnd;
            return;
        }

        var clampedStart = Math.Clamp(startIdx, 0, totalTracks - 1);
        var clampedEnd = Math.Clamp(startIdx + span - 1, clampedStart, totalTracks - 1);

        if (isReverse)
        {
            axisStart = end.IsAuto && !start.IsLine
                ? padStart
                : (contentOrigin + tracks[clampedEnd].Position);
            axisEnd = start.IsAuto
                ? padEnd
                : (contentOrigin + tracks[clampedStart].Position + tracks[clampedStart].BaseSize);
        }
        else
        {
            axisStart = start.IsAuto ? padStart : (contentOrigin + tracks[clampedStart].Position);
            axisEnd = end.IsAuto && !start.IsLine
                ? padEnd
                : (contentOrigin + tracks[clampedEnd].Position + tracks[clampedEnd].BaseSize);
        }
    }

    private static int ResolveAbsoluteGridLine(int lineValue, int explicitTracks)
    {
        if (lineValue > 0) return lineValue - 1;
        if (lineValue < 0) return explicitTracks + 1 + lineValue;
        return 0;
    }

    private static float ResolveGridLineCoordinate(
        int zeroBasedLine,
        GridTrack[] tracks,
        int totalTracks,
        float contentOrigin,
        float padStart,
        float padEnd,
        bool isReverse)
    {
        if (isReverse)
        {
            if (zeroBasedLine <= 0)
            {
                return totalTracks > 0
                    ? contentOrigin + tracks[0].Position + tracks[0].BaseSize
                    : padEnd;
            }
            if (zeroBasedLine >= totalTracks)
            {
                return totalTracks > 0
                    ? contentOrigin + tracks[totalTracks - 1].Position
                    : padStart;
            }
            return contentOrigin + tracks[zeroBasedLine].Position + tracks[zeroBasedLine].BaseSize;
        }

        if (zeroBasedLine <= 0)
        {
            return totalTracks > 0 ? contentOrigin + tracks[0].Position : padStart;
        }
        if (zeroBasedLine >= totalTracks)
        {
            return totalTracks > 0
                ? contentOrigin + tracks[totalTracks - 1].Position + tracks[totalTracks - 1].BaseSize
                : padEnd;
        }
        return contentOrigin + tracks[zeroBasedLine].Position;
    }
}
