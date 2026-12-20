using System.Globalization;
using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    // =========================================================================
    // Static Chart Fixtures (zero per-mount allocations, CA1861-clean)
    // =========================================================================

    private static readonly ChartDatum[] ChartBaselineMultiSeries =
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

    private static readonly ChartDatum[] ChartExpandedMultiSeries =
    [
        new("Q1", 132.0, "Alpha"),
        new("Q2", 198.0, "Alpha"),
        new("Q3", 170.0, "Alpha"),
        new("Q4", 262.0, "Alpha"),
        new("Q5", 295.0, "Alpha"),
        new("Q1", 96.0, "Beta"),
        new("Q2", 142.0, "Beta"),
        new("Q3", 184.0, "Beta"),
        new("Q4", 224.0, "Beta"),
        new("Q5", 268.0, "Beta"),
        new("Q1", 62.0, "Gamma"),
        new("Q2", 88.0, "Gamma"),
        new("Q3", 118.0, "Gamma"),
        new("Q4", 146.0, "Gamma"),
        new("Q5", 182.0, "Gamma")
    ];

    private static readonly ChartDatum[] ChartCategoryShare =
    [
        new("Desktop", 420.0),
        new("Mobile", 310.0),
        new("Tablet", 160.0),
        new("Embedded", 95.0)
    ];

    private static readonly ChartDatum[] ChartSecondaryMargin =
    [
        new("Desktop", 28.5),
        new("Mobile", 34.2),
        new("Tablet", 22.8),
        new("Embedded", 41.0)
    ];

    private static readonly ChartDatum[] ChartFunnelStages =
    [
        new("Visit", 1000.0),
        new("Signup", 640.0),
        new("Activate", 380.0),
        new("Purchase", 190.0)
    ];

    private static readonly ChartDatum[] ChartBidirectionalTrade =
    [
        new("2022", 140.0, SecondaryValue: 115.0),
        new("2023", 180.0, SecondaryValue: 160.0),
        new("2024", 215.0, SecondaryValue: 195.0),
        new("2025", 260.0, SecondaryValue: 230.0)
    ];

    private static readonly ChartDatum[] ChartRadarCapabilities =
    [
        new("Speed", 92.0, "WowUI"),
        new("Memory", 88.0, "WowUI"),
        new("AOT", 96.0, "WowUI"),
        new("Layout", 86.0, "WowUI"),
        new("Render", 94.0, "WowUI"),
        new("Speed", 68.0, "Baseline"),
        new("Memory", 64.0, "Baseline"),
        new("AOT", 52.0, "Baseline"),
        new("Layout", 74.0, "Baseline"),
        new("Render", 70.0, "Baseline")
    ];

    private static readonly ChartDatum[] ChartWaterfallFinance =
    [
        new("Revenue", 420.0),
        new("COGS", -165.0),
        new("Services", 95.0),
        new("OpEx", -140.0),
        new("Tax", -45.0)
    ];

    private static readonly ChartScatterPoint[] ChartScatterClusters =
    [
        new(12.0, 44.0, 8.0, "ClusterA", "A1"),
        new(24.0, 62.0, 14.0, "ClusterA", "A2"),
        new(38.0, 71.0, 22.0, "ClusterA", "A3"),
        new(52.0, 35.0, 12.0, "ClusterB", "B1"),
        new(67.0, 58.0, 19.0, "ClusterB", "B2"),
        new(81.0, 86.0, 26.0, "ClusterB", "B3")
    ];

    private static readonly ChartWordDatum[] ChartWordCloudItems =
    [
        new("NativeAOT", 100.0, "Runtime"),
        new("Impeller", 88.0, "GPU"),
        new("Signals", 76.0, "Reactive"),
        new("Flexbox", 64.0, "Layout"),
        new("VectorPath", 56.0, "GPU"),
        new("Tokens", 50.0, "Style"),
        new("AntDesign", 46.0, "UI")
    ];

    private static readonly ChartHeatmapCell[] ChartHeatmapWeekly =
    [
        new("Mon", "Morning", 12.0),
        new("Tue", "Morning", 28.0),
        new("Wed", "Morning", 45.0),
        new("Thu", "Morning", 32.0),
        new("Fri", "Morning", 54.0),
        new("Mon", "Afternoon", 36.0),
        new("Tue", "Afternoon", 64.0),
        new("Wed", "Afternoon", 52.0),
        new("Thu", "Afternoon", 71.0),
        new("Fri", "Afternoon", 48.0),
        new("Mon", "Evening", 19.0),
        new("Tue", "Evening", 41.0),
        new("Wed", "Evening", 78.0),
        new("Thu", "Evening", 62.0),
        new("Fri", "Evening", 84.0)
    ];

    private static readonly double[] ChartHistogramLatency =
    [
        10.2, 12.8, 14.5, 16.0, 17.3,
        19.1, 20.4, 21.8, 22.0, 23.7,
        24.9, 25.5, 27.1, 28.6, 30.2,
        32.4, 35.0, 38.7, 42.1, 46.8
    ];

    private static readonly ChartBoxDatum[] ChartBoxLatency =
    [
        new("API", 12.0, 24.0, 35.0, 48.0, 66.0, "Latency"),
        new("DB", 18.0, 31.0, 42.0, 58.0, 82.0, "Latency"),
        new("Cache", 4.0, 8.0, 12.0, 18.0, 27.0, "Latency")
    ];

    private static readonly double[] ChartBulletRangesA = [150.0, 225.0, 300.0];
    private static readonly double[] ChartBulletMeasuresA = [210.0, 260.0];
    private static readonly double[] ChartBulletRangesB = [100.0, 180.0, 250.0];
    private static readonly double[] ChartBulletMeasuresB = [195.0];

    private static readonly ChartBulletDatum[] ChartBulletKpis =
    [
        new("Revenue", ChartBulletRangesA, ChartBulletMeasuresA, 250.0),
        new("Profit", ChartBulletRangesB, ChartBulletMeasuresB, 210.0)
    ];

    private static readonly double[] ChartGaugeRangeStops = [0.35, 0.70, 1.0];

    private static readonly ChartSankeyLink[] ChartSankeyTraffic =
    [
        new("Direct", "Signup", 120.0),
        new("Search", "Signup", 180.0),
        new("Referral", "Signup", 85.0),
        new("Signup", "Active", 275.0),
        new("Signup", "Churned", 110.0)
    ];

    private static readonly ChartStockDatum[] ChartStockOhlc =
    [
        new("Mon", 100.0, 108.0, 112.0, 97.0),
        new("Tue", 108.0, 103.0, 111.0, 101.0),
        new("Wed", 103.0, 114.0, 117.0, 102.0),
        new("Thu", 114.0, 110.0, 118.0, 107.0),
        new("Fri", 110.0, 121.0, 124.0, 109.0)
    ];

    private static readonly string[] ChartVennWeb = ["Web"];
    private static readonly string[] ChartVennMobile = ["Mobile"];
    private static readonly string[] ChartVennDesktop = ["Desktop"];
    private static readonly string[] ChartVennWebMobile = ["Web", "Mobile"];
    private static readonly string[] ChartVennMobileDesktop = ["Mobile", "Desktop"];
    private static readonly string[] ChartVennAll = ["Web", "Mobile", "Desktop"];

    private static readonly ChartVennSet[] ChartVennPlatforms =
    [
        new(ChartVennWeb, 120.0, "Web"),
        new(ChartVennMobile, 95.0, "Mobile"),
        new(ChartVennDesktop, 80.0, "Desktop"),
        new(ChartVennWebMobile, 36.0, "Web + Mobile"),
        new(ChartVennMobileDesktop, 24.0, "Mobile + Desktop"),
        new(ChartVennAll, 14.0, "All Platforms")
    ];

    private static readonly double[] ChartTinySparkA = [14.0, 22.0, 18.0, 31.0, 27.0, 40.0, 36.0, 48.0];
    private static readonly double[] ChartTinySparkB = [32.0, 28.0, 35.0, 42.0, 38.0, 51.0, 49.0, 62.0];
    private static readonly double[] ChartTinyBars = [12.0, 26.0, 19.0, 34.0, 42.0, 29.0, 38.0, 45.0, 33.0, 52.0];

    private static readonly double[] ChartViolinA = [18.0, 22.0, 24.0, 25.0, 26.0, 27.0, 29.0, 31.0, 34.0, 38.0];
    private static readonly double[] ChartViolinB = [30.0, 33.0, 35.0, 36.0, 38.0, 40.0, 41.0, 43.0, 46.0, 50.0];

    private static readonly ChartViolinSeries[] ChartViolinEngines =
    [
        new("Impeller", ChartViolinA, "Latency"),
        new("Fallback", ChartViolinB, "Latency")
    ];

    private static readonly ChartHierarchyNode ChartArchitectureTree = new(
        Id: "root",
        Label: "WowUI",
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
        Subtitle: "Native AOT UI",
        Tag: "Root");

    private static readonly ChartGraphNode[] ChartPipelineNodes =
    [
        new("ingest", "Ingest", "Source", "10k/s", 2.0),
        new("parse", "Parse", "Transform", "Zero-Copy", 1.6),
        new("validate", "Validate", "Transform", "Schema", 1.4),
        new("enrich", "Enrich", "Compute", "Tokenize", 1.8),
        new("publish", "Publish", "GPU Frame", "Vulkan", 2.2)
    ];

    private static readonly ChartGraphEdge[] ChartPipelineEdges =
    [
        new("ingest", "parse", "raw", 4.0),
        new("ingest", "validate", "meta", 2.0),
        new("parse", "enrich", "ast", 3.0),
        new("validate", "enrich", "ok", 2.5),
        new("enrich", "publish", "ir", 5.0)
    ];

    private static readonly ChartGeoPoint[] ChartGlobalEdgePoints =
    [
        new(-122.4194, 37.7749, 840.0, "San Francisco", "Primary"),
        new(-74.0060, 40.7128, 790.0, "New York", "Primary"),
        new(-0.1276, 51.5072, 720.0, "London", "Primary"),
        new(13.4050, 52.5200, 610.0, "Berlin", "Edge"),
        new(121.4737, 31.2304, 880.0, "Shanghai", "Primary"),
        new(139.6917, 35.6895, 910.0, "Tokyo", "Primary"),
        new(151.2093, -33.8688, 430.0, "Sydney", "Edge"),
        new(-46.6333, -23.5505, 510.0, "Sao Paulo", "Edge")
    ];

    // =========================================================================
    // Page 8: Ant Design Charts (All 42 Concrete Chart Classes + ChartContainer)
    // =========================================================================
    private void MountChartsPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Ant Design Charts",
            "37 chart families (42 concrete GPU VectorPath classes) + C+D ChartContainer · Hover tooltips, clickable legend filters & live Light/Dark tokens",
            "42 Charts + Container");

        var useExpandedData = false;
        var smoothEnabled = true;
        var stackedEnabled = true;
        var gridEnabled = true;

        void NotifyChartClick(ChartTooltipInfo info)
        {
            _messageApi?.Info($"Chart: {info.Title} · {(string.IsNullOrEmpty(info.Series) ? info.FormattedValue : $"{info.Series} = {info.FormattedValue}")}");
        }

        // Interactive toolbar controlling mounted charts reactively without remounting
        var toolbarCard = Track(new AntCard
        {
            Title = "Interactive Chart Controls · Click legend chips to filter series, hover or click plot elements",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var controls = Track(new AntSpace
                {
                    Size = AntSpaceSize.Middle,
                    Align = AntSpaceAlign.Center,
                    Wrap = true,
                    Children =
                    [
                        Track(new AntButton
                        {
                            Text = "Toggle Dataset (Q1–Q4 / Q1–Q5)",
                            Type = AntButtonType.Primary,
                            Size = AntButtonSize.Small,
                            Animations = _animations,
                            OnClick = () =>
                            {
                                useExpandedData = !useExpandedData;
                                var next = useExpandedData ? ChartExpandedMultiSeries : ChartBaselineMultiSeries;
                                using (_scheduler.EnterScope())
                                {
                                    if (_chartLine is not null) _chartLine.Data = next;
                                    if (_chartColumn is not null) _chartColumn.Data = next;
                                    if (_chartBar is not null) _chartBar.Data = next;
                                    if (_chartArea is not null) _chartArea.Data = next;
                                    _scheduler.FlushFrame();
                                }
                                _messageApi?.Success(useExpandedData ? "Loaded expanded 3-series Q1–Q5 dataset" : "Restored baseline 2-series Q1–Q4 dataset");
                                ThemeChanged?.Invoke();
                            }
                        }),
                        Track(new AntText { Text = "Smooth", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                        Track(new AntSwitch
                        {
                            Checked = smoothEnabled,
                            Animations = _animations,
                            CheckedChanged = on =>
                            {
                                smoothEnabled = on;
                                using (_scheduler.EnterScope())
                                {
                                    if (_chartLine is not null) _chartLine.Smooth = on;
                                    if (_chartArea is not null) _chartArea.Smooth = on;
                                    _scheduler.FlushFrame();
                                }
                                ThemeChanged?.Invoke();
                            }
                        }),
                        Track(new AntText { Text = "Stack", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                        Track(new AntSwitch
                        {
                            Checked = stackedEnabled,
                            Animations = _animations,
                            CheckedChanged = on =>
                            {
                                stackedEnabled = on;
                                using (_scheduler.EnterScope())
                                {
                                    if (_chartColumn is not null) _chartColumn.IsStack = on;
                                    if (_chartBar is not null) _chartBar.IsStack = on;
                                    if (_chartArea is not null) _chartArea.IsStack = on;
                                    _scheduler.FlushFrame();
                                }
                                ThemeChanged?.Invoke();
                            }
                        }),
                        Track(new AntText { Text = "Grid", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                        Track(new AntSwitch
                        {
                            Checked = gridEnabled,
                            Animations = _animations,
                            CheckedChanged = on =>
                            {
                                gridEnabled = on;
                                using (_scheduler.EnterScope())
                                {
                                    for (var i = 0; i < _pageComponents.Count; i++)
                                    {
                                        if (_pageComponents[i] is ChartCanvasBase chart && chart is not TinyLineChart and not TinyAreaChart and not TinyColumnChart and not TinyProgressChart and not TinyRingChart and not TinyChart)
                                        {
                                            chart.ShowGrid = on;
                                        }
                                    }
                                    _scheduler.FlushFrame();
                                }
                                ThemeChanged?.Invoke();
                            }
                        }),
                        Track(new AntButton
                        {
                            Text = "Reset Hidden Series",
                            Size = AntButtonSize.Small,
                            Animations = _animations,
                            OnClick = () =>
                            {
                                using (_scheduler.EnterScope())
                                {
                                    for (var i = 0; i < _pageComponents.Count; i++)
                                    {
                                        if (_pageComponents[i] is ChartCanvasBase chart)
                                        {
                                            chart.ClearHiddenSeries();
                                        }
                                    }
                                    _scheduler.FlushFrame();
                                }
                                _messageApi?.Info("All hidden chart series restored");
                                ThemeChanged?.Invoke();
                            }
                        })
                    ]
                });
                controls.Mount(ctx.Arena, parent, before);
            }
        });
        toolbarCard.Mount(_arena, host);

        _chartsTabs = Track(new AntTabs
        {
            TabType = AntTabType.Card,
            ActiveKey = "basic",
            FocusManager = _focus,
            OnChange = _ =>
            {
                ApplyCurrentTheme();
                ThemeChanged?.Invoke();
            },
            Items =
            [
                new AntTabItem
                {
                    Key = "basic",
                    Label = "Basic Plots (12)",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                        MountChartsBasicTab(tctx.Arena, tparent, tbefore, NotifyChartClick)
                },
                new AntTabItem
                {
                    Key = "stats",
                    Label = "Statistical & Hierarchy (15)",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                        MountChartsStatisticalTab(tctx.Arena, tparent, tbefore, NotifyChartClick)
                },
                new AntTabItem
                {
                    Key = "tiny",
                    Label = "Tiny Sparklines (6)",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                        MountChartsTinyTab(tctx.Arena, tparent, tbefore, NotifyChartClick)
                },
                new AntTabItem
                {
                    Key = "graphs",
                    Label = "Graphs & Geo Map (9)",
                    Content = (ref ComponentMountContext tctx, NodeId tparent, NodeId tbefore, ref DisposableBag _) =>
                        MountChartsGraphsTab(tctx.Arena, tparent, tbefore, NotifyChartClick)
                }
            ]
        });
        _chartsTabs.Mount(_arena, host);
    }

    private void MountChartsBasicTab(NodeArena arena, NodeId parent, NodeId before, Action<ChartTooltipInfo> onClick)
    {
        using (_scheduler.EnterScope())
        {
            const float w = 480f;
            const float h = 228f;

            var wrappedLine = Track(new ChartContainer
            {
                Title = "ChartContainer (C+D .wowui) + LineChart",
                Subtitle = "Pure C# GPU chart wrapped inside scoped ChartFrame.wowui card",
                Bordered = true,
                DefaultSlot = (ref ComponentMountContext cctx, NodeId cparent, NodeId cbefore, ref DisposableBag _) =>
                {
                    _chartLine = Track(new LineChart
                    {
                        Title = "LineChart · Smooth Multi-Series",
                        Width = 456f,
                        Height = 196f,
                        Smooth = true,
                        ShowPoints = true,
                        Data = ChartBaselineMultiSeries,
                        OnElementClick = onClick
                    });
                    _chartLine.Mount(cctx.Arena, cparent, cbefore);
                }
            });

            _chartColumn = Track(new ColumnChart
            {
                Title = "ColumnChart · Grouped / Stacked",
                Width = w,
                Height = h,
                IsStack = false,
                Data = ChartBaselineMultiSeries,
                OnElementClick = onClick
            });

            _chartBar = Track(new BarChart
            {
                Title = "BarChart · Horizontal Stacked",
                Width = w,
                Height = h,
                IsStack = true,
                Data = ChartBaselineMultiSeries,
                OnElementClick = onClick
            });

            _chartArea = Track(new AreaChart
            {
                Title = "AreaChart · Smooth Stacked Area",
                Width = w,
                Height = h,
                Smooth = true,
                IsStack = true,
                ShowPoints = true,
                Data = ChartBaselineMultiSeries,
                OnElementClick = onClick
            });

            var pie = Track(new PieChart
            {
                Title = "PieChart · Donut Device Share",
                Width = w,
                Height = h,
                InnerRadius = 0.48f,
                Data = ChartCategoryShare,
                OnElementClick = onClick
            });

            var dualAxes = Track(new DualAxesChart
            {
                Title = "DualAxesChart · Volume vs Margin %",
                Width = w,
                Height = h,
                LeftSeriesName = "Volume",
                RightSeriesName = "Margin %",
                LeftData = ChartCategoryShare,
                RightData = ChartSecondaryMargin,
                OnElementClick = onClick
            });

            var scatter = Track(new ScatterChart
            {
                Title = "ScatterChart · Quadrant Bubble Clusters",
                Width = w,
                Height = h,
                ShowQuadrantLines = true,
                Data = ChartScatterClusters,
                OnElementClick = onClick
            });

            var funnel = Track(new FunnelChart
            {
                Title = "FunnelChart · Acquisition Conversion",
                Width = w,
                Height = h,
                Data = ChartFunnelStages,
                OnElementClick = onClick
            });

            var radar = Track(new RadarChart
            {
                Title = "RadarChart · WowUI vs Baseline",
                Width = w,
                Height = h,
                Data = ChartRadarCapabilities,
                OnElementClick = onClick
            });

            var rose = Track(new RoseChart
            {
                Title = "RoseChart · Nightingale Polar Sectors",
                Width = w,
                Height = h,
                Data = ChartCategoryShare,
                OnElementClick = onClick
            });

            var waterfall = Track(new WaterfallChart
            {
                Title = "WaterfallChart · Profit Bridge",
                Width = w,
                Height = h,
                ShowTotal = true,
                ShowConnectors = true,
                Data = ChartWaterfallFinance,
                OnElementClick = onClick
            });

            var radialBar = Track(new RadialBarChart
            {
                Title = "RadialBarChart · Concentric Arcs",
                Width = w,
                Height = h,
                Data = ChartCategoryShare,
                OnElementClick = onClick
            });

            var grid = Track(new AntSpace
            {
                Direction = AntSpaceDirection.Vertical,
                Size = AntSpaceSize.Middle,
                Children =
                [
                    BuildTwoColChartRow(wrappedLine, _chartColumn),
                    BuildTwoColChartRow(_chartBar, _chartArea),
                    BuildTwoColChartRow(pie, dualAxes),
                    BuildTwoColChartRow(scatter, funnel),
                    BuildTwoColChartRow(radar, rose),
                    BuildTwoColChartRow(waterfall, radialBar)
                ]
            });
            grid.Mount(arena, parent, before);
            _scheduler.FlushFrame();
        }
    }

    private void MountChartsStatisticalTab(NodeArena arena, NodeId parent, NodeId before, Action<ChartTooltipInfo> onClick)
    {
        using (_scheduler.EnterScope())
        {
            const float w = 480f;
            const float h = 228f;

            var histogram = Track(new HistogramChart
            {
                Title = "HistogramChart · Freedman-Diaconis Latency Bins",
                Width = w,
                Height = h,
                Values = ChartHistogramLatency,
                OnElementClick = onClick
            });

            var box = Track(new BoxChart
            {
                Title = "BoxChart · API / DB / Cache Quartiles",
                Width = w,
                Height = h,
                Data = ChartBoxLatency,
                OnElementClick = onClick
            });

            var violin = Track(new ViolinChart
            {
                Title = "ViolinChart · KDE Density Distribution",
                Width = w,
                Height = h,
                SeriesData = ChartViolinEngines,
                OnElementClick = onClick
            });

            var heatmap = Track(new HeatmapChart
            {
                Title = "HeatmapChart · Weekly Activity Matrix",
                Width = w,
                Height = h,
                Data = ChartHeatmapWeekly,
                OnElementClick = onClick
            });

            var bullet = Track(new BulletChart
            {
                Title = "BulletChart · Revenue & Profit Targets",
                Width = w,
                Height = h,
                Data = ChartBulletKpis,
                OnElementClick = onClick
            });

            var bidirectional = Track(new BidirectionalBarChart
            {
                Title = "BidirectionalBarChart · Import vs Export",
                Width = w,
                Height = h,
                LeftLabel = "Import",
                RightLabel = "Export",
                Data = ChartBidirectionalTrade,
                OnElementClick = onClick
            });

            var stock = Track(new StockChart
            {
                Title = "StockChart · OHLC Candlesticks",
                Width = w,
                Height = h,
                Data = ChartStockOhlc,
                OnElementClick = onClick
            });

            var sankey = Track(new SankeyChart
            {
                Title = "SankeyChart · Traffic Conversion Flows",
                Width = w,
                Height = h,
                Links = ChartSankeyTraffic,
                OnElementClick = onClick
            });

            var wordCloud = Track(new WordCloudChart
            {
                Title = "WordCloudChart · Weighted Architecture Terms",
                Width = w,
                Height = h,
                Data = ChartWordCloudItems,
                OnElementClick = onClick
            });

            var venn = Track(new VennChart
            {
                Title = "VennChart · Multi-Platform Set Overlap",
                Width = w,
                Height = h,
                Sets = ChartVennPlatforms,
                OnElementClick = onClick
            });

            var liquidCard = Track(new AntCard
            {
                Title = "LiquidChart · Interactive Fill & Wave",
                Bordered = true,
                Size = AntCardSize.Small,
                Extra = (ref ComponentMountContext lctx, NodeId lparent, NodeId lbefore, ref DisposableBag _) =>
                {
                    var btns = Track(new AntSpace
                    {
                        Size = AntSpaceSize.Small,
                        Children =
                        [
                            Track(new AntButton
                            {
                                Text = "-10%",
                                Size = AntButtonSize.Small,
                                OnClick = () =>
                                {
                                    if (_chartLiquid is not null)
                                    {
                                        using (_scheduler.EnterScope())
                                        {
                                            _chartLiquid.Percent = Math.Max(0.05, _chartLiquid.Percent - 0.10);
                                            _chartLiquid.WavePhase += 0.6f;
                                            _scheduler.FlushFrame();
                                        }
                                        ThemeChanged?.Invoke();
                                    }
                                }
                            }),
                            Track(new AntButton
                            {
                                Text = "+10%",
                                Type = AntButtonType.Primary,
                                Size = AntButtonSize.Small,
                                OnClick = () =>
                                {
                                    if (_chartLiquid is not null)
                                    {
                                        using (_scheduler.EnterScope())
                                        {
                                            _chartLiquid.Percent = Math.Min(0.95, _chartLiquid.Percent + 0.10);
                                            _chartLiquid.WavePhase += 0.6f;
                                            _scheduler.FlushFrame();
                                        }
                                        ThemeChanged?.Invoke();
                                    }
                                }
                            })
                        ]
                    });
                    btns.Mount(lctx.Arena, lparent, lbefore);
                },
                DefaultSlot = (ref ComponentMountContext lctx, NodeId lparent, NodeId lbefore, ref DisposableBag _) =>
                {
                    _chartLiquid = Track(new LiquidChart
                    {
                        Title = "LiquidChart · Storage Capacity Wave",
                        Width = 456f,
                        Height = 200f,
                        Percent = 0.64,
                        WavePhase = 0.45f,
                        OnElementClick = onClick
                    });
                    _chartLiquid.Mount(lctx.Arena, lparent, lbefore);
                }
            });

            var gauge = Track(new GaugeChart
            {
                Title = "GaugeChart · GPU Utilization",
                Width = w,
                Height = h,
                Percent = 0.72,
                RangeStops = ChartGaugeRangeStops,
                OnElementClick = onClick
            });

            var treemap = Track(new TreemapChart
            {
                Title = "TreemapChart · Architecture Weight",
                Width = 326f,
                Height = 220f,
                Root = ChartArchitectureTree,
                OnElementClick = onClick
            });

            var sunburst = Track(new SunburstChart
            {
                Title = "SunburstChart · Radial Hierarchy",
                Width = 326f,
                Height = 220f,
                Root = ChartArchitectureTree,
                OnElementClick = onClick
            });

            var circlePacking = Track(new CirclePackingChart
            {
                Title = "CirclePackingChart · Nested Modules",
                Width = 326f,
                Height = 220f,
                Root = ChartArchitectureTree,
                OnElementClick = onClick
            });

            var hierarchyRow = Track(new AntRow
            {
                GutterHorizontal = 14f,
                Wrap = false,
                Children =
                [
                    Track(new AntCol { Span = 8, Children = [treemap] }),
                    Track(new AntCol { Span = 8, Children = [sunburst] }),
                    Track(new AntCol { Span = 8, Children = [circlePacking] })
                ]
            });

            var stack = Track(new AntSpace
            {
                Direction = AntSpaceDirection.Vertical,
                Size = AntSpaceSize.Middle,
                Children =
                [
                    BuildTwoColChartRow(histogram, box),
                    BuildTwoColChartRow(violin, heatmap),
                    BuildTwoColChartRow(bullet, bidirectional),
                    BuildTwoColChartRow(stock, sankey),
                    BuildTwoColChartRow(wordCloud, venn),
                    BuildTwoColChartRow(liquidCard, gauge),
                    hierarchyRow
                ]
            });
            stack.Mount(arena, parent, before);
            _scheduler.FlushFrame();
        }
    }

    private void MountChartsTinyTab(NodeArena arena, NodeId parent, NodeId before, Action<ChartTooltipInfo> onClick)
    {
        using (_scheduler.EnterScope())
        {
            var row1 = Track(new AntRow
            {
                GutterHorizontal = 14f,
                Wrap = false,
                Children =
                [
                    Track(new AntCol
                    {
                        Span = 8,
                        Children =
                        [
                            Track(new AntCard
                            {
                                Title = "TinyLineChart · Requests / sec",
                                Bordered = true,
                                Size = AntCardSize.Small,
                                DefaultSlot = (ref ComponentMountContext ctx, NodeId p, NodeId b, ref DisposableBag _) =>
                                {
                                    var col = Track(new AntSpace
                                    {
                                        Direction = AntSpaceDirection.Vertical,
                                        Size = AntSpaceSize.Small,
                                        Children =
                                        [
                                            Track(new AntStatistic { Title = "Throughput", Value = 48.2m, Suffix = "k/s" }),
                                            Track(new TinyLineChart { Width = 260f, Height = 72f, Data = ChartTinySparkA, Smooth = true, OnElementClick = onClick })
                                        ]
                                    });
                                    col.Mount(ctx.Arena, p, b);
                                }
                            })
                        ]
                    }),
                    Track(new AntCol
                    {
                        Span = 8,
                        Children =
                        [
                            Track(new AntCard
                            {
                                Title = "TinyAreaChart · Frame Pacing",
                                Bordered = true,
                                Size = AntCardSize.Small,
                                DefaultSlot = (ref ComponentMountContext ctx, NodeId p, NodeId b, ref DisposableBag _) =>
                                {
                                    var col = Track(new AntSpace
                                    {
                                        Direction = AntSpaceDirection.Vertical,
                                        Size = AntSpaceSize.Small,
                                        Children =
                                        [
                                            Track(new AntStatistic { Title = "Avg FPS", Value = 120m, Suffix = "Hz" }),
                                            Track(new TinyAreaChart { Width = 260f, Height = 72f, Data = ChartTinySparkB, Smooth = true, OnElementClick = onClick })
                                        ]
                                    });
                                    col.Mount(ctx.Arena, p, b);
                                }
                            })
                        ]
                    }),
                    Track(new AntCol
                    {
                        Span = 8,
                        Children =
                        [
                            Track(new AntCard
                            {
                                Title = "TinyColumnChart · Daily Deploys",
                                Bordered = true,
                                Size = AntCardSize.Small,
                                DefaultSlot = (ref ComponentMountContext ctx, NodeId p, NodeId b, ref DisposableBag _) =>
                                {
                                    var col = Track(new AntSpace
                                    {
                                        Direction = AntSpaceDirection.Vertical,
                                        Size = AntSpaceSize.Small,
                                        Children =
                                        [
                                            Track(new AntStatistic { Title = "Releases", Value = 52m }),
                                            Track(new TinyColumnChart { Width = 260f, Height = 72f, Data = ChartTinyBars, OnElementClick = onClick })
                                        ]
                                    });
                                    col.Mount(ctx.Arena, p, b);
                                }
                            })
                        ]
                    })
                ]
            });

            var row2 = Track(new AntRow
            {
                GutterHorizontal = 14f,
                Wrap = false,
                Children =
                [
                    Track(new AntCol
                    {
                        Span = 8,
                        Children =
                        [
                            Track(new AntCard
                            {
                                Title = "TinyProgressChart · AOT Coverage",
                                Bordered = true,
                                Size = AntCardSize.Small,
                                DefaultSlot = (ref ComponentMountContext ctx, NodeId p, NodeId b, ref DisposableBag _) =>
                                {
                                    var col = Track(new AntSpace
                                    {
                                        Direction = AntSpaceDirection.Vertical,
                                        Size = AntSpaceSize.Small,
                                        Children =
                                        [
                                            Track(new AntStatistic { Title = "Trim Safety", Value = 78m, Suffix = "%" }),
                                            Track(new TinyProgressChart { Width = 260f, Height = 36f, Percent = 0.78, OnElementClick = onClick })
                                        ]
                                    });
                                    col.Mount(ctx.Arena, p, b);
                                }
                            })
                        ]
                    }),
                    Track(new AntCol
                    {
                        Span = 6,
                        Children =
                        [
                            Track(new AntCard
                            {
                                Title = "TinyRingChart · Cache Hit",
                                Bordered = true,
                                Size = AntCardSize.Small,
                                DefaultSlot = (ref ComponentMountContext ctx, NodeId p, NodeId b, ref DisposableBag _) =>
                                {
                                    var row = Track(new AntSpace
                                    {
                                        Size = AntSpaceSize.Middle,
                                        Align = AntSpaceAlign.Center,
                                        Children =
                                        [
                                            Track(new TinyRingChart { Width = 96f, Height = 96f, Percent = 0.84, OnElementClick = onClick }),
                                            Track(new AntStatistic { Title = "LRU Hit", Value = 84m, Suffix = "%" })
                                        ]
                                    });
                                    row.Mount(ctx.Arena, p, b);
                                }
                            })
                        ]
                    }),
                    Track(new AntCol
                    {
                        Span = 10,
                        Children =
                        [
                            Track(new AntCard
                            {
                                Title = "TinyChart · Unified Interactive Kind Switcher",
                                Bordered = true,
                                Size = AntCardSize.Small,
                                DefaultSlot = (ref ComponentMountContext ctx, NodeId p, NodeId b, ref DisposableBag _) =>
                                {
                                    _chartTinyUnified = Track(new TinyChart
                                    {
                                        Kind = TinyChartKind.Area,
                                        Width = 340f,
                                        Height = 96f,
                                        Data = ChartTinySparkB,
                                        Percent = 0.76,
                                        Smooth = true,
                                        OnElementClick = onClick
                                    });

                                    var kindSeg = Track(new AntSegmented
                                    {
                                        DefaultValue = "area",
                                        Options =
                                        [
                                            new AntSegmentedOption("line", "Line"),
                                            new AntSegmentedOption("area", "Area"),
                                            new AntSegmentedOption("column", "Column"),
                                            new AntSegmentedOption("progress", "Progress"),
                                            new AntSegmentedOption("ring", "Ring")
                                        ],
                                        OnChange = key =>
                                        {
                                            if (_chartTinyUnified is null) return;
                                            using (_scheduler.EnterScope())
                                            {
                                                _chartTinyUnified.Kind = key switch
                                                {
                                                    "line" => TinyChartKind.Line,
                                                    "column" => TinyChartKind.Column,
                                                    "progress" => TinyChartKind.Progress,
                                                    "ring" => TinyChartKind.Ring,
                                                    _ => TinyChartKind.Area
                                                };
                                                _scheduler.FlushFrame();
                                            }
                                            ThemeChanged?.Invoke();
                                        }
                                    });

                                    var col = Track(new AntSpace
                                    {
                                        Direction = AntSpaceDirection.Vertical,
                                        Size = AntSpaceSize.Small,
                                        Children = [kindSeg, _chartTinyUnified]
                                    });
                                    col.Mount(ctx.Arena, p, b);
                                }
                            })
                        ]
                    })
                ]
            });

            var stack = Track(new AntSpace
            {
                Direction = AntSpaceDirection.Vertical,
                Size = AntSpaceSize.Middle,
                Children = [row1, row2]
            });
            stack.Mount(arena, parent, before);
            _scheduler.FlushFrame();
        }
    }

    private void MountChartsGraphsTab(NodeArena arena, NodeId parent, NodeId before, Action<ChartTooltipInfo> onClick)
    {
        using (_scheduler.EnterScope())
        {
            const float w = 480f;
            const float h = 250f;

            var mindMap = Track(new MindMapGraph
            {
                Title = "MindMapGraph · Balanced Architecture Map",
                Width = w,
                Height = h,
                Root = ChartArchitectureTree,
                BalancedSides = true,
                OnElementClick = onClick
            });

            var fishbone = Track(new FishboneGraph
            {
                Title = "FishboneGraph · Root Cause Analysis",
                Width = w,
                Height = h,
                Root = ChartArchitectureTree,
                RibAngleDeg = 60f,
                OnElementClick = onClick
            });

            var indentedTree = Track(new IndentedTreeGraph
            {
                Title = "IndentedTreeGraph · Module Hierarchy",
                Width = w,
                Height = h,
                Root = ChartArchitectureTree,
                IndentStep = 28f,
                OnElementClick = onClick
            });

            var dendrogram = Track(new DendrogramGraph
            {
                Title = "DendrogramGraph · Cluster Tree",
                Width = w,
                Height = h,
                Root = ChartArchitectureTree,
                Horizontal = true,
                OnElementClick = onClick
            });

            var orgChart = Track(new OrganizationChartGraph
            {
                Title = "OrganizationChartGraph · Platform Teams",
                Width = w,
                Height = h,
                Root = ChartArchitectureTree,
                OnElementClick = onClick
            });

            var flowGraph = Track(new FlowGraph
            {
                Title = "FlowGraph · Render Pipeline DAG",
                Width = w,
                Height = h,
                Nodes = ChartPipelineNodes,
                Edges = ChartPipelineEdges,
                OnElementClick = onClick
            });

            var flowDirCard = Track(new AntCard
            {
                Title = "FlowDirectionGraph · Orientation Switcher",
                Bordered = true,
                Size = AntCardSize.Small,
                Extra = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                {
                    var dirSeg = Track(new AntSegmented
                    {
                        DefaultValue = "lr",
                        Options =
                        [
                            new AntSegmentedOption("lr", "LR"),
                            new AntSegmentedOption("tb", "TB"),
                            new AntSegmentedOption("rl", "RL"),
                            new AntSegmentedOption("bt", "BT")
                        ],
                        OnChange = key =>
                        {
                            if (_chartFlowDirection is null) return;
                            using (_scheduler.EnterScope())
                            {
                                _chartFlowDirection.Direction = key switch
                                {
                                    "tb" => ChartFlowDirection.TopToBottom,
                                    "rl" => ChartFlowDirection.RightToLeft,
                                    "bt" => ChartFlowDirection.BottomToTop,
                                    _ => ChartFlowDirection.LeftToRight
                                };
                                _scheduler.FlushFrame();
                            }
                            ThemeChanged?.Invoke();
                        }
                    });
                    dirSeg.Mount(fctx.Arena, fparent, fbefore);
                },
                DefaultSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                {
                    _chartFlowDirection = Track(new FlowDirectionGraph
                    {
                        Title = "FlowDirectionGraph · Directed Workflow",
                        Width = 456f,
                        Height = 224f,
                        Nodes = ChartPipelineNodes,
                        Edges = ChartPipelineEdges,
                        Direction = ChartFlowDirection.LeftToRight,
                        ShowEdgeLabels = true,
                        OnElementClick = onClick
                    });
                    _chartFlowDirection.Mount(fctx.Arena, fparent, fbefore);
                }
            });

            var network = Track(new NetworkGraph
            {
                Title = "NetworkGraph · Deterministic Force-Directed Mesh",
                Width = w,
                Height = 276f,
                Nodes = ChartPipelineNodes,
                Edges = ChartPipelineEdges,
                Iterations = 60,
                OnElementClick = onClick
            });

            _chartDotMap = Track(new DotMapChart
            {
                Title = "DotMapChart · Global Edge PoPs (Equirectangular Projection + Graticule)",
                Width = 1040f,
                Height = 300f,
                Points = ChartGlobalEdgePoints,
                ShowGraticule = true,
                ShowWorldMap = true,
                OnElementClick = onClick
            });

            var stack = Track(new AntSpace
            {
                Direction = AntSpaceDirection.Vertical,
                Size = AntSpaceSize.Middle,
                Children =
                [
                    BuildTwoColChartRow(mindMap, fishbone),
                    BuildTwoColChartRow(indentedTree, dendrogram),
                    BuildTwoColChartRow(orgChart, flowGraph),
                    BuildTwoColChartRow(flowDirCard, network),
                    _chartDotMap
                ]
            });
            stack.Mount(arena, parent, before);
            _scheduler.FlushFrame();
        }
    }

    private AntRow BuildTwoColChartRow(WowComponent left, WowComponent right)
    {
        return Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol { Span = 12, Children = [left] }),
                Track(new AntCol { Span = 12, Children = [right] })
            ]
        });
    }
}
