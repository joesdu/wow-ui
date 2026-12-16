using BenchmarkDotNet.Attributes;
using WowUI.Core;
using WowUI.Layout;

namespace WowUI.Benchmarks;

/// <summary>
/// Benchmarks for M10-01 layout performance: 10,000-node full Flexbox layout,
/// 10,000-node <see cref="NodeBoundaryFlags.RelayoutBoundary"/> single-section incremental relayout,
/// and 1,000-cell CSS Grid layout (<c>GridLayoutEngine</c> via <see cref="FlexLayoutEngine"/>).
/// </summary>
[MemoryDiagnoser]
public class Layout10kBenchmarks
{
    private const int SectionCount = 303;
    private const int ChildrenPerSection = 32; // 1 root + 303 * (1 + 32) = 10,000 exact nodes
    private const int GridColumns = 10;
    private const int GridRows = 100; // 10 * 100 = 1,000 exact grid cells (+ 1 root = 1,001 nodes)

    private const string InitialTargetText = "Cell 151:16";
    private const string UpdatedTargetText = "Updated Cell 151:16 Value";

    private NodeArena _fullArena = null!;
    private FlexLayoutEngine _fullEngine = null!;
    private NodeId _fullRoot;
    private bool _fullWidthToggle;

    private NodeArena _incArena = null!;
    private FlexLayoutEngine _incEngine = null!;
    private NodeId _incRoot;
    private NodeId _incTargetText;
    private bool _incTextToggle;

    private NodeArena _gridArena = null!;
    private FlexLayoutEngine _gridEngine = null!;
    private NodeId _gridRoot;
    private bool _gridWidthToggle;

    /// <summary>Initializes the 10,000-node Flexbox trees and the 1,000-cell CSS Grid tree.</summary>
    [GlobalSetup]
    public void Setup()
    {
        // 1. 10,000-node full Flexbox tree (alternating viewport width forces every stretched section and flex-grow leaf to relayout).
        (_fullArena, _fullRoot, _) = BuildTenThousandNodeFlexTree(withRelayoutBoundaries: false);
        _fullEngine = new FlexLayoutEngine();
        var fullA = _fullEngine.ComputeLayout(_fullArena, _fullRoot, 1280f, 16_000f);
        var fullB = _fullEngine.ComputeLayout(_fullArena, _fullRoot, 1284f, 16_000f);
        if (_fullArena.ActiveCount != 10_000 || fullA.NodesLaidOut != 10_000 || fullB.NodesLaidOut != 10_000)
        {
            throw new InvalidOperationException(
                $"FullFlex invariant failed: active={_fullArena.ActiveCount}, passA={fullA.NodesLaidOut}, passB={fullB.NodesLaidOut}.");
        }

        // 2. 10,000-node RelayoutBoundary tree (mutating one leaf inside section #151 relayouts only that section).
        (_incArena, _incRoot, _incTargetText) = BuildTenThousandNodeFlexTree(withRelayoutBoundaries: true);
        _incEngine = new FlexLayoutEngine();
        var incInit = _incEngine.ComputeLayout(_incArena, _incRoot, 1280f, 16_000f);
        _incArena.SetText(_incTargetText, UpdatedTargetText);
        var incStep = _incEngine.ComputeLayout(_incArena, _incRoot, 1280f, 16_000f);
        _incArena.SetText(_incTargetText, InitialTargetText);
        _incEngine.ComputeLayout(_incArena, _incRoot, 1280f, 16_000f);
        if (_incArena.ActiveCount != 10_000
            || incInit.NodesLaidOut != 10_000
            || incStep.NodesLaidOut > ChildrenPerSection + 1
            || _incEngine.LastPassCacheStats.RelayoutBoundaryCutoffs != 1)
        {
            throw new InvalidOperationException(
                $"RelayoutBoundary invariant failed: active={_incArena.ActiveCount}, init={incInit.NodesLaidOut}, step={incStep.NodesLaidOut}, cutoffs={_incEngine.LastPassCacheStats.RelayoutBoundaryCutoffs}.");
        }

        // 3. 1,000-cell CSS Grid tree (10 columns x 100 rows = 1,000 cells + 1 Grid root = 1,001 nodes).
        (_gridArena, _gridRoot) = BuildThousandCellGridTree();
        _gridEngine = new FlexLayoutEngine();
        var gridA = _gridEngine.ComputeLayout(_gridArena, _gridRoot, 1280f, 4_000f);
        var gridB = _gridEngine.ComputeLayout(_gridArena, _gridRoot, 1320f, 4_000f);
        const int expectedGridNodes = GridColumns * GridRows + 1;
        if (_gridArena.ActiveCount != expectedGridNodes
            || gridA.NodesLaidOut != expectedGridNodes
            || gridB.NodesLaidOut != expectedGridNodes)
        {
            throw new InvalidOperationException(
                $"CssGrid invariant failed: active={_gridArena.ActiveCount}, passA={gridA.NodesLaidOut}, passB={gridB.NodesLaidOut}.");
        }
    }

