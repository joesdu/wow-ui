using WowUI.Reactive;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// Ant Design Charts FlowDirectionGraph supporting configurable flow orientations
/// (<see cref="ChartFlowDirection.LeftToRight"/>, <see cref="ChartFlowDirection.TopToBottom"/>,
/// <see cref="ChartFlowDirection.RightToLeft"/>, <see cref="ChartFlowDirection.BottomToTop"/>)
/// with directional arrows and edge label pill indicators.
/// </summary>
public sealed class FlowDirectionGraph : ChartCanvasBase
{
    private readonly Signal<IReadOnlyList<ChartGraphNode>> _nodesSig = new([]);
    private readonly Signal<IReadOnlyList<ChartGraphEdge>> _edgesSig = new([]);
    private readonly Signal<ChartFlowDirection> _directionSig = new(ChartFlowDirection.LeftToRight);
    private readonly Signal<bool> _showEdgeLabelsSig = new(true);
    private readonly Signal<float> _nodeWidthSig = new(86f);
    private readonly Signal<float> _nodeHeightSig = new(30f);

    /// <summary>Initializes a <see cref="FlowDirectionGraph"/> with Cartesian axes and grid disabled by default.</summary>
    public FlowDirectionGraph()
    {
        ShowAxes = false;
        ShowGrid = false;
    }

    /// <summary>Workflow nodes to arrange along the selected <see cref="Direction"/>.</summary>
    public IReadOnlyList<ChartGraphNode> Nodes
    {
        get => _nodesSig.Value;
        set => _nodesSig.Value = value ?? [];
    }

    /// <summary>Directed workflow edges with optional labels and weights.</summary>
    public IReadOnlyList<ChartGraphEdge> Edges
    {
        get => _edgesSig.Value;
        set => _edgesSig.Value = value ?? [];
    }

    /// <summary>Primary layout direction (default <see cref="ChartFlowDirection.LeftToRight"/>).</summary>
    public ChartFlowDirection Direction
    {
        get => _directionSig.Value;
        set => _directionSig.Value = value;
    }

    /// <summary>Whether midpoint label pills are rendered along labeled edges (default <see langword="true"/>).</summary>
    public bool ShowEdgeLabels
    {
        get => _showEdgeLabelsSig.Value;
        set => _showEdgeLabelsSig.Value = value;
    }

    /// <summary>Maximum node card width in logical pixels (default <c>86</c>).</summary>
    public float NodeWidth
    {
        get => _nodeWidthSig.Value;
        set => _nodeWidthSig.Value = float.IsFinite(value) ? Math.Clamp(value, 28f, 180f) : 86f;
    }

    /// <summary>Maximum node card height in logical pixels (default <c>30</c>).</summary>
    public float NodeHeight
    {
        get => _nodeHeightSig.Value;
        set => _nodeHeightSig.Value = float.IsFinite(value) ? Math.Clamp(value, 16f, 64f) : 30f;
    }

    /// <inheritdoc />
    protected override (float Left, float Top, float Right, float Bottom) GetPlotPadding() => (14f, 14f, 14f, 14f);

    /// <inheritdoc />
    protected override void BuildChart(ChartRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        LayeredGraphRenderer.Render(
            context,
            Nodes,
            Edges,
            Direction,
            NodeWidth,
            NodeHeight,
            ShowEdgeLabels);
    }
}
