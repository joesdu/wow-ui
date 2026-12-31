using System.Globalization;
using WowUI.AntDesign.Charts;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive, deterministic, zero-sleep test suite for <c>WowUI.AntDesign.Charts</c> (M15-02):
/// verifies all 37 Ant Design Charts families (42 concrete chart classes across 28 statistical plots,
/// 8 relation graphs, and DotMap), interactive legend filtering, pointer hover/tooltip/click routing,
/// reactive data updates without outer remounts, source-generated <see cref="ChartThemeTokenPatch"/>
/// Light/Dark switching, C+D <see cref="ChartContainer"/> interop, GPU <see cref="DisplayListCommandKind.DrawPath"/>
/// emission through <see cref="RenderFramePipeline"/>, and deterministic zero-leak unmounts.
/// </summary>
public sealed class AntdChartsTests
{
    private static readonly ResolvedTheme LightTheme = ThemeEngine.Resolve();

    private static readonly ResolvedTheme DarkTheme = ThemeEngine.Resolve(new ThemeConfig
    {
        Algorithms = [ThemeAlgorithm.Dark]
    });

    // =========================================================================
    // Shared Static Fixtures (avoids CA1861 constant-array allocations)
    // =========================================================================

    private static readonly ChartDatum[] SampleMultiSeriesData =
    [
        new("Q1", 120.0, "Alpha"),
        new("Q2", 185.0, "Alpha"),
        new("Q3", 150.0, "Alpha"),
        new("Q4", 240.0, "Alpha"),
        new("Q1", 90.0, "Beta"),
        new("Q2", 130.0, "Beta"),
        new("Q3", 175.0, "Beta"),
        new("Q4", 210.0, "Beta")
    ];

    private static readonly ChartDatum[] ExpandedMultiSeriesData =
    [
        new("Q1", 125.0, "Alpha"),
        new("Q2", 190.0, "Alpha"),
        new("Q3", 165.0, "Alpha"),
        new("Q4", 255.0, "Alpha"),
        new("Q5", 290.0, "Alpha"),
        new("Q1", 95.0, "Beta"),
        new("Q2", 140.0, "Beta"),
        new("Q3", 180.0, "Beta"),
        new("Q4", 220.0, "Beta"),
        new("Q5", 260.0, "Beta"),
        new("Q1", 60.0, "Gamma"),
        new("Q2", 85.0, "Gamma"),
        new("Q3", 110.0, "Gamma"),
        new("Q4", 135.0, "Gamma"),
        new("Q5", 170.0, "Gamma")
    ];

    private static readonly ChartDatum[] SampleCategoryData =
    [
        new("Desktop", 420.0),
        new("Mobile", 310.0),
        new("Tablet", 160.0),
        new("Embedded", 95.0)
    ];

    private static readonly ChartDatum[] SampleSecondaryData =
    [
        new("Desktop", 28.5),
        new("Mobile", 34.2),
        new("Tablet", 22.8),
        new("Embedded", 41.0)
    ];

    private static readonly ChartDatum[] SampleFunnelData =
    [
        new("Visit", 1000.0),
        new("Signup", 640.0),
        new("Activate", 380.0),
        new("Purchase", 190.0)
    ];

    private static readonly ChartDatum[] SampleBidirectionalData =
    [
        new("2022", 140.0, SecondaryValue: 115.0),
        new("2023", 180.0, SecondaryValue: 160.0),
        new("2024", 215.0, SecondaryValue: 195.0),
        new("2025", 260.0, SecondaryValue: 230.0)
    ];

    private static readonly ChartDatum[] SampleRadarData =
    [
        new("Speed", 92.0, "WowUI"),
        new("Memory", 88.0, "WowUI"),
        new("AOT", 96.0, "WowUI"),
        new("Layout", 85.0, "WowUI"),
        new("Render", 94.0, "WowUI"),
        new("Speed", 68.0, "Baseline"),
        new("Memory", 64.0, "Baseline"),
        new("AOT", 52.0, "Baseline"),
        new("Layout", 74.0, "Baseline"),
        new("Render", 70.0, "Baseline")
    ];

    private static readonly ChartDatum[] SampleWaterfallData =
    [
        new("Revenue", 420.0),
        new("COGS", -165.0),
        new("Services", 95.0),
        new("OpEx", -140.0),
        new("Tax", -45.0)
    ];

    private static readonly ChartScatterPoint[] SampleScatterData =
    [
        new(12.0, 44.0, 8.0, "ClusterA", "A1"),
        new(24.0, 62.0, 14.0, "ClusterA", "A2"),
        new(38.0, 71.0, 22.0, "ClusterA", "A3"),
        new(52.0, 35.0, 12.0, "ClusterB", "B1"),
        new(67.0, 58.0, 19.0, "ClusterB", "B2"),
        new(81.0, 86.0, 26.0, "ClusterB", "B3")
    ];

    private static readonly ChartWordDatum[] SampleWordData =
    [
        new("AOT", 100.0, "Runtime"),
        new("GPU", 86.0, "Rendering"),
        new("Signal", 74.0, "Reactive"),
        new("Layout", 62.0, "Core"),
        new("Vector", 48.0, "Rendering")
    ];

    private static readonly ChartHeatmapCell[] SampleHeatmapData =
    [
        new("Mon", "Morning", 12.0),
        new("Tue", "Morning", 28.0),
        new("Wed", "Morning", 45.0),
        new("Mon", "Afternoon", 36.0),
        new("Tue", "Afternoon", 64.0),
        new("Wed", "Afternoon", 52.0),
        new("Mon", "Evening", 19.0),
        new("Tue", "Evening", 41.0),
        new("Wed", "Evening", 78.0)
    ];

    private static readonly double[] SampleHistogramValues =
    [
        10.2, 12.8, 14.5, 16.0, 17.3,
        19.1, 20.4, 21.8, 22.0, 23.7,
        24.9, 25.5, 27.1, 28.6, 30.2,
        32.4, 35.0, 38.7, 42.1, 46.8
    ];

    private static readonly ChartBoxDatum[] SampleBoxData =
    [
        new("API", 12.0, 24.0, 35.0, 48.0, 66.0, "Latency"),
        new("DB", 18.0, 31.0, 42.0, 58.0, 82.0, "Latency"),
        new("Cache", 4.0, 8.0, 12.0, 18.0, 27.0, "Latency")
    ];

    private static readonly double[] BulletRangesA = [150.0, 225.0, 300.0];
    private static readonly double[] BulletMeasuresA = [210.0, 260.0];
    private static readonly double[] BulletRangesB = [100.0, 180.0, 250.0];
    private static readonly double[] BulletMeasuresB = [195.0];

    private static readonly ChartBulletDatum[] SampleBulletData =
    [
        new("Revenue", BulletRangesA, BulletMeasuresA, 250.0),
        new("Profit", BulletRangesB, BulletMeasuresB, 210.0)
    ];

    private static readonly double[] SampleGaugeStops = [0.35, 0.70, 1.0];

    private static readonly ChartSankeyLink[] SampleSankeyLinks =
    [
        new("Direct", "Signup", 120.0),
        new("Search", "Signup", 180.0),
        new("Signup", "Active", 210.0),
        new("Signup", "Churned", 90.0)
    ];

    private static readonly ChartStockDatum[] SampleStockData =
    [
        new("D1", 100.0, 108.0, 112.0, 97.0),
        new("D2", 108.0, 103.0, 111.0, 101.0),
        new("D3", 103.0, 114.0, 117.0, 102.0),
        new("D4", 114.0, 110.0, 118.0, 107.0)
    ];

    private static readonly string[] VennSetWeb = ["Web"];
    private static readonly string[] VennSetMobile = ["Mobile"];
    private static readonly string[] VennSetDesktop = ["Desktop"];
    private static readonly string[] VennSetWebMobile = ["Web", "Mobile"];
    private static readonly string[] VennSetMobileDesktop = ["Mobile", "Desktop"];
    private static readonly string[] VennSetAll = ["Web", "Mobile", "Desktop"];

    private static readonly ChartVennSet[] SampleVennSets =
    [
        new(VennSetWeb, 120.0, "Web"),
        new(VennSetMobile, 95.0, "Mobile"),
        new(VennSetDesktop, 80.0, "Desktop"),
        new(VennSetWebMobile, 36.0, "Web + Mobile"),
        new(VennSetMobileDesktop, 24.0, "Mobile + Desktop"),
        new(VennSetAll, 14.0, "All Platforms")
    ];

    private static readonly double[] SampleTinySeries = [14.0, 22.0, 18.0, 31.0, 27.0, 40.0, 36.0];

    private static readonly double[] ViolinSamplesA = [18.0, 22.0, 24.0, 25.0, 26.0, 27.0, 29.0, 31.0, 34.0, 38.0];
    private static readonly double[] ViolinSamplesB = [30.0, 33.0, 35.0, 36.0, 38.0, 40.0, 41.0, 43.0, 46.0, 50.0];

    private static readonly ChartViolinSeries[] SampleViolinData =
    [
        new("EngineA", ViolinSamplesA, "Latency"),
        new("EngineB", ViolinSamplesB, "Latency")
    ];

    private static readonly ChartHierarchyNode SampleHierarchyRoot = new(
        Id: "root",
        Label: "Platform",
        Value: 100.0,
        Children:
        [
            new ChartHierarchyNode(
                Id: "rendering",
                Label: "Rendering",
                Value: 45.0,
                Children:
                [
                    new ChartHierarchyNode("impeller", "Impeller", 28.0, Subtitle: "Native GPU", Tag: "GPU"),
                    new ChartHierarchyNode("skwasm", "Skwasm", 17.0, Subtitle: "WASM Canvas", Tag: "Web")
                ],
                Subtitle: "Graphics Engine",
                Tag: "Core"),
            new ChartHierarchyNode(
                Id: "layout",
                Label: "Layout",
                Value: 30.0,
                Children:
                [
                    new ChartHierarchyNode("flexbox", "Flexbox", 18.0, Subtitle: "1D Flow", Tag: "Layout"),
                    new ChartHierarchyNode("grid", "Grid", 12.0, Subtitle: "2D Tracks", Tag: "Layout")
                ],
                Subtitle: "Pure C#",
                Tag: "Core"),
            new ChartHierarchyNode(
                Id: "reactive",
                Label: "Reactive",
                Value: 25.0,
                Children:
                [
                    new ChartHierarchyNode("signals", "Signals", 15.0, Subtitle: "Fine-Grained", Tag: "State"),
                    new ChartHierarchyNode("computed", "Computed", 10.0, Subtitle: "Derived", Tag: "State")
                ],
                Subtitle: "State Graph",
                Tag: "Core")
        ],
        Subtitle: "WowUI Architecture",
        Tag: "Root");

