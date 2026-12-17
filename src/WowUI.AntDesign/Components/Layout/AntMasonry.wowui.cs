using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v6 Masonry layout component (<c>AntMasonry.wowui</c> + <c>AntMasonry.wowui.cs</c>)
/// distributing variable-height items across <see cref="Columns"/> shortest-first balanced columns.
/// </summary>
public partial class AntMasonry<TItem>
{
    private NodeId _gridRoot = NodeId.None;
    private readonly List<NodeId> _columnNodes = new();
    private int[] _columnAssignments = Array.Empty<int>();

    /// <summary>Root grid container node of the masonry layout.</summary>
    public NodeId GridRoot => _gridRoot;

    /// <summary>Items rendered into the masonry grid.</summary>
    public IReadOnlyList<TItem> Items { get; set; } = Array.Empty<TItem>();

    /// <summary>Optional height estimator per item used for shortest-column balancing (defaults to uniform 100px).</summary>
    public Func<TItem, float>? EstimateHeight { get; set; }

    /// <summary>Factory producing a <see cref="WowComponent"/> for each item and its zero-based index.</summary>
    public Func<TItem, int, WowComponent>? ItemRenderer { get; set; }

    /// <summary>Zero-based column index assigned to each item in <see cref="Items"/>.</summary>
    public IReadOnlyList<int> ColumnAssignments => _columnAssignments;

    /// <summary>Number of rendered masonry columns.</summary>
    public int MountedColumnCount => _columnNodes.Count;

    /// <summary>Computes shortest-column greedy assignments for <see cref="Items"/> across <paramref name="columnCount"/> columns.</summary>
    public int[] ComputeAssignments(int columnCount)
    {
        var cols = Math.Max(1, columnCount);
        var count = Items.Count;
        var assignments = new int[count];
        var heights = new float[cols];
        var rowGap = RowGutter ?? Gutter;

        for (var i = 0; i < count; i++)
        {
            var shortest = 0;
            for (var c = 1; c < cols; c++)
            {
                if (heights[c] < heights[shortest])
                {
                    shortest = c;
                }
            }
            assignments[i] = shortest;
            var est = EstimateHeight is not null ? MathF.Max(1f, EstimateHeight(Items[i])) : 100f;
            heights[shortest] += est + rowGap;
        }
        return assignments;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        _columnNodes.Clear();

        var cols = Math.Max(1, Columns);
        var colClass = CssAtomRegistry.Intern("ant-masonry-column");
        var rowGap = RowGutter ?? Gutter;

        for (var c = 0; c < cols; c++)
        {
            var colNode = ctx.CreateElement(ElementTag.Div, $"ant-masonry-col-{c}");
            StyleResolver.SetNodeScope(arena, colNode, AntMasonryStyles.StyleKey.ScopeId);
            arena.ToggleClass(colNode, colClass, true);
            arena.GetLayoutSpec(colNode).Gap = rowGap;
            arena.AppendChild(rootNode, colNode);
            _columnNodes.Add(colNode);
        }

        _columnAssignments = ComputeAssignments(cols);

        for (var i = 0; i < Items.Count; i++)
        {
            var colNode = _columnNodes[_columnAssignments[i]];
            if (ItemRenderer is not null)
            {
                var comp = ItemRenderer(Items[i], i);
                ctx.MountChild(comp, colNode, ref disposables);
            }
            else
            {
                _ = ctx.CreateText(colNode, Items[i]?.ToString() ?? string.Empty, "ant-masonry-item");
            }
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
    }
}
