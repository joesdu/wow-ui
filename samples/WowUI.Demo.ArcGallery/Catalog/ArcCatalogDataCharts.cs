using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Demo.ArcGallery;

public static partial class ArcComponentCatalog
{
    private static void AddDataAndChartEntries(List<ArcCatalogEntry> list)
    {
        // ═══════════════════════════════════════════════════════════════════════
        // 7. CARDS, AVATARS, ACTIVITY, EXPAND & CONTENT (19 = 4+4+2+5+4)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcCard", typeof(ArcCard), ArcGalleryPage.CardsContent, "Cards",
            "Elevated, hoverable surface card with header & clickable option.", false,
            ctx =>
            {
                var card = new ArcCard
                {
                    Title = "Interactive Surface Card",
                    Subtitle = "Click me to log interaction",
                    Variant = ArcCardVariant.Elevated,
                    Hoverable = true,
                    Clickable = true,
                    OnClick = () => ctx.LogInteraction("ArcCard clicked")
                };
                card.SetSlot("default", TextSlot("AntD-calibrated 8px panel corners with crisp elevation shadow."));
                return card;
            }));

        list.Add(new("ArcEmptyState", typeof(ArcEmptyState), ArcGalleryPage.CardsContent, "Cards",
            "Empty view placeholder with icon and primary CTA.", false,
            ctx => new ArcEmptyState
            {
                Icon = ArcIconName.Inbox,
                Title = "No alerts yet",
                Description = "Everything is running smoothly on Vulkan Impeller.",
                ActionLabel = "Create Rule",
                Compact = true,
                OnAction = () => ctx.LogInteraction("ArcEmptyState action clicked")
            }));

        list.Add(new("ArcMetricCard", typeof(ArcMetricCard), ArcGalleryPage.CardsContent, "Cards",
            "KPI metric tile with trend indicator and delta pill.", false,
            _ => new ArcMetricCard
            {
                Label = "Components Verified",
                Value = "276",
                Delta = "+100%",
                Trend = ArcMetricTrend.Up,
                Icon = ArcIconName.Layers,
                Caption = "0 warnings · Native AOT"
            }));

        list.Add(new("ArcMetricTicker", typeof(ArcMetricTicker), ArcGalleryPage.CardsContent, "Cards",
            "Compact multi-KPI ticker strip.", false,
            ctx =>
            {
                var ticker = new ArcMetricTicker
                {
                    OnItemClick = item => ctx.LogInteraction($"ArcMetricTicker -> {item.Label}")
                };
                ticker.Items =
                [
                    new("fps", "FPS", "144", "+12%", ArcMetricTrend.Up),
                    new("mem", "Heap", "42 MB", "-8%", ArcMetricTrend.Down),
                    new("cmds", "Draws", "186", "0%", ArcMetricTrend.Flat)
                ];
                return ticker;
            }));

        list.Add(new("ArcAvatar", typeof(ArcAvatar), ArcGalleryPage.CardsContent, "Avatars",
            "Initials/icon avatar with online/busy/away status dot.", false,
            ctx => new ArcDemoGroup(
            [
                new ArcAvatar { Name = "Ada Lovelace", StatusDot = ArcPresenceStatus.Online, OnClick = () => ctx.LogInteraction("ArcAvatar: Ada") },
                new ArcAvatar { Name = "Grace Hopper", Shape = ArcAvatarShape.Rounded, StatusDot = ArcPresenceStatus.Busy },
                new ArcAvatar { Icon = ArcIconName.Cpu, StatusDot = ArcPresenceStatus.Away }
            ], horizontal: true, gap: 10f)));

        list.Add(new("ArcAvatarGroup", typeof(ArcAvatarGroup), ArcGalleryPage.CardsContent, "Avatars",
            "Overlapping avatar stack with +N overflow indicator.", false,
            ctx =>
            {
                var grp = new ArcAvatarGroup
                {
                    MaxVisible = 3,
                    OnOverflowClick = n => ctx.LogInteraction($"ArcAvatarGroup +{n} clicked")
                };
                grp.Items =
                [
                    new("1", "Ada Lovelace"),
                    new("2", "Grace Hopper"),
                    new("3", "Alan Turing"),
                    new("4", "Linus Torvalds"),
                    new("5", "Margaret Hamilton")
                ];
                return grp;
            }));

        list.Add(new("ArcBadge", typeof(ArcBadge), ArcGalleryPage.CardsContent, "Avatars",
            "Semantic status pills, outline tags, dot & numeric badges.", false,
            _ => new ArcDemoGroup(
            [
                new ArcBadge { Text = "Info", Status = ArcStatus.Info },
                new ArcBadge { Text = "Success", Status = ArcStatus.Success },
                new ArcBadge { Text = "Warning", Status = ArcStatus.Warning },
                new ArcBadge { Text = "Outline", Variant = ArcBadgeVariant.Outline },
                new ArcBadge { Count = 276, OverflowCount = 99, Status = ArcStatus.Danger, Pill = true }
            ], horizontal: true)));

        list.Add(new("ArcPresenceStack", typeof(ArcPresenceStack), ArcGalleryPage.CardsContent, "Avatars",
            "Live collaborators presence row with online counts.", false,
            ctx =>
            {
                var ps = new ArcPresenceStack
                {
                    Label = "3 online",
                    OnMemberClick = m => ctx.LogInteraction($"ArcPresenceStack -> {m.Name}")
                };
                ps.Members =
                [
                    new("1", "Ada", Status: ArcPresenceStatus.Online),
                    new("2", "Grace", Status: ArcPresenceStatus.Online),
                    new("3", "Alan", Status: ArcPresenceStatus.Away)
                ];
                return ps;
            }));

        list.Add(new("ArcCommentThread", typeof(ArcCommentThread), ArcGalleryPage.CardsContent, "Activity",
            "Nested discussion comments with Like & Reply composer.", true,
            ctx =>
            {
                var ct = new ArcCommentThread
                {
                    ReplyPlaceholder = "Write a reply...",
                    OnLike = item => ctx.LogInteraction($"ArcCommentThread liked {item.Author}"),
                    OnSubmitReply = (pid, text) => ctx.LogInteraction($"ArcCommentThread reply='{text}'")
                };
                ct.Comments =
                [
                    new("c1", "Ada", "All 23 GPU charts now pop up region tooltips on hover!", "2m ago", Likes: 4,
                        Replies: [new("c2", "Grace", "Zero-reflection portal rendering looks razor sharp.", "Just now", Likes: 2)])
                ];
                return ct;
            }));

        list.Add(new("ArcTimeline", typeof(ArcTimeline), ArcGalleryPage.CardsContent, "Activity",
            "Vertical milestone timeline with status indicators.", false,
            _ =>
            {
                var tl = new ArcTimeline();
                tl.Items =
                [
                    new("t1", "Audit Completed", "Inspected all 276 .wowui components", "10:00", ArcStatus.Success),
                    new("t2", "Chart Hover Tooltips", "Added floating overlays to 25 charts", "10:30", ArcStatus.Info),
                    new("t3", "Native AOT Verification", "0 warnings, 0 IL errors", "Now", ArcStatus.Success)
                ];
                return tl;
            }));

        list.Add(new("ArcAccordion", typeof(ArcAccordion), ArcGalleryPage.CardsContent, "Expand",
            "Collapsible accordion sections supporting single/multi open.", false,
            ctx => new ArcAccordion
            {
                ExpandedKeys = ["a1"],
                Items =
                [
                    new("a1", "Rendering Pipeline", "Avalonia.NImpeller Vulkan on Desktop, Skwasm on WebAssembly."),
                    new("a2", "Design Tokens", "Three-layer OKLCH tokens with Default and Compact density."),
                    new("a3", "Native AOT", "100% source-generated bindings with zero runtime reflection.")
                ],
                OnChange = keys => ctx.LogInteraction($"ArcAccordion open=[{string.Join(",", keys)}]")
            }));

        list.Add(new("ArcExpandableCard", typeof(ArcExpandableCard), ArcGalleryPage.CardsContent, "Expand",
            "Disclosure card toggling inner body visibility.", false,
            ctx =>
            {
                var ec = new ArcExpandableCard
                {
                    Title = "Diagnostic Telemetry",
                    Subtitle = "Click header to expand/collapse",
                    Expanded = true,
                    OnExpandedChange = e => ctx.LogInteraction($"ArcExpandableCard expanded={e}")
                };
                ec.SetSlot("default", TextSlot("Frame time: 0.4ms | Active GPU Swapchain: Vulkan Impeller"));
                return ec;
            }));

        list.Add(new("ArcExpandableText", typeof(ArcExpandableText), ArcGalleryPage.CardsContent, "Expand",
            "Long prose truncation with Show more / Show less toggle.", false,
            ctx => new ArcExpandableText
            {
                CollapsedCharLimit = 90,
                Text = "WowUI.ArcDesign delivers 276 zero-reflection .wowui components compiled with Roslyn source generators, styled with OKLCH CSS-in-C# design tokens, and rendered natively on the GPU with Vulkan Impeller.",
                OnExpandedChange = e => ctx.LogInteraction($"ArcExpandableText expanded={e}")
            }));

        list.Add(new("ArcResizablePanels", typeof(ArcResizablePanels), ArcGalleryPage.CardsContent, "Expand",
            "Draggable two-pane split container with collapse toggle.", false,
            ctx =>
            {
                var rp = new ArcResizablePanels
                {
                    SplitRatio = 0.45f,
                    Collapsible = true,
                    ContainerSizePx = 420f,
                    OnSplitChange = r => ctx.LogInteraction($"ArcResizablePanels ratio={r:0.00}")
                };
                rp.FirstSlot = TextSlot("Left Pane (drag divider)");
                rp.SecondSlot = TextSlot("Right Pane (resizable)");
                return rp;
            }));

        list.Add(new("ArcScrollArea", typeof(ArcScrollArea), ArcGalleryPage.CardsContent, "Expand",
            "Scrollable viewport with mouse-wheel support and scrollbar.", false,
            ctx =>
            {
                var sa = new ArcScrollArea
                {
                    MaxHeightPx = 110f,
                    OnScroll = (_, y) => ctx.LogInteraction($"ArcScrollArea scrollY={y:0}")
                };
                sa.SetSlot("default", TextSlot(
                    "Line 01 — Scroll here with mouse wheel!\n" +
                    "Line 02 — Smooth ScrollBy desktop handling.\n" +
                    "Line 03 — Decorative scrollbar ignores hit-test.\n" +
                    "Line 04 — Preserves MaxHeightPx across themes.\n" +
                    "Line 05 — Zero-allocation frame hot path.\n" +
                    "Line 06 — Native AOT verified.\n" +
                    "Line 07 — Bottom of ArcScrollArea reached!"));
                return sa;
            }));

        list.Add(new("ArcChatComposer", typeof(ArcChatComposer), ArcGalleryPage.CardsContent, "Content",
            "Message input bar with attachment chips and Send button.", false,
            ctx => new ArcChatComposer
            {
                Placeholder = "Ask ArcDesign anything...",
                Attachments = [new("f1", "ROADMAP.md", "18 KB")],
                OnSend = msg => ctx.LogInteraction($"ArcChatComposer sent '{msg}'"),
                OnAttach = () => ctx.LogInteraction("ArcChatComposer attach")
            }));

        list.Add(new("ArcChatThread", typeof(ArcChatThread), ArcGalleryPage.CardsContent, "Content",
            "User/Assistant chat message stream with copy buttons.", false,
            ctx => new ArcChatThread
            {
                Messages =
                [
                    new("m1", ArcChatMessageRole.User, "How many ArcDesign components exist?", Timestamp: "10:12"),
                    new("m2", ArcChatMessageRole.Assistant, "All 276 components are live and interactive right here in ArcGallery!", Timestamp: "10:12")
                ],
                OnCopyMessage = m => ctx.LogInteraction($"ArcChatThread copied {m.Id}")
            }));

        list.Add(new("ArcMarkdown", typeof(ArcMarkdown), ArcGalleryPage.CardsContent, "Content",
            "Zero-reflection native Markdown block renderer.", false,
            _ => new ArcMarkdown
            {
                Content = "### ArcMarkdown\nRenders **headings**, `inline code`, and lists natively.\n- Zero WebView\n- Native GPU text"
            }));

        list.Add(new("ArcWindow", typeof(ArcWindow), ArcGalleryPage.CardsContent, "Content",
            "Adaptive Windows/macOS/Linux frameless window chrome shell.", true,
            ctx =>
            {
                var win = new ArcWindow
                {
                    Title = "Arc Studio Preview",
                    Subtitle = "Vulkan Impeller",
                    Icon = ArcIconName.Sparkles,
                    OnMinimize = () => ctx.LogInteraction("ArcWindow Minimize"),
                    OnMaximizeToggle = () => ctx.LogInteraction("ArcWindow Maximize"),
                    OnClose = () => ctx.LogInteraction("ArcWindow Close")
                };
                win.SetSlot("default", TextSlot("Embedded ArcWindow chrome with titlebar actions & double-click maximize."));
                return win;
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 8. TABLES & DATAGRID (10 = 9 Tables + 1 DataGrid)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcDataGrid", typeof(ArcDataGrid), ArcGalleryPage.Tables, "DataGrid",
            "Typed ERP grid: typed columns, validation, change tracking, clipboard & Undo/Redo.", true,
            ctx => new ArcDataGrid
            {
                Compact = ctx.IsCompact,
                Columns =
                [
                    new("pkg", "Module", 176f) { ValidationRules = [ArcDataGridRules.Required()] },
                    new("count", "Count", 92f, Numeric: true, Align: ArcDataGridColumnAlign.Right)
                    {
                        DataType = ArcDataGridColumnDataType.WholeNumber,
                        DefaultValue = 1,
                        ValidationRules = [ArcDataGridRules.NumberRange(0, 10000)]
                    },
                    new("budget", "Budget", 112f, Numeric: true, Align: ArcDataGridColumnAlign.Right)
                    {
                        DataType = ArcDataGridColumnDataType.Currency,
                        CurrencySymbol = "$",
                        DecimalPlaces = 2,
                        DefaultValue = 0m
                    },
                    new("active", "Active", 88f)
                    {
                        DataType = ArcDataGridColumnDataType.Boolean,
                        DefaultValue = true
                    },
                    new("status", "Status", 128f)
                    {
                        DataType = ArcDataGridColumnDataType.Enum,
                        DefaultValue = "Verified",
                        EnumOptions =
                        [
                            ArcDataGridEnumOption.Of("Verified"),
                            ArcDataGridEnumOption.Of("Tooltips"),
                            ArcDataGridEnumOption.Of("Draft")
                        ]
                    },
                    new("notes", "Notes", 200f)
                ],
                Rows =
                [
                    new("r1", new Dictionary<string, string> { ["pkg"] = "Core Controls", ["count"] = "160", ["budget"] = "12500", ["active"] = "true", ["status"] = "Verified", ["notes"] = "Double-click any cell to edit" }),
                    new("r2", new Dictionary<string, string> { ["pkg"] = "Charts + Advanced", ["count"] = "23", ["budget"] = "4800.5", ["active"] = "true", ["status"] = "Tooltips", ["notes"] = "Ctrl+Z / Ctrl+Y Undo & Redo" }),
                    new("r3", new Dictionary<string, string> { ["pkg"] = "Special + AI", ["count"] = "50", ["budget"] = "9200", ["active"] = "true", ["status"] = "Verified", ["notes"] = "Shift-click range + Fill Down" }),
                    new("r4", new Dictionary<string, string> { ["pkg"] = "Blocks + Mobile", ["count"] = "32", ["budget"] = "3150", ["active"] = "false", ["status"] = "Draft", ["notes"] = "44px / 36px touch targets" })
                ],
                OnCellEdited = (r, c, v) => ctx.LogInteraction($"ArcDataGrid edit R{r + 1}C{c + 1}='{v}'")
            }));

        list.Add(new("ArcTable", typeof(ArcTable<,>), ArcGalleryPage.Tables, "Tables",
            "Virtualized sortable data table with fixed header & row selection.", true,
            ctx =>
            {
                var tbl = new ArcTable<(string Id, string Name, int Count, string Tier), string>
                {
                    ViewportHeight = 160f,
                    Striped = true,
                    Compact = ctx.IsCompact,
                    KeySelector = static r => r.Id,
                    Columns =
                    [
                        new() { Key = "name", Title = "Category", ValueSelector = static r => r.Name, Comparer = Comparer<(string Id, string Name, int Count, string Tier)>.Create((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)) },
                        new() { Key = "count", Title = "Components", Width = 120f, AlignRight = true, ValueSelector = static r => r.Count.ToString(CultureInfo.InvariantCulture), Comparer = Comparer<(string Id, string Name, int Count, string Tier)>.Create((a, b) => a.Count.CompareTo(b.Count)) },
                        new() { Key = "tier", Title = "Status", Width = 140f, ValueSelector = static r => r.Tier }
                    ],
                    Rows =
                    [
                        ("1", "Buttons & Toggles", 27, "AOT Verified"),
                        ("2", "Charts & AdvancedCharts", 23, "Hover Tooltips"),
                        ("3", "Special & AI Suite", 50, "Interactive"),
                        ("4", "Blocks & Mobile", 32, "Responsive")
                    ],
                    OnRowClick = (r, _) => ctx.LogInteraction($"ArcTable row '{r.Name}'"),
                    OnSortChange = (k, d) => ctx.LogInteraction($"ArcTable sort {k ?? "none"} {d}")
                };
                return tbl;
            }));

        list.Add(new("ArcTreeTable", typeof(ArcTreeTable), ArcGalleryPage.Tables, "Tables",
            "Expandable hierarchical tree table with multi-column values.", true,
            ctx => new ArcTreeTable
            {
                Compact = ctx.IsCompact,
                ExpandedKeys = ["root"],
                Columns =
                [
                    new("name", "Package", 220f),
                    new("items", "Count", 100f, AlignRight: true),
                    new("target", "TFM", 140f)
                ],
                Rows =
                [
                    new("root", new Dictionary<string, string> { ["name"] = "WowUI.ArcDesign", ["items"] = "276", ["target"] = "net11.0" },
                    [
                        new("charts", new Dictionary<string, string> { ["name"] = "Charts + AdvCharts", ["items"] = "23", ["target"] = "net11.0" }),
                        new("ai", new Dictionary<string, string> { ["name"] = "AI Suite", ["items"] = "22", ["target"] = "net11.0" })
                    ])
                ],
                OnRowSelect = r => ctx.LogInteraction($"ArcTreeTable selected {r.Key}")
            }));

        list.Add(new("ArcTreeView", typeof(ArcTreeView), ArcGalleryPage.Tables, "Tables",
            "Checkable collapsible tree view with folder/file icons.", false,
            ctx => new ArcTreeView
            {
                Checkable = true,
                ExpandedKeys = ["src"],
                CheckedKeys = ["core"],
                Nodes =
                [
                    new("src", "src/", Icon: ArcIconName.Folder, Children:
                    [
                        new("core", "WowUI.Core", Icon: ArcIconName.FileCode),
                        new("arc", "WowUI.ArcDesign", Icon: ArcIconName.Sparkles),
                        new("desk", "WowUI.Desktop", Icon: ArcIconName.Cpu)
                    ])
                ],
                OnSelect = n => ctx.LogInteraction($"ArcTreeView -> {n.Label}"),
                OnCheckChange = k => ctx.LogInteraction($"ArcTreeView checked={k.Count}")
            }));

        list.Add(new("ArcReorderableList", typeof(ArcReorderableList), ArcGalleryPage.Tables, "Tables",
            "Drag-and-drop & up/down reorderable list.", false,
            ctx => new ArcReorderableList
            {
                Items =
                [
                    new("1", "1. Audit 276 Components", "Completed"),
                    new("2", "2. Add Chart Hover Tooltips", "Completed"),
                    new("3", "3. Full AOT + GPU Verify", "Active")
                ],
                OnReorder = (_, from, to) => ctx.LogInteraction($"ArcReorderableList {from}->{to}")
            }));

        list.Add(new("ArcFilterToolbar", typeof(ArcFilterToolbar), ArcGalleryPage.Tables, "Tables",
            "Search input + removable active filter chips + match count.", false,
            ctx => new ArcFilterToolbar
            {
                Placeholder = "Filter records...",
                TotalCount = 276,
                FilteredCount = 23,
                ActiveFilters = [new("f1", "Group: Charts"), new("f2", "Tooltips: On")],
                OnQueryChange = q => ctx.LogInteraction($"ArcFilterToolbar query='{q}'"),
                OnRemoveFilter = id => ctx.LogInteraction($"ArcFilterToolbar removed {id}"),
                OnClearAll = () => ctx.LogInteraction("ArcFilterToolbar cleared")
            }));

        list.Add(new("ArcTextFilterBox", typeof(ArcTextFilterBox), ArcGalleryPage.Tables, "Tables",
            "Operator + text value filter input box.", false,
            ctx => new ArcTextFilterBox
            {
                Value = "Chart",
                OnFilterChange = (op, v) => ctx.LogInteraction($"ArcTextFilterBox {op} '{v}'")
            }));

        list.Add(new("ArcNumberFilterBox", typeof(ArcNumberFilterBox), ArcGalleryPage.Tables, "Tables",
            "Numeric comparison / range filter box.", false,
            ctx => new ArcNumberFilterBox
            {
                Operator = ArcNumberFilterOperator.Between,
                MinValue = 10,
                MaxValue = 100,
                OnFilterChange = (op, a, b) => ctx.LogInteraction($"ArcNumberFilterBox {op} {a}..{b}")
            }));

        list.Add(new("ArcCodeBlock", typeof(ArcCodeBlock), ArcGalleryPage.Tables, "Tables",
            "Syntax code snippet block with line numbers and Copy button.", false,
            ctx => new ArcCodeBlock
            {
                Title = "Program.cs",
                Language = "csharp",
                Code = "builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);\nusing var app = builder.Build();",
                OnCopied = _ => ctx.LogInteraction("ArcCodeBlock copied")
            }));

        list.Add(new("ArcJsonViewer", typeof(ArcJsonViewer), ArcGalleryPage.Tables, "Tables",
            "Collapsible syntax-colored JSON tree inspector.", false,
            _ => new ArcJsonViewer
            {
                Json = "{\"library\":\"WowUI.ArcDesign\",\"components\":276,\"chartsWithTooltips\":25,\"nativeAot\":true}"
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 9. CORE CHARTS (14) — ALL WITH LIVE HOVER TOOLTIPS
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcBarChart", typeof(ArcBarChart), ArcGalleryPage.Charts, "Charts",
            "Hover any bar for floating data tooltip; click to select.", false,
            ctx => new ArcBarChart
            {
                Title = "Components by Layer",
                WidthPx = 360f,
                HeightPx = 170f,
                Points = [new("Core", 160), new("Special", 28), new("AI", 22), new("Blocks", 16), new("Mobile", 16), new("Charts", 23)],
                OnPointSelect = (_, pt) => ctx.LogInteraction($"ArcBarChart selected {pt.Label}={pt.Value}")
            }));

        list.Add(new("ArcLineChart", typeof(ArcLineChart), ArcGalleryPage.Charts, "Charts",
            "Hover along X-axis for vertical crosshair & multi-series tooltip.", false,
            _ => new ArcLineChart
            {
                Title = "Frame Throughput (FPS)",
                WidthPx = 360f,
                HeightPx = 170f,
                ShowArea = true,
                Series =
                [
                    new("Vulkan GPU", [118, 134, 142, 139, 144, 144]),
                    new("Headless", [92, 98, 105, 110, 115, 120])
                ]
            }));

        list.Add(new("ArcDonutChart", typeof(ArcDonutChart), ArcGalleryPage.Charts, "Charts",
            "Hover any slice or legend item for percentage tooltip.", false,
            _ => new ArcDonutChart
            {
                Title = "Ecosystem Breakdown",
                SizePx = 170f,
                CenterValue = "276",
                CenterLabel = "Total",
                Slices = [new("Core", 160), new("Special/AI", 50), new("Workspace", 34), new("Blocks/Mob", 32)]
            }));

        list.Add(new("ArcGauge", typeof(ArcGauge), ArcGalleryPage.Charts, "Charts",
            "Hover gauge arc for live value, range & percent tooltip.", false,
            _ => new ArcGauge { Value = 96.0, Min = 0, Max = 100, Label = "AOT Score", Unit = "%", SizePx = 156f, Status = ArcStatus.Success }));

        list.Add(new("ArcSparkline", typeof(ArcSparkline), ArcGalleryPage.Charts, "Charts",
            "Hover sparkline to inspect each sample & delta.", false,
            _ => new ArcSparkline { Values = [14, 18, 16, 25, 23, 31, 29, 38, 42], WidthPx = 240f, HeightPx = 56f, Status = ArcStatus.Info }));

        list.Add(new("ArcActivityHeatmap", typeof(ArcActivityHeatmap), ArcGalleryPage.Charts, "Charts",
            "Hover any cell to inspect row/column activity intensity.", false,
            _ => new ArcActivityHeatmap
            {
                Title = "Commit Heatmap",
                Columns = 12,
                Rows = 5,
                WidthPx = 320f,
                HeightPx = 125f,
                Cells =
                [
                    0,1,2,4,3,1,0,2,4,5,3,2,
                    1,3,4,2,1,2,3,4,2,1,3,4,
                    2,4,5,3,2,0,1,3,5,4,2,1,
                    0,2,3,4,5,3,2,1,2,3,4,2,
                    1,1,2,3,4,4,3,2,1,2,3,5
                ]
            }));

        list.Add(new("ArcAnimatedCounter", typeof(ArcAnimatedCounter), ArcGalleryPage.Charts, "Charts",
            "Hover for animated target details; click to replay count-up.", false,
            _ => new ArcAnimatedCounter { Value = 276, FromValue = 0, Prefix = "", Suffix = " Components", DurationMs = 600 }));

        list.Add(new("ArcBrushChart", typeof(ArcBrushChart), ArcGalleryPage.Charts, "Charts",
            "Hover for sample value tooltip; drag handles to brush range.", false,
            ctx => new ArcBrushChart
            {
                Values = [12, 18, 25, 22, 34, 29, 41, 38, 46, 33, 27, 44],
                SelectionStart = 0.2,
                SelectionEnd = 0.75,
                WidthPx = 340f,
                HeightPx = 96f,
                OnSelectionChange = (s, e) => ctx.LogInteraction($"ArcBrushChart [{s:0.00}..{e:0.00}]")
            }));

        list.Add(new("ArcRidgeline", typeof(ArcRidgeline), ArcGalleryPage.Charts, "Charts",
            "Hover ridge bands to inspect series density at X.", false,
            _ => new ArcRidgeline
            {
                WidthPx = 340f,
                HeightPx = 175f,
                Series =
                [
                    new("Layout", [2, 6, 12, 16, 11, 5, 2]),
                    new("Style", [1, 4, 9, 14, 18, 10, 3]),
                    new("Paint", [3, 8, 15, 12, 7, 4, 1])
                ]
            }));

        list.Add(new("ArcSlopeChart", typeof(ArcSlopeChart), ArcGalleryPage.Charts, "Charts",
            "Hover slope lines or endpoints for Before -> After delta tooltip.", false,
            _ => new ArcSlopeChart
            {
                LeftTitle = "v0.9",
                RightTitle = "v1.0",
                WidthPx = 320f,
                HeightPx = 175f,
                Items = [new("Components", 160, 276), new("Tooltips", 0, 25), new("Coverage", 64, 100)]
            }));

        list.Add(new("ArcSplitBar", typeof(ArcSplitBar), ArcGalleryPage.Charts, "Charts",
            "Hover any horizontal segment for exact count & share tooltip.", false,
            _ => new ArcSplitBar
            {
                WidthPx = 340f,
                BarHeightPx = 18f,
                Segments = [new("Pass", 268), new("Warning", 6), new("Skipped", 2)]
            }));

        list.Add(new("ArcStreamgraph", typeof(ArcStreamgraph), ArcGalleryPage.Charts, "Charts",
            "Hover across stream bands for multi-series stack breakdown.", false,
            _ => new ArcStreamgraph
            {
                Title = "Workload Stream",
                WidthPx = 350f,
                HeightPx = 170f,
                Series =
                [
                    new("Desktop", [18, 26, 32, 28, 35, 40]),
                    new("Mobile", [10, 14, 18, 24, 22, 28]),
                    new("WASM", [6, 9, 12, 15, 19, 24])
                ]
            }));

        list.Add(new("ArcTreemap", typeof(ArcTreemap), ArcGalleryPage.Charts, "Charts",
            "Hover any treemap tile for value & total share tooltip.", false,
            _ => new ArcTreemap
            {
                Title = "Codebase Footprint",
                WidthPx = 350f,
                HeightPx = 180f,
                Items = [new("Core UI", 160), new("Special", 28), new("Charts", 23), new("AI Suite", 22), new("Blocks", 16), new("Mobile", 16)]
            }));

        list.Add(new("ArcWaffleChart", typeof(ArcWaffleChart), ArcGalleryPage.Charts, "Charts",
            "Hover waffle cells to inspect category share & cell index.", false,
            _ => new ArcWaffleChart
            {
                SizePx = 165f,
                Items = [new("Native AOT", 72), new("GPU Shaders", 18), new("Tooling", 10)]
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 10. ADVANCED CHARTS (9) — ALL WITH LIVE HOVER TOOLTIPS
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcBeeswarm", typeof(ArcBeeswarm), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover individual swarm dots to inspect cluster point value.", false,
            _ => new ArcBeeswarm
            {
                Title = "Frame Latency (ms)",
                WidthPx = 360f,
                HeightPx = 170f,
                Items =
                [
                    new("Layout", 0.4, "CPU"), new("Style", 0.6, "CPU"), new("Signals", 0.3, "CPU"),
                    new("DisplayList", 0.8, "GPU"), new("Impeller", 1.2, "GPU"), new("Present", 1.5, "GPU"),
                    new("HitTest", 0.2, "Input"), new("Portal", 0.5, "Input")
                ]
            }));

        list.Add(new("ArcChordDiagram", typeof(ArcChordDiagram), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover outer arcs or inner ribbons for flow matrix tooltips.", false,
            _ => new ArcChordDiagram
            {
                Title = "Module Dependencies",
                SizePx = 200f,
                Labels = ["Core", "Style", "Layout", "GPU"],
                Matrix =
                [
                    [0, 35, 25, 15],
                    [20, 0, 30, 25],
                    [15, 22, 0, 40],
                    [10, 18, 32, 0]
                ]
            }));

        list.Add(new("ArcFunnelChart", typeof(ArcFunnelChart), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover each funnel trapezoid for conversion & drop-off tooltip.", false,
            _ => new ArcFunnelChart
            {
                Title = "Release Funnel",
                WidthPx = 330f,
                HeightPx = 190f,
                Stages = [new("Design", 1000), new("Build", 780), new("Test", 640), new("AOT Ship", 520)]
            }));

        list.Add(new("ArcRaceBarChart", typeof(ArcRaceBarChart), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover bars for rank/value tooltip; click Prev/Play/Next to scrub frames.", false,
            _ => new ArcRaceBarChart
            {
                Title = "Adoption Race",
                WidthPx = 360f,
                HeightPx = 190f,
                Frames =
                [
                    new("Q1", [new("C# .NET 11", 72), new("Impeller", 58), new("Skwasm", 44), new("AOT", 62)]),
                    new("Q2", [new("C# .NET 11", 86), new("Impeller", 74), new("Skwasm", 56), new("AOT", 80)]),
                    new("Q3", [new("C# .NET 11", 98), new("Impeller", 91), new("Skwasm", 72), new("AOT", 95)])
                ]
            }));

        list.Add(new("ArcRadarChart", typeof(ArcRadarChart), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover radar spokes/vertices for multi-series axis breakdown.", false,
            _ => new ArcRadarChart
            {
                Title = "Architecture Profile",
                SizePx = 200f,
                Axes = ["AOT", "GPU", "Density", "Tokens", "Motion", "A11y"],
                Series =
                [
                    new("ArcDesign", [98, 96, 95, 99, 92, 94]),
                    new("Baseline", [72, 78, 64, 70, 75, 68])
                ]
            }));

        list.Add(new("ArcRealtimeStream", typeof(ArcRealtimeStream), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover streaming curve for sample readout; click to push new tick.", false,
            ctx =>
            {
                var stream = new ArcRealtimeStream { Title = "Live GPU FPS", Unit = "fps", WidthPx = 350f, HeightPx = 140f, Status = ArcStatus.Success };
                stream.PushSample(122); stream.PushSample(130); stream.PushSample(128);
                stream.PushSample(138); stream.PushSample(142); stream.PushSample(144);
                var tick = 0;
                return new ArcDemoGroup(
                [
                    stream,
                    new ArcButton
                    {
                        Text = "Push Live Sample",
                        Size = ArcControlSize.Small,
                        Variant = ArcButtonVariant.Outline,
                        OnClick = () =>
                        {
                            tick++;
                            var v = 126 + ((tick * 7) % 20);
                            stream.PushSample(v);
                            ctx.LogInteraction($"ArcRealtimeStream pushed {v} fps");
                        }
                    }
                ]);
            }));

        list.Add(new("ArcSankeyFlow", typeof(ArcSankeyFlow), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover any node or curved flow band for volume tooltip.", false,
            _ => new ArcSankeyFlow
            {
                Title = "Render Data Flow",
                WidthPx = 370f,
                HeightPx = 190f,
                Nodes =
                [
                    new("tokens", "OKLCH", 0), new("less", "LESS", 0),
                    new("ir", "StyleIR", 1),
                    new("vk", "Vulkan", 2), new("web", "Skwasm", 2)
                ],
                Links =
                [
                    new("tokens", "ir", 65), new("less", "ir", 45),
                    new("ir", "vk", 75), new("ir", "web", 35)
                ]
            }));

        list.Add(new("ArcSunburst", typeof(ArcSunburst), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover any hierarchical ring sector for path & share tooltip.", false,
            _ => new ArcSunburst
            {
                Title = "Component Hierarchy",
                SizePx = 200f,
                Root = new ArcSunburstNode("ArcDesign", 0,
                [
                    new("Core", 0, [new("Inputs", 38), new("Selects", 15), new("Feedback", 25)]),
                    new("Data", 0, [new("Charts", 23), new("Tables", 10)]),
                    new("Pro", 0, [new("Special", 28), new("AI", 22), new("Blocks", 32)])
                ])
            }));

        list.Add(new("ArcWindRoseChart", typeof(ArcWindRoseChart), ArcGalleryPage.AdvancedCharts, "AdvancedCharts",
            "Hover polar rose petals for directional magnitude tooltip.", false,
            _ => new ArcWindRoseChart
            {
                Title = "Directional Load",
                SizePx = 200f,
                Sectors = [new("N", 84), new("NE", 62), new("E", 75), new("SE", 48), new("S", 55), new("SW", 40), new("W", 70), new("NW", 66)]
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 11. LAYOUT, MEDIA, TEXT EFFECTS, QR & ILLUSTRATIONS (22 = 7+4+6+1+4)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcBackToTop", typeof(ArcBackToTop), ArcGalleryPage.LayoutMedia, "Layout",
            "Scroll-threshold floating back-to-top button.", false,
            ctx => new ArcBackToTop { CurrentScrollY = 400f, Label = "Back to Top", OnClick = () => ctx.LogInteraction("ArcBackToTop clicked") }));

        list.Add(new("ArcCyclicPanel", typeof(ArcCyclicPanel), ArcGalleryPage.LayoutMedia, "Layout",
            "Wrap-around cyclic item selector panel.", false,
            ctx => new ArcCyclicPanel
            {
                Items = ["Vulkan", "Metal", "Direct3D", "Skwasm", "Headless"],
                VisibleCount = 3,
                OnActiveIndexChange = idx => ctx.LogInteraction($"ArcCyclicPanel -> index {idx}")
            }));

        list.Add(new("ArcFullScreenPanel", typeof(ArcFullScreenPanel), ArcGalleryPage.LayoutMedia, "Layout",
            "Expandable full-screen stage wrapper.", false,
            ctx =>
            {
                var panel = new ArcFullScreenPanel
                {
                    Title = "Full-Screen Stage",
                    OnFullScreenChange = fs => ctx.LogInteraction($"ArcFullScreenPanel fullScreen={fs}")
                };
                panel.SetSlot("default", TextSlot("Click the expand button in the top-right corner to toggle full-screen mode."));
                return panel;
            }));

        list.Add(new("ArcSticky", typeof(ArcSticky), ArcGalleryPage.LayoutMedia, "Layout",
            "Scroll-aware sticky header container.", false,
            _ =>
            {
                var st = new ArcSticky { CurrentScrollY = 120f, AnchorY = 40f };
                st.SetSlot("default", TextSlot("Pinned sticky header bar (Stuck = true)"));
                return st;
            }));

        list.Add(new("ArcTilePanel", typeof(ArcTilePanel), ArcGalleryPage.LayoutMedia, "Layout",
            "Uniform responsive CSS Grid tile panel.", false,
            _ =>
            {
                var tp = new ArcTilePanel { Columns = 3, GapPx = 8f };
                tp.SetSlot("default", (ref ComponentMountContext c, NodeId p, NodeId before, ref DisposableBag d) =>
                {
                    c.MountChild(new ArcBadge { Text = "Tile 1", Status = ArcStatus.Info }, p, ref d, before);
                    c.MountChild(new ArcBadge { Text = "Tile 2", Status = ArcStatus.Success }, p, ref d, before);
                    c.MountChild(new ArcBadge { Text = "Tile 3", Status = ArcStatus.Warning }, p, ref d, before);
                });
                return tp;
            }));

        list.Add(new("ArcVirtualizingUniformWrapPanel", typeof(ArcVirtualizingUniformWrapPanel), ArcGalleryPage.LayoutMedia, "Layout",
            "Windowed wrap-grid virtualizing 1,000 tiles with wheel scroll.", true,
            ctx => new ArcVirtualizingUniformWrapPanel
            {
                TotalCount = 1000,
                ItemWidth = 104f,
                ItemHeight = 46f,
                ViewportWidth = 480f,
                ViewportHeight = 140f,
                GapPx = 6f,
                OnItemClick = idx => ctx.LogInteraction($"ArcVirtualizingUniformWrapPanel item #{idx + 1}")
            }));

        list.Add(new("ArcWaterfallPanel", typeof(ArcWaterfallPanel), ArcGalleryPage.LayoutMedia, "Layout",
            "Masonry waterfall column layout with variable item heights.", false,
            ctx => new ArcWaterfallPanel
            {
                Columns = 3,
                GapPx = 8f,
                Items =
                [
                    new("w1", "Tokens", 56f, "OKLCH palettes"),
                    new("w2", "Vulkan", 76f, "Impeller pipeline"),
                    new("w3", "AOT", 60f, "Zero reflection"),
                    new("w4", "Charts", 68f, "23 hover tooltips")
                ],
                OnItemClick = (item, _) => ctx.LogInteraction($"ArcWaterfallPanel -> {item.Title}")
            }));

        list.Add(new("ArcCardStack", typeof(ArcCardStack), ArcGalleryPage.LayoutMedia, "Media",
            "Layered interactive card deck with Prev/Next/Dismiss.", false,
            ctx => new ArcCardStack
            {
                Cards =
                [
                    new("c1", "Vulkan Impeller", "Zero-copy GPU draw commands", "GPU"),
                    new("c2", "Roslyn .wowui", "Compile-time template generation", "AOT"),
                    new("c3", "Hover Tooltips", "Portal floating data overlays", "Charts")
                ],
                OnIndexChange = i => ctx.LogInteraction($"ArcCardStack -> card {i + 1}")
            }));

        list.Add(new("ArcCarousel", typeof(ArcCarousel), ArcGalleryPage.LayoutMedia, "Media",
            "Slide carousel with arrow buttons and pagination dots.", false,
            ctx => new ArcCarousel
            {
                HeightPx = 140f,
                Slides =
                [
                    new("s1", "ArcDesign 276", "Every component verified & interactive", Caption: "v1.0"),
                    new("s2", "Crisp AntD Radii", "6px controls · 8px panels · 4px compact", Caption: "Tokens"),
                    new("s3", "GPU Charts", "Hover any region for live data tooltips", Caption: "Charts")
                ],
                OnSlideChange = i => ctx.LogInteraction($"ArcCarousel -> slide {i + 1}")
            }));

        list.Add(new("ArcImageCompare", typeof(ArcImageCompare), ArcGalleryPage.LayoutMedia, "Media",
            "Draggable before/after split comparison frame.", false,
            ctx => new ArcImageCompare
            {
                BeforeLabel = "Light",
                AfterLabel = "Dark",
                BeforeColor = ColorRgba.FromHex("#DCE9FF"),
                AfterColor = ColorRgba.FromHex("#1F2538"),
                HeightPx = 136f,
                SplitRatio = 0.5f,
                OnSplitChange = r => ctx.LogInteraction($"ArcImageCompare split={r:0.00}")
            }));

        list.Add(new("ArcPageViewer", typeof(ArcPageViewer), ArcGalleryPage.LayoutMedia, "Media",
            "Multi-page document viewer with zoom & page controls.", false,
            ctx => new ArcPageViewer
            {
                CurrentPage = 1,
                TotalPages = 5,
                PageTitle = "Architecture Overview",
                PageContent = "Use page arrows or zoom controls to navigate and inspect pages.",
                OnPageChange = p => ctx.LogInteraction($"ArcPageViewer page {p}"),
                OnZoomChange = z => ctx.LogInteraction($"ArcPageViewer zoom {z}%")
            }));

        list.Add(new("ArcInViewTitle", typeof(ArcInViewTitle), ArcGalleryPage.LayoutMedia, "TextEffects",
            "Animated entrance heading with subtitle.", false,
            _ => new ArcInViewTitle { Text = "Native GPU Typography", Subtitle = "Crisp Impeller glyph atlas", Level = 2 }));

        list.Add(new("ArcSlotText", typeof(ArcSlotText), ArcGalleryPage.LayoutMedia, "TextEffects",
            "Odometer-style slot-rolling numeric text.", false,
            ctx =>
            {
                var st = new ArcSlotText { Text = "276", PreviousText = "275" };
                var val = 276;
                return new ArcDemoGroup(
                [
                    st,
                    new ArcButton { Text = "+1", Size = ArcControlSize.Small, Variant = ArcButtonVariant.Outline, OnClick = () => { st.PreviousText = val.ToString(CultureInfo.InvariantCulture); val++; st.Text = val.ToString(CultureInfo.InvariantCulture); ctx.LogInteraction($"ArcSlotText -> {val}"); } }
                ], horizontal: true);
            }));

        list.Add(new("ArcTextMorph", typeof(ArcTextMorph), ArcGalleryPage.LayoutMedia, "TextEffects",
            "Morphing phrase rotator (click Next to cycle).", false,
            ctx =>
            {
                var tm = new ArcTextMorph { Texts = ["Native GPU", "Zero Reflection", "276 Components", "Native AOT"] };
                return new ArcDemoGroup(
                [
                    tm,
                    new ArcButton { Text = "Next Phrase", Size = ArcControlSize.Small, Variant = ArcButtonVariant.Outline, OnClick = () => { tm.ActiveIndex = (tm.ActiveIndex + 1) % 4; ctx.LogInteraction($"ArcTextMorph -> {tm.ActiveIndex}"); } }
                ], horizontal: true);
            }));

        list.Add(new("ArcTextReveal", typeof(ArcTextReveal), ArcGalleryPage.LayoutMedia, "TextEffects",
            "Staggered word/character reveal with replay trigger.", false,
            ctx => new ArcTextReveal { Text = "ArcDesign GPU Reveal", ByWord = true, OnReplay = () => ctx.LogInteraction("ArcTextReveal replayed") }));

        list.Add(new("ArcTextShimmer", typeof(ArcTextShimmer), ArcGalleryPage.LayoutMedia, "TextEffects",
            "Animated shimmer status text for AI/loading states.", false,
            _ => new ArcTextShimmer { Text = "Synthesizing GPU display list...", Active = true }));

        list.Add(new("ArcWaveText", typeof(ArcWaveText), ArcGalleryPage.LayoutMedia, "TextEffects",
            "Sinusoidal wave-animated display text.", false,
            _ => new ArcWaveText { Text = "WowUI.ArcDesign", Active = true, AmplitudePx = 4f }));

        list.Add(new("ArcQrCode", typeof(ArcQrCode), ArcGalleryPage.LayoutMedia, "QrCode",
            "Pure C# ISO 18004 GPU VectorPath QR code encoder.", false,
            ctx => new ArcQrCode { Value = "https://docs.tkcode.si/components", SizePx = 124f, OnRefresh = () => ctx.LogInteraction("ArcQrCode refreshed") }));

        list.Add(new("ArcBarcode", typeof(ArcBarcode), ArcGalleryPage.LayoutMedia, "QrCode",
            "1D (Code128/39/EAN-13/8/UPC-A/ITF/Codabar) & Data Matrix ECC 200 GPU vector + PNG/SVG barcode.", true,
            _ => new ArcDemoGroup(
            [
                new ArcBarcode { Value = "WOW-2026-ERP", Symbology = WowUI.Controls.BarcodeSymbology.Code128, WidthPx = 220f, HeightPx = 88f },
                new ArcBarcode { Value = "DM-ECC200-OK", Symbology = WowUI.Controls.BarcodeSymbology.DataMatrix, WidthPx = 96f, HeightPx = 88f, ShowText = false }
            ], horizontal: true, gap: 12f)));

        list.Add(new("ArcDataFlow", typeof(ArcDataFlow), ArcGalleryPage.LayoutMedia, "Illustrations",
            "GPU vector animated data pipeline diagram.", false,
            _ => new ArcDataFlow { Title = "UI Pipeline", WidthPx = 360f, HeightPx = 120f }));

        list.Add(new("ArcMultiRegionFailover", typeof(ArcMultiRegionFailover), ArcGalleryPage.LayoutMedia, "Illustrations",
            "Interactive multi-region failover topology illustration.", false,
            ctx =>
            {
                var il = new ArcMultiRegionFailover { PrimaryRegion = "us-east-1", SecondaryRegion = "eu-west-1", WidthPx = 360f, HeightPx = 135f };
                return new ArcDemoGroup(
                [
                    il,
                    new ArcButton { Text = "Toggle Failover", Size = ArcControlSize.Small, Variant = ArcButtonVariant.Outline, OnClick = () => { il.FailedOver = !il.FailedOver; ctx.LogInteraction($"ArcMultiRegionFailover failedOver={il.FailedOver}"); } }
                ]);
            }));

        list.Add(new("ArcPaymentFlow", typeof(ArcPaymentFlow), ArcGalleryPage.LayoutMedia, "Illustrations",
            "Multi-stage payment state machine illustration.", false,
            ctx =>
            {
                var pf = new ArcPaymentFlow { Stage = ArcPaymentStage.Authorizing, AmountText = "$29.00", WidthPx = 360f, HeightPx = 130f };
                return new ArcDemoGroup(
                [
                    pf,
                    new ArcButton { Text = "Next Stage", Size = ArcControlSize.Small, Variant = ArcButtonVariant.Outline, OnClick = () => { pf.Stage = (ArcPaymentStage)(((int)pf.Stage + 1) % 4); ctx.LogInteraction($"ArcPaymentFlow -> {pf.Stage}"); } }
                ]);
            }));

        list.Add(new("ArcVectorSearch", typeof(ArcVectorSearch), ArcGalleryPage.LayoutMedia, "Illustrations",
            "Embedding vector similarity search diagram.", false,
            _ => new ArcVectorSearch { QueryLabel = "arcdesign tooltips", MatchCount = 5, WidthPx = 360f, HeightPx = 145f }));
    }
}