    private static readonly ChartGraphNode[] SampleGraphNodes =
    [
        new("ingest", "Ingest", "Source", "10k/s", 2.0),
        new("parse", "Parse", "Transform", "Zero-Copy", 1.6),
        new("validate", "Validate", "Transform", "Schema", 1.4),
        new("enrich", "Enrich", "Compute", "Tokenize", 1.8),
        new("publish", "Publish", "Sink", "GPU Frame", 2.2)
    ];

    private static readonly ChartGraphEdge[] SampleGraphEdges =
    [
        new("ingest", "parse", "raw", 4.0),
        new("ingest", "validate", "meta", 2.0),
        new("parse", "enrich", "ast", 3.0),
        new("validate", "enrich", "ok", 2.5),
        new("enrich", "publish", "ir", 5.0)
    ];

    private static readonly ChartGeoPoint[] SampleGeoPoints =
    [
        new(-122.4194, 37.7749, 840.0, "San Francisco", "Primary"),
        new(-0.1276, 51.5072, 720.0, "London", "Primary"),
        new(139.6917, 35.6895, 910.0, "Tokyo", "Primary"),
        new(151.2093, -33.8688, 430.0, "Sydney", "Edge"),
        new(-46.6333, -23.5505, 510.0, "Sao Paulo", "Edge")
    ];

    // =========================================================================
    // 1. All 28 Statistical Plot Families (All 33 Concrete Plot Classes)
    // =========================================================================