    /// <summary>Runs a full Flexbox layout pass across all 10,000 active nodes.</summary>
    [Benchmark(Description = "Flex Full Layout (10,000 nodes)")]
    public int FlexFull10kNodes()
    {
        _fullWidthToggle = !_fullWidthToggle;
        var width = _fullWidthToggle ? 1280f : 1284f;
        return _fullEngine.ComputeLayout(_fullArena, _fullRoot, width, 16_000f).NodesLaidOut;
    }

    /// <summary>Mutates a single text leaf inside one <see cref="NodeBoundaryFlags.RelayoutBoundary"/> section of a 10,000-node tree.</summary>
    [Benchmark(Description = "Flex RelayoutBoundary Incremental (10,000 nodes)")]
    public int FlexRelayoutBoundary10kNodes()
    {
        _incTextToggle = !_incTextToggle;
        _incArena.SetText(_incTargetText, _incTextToggle ? UpdatedTargetText : InitialTargetText);
        return _incEngine.ComputeLayout(_incArena, _incRoot, 1280f, 16_000f).NodesLaidOut;
    }

    /// <summary>Runs a full CSS Grid layout pass across 1,000 cells (10x100 mixed px/minmax/fr tracks).</summary>
    [Benchmark(Description = "CSS Grid Layout (1,000 cells)")]
    public int CssGrid1000Cells()
    {
        _gridWidthToggle = !_gridWidthToggle;
        var width = _gridWidthToggle ? 1280f : 1320f;
        return _gridEngine.ComputeLayout(_gridArena, _gridRoot, width, 4_000f).NodesLaidOut;
    }

    private static (NodeArena Arena, NodeId Root, NodeId TargetText) BuildTenThousandNodeFlexTree(bool withRelayoutBoundaries)
    {
        var arena = new NodeArena(initialCapacity: 10_240);
        var root = arena.CreateNode(ElementTag.Root, "FlexBenchRoot");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec
        {
            IsFlexRow = false,
            AlignItems = (byte)AlignItems.Stretch,
            Gap = 4f,
            Padding = EdgeInsets.All(8f)
        };

        var targetText = NodeId.None;
        for (var s = 0; s < SectionCount; s++)
        {
            var section = arena.CreateNode(ElementTag.Div);
            if (withRelayoutBoundaries)
            {
                arena.SetBoundaries(section, NodeBoundaryFlags.RelayoutBoundary);
            }

            arena.GetLayoutSpec(section) = new NodeLayoutSpec
            {
                IsFlexRow = true,
                HasExplicitHeight = true,
                Height = 44f,
                AlignItems = (byte)AlignItems.Center,
                Gap = 4f,
                Padding = EdgeInsets.All(4f)
            };
            arena.AppendChild(root, section);

            for (var c = 0; c < ChildrenPerSection; c++)
            {
                var isTarget = s == 151 && c == 16;
                var isText = isTarget || (c & 1) == 1;
                var child = arena.CreateNode(isText ? ElementTag.Text : ElementTag.Div);

                if (withRelayoutBoundaries && isTarget)
                {
                    // Auto-sized text inside the RelayoutBoundary so text length changes trigger local sibling reflow.
                    arena.GetLayoutSpec(child) = new NodeLayoutSpec
                    {
                        FlexShrink = 1f,
                        Padding = new EdgeInsets(2f, 4f, 2f, 4f)
                    };
                    arena.GetVisualStyle(child).FontSize = 14f;
                    arena.SetText(child, InitialTargetText);
                    targetText = child;
                }
                else
                {
                    arena.GetLayoutSpec(child) = new NodeLayoutSpec
                    {
                        FlexGrow = 1f,
                        FlexShrink = 1f,
                        HasExplicitHeight = !isText,
                        Height = isText ? 0f : 28f,
                        Padding = new EdgeInsets(2f, 4f, 2f, 4f)
                    };
                    if (isText)
                    {
                        arena.GetVisualStyle(child).FontSize = 14f;
                        arena.SetText(child, "Cell");
                    }
                }

                arena.AppendChild(section, child);
            }
        }

        return (arena, root, targetText);
    }

    private static (NodeArena Arena, NodeId Root) BuildThousandCellGridTree()
    {
        var arena = new NodeArena(initialCapacity: 1_024);
        var root = arena.CreateNode(ElementTag.Root, "GridBenchRoot");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec
        {
            Padding = EdgeInsets.All(8f)
        };

        ref var gridStyle = ref LayoutStyleTable.Edit(arena, root);
        gridStyle.SetGridTemplateColumns("minmax(100px, 1.2fr) repeat(8, minmax(60px, 1fr)) 100px");
        gridStyle.SetGridTemplateRows("repeat(100, 32px)");
        gridStyle.SetGap(rowGap: 4f, columnGap: 4f);

        const int totalCells = GridColumns * GridRows;
        for (var i = 0; i < totalCells; i++)
        {
            var cell = arena.CreateNode(ElementTag.Div);
            arena.GetLayoutSpec(cell) = new NodeLayoutSpec
            {
                Padding = new EdgeInsets(4f, 6f, 4f, 6f)
            };
            arena.AppendChild(root, cell);
        }

        return (arena, root);
    }
}