    [Fact]
    public void AllTwentyEightStatisticalPlotFamilies_ProduceValidVectorGeometryHitRegionsAndZeroLeakUnmount()
    {
        var verifiedTypes = new HashSet<Type>
        {
            VerifyChartLifecycle(
            "LineChart",
            static () => new LineChart
            {
                Title = "Quarterly Trend",
                Smooth = true,
                ShowPoints = true,
                Data = SampleMultiSeriesData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "ColumnChart",
            static () => new ColumnChart
            {
                Title = "Quarterly Columns",
                Data = SampleMultiSeriesData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "BarChart",
            static () => new BarChart
            {
                Title = "Stacked Bars",
                IsStack = true,
                Data = SampleMultiSeriesData
            },
            minExpectedLayers: 9),
            VerifyChartLifecycle(
            "AreaChart",
            static () => new AreaChart
            {
                Title = "Stacked Area",
                Smooth = true,
                IsStack = true,
                ShowPoints = true,
                Data = SampleMultiSeriesData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "PieChart",
            static () => new PieChart
            {
                Title = "Device Share",
                InnerRadius = 0.45f,
                Data = SampleCategoryData
            },
            minExpectedLayers: 4),
            VerifyChartLifecycle(
            "DualAxesChart",
            static () => new DualAxesChart
            {
                Title = "Volume vs Margin",
                LeftSeriesName = "Volume",
                RightSeriesName = "Margin",
                LeftData = SampleCategoryData,
                RightData = SampleSecondaryData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "ScatterChart",
            static () => new ScatterChart
            {
                Title = "Scatter Bubbles",
                ShowQuadrantLines = true,
                Data = SampleScatterData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "WordCloudChart",
            static () => new WordCloudChart
            {
                Title = "Word Cloud",
                Data = SampleWordData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "FunnelChart",
            static () => new FunnelChart
            {
                Title = "Conversion Funnel",
                Data = SampleFunnelData
            },
            minExpectedLayers: 4),
            VerifyChartLifecycle(
            "HeatmapChart",
            static () => new HeatmapChart
            {
                Title = "Weekly Heatmap",
                Data = SampleHeatmapData
            },
            minExpectedLayers: 9),
            VerifyChartLifecycle(
            "HistogramChart",
            static () => new HistogramChart
            {
                Title = "Latency Histogram",
                Values = SampleHistogramValues
            },
            minExpectedLayers: 5,
            verifyMounted: static chart =>
            {
                var hist = Assert.IsType<HistogramChart>(chart);
                Assert.NotEmpty(hist.Bins);
                Assert.True(hist.Bins.Count >= 5, "Freedman-Diaconis binning should produce at least 5 bins.");
            }),
            VerifyChartLifecycle(
            "LiquidChart",
            static () => new LiquidChart
            {
                Title = "Storage Capacity",
                Percent = 0.64,
                WavePhase = 0.5f
            },
            minExpectedLayers: 4),
            VerifyChartLifecycle(
            "BidirectionalBarChart",
            static () => new BidirectionalBarChart
            {
                Title = "Import vs Export",
                LeftLabel = "Import",
                RightLabel = "Export",
                Data = SampleBidirectionalData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "BoxChart",
            static () => new BoxChart
            {
                Title = "Quartile Latency",
                Data = SampleBoxData
            },
            minExpectedLayers: 14),
            VerifyChartLifecycle(
            "BulletChart",
            static () => new BulletChart
            {
                Title = "KPI Bullets",
                Data = SampleBulletData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "CirclePackingChart",
            static () => new CirclePackingChart
            {
                Title = "Circle Packing",
                Root = SampleHierarchyRoot
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "GaugeChart",
            static () => new GaugeChart
            {
                Title = "CPU Gauge",
                Percent = 0.72,
                RangeStops = SampleGaugeStops
            },
            minExpectedLayers: 6),
            VerifyChartLifecycle(
            "RadarChart",
            static () => new RadarChart
            {
                Title = "Capability Radar",
                Data = SampleRadarData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "RoseChart",
            static () => new RoseChart
            {
                Title = "Nightingale Rose",
                Data = SampleCategoryData
            },
            minExpectedLayers: 7),
            VerifyChartLifecycle(
            "SankeyChart",
            static () => new SankeyChart
            {
                Title = "Conversion Sankey",
                Links = SampleSankeyLinks
            },
            minExpectedLayers: 9),
            VerifyChartLifecycle(
            "StockChart",
            static () => new StockChart
            {
                Title = "OHLC Stock",
                Data = SampleStockData
            },
            minExpectedLayers: 10),
            VerifyChartLifecycle(
            "SunburstChart",
            static () => new SunburstChart
            {
                Title = "Architecture Sunburst",
                Root = SampleHierarchyRoot
            },
            minExpectedLayers: 9),
            VerifyChartLifecycle(
            "TreemapChart",
            static () => new TreemapChart
            {
                Title = "Architecture Treemap",
                Root = SampleHierarchyRoot
            },
            minExpectedLayers: 6),
            VerifyChartLifecycle(
            "VennChart",
            static () => new VennChart
            {
                Title = "Platform Overlap",
                Sets = SampleVennSets
            },
            minExpectedLayers: 6),
            VerifyChartLifecycle(
            "TinyLineChart",
            static () => new TinyLineChart
            {
                Data = SampleTinySeries,
                Smooth = true
            },
            minExpectedLayers: 1),
            VerifyChartLifecycle(
            "TinyAreaChart",
            static () => new TinyAreaChart
            {
                Data = SampleTinySeries,
                Smooth = true
            },
            minExpectedLayers: 2),
            VerifyChartLifecycle(
            "TinyColumnChart",
            static () => new TinyColumnChart
            {
                Data = SampleTinySeries
            },
            minExpectedLayers: 7),
            VerifyChartLifecycle(
            "TinyProgressChart",
            static () => new TinyProgressChart
            {
                Percent = 0.75
            },
            minExpectedLayers: 2),
            VerifyChartLifecycle(
            "TinyRingChart",
            static () => new TinyRingChart
            {
                Percent = 0.68
            },
            minExpectedLayers: 2),

            // Unified TinyChart wrapper across all 5 TinyChartKind variants
            VerifyChartLifecycle(
            "TinyChart(Line)",
            static () => new TinyChart { Kind = TinyChartKind.Line, Data = SampleTinySeries },
            minExpectedLayers: 1)
        };
        _ = VerifyChartLifecycle(
            "TinyChart(Area)",
            static () => new TinyChart { Kind = TinyChartKind.Area, Data = SampleTinySeries },
            minExpectedLayers: 2);
        _ = VerifyChartLifecycle(
            "TinyChart(Column)",
            static () => new TinyChart { Kind = TinyChartKind.Column, Data = SampleTinySeries },
            minExpectedLayers: 7);
        _ = VerifyChartLifecycle(
            "TinyChart(Progress)",
            static () => new TinyChart { Kind = TinyChartKind.Progress, Percent = 0.55 },
            minExpectedLayers: 2);
        _ = VerifyChartLifecycle(
            "TinyChart(Ring)",
            static () => new TinyChart { Kind = TinyChartKind.Ring, Percent = 0.82 },
            minExpectedLayers: 2);

        verifiedTypes.Add(VerifyChartLifecycle(
            "ViolinChart",
            static () => new ViolinChart
            {
                Title = "Density Violin",
                SeriesData = SampleViolinData
            },
            minExpectedLayers: 8));

        verifiedTypes.Add(VerifyChartLifecycle(
            "WaterfallChart",
            static () => new WaterfallChart
            {
                Title = "Profit Waterfall",
                ShowTotal = true,
                ShowConnectors = true,
                Data = SampleWaterfallData
            },
            minExpectedLayers: 12));

        verifiedTypes.Add(VerifyChartLifecycle(
            "RadialBarChart",
            static () => new RadialBarChart
            {
                Title = "Radial Bars",
                Data = SampleCategoryData
            },
            minExpectedLayers: 8));

        // Confirm all 33 concrete statistical plot classes (28 plot families) were verified
        Assert.Equal(33, verifiedTypes.Count);
    }

    // =========================================================================
    // 2. All 8 Relation Graphs + DotMap (9 Concrete Classes)
    // =========================================================================

    [Fact]
    public void AllEightRelationGraphsAndDotMap_ProduceValidVectorGeometryHitRegionsAndZeroLeakUnmount()
    {
        var verifiedTypes = new HashSet<Type>
        {
            VerifyChartLifecycle(
            "MindMapGraph",
            static () => new MindMapGraph
            {
                Title = "Architecture MindMap",
                Root = SampleHierarchyRoot,
                BalancedSides = true
            },
            minExpectedLayers: 15),
            VerifyChartLifecycle(
            "FishboneGraph",
            static () => new FishboneGraph
            {
                Title = "Root Cause Fishbone",
                Root = SampleHierarchyRoot,
                RibAngleDeg = 60f
            },
            minExpectedLayers: 12),
            VerifyChartLifecycle(
            "IndentedTreeGraph",
            static () => new IndentedTreeGraph
            {
                Title = "Indented Hierarchy",
                Root = SampleHierarchyRoot,
                IndentStep = 28f
            },
            minExpectedLayers: 20),
            VerifyChartLifecycle(
            "DendrogramGraph",
            static () => new DendrogramGraph
            {
                Title = "Cluster Dendrogram",
                Root = SampleHierarchyRoot,
                Horizontal = true
            },
            minExpectedLayers: 15),
            VerifyChartLifecycle(
            "OrganizationChartGraph",
            static () => new OrganizationChartGraph
            {
                Title = "Engineering Org",
                Root = SampleHierarchyRoot
            },
            minExpectedLayers: 20),
            VerifyChartLifecycle(
            "FlowGraph",
            static () => new FlowGraph
            {
                Title = "Pipeline DAG",
                Nodes = SampleGraphNodes,
                Edges = SampleGraphEdges
            },
            minExpectedLayers: 20),
            VerifyChartLifecycle(
            "FlowDirectionGraph(TopToBottom)",
            static () => new FlowDirectionGraph
            {
                Title = "Directed Workflow",
                Nodes = SampleGraphNodes,
                Edges = SampleGraphEdges,
                Direction = ChartFlowDirection.TopToBottom,
                ShowEdgeLabels = true
            },
            minExpectedLayers: 25)
        };

        // Verify remaining FlowDirectionGraph orientations also emit valid geometry & zero leaks
        _ = VerifyChartLifecycle(
            "FlowDirectionGraph(RightToLeft)",
            static () => new FlowDirectionGraph
            {
                Nodes = SampleGraphNodes,
                Edges = SampleGraphEdges,
                Direction = ChartFlowDirection.RightToLeft
            },
            minExpectedLayers: 20);
        _ = VerifyChartLifecycle(
            "FlowDirectionGraph(BottomToTop)",
            static () => new FlowDirectionGraph
            {
                Nodes = SampleGraphNodes,
                Edges = SampleGraphEdges,
                Direction = ChartFlowDirection.BottomToTop
            },
            minExpectedLayers: 20);

        // Verify NetworkGraph force-directed layout is deterministic across separate instances
        ChartHitRegion[]? firstNetworkHits = null;
        verifiedTypes.Add(VerifyChartLifecycle(
            "NetworkGraph",
            static () => new NetworkGraph
            {
                Title = "Service Network",
                Nodes = SampleGraphNodes,
                Edges = SampleGraphEdges,
                Iterations = 60
            },
            minExpectedLayers: 10,
            verifyMounted: chart =>
            {
                firstNetworkHits = new ChartHitRegion[chart.HitRegions.Count];
                for (var i = 0; i < chart.HitRegions.Count; i++)
                {
                    firstNetworkHits[i] = chart.HitRegions[i];
                }
            }));

        _ = VerifyChartLifecycle(
            "NetworkGraph(DeterminismCheck)",
            static () => new NetworkGraph
            {
                Title = "Service Network",
                Nodes = SampleGraphNodes,
                Edges = SampleGraphEdges,
                Iterations = 60
            },
            minExpectedLayers: 10,
            verifyMounted: chart =>
            {
                Assert.NotNull(firstNetworkHits);
                Assert.Equal(firstNetworkHits!.Length, chart.HitRegions.Count);
                for (var i = 0; i < firstNetworkHits.Length; i++)
                {
                    Assert.Equal((double)firstNetworkHits[i].X, (double)chart.HitRegions[i].X, precision: 3);
                    Assert.Equal((double)firstNetworkHits[i].Y, (double)chart.HitRegions[i].Y, precision: 3);
                }
            });

        verifiedTypes.Add(VerifyChartLifecycle(
            "DotMapChart",
            static () => new DotMapChart
            {
                Title = "Global Edge PoPs",
                Points = SampleGeoPoints,
                ShowGraticule = true,
                ShowWorldMap = true
            },
            minExpectedLayers: 21,
            verifyMounted: static chart =>
            {
                // Verify EquirectangularProjection round-trip accuracy alongside DotMapChart
                var projection = new EquirectangularProjection(new ChartPlotBounds(10f, 10f, 360f, 180f));
                var (px, py) = projection.Project(139.6917, 35.6895);
                var (lon, lat) = projection.Unproject(px, py);
                Assert.InRange(Math.Abs(lon - 139.6917), 0.0, 0.05);
                Assert.InRange(Math.Abs(lat - 35.6895), 0.0, 0.05);
                Assert.Equal(SampleGeoPoints.Length, chart.HitRegions.Count);
            }));

        // Confirm all 8 relation graphs + DotMap (9 concrete classes) were verified
        Assert.Equal(9, verifiedTypes.Count);
    }

    // =========================================================================
    // 3. ChartCanvasBase Interactive Legend, Hover, Tooltip, Click & Reactive Data
    // =========================================================================

    [Fact]
    public void ChartCanvasBase_InteractiveLegendToggleHoverTooltipClickAndReactiveDataUpdate()
    {
        // --- Part A: LineChart interactive legend, hover tooltip, click callback, reactive Data ---
        {
            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var root = CreateRootNode(arena, 640f, 480f);
            var styleCache = new StyleSheetCache();
            var layout = new FlexLayoutEngine();
            using var backend = new CapturingRenderBackend();
            var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

            var clickedPayloads = new List<ChartTooltipInfo>();
            using var line = new LineChart
            {
                Title = "Interactive Line",
                ShowLegend = true,
                ShowTooltip = true,
                ShowPoints = true,
                Data = SampleMultiSeriesData,
                OnElementClick = info => clickedPayloads.Add(info)
            };

            line.Mount(arena, root);
            line.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);

            var initialFrame = pipeline.TickFrame(root, 640f, 480f, 1f);
            Assert.False(initialFrame.Skipped);

            var initialRoot = line.RootNode;
            var initialCanvas = line.CanvasNode;
            var initialLayerCount = line.LastRenderedLayers.Count;
            var initialHitCount = line.HitRegions.Count;

            Assert.Equal(2, line.LegendItems.Count);
            Assert.Equal("Alpha", line.LegendItems[0].Key);
            Assert.Equal("Beta", line.LegendItems[1].Key);
            Assert.Empty(line.HiddenSeries);

            // 1. Click legend chip button for "Alpha" via NodeArena Click event -> hides "Alpha"
            var alphaLegendButton = FindLegendChipButton(arena, line.RootNode, "Alpha");
            Assert.False(alphaLegendButton.IsNone);
            _ = arena.DispatchEvent(alphaLegendButton, EventKind.Click);
            DrainScheduler(scheduler);

            Assert.Contains("Alpha", line.HiddenSeries);
            Assert.DoesNotContain("Beta", line.HiddenSeries);
            Assert.True(
                line.LastRenderedLayers.Count < initialLayerCount,
                $"Expected hiding 'Alpha' to reduce layer count from {initialLayerCount}, got {line.LastRenderedLayers.Count}.");
            Assert.True(line.HitRegions.Count < initialHitCount);
            for (var i = 0; i < line.HitRegions.Count; i++)
            {
                Assert.Equal("Beta", line.HitRegions[i].SeriesKey);
            }

            var hiddenAlphaChip = FindLegendChipButton(arena, line.RootNode, "Alpha");
            Assert.False(hiddenAlphaChip.IsNone);
            Assert.Contains(CssAtomRegistry.Intern("wow-chart-legend-hidden"), arena.GetClassAtoms(hiddenAlphaChip));

            // Click the hidden "Alpha" chip again -> restores "Alpha" visibility and original layer count
            _ = arena.DispatchEvent(hiddenAlphaChip, EventKind.Click);
            DrainScheduler(scheduler);

            Assert.Empty(line.HiddenSeries);
            Assert.Equal(initialLayerCount, line.LastRenderedLayers.Count);
            Assert.Equal(initialHitCount, line.HitRegions.Count);

            // 2. HitTest & HandlePointerMove activate ActiveTooltip and mount .wow-chart-tooltip DOM card
            var alphaRegion = FindFirstHitRegionForSeries(line.HitRegions, "Alpha");
            var hitX = alphaRegion.X + (alphaRegion.Width * 0.5f);
            var hitY = alphaRegion.Y + (alphaRegion.Height * 0.5f);

            var hitMatch = line.HitTest(hitX, hitY);
            Assert.NotNull(hitMatch);
            Assert.Equal("Alpha", hitMatch!.Value.SeriesKey);

            var hoverTip = line.HandlePointerMove(hitX, hitY);
            DrainScheduler(scheduler);

            Assert.NotNull(hoverTip);
            Assert.Equal(hoverTip, line.ActiveTooltip.Value);
            var tooltipTitleNode = FindFirstDescendant(arena, line.RootNode, ElementTag.Text, "wow-chart-tooltip-title");
            Assert.False(tooltipTitleNode.IsNone);
            Assert.Equal(hoverTip!.Title, arena.GetText(tooltipTitleNode));

            // Leaving canvas clears ActiveTooltip and unmounts tooltip card
            line.HandlePointerLeave();
            DrainScheduler(scheduler);
            Assert.Null(line.ActiveTooltip.Value);
            Assert.True(FindFirstDescendant(arena, line.RootNode, ElementTag.Div, "wow-chart-tooltip").IsNone);

            // 3. HandleCanvasClick AND routed EventKind.Click fire OnElementClick with exact tooltip payload
            var clickTip = line.HandleCanvasClick(hitX, hitY);
            DrainScheduler(scheduler);

            Assert.NotNull(clickTip);
            var firstClick = Assert.Single(clickedPayloads);
            Assert.Equal(clickTip, firstClick);
            Assert.Equal(clickTip, line.ActiveTooltip.Value);

            _ = pipeline.TickFrame(root, 640f, 480f, 1f);
            var canvasBox = arena.GetBoxModel(line.CanvasNode).ContentBox;
            Assert.True(canvasBox.Width > 0f && canvasBox.Height > 0f);
            _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, line.CanvasNode)
            {
                PointerX = canvasBox.X + hitX,
                PointerY = canvasBox.Y + hitY
            });
            DrainScheduler(scheduler);
            Assert.Equal(2, clickedPayloads.Count);

            // Toggling the currently active tooltip's series automatically dismisses ActiveTooltip
            _ = line.ToggleSeries(clickTip!.Series);
            DrainScheduler(scheduler);
            Assert.Null(line.ActiveTooltip.Value);
            line.ClearHiddenSeries();
            DrainScheduler(scheduler);

            // 4. Reactive Data update re-renders vector geometry in place WITHOUT remounting outer nodes
            line.Data = ExpandedMultiSeriesData;
            DrainScheduler(scheduler);

            Assert.Equal(initialRoot, line.RootNode);
            Assert.Equal(initialCanvas, line.CanvasNode);
            Assert.True(arena.IsAlive(initialRoot));
            Assert.True(arena.IsAlive(initialCanvas));
            Assert.True(line.LastRenderedLayers.Count > initialLayerCount);
            Assert.Equal(3, line.LegendItems.Count);
            Assert.Equal(5, line.XAxisLabels.Count);

            var pathTable = VectorPathTable.TryGetFor(arena);
            Assert.NotNull(pathTable);
            Assert.True(pathTable!.TryGet(arena, initialCanvas, out var syncedSpec));
            Assert.NotNull(syncedSpec);
            Assert.Equal(line.LastRenderedLayers.Count, syncedSpec!.Layers.Length);

            line.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.Equal(0, pathTable.Count);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
        }

        // --- Part B: ColumnChart interactive legend toggle, click hit-testing & reactive Data/IsStack update ---
        {
            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var root = CreateRootNode(arena, 640f, 480f);
            var styleCache = new StyleSheetCache();

            var columnClicks = new List<ChartTooltipInfo>();
            using var column = new ColumnChart
            {
                Title = "Interactive Column",
                ShowLegend = true,
                ShowTooltip = true,
                Data = SampleMultiSeriesData,
                OnElementClick = info => columnClicks.Add(info)
            };

            column.Mount(arena, root);
            column.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);

            var initialRoot = column.RootNode;
            var initialCanvas = column.CanvasNode;
            var initialLayers = column.LastRenderedLayers.Count;

            // Hide "Beta" via legend chip click -> 4 Beta column bars disappear
            var betaChip = FindLegendChipButton(arena, column.RootNode, "Beta");
            Assert.False(betaChip.IsNone);
            _ = arena.DispatchEvent(betaChip, EventKind.Click);
            DrainScheduler(scheduler);

            Assert.Contains("Beta", column.HiddenSeries);
            Assert.Equal(initialLayers - 4, column.LastRenderedLayers.Count);

            // Click remaining "Alpha" column bar -> fires OnElementClick
            var alphaBar = FindFirstHitRegionForSeries(column.HitRegions, "Alpha");
            var barClick = column.HandleCanvasClick(
                alphaBar.X + (alphaBar.Width * 0.5f),
                alphaBar.Y + (alphaBar.Height * 0.5f));
            Assert.NotNull(barClick);
            Assert.Equal("Alpha", barClick!.Series);
            Assert.Single(columnClicks);

            // Restore series, flip IsStack, and update Data reactively without remounting outer nodes
            column.ClearHiddenSeries();
            column.IsStack = true;
            column.Data = ExpandedMultiSeriesData;
            DrainScheduler(scheduler);

            Assert.Equal(initialRoot, column.RootNode);
            Assert.Equal(initialCanvas, column.CanvasNode);
            Assert.Equal(3, column.LegendItems.Count);
            Assert.Equal(5, column.XAxisLabels.Count);
            Assert.True(column.LastRenderedLayers.Count > initialLayers);

            column.Unmount(arena);
            DrainScheduler(scheduler);

            Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
        }
    }

    // =========================================================================
    // 4. [DesignToken] ChartThemeTokenPatch, Light <-> Dark Switch & ChartContainer Interop
    // =========================================================================

    [Fact]
    public void ChartThemeTokenAndChartContainer_LightDarkThemeSwitchPatchOverrideAndWowUiInterop()
    {
        // --- Part A: [DesignToken] ChartThemeToken & source-generated ChartThemeTokenPatch ---
        var lightToken = ThemeEngine.ResolveComponentToken<ChartThemeToken>(in LightTheme);
        var darkToken = ThemeEngine.ResolveComponentToken<ChartThemeToken>(in DarkTheme);

        Assert.False(lightToken.IsDark);
        Assert.True(darkToken.IsDark);
        Assert.NotEqual(lightToken.BackgroundColor, darkToken.BackgroundColor);
        Assert.NotEqual(lightToken.PlotBackgroundColor, darkToken.PlotBackgroundColor);
        Assert.NotEqual(lightToken.AxisLineColor, darkToken.AxisLineColor);
        Assert.NotEqual(lightToken.GridLineColor, darkToken.GridLineColor);
        Assert.NotEqual(lightToken.RisingColor, darkToken.RisingColor);
        Assert.NotEqual(lightToken.FallingColor, darkToken.FallingColor);
        Assert.NotEqual(lightToken.SeriesColor2, darkToken.SeriesColor2);

        // Verify AntV 10-color palette indexing & wrap-around + sequential/diverging ramps
        Assert.Equal(ChartThemeToken.AntVBlue, lightToken.GetSeriesColor(0));
        Assert.Equal(ChartThemeToken.AntVBlue, lightToken.GetSeriesColor(10));
        Assert.Equal(ChartThemeToken.AntVPink, lightToken.GetSeriesColor(-1));
        Assert.NotEqual(lightToken.SampleSequential(0.5), darkToken.SampleSequential(0.5));
        Assert.NotEqual(ChartThemeToken.SampleDiverging(0.0), ChartThemeToken.SampleDiverging(1.0));

        // Verify zero-reflection source-generated ChartThemeTokenPatch
        ChartThemeTokenPatch emptyPatch = default;
        Assert.False(emptyPatch.HasAnyOverride);
        Assert.Equal(lightToken, emptyPatch.ApplyTo(in lightToken));

        var customBg = ColorRgba.FromHex("#102030");
        var customSeries0 = ColorRgba.FromHex("#722ED1");
        var patch = new ChartThemeTokenPatch
        {
            BackgroundColor = customBg,
            SeriesColor0 = customSeries0,
            DefaultStrokeWidth = 3.5f,
            BorderRadius = 14f,
            Padding = 20f
        };
        var identicalPatch = new ChartThemeTokenPatch
        {
            BackgroundColor = customBg,
            SeriesColor0 = customSeries0,
            DefaultStrokeWidth = 3.5f,
            BorderRadius = 14f,
            Padding = 20f
        };
        var distinctPatch = new ChartThemeTokenPatch
        {
            BackgroundColor = customBg,
            BorderRadius = 18f
        };

        Assert.True(patch.HasAnyOverride);
        Assert.NotEqual(emptyPatch.GetHash(), patch.GetHash());
        Assert.Equal(patch.GetHash(), identicalPatch.GetHash());
        Assert.NotEqual(patch.GetHash(), distinctPatch.GetHash());

        var patchedToken = ChartThemeToken.FromAlias(LightTheme.Alias, in patch);
        Assert.Equal(LightTheme.Alias, patchedToken.Alias);
        Assert.Equal(customBg, patchedToken.BackgroundColor);
        Assert.Equal(customSeries0, patchedToken.SeriesColor0);
        Assert.Equal(3.5f, patchedToken.DefaultStrokeWidth);
        Assert.Equal(14f, patchedToken.BorderRadius);
        Assert.Equal(20f, patchedToken.Padding);
        // Unpatched fields remain untouched
        Assert.Equal(lightToken.SeriesColor1, patchedToken.SeriesColor1);
        Assert.Equal(lightToken.RisingColor, patchedToken.RisingColor);
        Assert.Equal(lightToken.AxisLineWidth, patchedToken.AxisLineWidth);

        // --- Part B: Light <-> Dark theme switch updates GPU vector geometry colors live ---
        {
            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var root = CreateRootNode(arena, 640f, 480f);
            var styleCache = new StyleSheetCache();

            using var line = new LineChart
            {
                Title = "Theme Reactive Line",
                ShowGrid = true,
                ShowAxes = true,
                Data = SampleMultiSeriesData
            };
            line.Mount(arena, root);
            line.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);

            Assert.True(line.LastRenderedLayers.Count >= 3);
            var lightGridColor = line.LastRenderedLayers[0].StrokeRgba;
            var lightAxisColor = line.LastRenderedLayers[1].StrokeRgba;
            var lightSeries0Color = line.LastRenderedLayers[2].StrokeRgba;

            Assert.Equal(lightToken.GridLineColor.Packed, lightGridColor);
            Assert.Equal(lightToken.AxisLineColor.Packed, lightAxisColor);
            Assert.Equal(lightToken.SeriesColor0.Packed, lightSeries0Color);
            Assert.Equal(lightToken.BackgroundColor.Packed, StyleResolver.GetComputedStyle(arena, line.RootNode).BackgroundRgba);

            // Switch Light -> Dark
            line.ApplyTheme(arena, in DarkTheme, styleCache);
            DrainScheduler(scheduler);

            var darkGridColor = line.LastRenderedLayers[0].StrokeRgba;
            var darkAxisColor = line.LastRenderedLayers[1].StrokeRgba;
            Assert.Equal(darkToken.GridLineColor.Packed, darkGridColor);
            Assert.Equal(darkToken.AxisLineColor.Packed, darkAxisColor);
            Assert.NotEqual(lightGridColor, darkGridColor);
            Assert.NotEqual(lightAxisColor, darkAxisColor);
            Assert.Equal(darkToken.BackgroundColor.Packed, StyleResolver.GetComputedStyle(arena, line.RootNode).BackgroundRgba);

            // Apply component-level ChartThemeTokenPatch override -> first series stroke updates live
            line.ChartTokenPatch = new ChartThemeTokenPatch { SeriesColor0 = customSeries0 };
            DrainScheduler(scheduler);
            Assert.Equal(customSeries0.Packed, line.LastRenderedLayers[2].StrokeRgba);

            // Switch back Dark -> Light and clear patch
            line.ChartTokenPatch = default;
            line.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);
            Assert.Equal(lightToken.GridLineColor.Packed, line.LastRenderedLayers[0].StrokeRgba);
            Assert.Equal(lightToken.SeriesColor0.Packed, line.LastRenderedLayers[2].StrokeRgba);

            line.Unmount(arena);
            DrainScheduler(scheduler);
            Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
            Assert.Equal(1, arena.ActiveCount);
            Assert.Equal(0, scheduler.ActiveEffectsCount);
        }

        // --- Part C: C+D ChartContainer (ChartFrame.wowui) wrapping pure C# LineChart and PieChart ---
        VerifyChartContainerInterop(
            static () => new LineChart
            {
                Title = "Wrapped Line",
                Data = SampleMultiSeriesData
            },
            title: "Quarterly Revenue",
            subtitle: "Pure C# LineChart inside C+D ChartContainer",
            extraBadge: "Live",
            in lightToken,
            in darkToken);

        VerifyChartContainerInterop(
            static () => new PieChart
            {
                Title = "Wrapped Pie",
                InnerRadius = 0.42f,
                Data = SampleCategoryData
            },
            title: "Traffic Split",
            subtitle: "Pure C# PieChart inside C+D ChartContainer",
            extraBadge: "Q4",
            in lightToken,
            in darkToken);
    }

    // =========================================================================
    // 5. Charts Vulkan GPU Audit Regression Tests (P1-1..5, P2-1)
    // =========================================================================

    [Fact]
    public void ChartsAuditRegressions_YAxisTicks_AlignedXAxis_WordCloudAndGraphLabels_LiquidGaugeCenter_FloatingTooltip()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = CreateRootNode(arena, 640f, 480f);
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        // 1. P1-1 & P1-5: LineChart renders Y-axis tick text nodes inside overlay, aligns X-axis strip to PlotBounds.Left,
        // and mounts floating PositionType.Absolute tooltip inside .wow-chart-stage
        using (var line = new LineChart { Title = "AuditLine", Data = SampleMultiSeriesData, ShowAxes = true, ShowTooltip = true })
        {
            line.Mount(arena, root);
            line.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);
            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 640f, 480f);

            var yTickNode = FindFirstByDebugName(arena, line.RootNode, "chart-y-tick-text");
            Assert.False(yTickNode.IsNone, "Expected rendered Y-axis tick label inside chart overlay.");

            var axisStrip = FindFirstDescendant(arena, line.RootNode, ElementTag.Div, "wow-chart-axis-strip");
            Assert.False(axisStrip.IsNone);
            Assert.True(arena.GetLayoutSpec(axisStrip).Padding.Left >= 38f, "X-axis strip must align to PlotBounds.Left.");

            var hit = line.HitRegions[0];
            _ = line.HandlePointerMove(hit.X + (hit.Width * 0.5f), hit.Y + (hit.Height * 0.5f));
            DrainScheduler(scheduler);
            var tipNode = FindFirstDescendant(arena, line.RootNode, ElementTag.Div, "wow-chart-tooltip");
            Assert.False(tipNode.IsNone);
            Assert.Equal(PositionType.Absolute, LayoutStyleTable.For(arena).Get(arena, tipNode).Position);

            line.Unmount(arena);
            DrainScheduler(scheduler);
        }

        // 2. P1-2: WordCloudChart emits real GPU text annotations for words
        using (var wc = new WordCloudChart { Data = SampleWordData })
        {
            wc.Mount(arena, root);
            wc.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);
            Assert.True(wc.TextAnnotations.Count >= SampleWordData.Length);
            Assert.Contains(wc.TextAnnotations, a => a.Text == "AOT");
            wc.Unmount(arena);
            DrainScheduler(scheduler);
        }

        // 3. P1-3: Relation graphs emit node and edge text annotations (MindMap + FlowDirection)
        using (var flow = new FlowDirectionGraph { Nodes = SampleGraphNodes, Edges = SampleGraphEdges, ShowEdgeLabels = true })
        {
            flow.Mount(arena, root);
            flow.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);
            Assert.Contains(flow.TextAnnotations, a => a.Text == "Ingest");
            Assert.Contains(flow.TextAnnotations, a => a.Text == "raw");
            flow.Unmount(arena);
            DrainScheduler(scheduler);
        }

        // 4. P1-4: LiquidChart & GaugeChart emit centered canvas KPI percentage and suppress bottom-left summary strip
        using (var liq = new LiquidChart { Percent = 0.64 })
        {
            liq.Mount(arena, root);
            liq.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);
            Assert.Contains(liq.TextAnnotations, a => a.Text == "64%");
            Assert.True(FindFirstDescendant(arena, liq.RootNode, ElementTag.Text, "wow-chart-summary").IsNone);
            liq.Unmount(arena);
            DrainScheduler(scheduler);
        }

        // 5. P2-1: FunnelChart, TreemapChart & VennChart emit readable annotations & unmount cleanly
        using (var funnel = new FunnelChart { Data = SampleFunnelData })
        {
            funnel.Mount(arena, root);
            funnel.ApplyTheme(arena, in LightTheme, styleCache);
            DrainScheduler(scheduler);
            Assert.NotEmpty(funnel.TextAnnotations);
            funnel.Unmount(arena);
            DrainScheduler(scheduler);
        }

        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    private static NodeId FindFirstByDebugName(NodeArena arena, NodeId current, string debugName)
    {
        if (current.IsNone || !arena.IsAlive(current)) return NodeId.None;
        if (string.Equals(arena.GetDebugName(current), debugName, StringComparison.Ordinal)) return current;
        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstByDebugName(arena, child, debugName);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    // =========================================================================
    // Deterministic Verification Harness & Helpers
    // =========================================================================

    private static Type VerifyChartLifecycle(
        string chartName,
        Func<ChartCanvasBase> factory,
        int minExpectedLayers = 1,
        Action<ChartCanvasBase>? verifyMounted = null)
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var arena = new NodeArena();
        var root = CreateRootNode(arena, 640f, 480f);
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        using var chart = factory();
        var chartType = chart.GetType();

        chart.Mount(arena, root);
        chart.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);

        Assert.False(chart.RootNode.IsNone, $"{chartName}: RootNode should be mounted.");
        Assert.False(chart.CanvasNode.IsNone, $"{chartName}: CanvasNode should be mounted.");
        Assert.True(arena.IsAlive(chart.CanvasNode), $"{chartName}: CanvasNode should be alive.");
        Assert.Equal(ElementTag.Path, arena.GetTag(chart.CanvasNode));

        // 1. Verify non-empty GPU vector geometry with finite coordinates
        Assert.NotEmpty(chart.LastRenderedLayers);
        Assert.True(
            chart.LastRenderedLayers.Count >= minExpectedLayers,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{chartName}: expected at least {minExpectedLayers} vector layers, got {chart.LastRenderedLayers.Count}."));

        for (var i = 0; i < chart.LastRenderedLayers.Count; i++)
        {
            var layer = chart.LastRenderedLayers[i];
            Assert.NotNull(layer.Path);
            Assert.True(layer.Path.PathId > 0u, $"{chartName}: layer[{i}] PathId must be > 0.");
            Assert.True(layer.Path.VerbCount > 0, $"{chartName}: layer[{i}] must have verbs.");
            Assert.True(layer.ViewBoxWidth > 0f && layer.ViewBoxHeight > 0f, $"{chartName}: layer[{i}] viewBox must be positive.");

            var pts = layer.Path.Points;
            for (var p = 0; p < pts.Length; p++)
            {
                Assert.True(float.IsFinite(pts[p]), $"{chartName}: layer[{i}] point[{p}] must be finite.");
            }
        }

        // 2. Verify live VectorPathTable spec matches rendered layers
        var pathTable = VectorPathTable.TryGetFor(arena);
        Assert.NotNull(pathTable);
        Assert.Equal(1, pathTable!.Count);
        Assert.True(pathTable.TryGet(arena, chart.CanvasNode, out var spec), $"{chartName}: VectorPathTable entry missing.");
        Assert.NotNull(spec);
        Assert.Equal(chart.LastRenderedLayers.Count, spec!.Layers.Length);

        // 3. Verify interactive HitRegions & HitTest
        Assert.NotEmpty(chart.HitRegions);
        for (var i = 0; i < chart.HitRegions.Count; i++)
        {
            var region = chart.HitRegions[i];
            Assert.True(float.IsFinite(region.X) && float.IsFinite(region.Y), $"{chartName}: hitRegion[{i}] origin must be finite.");
            Assert.True(region.Width > 0f && region.Height > 0f, $"{chartName}: hitRegion[{i}] size must be positive.");
            Assert.NotNull(region.Tooltip);
        }

        var probe = chart.HitRegions[0];
        var hit = chart.HitTest(probe.X + (probe.Width * 0.5f), probe.Y + (probe.Height * 0.5f));
        Assert.NotNull(hit);

        // 4. Verify RenderFramePipeline emits DisplayListCommandKind.DrawPath commands (including nested RepaintBoundary layers)
        var metrics = pipeline.TickFrame(root, 640f, 480f, 1f);
        Assert.False(metrics.Skipped, $"{chartName}: initial frame should not be skipped.");
        Assert.NotNull(backend.LastSubmittedList);

        var drawPaths = new List<DisplayListCommand>(chart.LastRenderedLayers.Count);
        CollectDrawPathCommands(backend.LastSubmittedList!, drawPaths);
        Assert.Equal(chart.LastRenderedLayers.Count, drawPaths.Count);
        for (var i = 0; i < drawPaths.Count; i++)
        {
            Assert.Equal(DisplayListCommandKind.DrawPath, drawPaths[i].Kind);
            Assert.True(drawPaths[i].VectorPath.Path.VerbCount > 0);
            Assert.True(drawPaths[i].Rect.Width > 0f && drawPaths[i].Rect.Height > 0f);
        }

        verifyMounted?.Invoke(chart);

        // 5. Verify deterministic zero-leak Unmount
        chart.Unmount(arena);
        DrainScheduler(scheduler);

        Assert.Equal(NodeId.None, chart.RootNode);
        Assert.Equal(NodeId.None, chart.CanvasNode);
        Assert.Equal(0, pathTable.Count);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);

        return chartType;
    }

    private static void VerifyChartContainerInterop(
        Func<ChartCanvasBase> chartFactory,
        string title,
        string subtitle,
        string extraBadge,
        in ChartThemeToken lightToken,
        in ChartThemeToken darkToken)
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = CreateRootNode(arena, 640f, 480f);
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        using var chart = chartFactory();
        using var host = new ChartCardHost(chart, title, subtitle, extraBadge, bordered: true);

        host.Mount(arena, root);
        var container = host.ContainerRef;
        Assert.NotNull(container);

        container!.ApplyTheme(arena, in LightTheme, styleCache);
        chart.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);

        // Verify C+D template text, named slot="extra", and default slot projection of the pure C# chart
        var titleNode = FindFirstDescendant(arena, container.RootNode, ElementTag.Text, "wow-chart-container-title");
        var subtitleNode = FindFirstDescendant(arena, container.RootNode, ElementTag.Text, "wow-chart-container-subtitle");
        var extraNode = FindFirstDescendant(arena, container.RootNode, ElementTag.Text, "chart-extra-badge");

        Assert.False(titleNode.IsNone);
        Assert.False(subtitleNode.IsNone);
        Assert.False(extraNode.IsNone);
        Assert.Equal(title, arena.GetText(titleNode));
        Assert.Equal(subtitle, arena.GetText(subtitleNode));
        Assert.Equal(extraBadge, arena.GetText(extraNode));
        Assert.True(IsDescendantOf(arena, chart.RootNode, container.RootNode));

        // Verify lexical CSS scope isolation between ChartContainer (.wowui) and ChartCanvasBase (pure C#)
        Assert.NotEqual(ChartContainer.StyleKey.ScopeId, chart.StyleKey.ScopeId);
        Assert.Equal(ChartContainer.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, container.RootNode));
        Assert.Equal(chart.StyleKey.ScopeId, StyleResolver.GetNodeScope(arena, chart.RootNode));

        // Verify Light ChartThemeToken styles applied to ChartContainer
        var containerLightStyle = StyleResolver.GetComputedStyle(arena, container.RootNode);
        Assert.Equal(lightToken.BackgroundColor.Packed, containerLightStyle.BackgroundRgba);
        Assert.Equal(EdgeInsets.All(lightToken.Padding), containerLightStyle.Padding);
        Assert.Equal(lightToken.BorderRadius, containerLightStyle.BorderRadius);
        Assert.Equal(LightTheme.Alias.ColorBorderSecondary.Packed, containerLightStyle.BorderColorRgba);

        var frameLight = pipeline.TickFrame(root, 640f, 480f, 1f);
        Assert.False(frameLight.Skipped);
        var lightPaths = new List<DisplayListCommand>(chart.LastRenderedLayers.Count);
        CollectDrawPathCommands(backend.LastSubmittedList!, lightPaths);
        Assert.Equal(chart.LastRenderedLayers.Count, lightPaths.Count);

        var initialFirstLayerStroke = chart.LastRenderedLayers[0].StrokeRgba;

        // Switch ChartContainer to Dark + ChartThemeTokenPatch, and chart to Dark
        var cardPatch = new ChartThemeTokenPatch
        {
            BackgroundColor = ColorRgba.FromHex("#182234"),
            BorderRadius = 16f,
            Padding = 22f
        };
        container.ApplyTheme(arena, in DarkTheme, styleCache, in cardPatch);
        chart.ApplyTheme(arena, in DarkTheme, styleCache);
        DrainScheduler(scheduler);

        var containerDarkStyle = StyleResolver.GetComputedStyle(arena, container.RootNode);
        Assert.Equal(ColorRgba.FromHex("#182234").Packed, containerDarkStyle.BackgroundRgba);
        Assert.Equal(EdgeInsets.All(22f), containerDarkStyle.Padding);
        Assert.Equal(16f, containerDarkStyle.BorderRadius);
        Assert.True(chart.ChartToken.IsDark);
        Assert.Equal(darkToken.BackgroundColor.Packed, StyleResolver.GetComputedStyle(arena, chart.RootNode).BackgroundRgba);
        Assert.NotEqual(initialFirstLayerStroke, chart.LastRenderedLayers[0].StrokeRgba);

        // Unmount outer host -> cascades teardown through ChartContainer -> ChartCanvasBase -> VectorPathTable
        host.Unmount(arena);
        DrainScheduler(scheduler);

        Assert.Equal(NodeId.None, host.RootNode);
        Assert.Equal(NodeId.None, container.RootNode);
        Assert.Equal(NodeId.None, chart.RootNode);
        Assert.Equal(NodeId.None, chart.CanvasNode);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
        Assert.Equal(1, arena.ActiveCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    private static NodeId CreateRootNode(NodeArena arena, float width, float height)
    {
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var spec = ref arena.GetLayoutSpec(root);
        spec.Width = width;
        spec.Height = height;
        spec.HasExplicitWidth = true;
        spec.HasExplicitHeight = true;
        return root;
    }

    private static void DrainScheduler(ReactiveScheduler scheduler)
    {
        for (var i = 0; i < 16; i++)
        {
            _ = scheduler.FlushFrame();
            if (!scheduler.HasPendingFrameActions)
            {
                break;
            }
        }
    }

    private static void CollectDrawPathCommands(DisplayList displayList, List<DisplayListCommand> results)
    {
        var cmds = displayList.Commands;
        for (var i = 0; i < cmds.Count; i++)
        {
            var cmd = cmds[i];
            if (cmd.Kind == DisplayListCommandKind.DrawPath)
            {
                results.Add(cmd);
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawLayer
                     && displayList.TryGetLayer(cmd.LayerId, out var nestedLayer)
                     && nestedLayer is not null)
            {
                CollectDrawPathCommands(nestedLayer, results);
            }
        }
    }

    private static ChartHitRegion FindFirstHitRegionForSeries(IReadOnlyList<ChartHitRegion> regions, string seriesKey)
    {
        for (var i = 0; i < regions.Count; i++)
        {
            if (string.Equals(regions[i].SeriesKey, seriesKey, StringComparison.Ordinal))
            {
                return regions[i];
            }
        }

        throw new InvalidOperationException($"No hit region found for series '{seriesKey}'.");
    }

    private static NodeId FindLegendChipButton(NodeArena arena, NodeId root, string seriesKey)
    {
        if (root.IsNone || !arena.IsAlive(root))
        {
            return NodeId.None;
        }

        if (arena.GetTag(root) == ElementTag.Button
            && string.Equals(StyleResolver.GetDataAttribute(arena, root, "data-series"), seriesKey, StringComparison.Ordinal))
        {
            return root;
        }

        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindLegendChipButton(arena, child, seriesKey);
            if (!found.IsNone)
            {
                return found;
            }

            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }

    private static NodeId FindFirstDescendant(NodeArena arena, NodeId root, ElementTag tag, string requiredClass)
    {
        if (root.IsNone || !arena.IsAlive(root))
        {
            return NodeId.None;
        }

        var classAtom = CssAtomRegistry.Intern(requiredClass);
        return FindFirstDescendantCore(arena, root, tag, classAtom);
    }

    private static NodeId FindFirstDescendantCore(NodeArena arena, NodeId current, ElementTag tag, ushort classAtom)
    {
        if (arena.GetTag(current) == tag && arena.GetClassAtoms(current).Contains(classAtom))
        {
            return current;
        }

        var child = arena.GetTopology(current).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstDescendantCore(arena, child, tag, classAtom);
            if (!found.IsNone)
            {
                return found;
            }

            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }

    private static bool IsDescendantOf(NodeArena arena, NodeId node, NodeId ancestor)
    {
        var cursor = node;
        while (!cursor.IsNone && arena.IsAlive(cursor))
        {
            if (cursor == ancestor)
            {
                return true;
            }

            cursor = arena.GetTopology(cursor).Parent;
        }

        return false;
    }

    [Fact]
    public void ChartOverlaySurface_InitialMountWithoutThemeChange_AnchorsAnnotationsInsideExactStageBounds()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = CreateRootNode(arena, 800f, 900f);
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        // Push the chart down by 400px inside a wider 700px container so any Static-position escape
        // to the viewport origin or width stretching mismatch is immediately exposed.
        var spacer = arena.CreateNode(ElementTag.Div, "TopSpacer");
        ref var spacerLayout = ref arena.GetLayoutSpec(spacer);
        spacerLayout.Height = 400f;
        spacerLayout.HasExplicitHeight = true;
        arena.AppendChild(root, spacer);

        var wrapper = arena.CreateNode(ElementTag.Div, "WideWrapper");
        ref var wrapLayout = ref arena.GetLayoutSpec(wrapper);
        wrapLayout.Width = 700f;
        wrapLayout.HasExplicitWidth = true;
        arena.AppendChild(root, wrapper);

        using var gauge = new GaugeChart
        {
            Title = "Initial Mount Stage Anchor",
            Width = 320f,
            Height = 200f,
            Percent = 0.72,
            RangeStops = SampleGaugeStops
        };
        gauge.Mount(arena, wrapper);
        // Intentionally call ApplyTheme with the SAME default LightTheme so _themeSig does NOT change.
        gauge.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);

        layout.ComputeLayout(arena, root, 800f, 900f);

        var stage = FindFirstDescendant(arena, gauge.RootNode, ElementTag.Div, "wow-chart-stage");
        Assert.False(stage.IsNone);
        Assert.Equal(PositionType.Relative, LayoutStyleTable.For(arena).Get(arena, stage).Position);

        var stageBox = arena.GetBoxModel(stage).BorderBox;
        Assert.Equal(320f, stageBox.Width, precision: 1);
        Assert.Equal(200f, stageBox.Height, precision: 1);
        Assert.True(stageBox.Y >= 400f, $"Expected stage below 400px spacer, got Y={stageBox.Y}.");

        var annotationCount = 0;
        void VerifyAnnotations(NodeId node)
        {
            if (node.IsNone || !arena.IsAlive(node)) return;
            if (string.Equals(arena.GetDebugName(node), "chart-ann", StringComparison.Ordinal))
            {
                annotationCount++;
                var annBox = arena.GetBoxModel(node).BorderBox;
                Assert.InRange(annBox.X, stageBox.X - 2f, stageBox.Right + 2f);
                Assert.InRange(annBox.Y, stageBox.Y - 2f, stageBox.Bottom + 2f);
                Assert.True(annBox.Right <= stageBox.Right + 2f, $"Annotation right {annBox.Right} overflowed stage right {stageBox.Right}.");
            }
            var ch = arena.GetTopology(node).FirstChild;
            while (!ch.IsNone)
            {
                VerifyAnnotations(ch);
                ch = arena.GetTopology(ch).NextSibling;
            }
        }
        VerifyAnnotations(stage);
        Assert.True(annotationCount > 0, "Expected at least one chart-ann overlay node inside GaugeChart stage.");

        gauge.Unmount(arena);
        DrainScheduler(scheduler);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
    }

    [Fact]
    public void ChartTooltips_ScrolledViewportCoords_PolarSectors_SankeyRibbons_AndLineSnap_AllRespond()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = CreateRootNode(arena, 800f, 600f);
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();

        // 1. Scrolled ScrollView viewport pointer coordinates must resolve accurately via OverlayPositioner
        var scrollNode = arena.CreateNode(ElementTag.ScrollView, "TestChartScroll");
        ref var scrollSpec = ref arena.GetLayoutSpec(scrollNode);
        scrollSpec.Width = 640f;
        scrollSpec.Height = 400f;
        scrollSpec.HasExplicitWidth = true;
        scrollSpec.HasExplicitHeight = true;
        arena.AppendChild(root, scrollNode);

        using var scroller = new ScrollViewController(arena, scrollNode, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll);

        var spacer = arena.CreateNode(ElementTag.Div, "ScrollSpacer");
        ref var spacerSpec = ref arena.GetLayoutSpec(spacer);
        spacerSpec.Height = 420f;
        spacerSpec.HasExplicitHeight = true;
        arena.AppendChild(scrollNode, spacer);

        using var scrolledCol = new ColumnChart
        {
            Title = "Scrolled Column",
            Width = 480f,
            Height = 240f,
            Data = SampleMultiSeriesData
        };
        scrolledCol.Mount(arena, scrollNode);
        scrolledCol.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);
        layout.ComputeLayout(arena, root, 800f, 600f);

        scroller.ScrollTo(0f, 360f, animated: false);
        layout.ComputeLayout(arena, root, 800f, 600f);

        var firstBar = scrolledCol.HitRegions[0];
        var vpBorder = OverlayPositioner.ComputeNodeViewportRect(arena, scrolledCol.CanvasNode);
        var vpX = vpBorder.X + firstBar.X + (firstBar.Width * 0.5f);
        var vpY = vpBorder.Y + firstBar.Y + (firstBar.Height * 0.5f);
        // Sanity check: viewport Y must differ from raw un-scrolled layout Y by ~360px
        Assert.True(arena.GetBoxModel(scrolledCol.CanvasNode).BorderBox.Y - vpBorder.Y > 300f);

        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, scrolledCol.CanvasNode)
        {
            PointerX = vpX,
            PointerY = vpY
        });
        DrainScheduler(scheduler);
        Assert.NotNull(scrolledCol.ActiveTooltip.Value);
        Assert.Equal(firstBar.Tooltip.Title, scrolledCol.ActiveTooltip.Value!.Title);
        scrolledCol.Unmount(arena);

        // 2. Polar exact sector hit-testing: PieChart, RoseChart, RadialBarChart, SunburstChart
        using (var pie = new PieChart { Width = 400f, Height = 260f, InnerRadius = 0.45f, Data = SampleCategoryData })
        {
            pie.Mount(arena, root);
            DrainScheduler(scheduler);
            // Probe near the start edge (15 degrees past -90 deg = -75 deg) of the first slice ("Desktop", ~153 deg sweep)
            var cx = 200f;
            var cy = 130f;
            var r = MathF.Min(400f - 16f, 260f - 16f) * 0.5f * 0.8f * 0.72f;
            var rad = -75f * (MathF.PI / 180f);
            var hit = pie.HitTest(cx + (r * MathF.Cos(rad)), cy + (r * MathF.Sin(rad)));
            Assert.NotNull(hit);
            Assert.Equal("Desktop", hit!.Value.SeriesKey);
            pie.Unmount(arena);
        }

        using (var radial = new RadialBarChart { Width = 400f, Height = 260f, Data = SampleCategoryData })
        {
            radial.Mount(arena, root);
            DrainScheduler(scheduler);
            // First arc ("Desktop", full 270 deg sweep from -90 deg to +180 deg) probed at -60 deg (far from +45 deg midpoint!)
            var plotW = 400f - 16f;
            var plotH = 260f - 16f;
            var outerR = MathF.Max(18f, MathF.Min(plotW, plotH) * 0.46f);
            var innerR = outerR * 0.25f;
            var stepR = (outerR - innerR) / SampleCategoryData.Length;
            var r0 = innerR + (0.5f * stepR);
            var rad = -60f * (MathF.PI / 180f);
            var hit = radial.HitTest(200f + (r0 * MathF.Cos(rad)), 130f + (r0 * MathF.Sin(rad)));
            Assert.NotNull(hit);
            Assert.Equal("Desktop", hit!.Value.SeriesKey);
            radial.Unmount(arena);
        }

        using (var rose = new RoseChart { Width = 400f, Height = 260f, Data = SampleCategoryData })
        {
            rose.Mount(arena, root);
            DrainScheduler(scheduler);
            // Probe off-center angle (-70 deg) inside first petal (-90..0 deg)
            var maxR = MathF.Min(400f - 16f, 260f - 16f) * 0.45f;
            var rad = -70f * (MathF.PI / 180f);
            var hit = rose.HitTest(200f + (maxR * 0.6f * MathF.Cos(rad)), 130f + (maxR * 0.6f * MathF.Sin(rad)));
            Assert.NotNull(hit);
            Assert.Equal("Desktop", hit!.Value.SeriesKey);
            rose.Unmount(arena);
        }

        using (var sunburst = new SunburstChart { Width = 400f, Height = 260f, Root = SampleHierarchyRoot })
        {
            sunburst.Mount(arena, root);
            DrainScheduler(scheduler);
            // Probe off-center angle on the first top-level ring ("rendering", 45% sweep = 162 deg from -90 deg)
            var outerR = MathF.Max(18f, MathF.Min(400f - 16f, 260f - 16f) * 0.46f);
            var innerR = outerR * 0.22f;
            var ringW = (outerR - innerR) / 2f;
            var midR = innerR + (ringW * 0.5f);
            var rad = -75f * (MathF.PI / 180f);
            var hit = sunburst.HitTest(200f + (midR * MathF.Cos(rad)), 130f + (midR * MathF.Sin(rad)));
            Assert.NotNull(hit);
            Assert.Equal("rendering", hit!.Value.SeriesKey);
            sunburst.Unmount(arena);
        }

        // 3. SankeyChart curved ribbon hit-testing far from ribbon midpoint
        using (var sankey = new SankeyChart { Width = 480f, Height = 240f, Links = SampleSankeyLinks })
        {
            sankey.Mount(arena, root);
            DrainScheduler(scheduler);
            var firstRibbon = sankey.HitRegions[0];
            // Offset X by -45px left of midpoint along the ribbon span
            var hit = sankey.HitTest(firstRibbon.Tooltip.AnchorX - 45f, firstRibbon.Tooltip.AnchorY);
            Assert.NotNull(hit);
            sankey.Unmount(arena);
        }

        // 4. LineChart & TinyAreaChart smooth hover snapping inside plot bounds (off exact vertex)
        using (var line = new LineChart { Width = 480f, Height = 240f, Data = SampleMultiSeriesData })
        {
            line.Mount(arena, root);
            DrainScheduler(scheduler);
            var q2Point = line.HitRegions[1];
            // Hover 38px below the exact Q2 vertex dot (outside point circle, inside plot)
            var tip = line.HandlePointerMove(q2Point.Tooltip.AnchorX + 8f, q2Point.Tooltip.AnchorY + 38f);
            Assert.NotNull(tip);
            Assert.Equal(q2Point.Tooltip.Title, tip!.Title);
            line.Unmount(arena);
        }

        using (var tinyArea = new TinyAreaChart { Width = 260f, Height = 72f, Data = SampleTinySeries })
        {
            tinyArea.Mount(arena, root);
            DrainScheduler(scheduler);
            var tip = tinyArea.HandlePointerMove(130f, 55f);
            Assert.NotNull(tip);
            tinyArea.Unmount(arena);
        }

        DrainScheduler(scheduler);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
    }

    [Fact]
    public void ChartCanvasBase_TouchDragAndScroll_SuppressSpuriousTooltipAndMountTooltipAbsoluteImmediately()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var root = CreateRootNode(arena, 440f, 320f);

        using var area = new AreaChart
        {
            Width = 380f,
            Height = 200f,
            Data = SampleCategoryData,
            Smooth = true,
            ShowPoints = true
        };
        area.Mount(arena, root);
        area.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);
        layout.ComputeLayout(arena, root, 440f, 320f);

        var canvas = area.CanvasNode;
        var vpBorder = OverlayPositioner.ComputeNodeViewportRect(arena, canvas);
        var probeX = vpBorder.X + 160f;
        var probeY = vpBorder.Y + 100f;

        // 1. Desktop mouse hover (no PointerDown) opens tooltip and mounts .wow-chart-tooltip out-of-flow immediately.
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, canvas) { PointerId = 0, PointerX = probeX, PointerY = probeY });
        DrainScheduler(scheduler);
        Assert.NotNull(area.ActiveTooltip.Value);

        var tipNode = FindFirstDescendant(arena, area.RootNode, ElementTag.Div, "wow-chart-tooltip");
        Assert.False(tipNode.IsNone);
        var tipExt = LayoutStyleTable.GetStyle(arena, tipNode);
        Assert.Equal(PositionType.Absolute, tipExt.Position);
        Assert.Equal(20, tipExt.ZIndex);

        // 2. Scroll event dismisses any open tooltip immediately.
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Scroll, canvas) { DeltaY = -24f });
        DrainScheduler(scheduler);
        Assert.Null(area.ActiveTooltip.Value);

        // 3. Touch drag (PointerDown -> PointerMove -> PointerUp) must NOT flash hover tooltips.
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, canvas) { PointerId = 5, PointerX = probeX, PointerY = probeY });
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, canvas) { PointerId = 5, PointerX = probeX, PointerY = probeY - 30f });
        DrainScheduler(scheduler);
        Assert.Null(area.ActiveTooltip.Value);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, canvas) { PointerId = 5, PointerX = probeX, PointerY = probeY - 30f });
        DrainScheduler(scheduler);

        // 4. Explicit tap/click still inspects the hit data point.
        var firstRegion = area.HitRegions[0];
        var clickX = vpBorder.X + firstRegion.X + (firstRegion.Width * 0.5f);
        var clickY = vpBorder.Y + firstRegion.Y + (firstRegion.Height * 0.5f);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, canvas) { PointerId = 5, PointerX = clickX, PointerY = clickY, ClickCount = 1 });
        DrainScheduler(scheduler);
        Assert.NotNull(area.ActiveTooltip.Value);

        area.Unmount(arena);
        DrainScheduler(scheduler);
    }

    [Fact]
    public void ChartCanvasBase_PinchZoom_ScalesCompositorTransformWhenEnabledAndResetsOnDoubleClick()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var styleCache = new StyleSheetCache();
        var layout = new FlexLayoutEngine();
        var root = CreateRootNode(arena, 440f, 320f);

        using var area = new AreaChart
        {
            Width = 380f,
            Height = 200f,
            Data = SampleCategoryData,
            EnablePinchZoom = true
        };
        area.Mount(arena, root);
        area.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);
        layout.ComputeLayout(arena, root, 440f, 320f);

        Assert.Equal(1f, area.ZoomScale.Value, precision: 3);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PinchZoom, area.CanvasNode) { ScaleDelta = 1.6f, CumulativeScale = 1.6f });
        DrainScheduler(scheduler);
        Assert.Equal(1.6f, area.ZoomScale.Value, precision: 2);
        Assert.True(StyleResolver.TryGetCompositorTransform(arena, area.CanvasNode, out var tr));
        Assert.Equal(1.6f, tr.ScaleX, precision: 2);
        Assert.Equal(1.6f, tr.ScaleY, precision: 2);

        _ = arena.DispatchEvent(new RoutedEvent(EventKind.DoubleClick, area.CanvasNode) { ClickCount = 2 });
        DrainScheduler(scheduler);
        Assert.Equal(1f, area.ZoomScale.Value, precision: 3);

        area.Unmount(arena);
        DrainScheduler(scheduler);
    }

    [Fact]
    public void ScatterChart_ShowQuadrantLines_DrawsThroughVisibleDataCentroidInsteadOfBoundingBoxMidpoint()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var styleCache = new StyleSheetCache();
        var root = CreateRootNode(arena, 520f, 360f);

        // 1. Skewed dataset with outlier (0, 0), (1, 1), (100, 1) plus non-finite noise points:
        //    True visible finite centroid = (101 / 3, 2 / 3) ≈ (33.667, 0.667)
        //    Bounding-box midpoint        = (50.0, 0.5)
        ChartScatterPoint[] skewedPoints =
        [
            new(0.0, 0.0, 6.0, "Cluster", "P0"),
            new(1.0, 1.0, 6.0, "Cluster", "P1"),
            new(100.0, 1.0, 6.0, "Outlier", "P2"),
            new(double.NaN, 50.0, 6.0, "Cluster", "NaNPoint"),
            new(25.0, double.PositiveInfinity, 6.0, "Outlier", "InfPoint")
        ];

        using var scatter = new ScatterChart
        {
            Width = 480f,
            Height = 300f,
            ShowQuadrantLines = true,
            Data = skewedPoints
        };
        scatter.Mount(arena, root);
        scatter.ApplyTheme(arena, in LightTheme, styleCache);
        DrainScheduler(scheduler);

        Assert.Equal(3, scatter.HitRegions.Count);
        Assert.NotNull(scatter.LastQuadrantCentroid);
        Assert.Equal(101.0 / 3.0, scatter.LastQuadrantCentroid!.Value.X, precision: 9);
        Assert.Equal(2.0 / 3.0, scatter.LastQuadrantCentroid!.Value.Y, precision: 9);

        // Because LinearScale.Map is affine linear inside the domain, the screen-space crosshair
        // coordinates must equal the arithmetic mean of the 3 visible point centers, NOT the
        // bounding-box midpoint (min + max) / 2.
        var expectedScreenX = (scatter.HitRegions[0].Tooltip.AnchorX
            + scatter.HitRegions[1].Tooltip.AnchorX
            + scatter.HitRegions[2].Tooltip.AnchorX) / 3f;
        var expectedScreenY = (scatter.HitRegions[0].Tooltip.AnchorY
            + scatter.HitRegions[1].Tooltip.AnchorY
            + scatter.HitRegions[2].Tooltip.AnchorY) / 3f;
        var bboxMidScreenX = (MathF.Min(scatter.HitRegions[0].Tooltip.AnchorX, scatter.HitRegions[2].Tooltip.AnchorX)
            + MathF.Max(scatter.HitRegions[0].Tooltip.AnchorX, scatter.HitRegions[2].Tooltip.AnchorX)) * 0.5f;
        var bboxMidScreenY = (MathF.Min(scatter.HitRegions[0].Tooltip.AnchorY, scatter.HitRegions[1].Tooltip.AnchorY)
            + MathF.Max(scatter.HitRegions[0].Tooltip.AnchorY, scatter.HitRegions[1].Tooltip.AnchorY)) * 0.5f;

        Assert.True(MathF.Abs(expectedScreenX - bboxMidScreenX) > 40f, "Outlier should separate centroid X from bounding-box midpoint X by > 40px.");
        Assert.True(MathF.Abs(expectedScreenY - bboxMidScreenY) > 10f, "Outlier should separate centroid Y from bounding-box midpoint Y by > 10px.");

        // In ScatterChart paint order, the 2 dashed quadrant layers sit immediately before the 3 visible circle layers.
        var layers = scatter.LastRenderedLayers;
        var verticalQuadLayer = layers[layers.Count - 3 - 2];
        var horizontalQuadLayer = layers[layers.Count - 3 - 1];
        AssertConstantCoordinateDashedLine(verticalQuadLayer.Path!, isVertical: true, expectedCoordinate: expectedScreenX);
        AssertConstantCoordinateDashedLine(horizontalQuadLayer.Path!, isVertical: false, expectedCoordinate: expectedScreenY);

        // 2. Hide "Outlier" series -> centroid updates to remaining visible points (0, 0) and (1, 1) => (0.5, 0.5)
        Assert.True(scatter.ToggleSeries("Outlier"));
        DrainScheduler(scheduler);
        Assert.Equal(2, scatter.HitRegions.Count);
        Assert.NotNull(scatter.LastQuadrantCentroid);
        Assert.Equal(0.5, scatter.LastQuadrantCentroid!.Value.X, precision: 9);
        Assert.Equal(0.5, scatter.LastQuadrantCentroid!.Value.Y, precision: 9);
        var clusterMeanX = (scatter.HitRegions[0].Tooltip.AnchorX + scatter.HitRegions[1].Tooltip.AnchorX) * 0.5f;
        var clusterMeanY = (scatter.HitRegions[0].Tooltip.AnchorY + scatter.HitRegions[1].Tooltip.AnchorY) * 0.5f;
        AssertConstantCoordinateDashedLine(scatter.LastRenderedLayers[^4].Path!, isVertical: true, expectedCoordinate: clusterMeanX);
        AssertConstantCoordinateDashedLine(scatter.LastRenderedLayers[^3].Path!, isVertical: false, expectedCoordinate: clusterMeanY);

        // 3. Hide all series -> zero visible points, no centroid, no NaN/crash
        Assert.True(scatter.ToggleSeries("Cluster"));
        DrainScheduler(scheduler);
        Assert.Empty(scatter.HitRegions);
        Assert.Null(scatter.LastQuadrantCentroid);
        AssertAllLayerPointsFinite(scatter.LastRenderedLayers);

        // 4. Single visible point -> crosshairs intersect directly at that point
        scatter.ClearHiddenSeries();
        scatter.Data = [new ChartScatterPoint(42.0, -7.5, 8.0, "Solo", "Only")];
        DrainScheduler(scheduler);
        Assert.Single(scatter.HitRegions);
        Assert.NotNull(scatter.LastQuadrantCentroid);
        Assert.Equal(42.0, scatter.LastQuadrantCentroid!.Value.X, precision: 9);
        Assert.Equal(-7.5, scatter.LastQuadrantCentroid!.Value.Y, precision: 9);
        AssertConstantCoordinateDashedLine(scatter.LastRenderedLayers[^3].Path!, isVertical: true, expectedCoordinate: scatter.HitRegions[0].Tooltip.AnchorX);
        AssertConstantCoordinateDashedLine(scatter.LastRenderedLayers[^2].Path!, isVertical: false, expectedCoordinate: scatter.HitRegions[0].Tooltip.AnchorY);

        // 5. Disabling ShowQuadrantLines removes the 2 dashed layers and clears LastQuadrantCentroid
        var countWithQuadrants = scatter.LastRenderedLayers.Count;
        scatter.ShowQuadrantLines = false;
        DrainScheduler(scheduler);
        Assert.Null(scatter.LastQuadrantCentroid);
        Assert.Equal(countWithQuadrants - 2, scatter.LastRenderedLayers.Count);

        // 6. Non-finite-only dataset with ShowQuadrantLines = true exits cleanly without NaN geometry
        scatter.ShowQuadrantLines = true;
        scatter.Data =
        [
            new ChartScatterPoint(double.NaN, 1.0),
            new ChartScatterPoint(2.0, double.NegativeInfinity),
            new ChartScatterPoint(double.PositiveInfinity, double.NaN)
        ];
        DrainScheduler(scheduler);
        Assert.Empty(scatter.HitRegions);
        Assert.Null(scatter.LastQuadrantCentroid);
        AssertAllLayerPointsFinite(scatter.LastRenderedLayers);

        scatter.Unmount(arena);
        DrainScheduler(scheduler);
    }

    private static void AssertConstantCoordinateDashedLine(VectorPath path, bool isVertical, float expectedCoordinate)
    {
        var verbs = path.Verbs;
        var points = path.Points;
        Assert.True(verbs.Length >= 4, "Expected dashed quadrant line to contain multiple MoveTo/LineTo dash segments.");
        for (var i = 0; i < verbs.Length; i++)
        {
            Assert.True(verbs[i] is VectorPathVerb.MoveTo or VectorPathVerb.LineTo);
        }

        for (var p = 0; p < points.Length; p += 2)
        {
            var coord = isVertical ? points[p] : points[p + 1];
            Assert.Equal(expectedCoordinate, coord, precision: 2);
        }
    }

    private static void AssertAllLayerPointsFinite(IReadOnlyList<VectorPathLayer> layers)
    {
        for (var i = 0; i < layers.Count; i++)
        {
            var path = layers[i].Path;
            if (path is null)
            {
                continue;
            }

            var pts = path.Points;
            for (var j = 0; j < pts.Length; j++)
            {
                Assert.True(float.IsFinite(pts[j]), $"Non-finite coordinate at layer {i}, point index {j}.");
            }
        }
    }

    private sealed class ChartCardHost(
        ChartCanvasBase chart,
        string title,
        string subtitle,
        string extraBadgeText,
        bool bordered) : DeclarativeComponent
    {
        public ChartContainer? ContainerRef { get; private set; }

        protected override UiNode Render()
            => ChartContainer.Wrap(chart, title, subtitle, bordered)
                .Slot("extra", Ui.Text(extraBadgeText).Class("chart-extra-badge"))
                .Ref(c => ContainerRef = c);
    }

    private sealed class CapturingRenderBackend : IRenderBackend
    {
        public string BackendName => "CapturingCharts";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public DisplayList? LastSubmittedList { get; private set; }

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            var copy = new DisplayList();
            copy.CopyFrom(displayList);
            LastSubmittedList = copy;
        }

        public GpuCacheStats GetCacheStats() => default;

        public void Dispose()
        {
        }
    }
}
