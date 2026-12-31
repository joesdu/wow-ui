using WowUI.ArcDesign;

namespace WowUI.Demo.ArcGallery;

public static partial class ArcComponentCatalog
{
    private static void AddWorkspaceSpecialAiEntries(List<ArcCatalogEntry> list)
    {
        // ═══════════════════════════════════════════════════════════════════════
        // 12. EDITORS & PRO MEDIA (13 = 4 Editors + 9 EditorsPro)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcAvatarUpload", typeof(ArcAvatarUpload), ArcGalleryPage.Editors, "Editors",
            "Avatar uploader with native file picker, live preview & Remove action.", false,
            ctx => new ArcAvatarUpload
            {
                Initials = "WD",
                OnFileSelected = f => ctx.LogInteraction($"ArcAvatarUpload picked '{f.Name}'"),
                OnRemove = () => ctx.LogInteraction("ArcAvatarUpload removed")
            }));

        list.Add(new("ArcFileDropzone", typeof(ArcFileDropzone), ArcGalleryPage.Editors, "Editors",
            "OS drag-and-drop + native browse file upload zone with extension checks.", false,
            ctx => new ArcFileDropzone
            {
                AcceptExtensions = [".png", ".jpg", ".json", ".wowui"],
                MaxFileSizeBytes = 10 * 1024 * 1024,
                Compact = ctx.IsCompact,
                Files = [new("f0", "App.wowui", 4280)],
                OnFilesAdded = files => ctx.LogInteraction($"ArcFileDropzone added {files.Count} file(s)"),
                OnFileRemoved = f => ctx.LogInteraction($"ArcFileDropzone removed {f.Name}")
            }));

        list.Add(new("ArcPropertyGrid", typeof(ArcPropertyGrid), ArcGalleryPage.Editors, "Editors",
            "Categorized searchable property inspector grid.", false,
            ctx => new ArcPropertyGrid
            {
                Compact = ctx.IsCompact,
                Entries =
                [
                    new("radius", "Control Radius", ArcPropertyValueKind.Text, "6px", "Geometry"),
                    new("aot", "Native AOT", ArcPropertyValueKind.Boolean, "true", "Build"),
                    new("fps", "Target FPS", ArcPropertyValueKind.Number, "144", "Runtime")
                ],
                OnPropertyChanged = (k, v) => ctx.LogInteraction($"ArcPropertyGrid {k}='{v}'")
            }));

        list.Add(new("ArcSignaturePad", typeof(ArcSignaturePad), ArcGalleryPage.Editors, "Editors",
            "Interactive GPU vector freehand signature pad (draw with mouse!).", false,
            ctx => new ArcSignaturePad
            {
                WidthPx = 360f,
                HeightPx = 140f,
                OnStrokesChanged = s => ctx.LogInteraction($"ArcSignaturePad strokes={s.Count}")
            }));

        list.Add(new("ArcCodeEditor", typeof(ArcCodeEditor), ArcGalleryPage.Editors, "EditorsPro",
            "Syntax-highlighted code editor with line numbers & active-line editing.", true,
            ctx => new ArcCodeEditor
            {
                Language = ArcSyntaxLanguage.CSharp,
                ActiveLine = 2,
                Compact = ctx.IsCompact,
                Code = "var cfg = new ArcThemeConfig\n{\n    Appearance = ArcAppearance.Dark,\n    CornerStyle = ArcCornerStyle.AntD\n};",
                OnCodeChange = c => ctx.LogInteraction($"ArcCodeEditor len={c.Length}")
            }));

        list.Add(new("ArcDiffEditor", typeof(ArcDiffEditor), ArcGalleryPage.Editors, "EditorsPro",
            "Pure C# LCS side-by-side & inline diff viewer.", true,
            ctx => new ArcDiffEditor
            {
                OriginalTitle = "Before",
                ModifiedTitle = "After",
                OriginalCode = "RadiusControl = 18px;\nTooltips = false;",
                ModifiedCode = "RadiusControl = 6px;\nTooltips = true; // 25 charts!",
                InlineMode = true,
                Compact = ctx.IsCompact
            }));

        list.Add(new("ArcRichTextEditor", typeof(ArcRichTextEditor), ArcGalleryPage.Editors, "EditorsPro",
            "Markdown rich-text toolbar editor with Undo/Redo & live preview.", true,
            ctx => new ArcRichTextEditor
            {
                MarkdownValue = "## Release Notes\nAll **276 components** support Native AOT and live interaction.",
                Compact = ctx.IsCompact,
                OnChange = md => ctx.LogInteraction($"ArcRichTextEditor len={md.Length}")
            }));

        list.Add(new("ArcTerminalView", typeof(ArcTerminalView), ArcGalleryPage.Editors, "EditorsPro",
            "Managed VT100/ANSI SGR terminal with command history & auto-scroll.", true,
            ctx =>
            {
                ArcTerminalView? term = null;
                term = new ArcTerminalView
                {
                    Title = "wowui-shell",
                    Prompt = "$",
                    Compact = ctx.IsCompact,
                    OnCommand = cmd =>
                    {
                        term?.WriteOutput($"\x1b[32m[OK]\x1b[0m Executed '{cmd}' on Vulkan Impeller.");
                        ctx.LogInteraction($"ArcTerminalView ran '{cmd}'");
                    }
                };
                term.WriteOutput("\x1b[36mWowUI.ArcDesign\x1b[0m \x1b[1mv1.0\x1b[0m ready — type 'help' and press Enter.");
                return term;
            }));

        list.Add(new("ArcPdfViewer", typeof(ArcPdfViewer), ArcGalleryPage.Editors, "EditorsPro",
            "Document reader with thumbnails, outline sidebar & zoom.", true,
            ctx => new ArcPdfViewer
            {
                DocumentTitle = "ArcDesign-Spec.pdf",
                Pages =
                [
                    new(1, "Overview", "WowUI.ArcDesign provides 276 zero-reflection GPU components.", "Architecture"),
                    new(2, "Charts", "Every chart renders native VectorPath geometry with floating hover tooltips.", "Visualization"),
                    new(3, "Native AOT", "Published with 0 IL2xxx/IL3xxx warnings across desktop targets.", "Deployment")
                ],
                OnPageChange = p => ctx.LogInteraction($"ArcPdfViewer page {p}")
            }));

        list.Add(new("ArcAudioPlayer", typeof(ArcAudioPlayer), ArcGalleryPage.Editors, "EditorsPro",
            "Waveform audio deck with drag-scrubbing, speed & mute.", false,
            ctx => new ArcAudioPlayer
            {
                Title = "Impeller Synth",
                Artist = "WowUI Sound Lab",
                DurationSeconds = 185.0,
                PositionSeconds = 42.0,
                OnPlayStateChange = p => ctx.LogInteraction($"ArcAudioPlayer playing={p}"),
                OnSeek = s => ctx.LogInteraction($"ArcAudioPlayer seek={s:0.#}s")
            }));

        list.Add(new("ArcVideoPlayer", typeof(ArcVideoPlayer), ArcGalleryPage.Editors, "EditorsPro",
            "Video transport deck with drag-scrubbing, CC, speed & fullscreen.", true,
            ctx => new ArcVideoPlayer
            {
                Title = "ArcDesign-Demo.mp4",
                DurationSeconds = 90.0,
                PositionSeconds = 18.0,
                WidthPx = 440f,
                HeightPx = 190f,
                CaptionsEnabled = true,
                ActiveCaption = "276 interactive GPU components running at 144 FPS.",
                OnPlayStateChange = p => ctx.LogInteraction($"ArcVideoPlayer playing={p}"),
                OnSeek = s => ctx.LogInteraction($"ArcVideoPlayer seek={s:0.#}s")
            }));

        list.Add(new("ArcGradientMesh", typeof(ArcGradientMesh), ArcGalleryPage.Editors, "EditorsPro",
            "Multi-stop procedural GPU vector gradient mesh.", false,
            _ => new ArcGradientMesh { WidthPx = 340f, HeightPx = 140f, Seed = 42 }));

        list.Add(new("ArcA2UiRenderer", typeof(ArcA2UiRenderer), ArcGalleryPage.Editors, "EditorsPro",
            "Zero-reflection JSON A2UI 1.0 declarative surface renderer.", false,
            ctx => new ArcA2UiRenderer
            {
                Compact = ctx.IsCompact,
                ProtocolJson = """{"type":"column","children":[{"type":"heading","text":"A2UI Live Surface"},{"type":"alert","tone":"success","title":"Declarative Protocol","text":"Click button below to emit an A2UI action."},{"type":"button","variant":"primary","text":"Run A2UI Action","actionId":"a2ui.run"}]}""",
                OnAction = (id, _) => ctx.LogInteraction($"ArcA2UiRenderer action='{id}'")
            }));

        list.Add(new("ArcWebView", typeof(ArcWebView), ArcGalleryPage.Editors, "EditorsPro",
            "Native Edge WebView2 host with app:// protocol, JS bridge, origin allowlist & overlay airspace guard.", true,
            ctx => new ArcWebView
            {
                Compact = ctx.IsCompact,
                HeightPx = 190f,
                Source = "app://erp/sign-form.html",
                AllowedMessageOrigins = ["app://erp"],
                OverlayManager = ctx.Overlays,
                ResourceRequestHandler = req => req.Uri.StartsWith("app://erp/", StringComparison.OrdinalIgnoreCase)
                    ? WowUI.Platform.Abstractions.WebViewResourceResponse.FromUtf8(
                        "<!doctype html><html><head><title>ERP E-Signature Portal</title></head><body style='font-family:Segoe UI,sans-serif;padding:16px'><h3>ERP E-Signature Ready</h3><p>Origin-guarded WebView2 host</p></body></html>")
                    : null,
                OnNavigationCompleted = e => ctx.LogInteraction($"ArcWebView loaded '{e.Uri}' (ok={e.IsSuccess})"),
                OnWebMessageReceived = m => ctx.LogInteraction($"ArcWebView msg from {m.NormalizedOrigin}: {m.MessageAsJson}")
            }));

        list.Add(new("ArcPrintPreview", typeof(ArcPrintPreview), ArcGalleryPage.Editors, "EditorsPro",
            "Multi-page print preview, overlay form calibration (X/Y mm), batch spooling & PDF/XLSX/HTML export.", true,
            ctx => new ArcPrintPreview
            {
                Compact = ctx.IsCompact,
                DocumentTitle = "Purchase-Order-2026.pdf",
                InitialOptions = new WowUI.Platform.Abstractions.PrintOptions
                {
                    DocumentTitle = "Purchase-Order-2026",
                    OverlayCalibration = new WowUI.Platform.Abstractions.PrintOverlayCalibration(
                        OffsetXMm: 2f,
                        OffsetYMm: 1f,
                        TemplateName: "ERP-Voucher-A4")
                },
                Sheet = new WowUI.Controls.TabularExportSheet(
                    "Orders",
                    [
                        new("code", "SKU", 100f),
                        new("item", "Description", 200f),
                        new("qty", "Qty", 80f, WowUI.Platform.Abstractions.PrintableTextAlign.Right, true),
                        new("amt", "Amount", 110f, WowUI.Platform.Abstractions.PrintableTextAlign.Right, true)
                    ],
                    [
                        [WowUI.Controls.TabularExportCell.Text("SKU-01"), WowUI.Controls.TabularExportCell.Text("Industrial Sensor"), WowUI.Controls.TabularExportCell.Number(12), WowUI.Controls.TabularExportCell.Number(1440.00, "$1,440.00")],
                        [WowUI.Controls.TabularExportCell.Text("SKU-02"), WowUI.Controls.TabularExportCell.Text("Servo Controller"), WowUI.Controls.TabularExportCell.Number(4), WowUI.Controls.TabularExportCell.Number(960.00, "$960.00")]
                    ],
                    Title: "Purchase Order #PO-2026-089",
                    SummaryRow: [WowUI.Controls.TabularExportCell.Text("Total"), WowUI.Controls.TabularExportCell.Text(""), WowUI.Controls.TabularExportCell.Number(16), WowUI.Controls.TabularExportCell.Number(2400.00, "$2,400.00")]),
                OnExported = (fmt, bytes) => ctx.LogInteraction($"ArcPrintPreview exported {fmt.ToUpperInvariant()} ({bytes.Length} B)"),
                OnPrintCompleted = res => ctx.LogInteraction($"ArcPrintPreview print -> {res.Status} ({res.PrintedPages}p)")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 13. DOCK, WORKFLOW & RIBBON (15 = 6 Dock + 3 Workflow + 6 Ribbon)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcDockLayout", typeof(ArcDockLayout), ArcGalleryPage.Workspace, "Dock",
            "Full IDE split docking workspace with draggable splitter & JSON snapshots.", true,
            ctx => new ArcDockLayout
            {
                SplitRatio = 0.55f,
                ActiveGroupId = "editor",
                Groups =
                [
                    new("editor",
                    [
                        new("app", "App.wowui", ArcIconName.FileCode, Modified: true, ContentText: "@component App() { return <ArcCard Title=\"Live\" />; }"),
                        new("style", "Tokens.cs", ArcIconName.Code, ContentText: "RadiusControl = 6px;")
                    ], "app"),
                    new("tools",
                    [
                        new("out", "Output", ArcIconName.Terminal, ContentText: "[PASS] 276 components verified")
                    ], "out")
                ],
                AutoHidePanes = [new("git", "Source Control", ArcIconName.GitBranch, ContentText: "Clean working tree")],
                OnLayoutChanged = _ => ctx.LogInteraction("ArcDockLayout updated")
            }));

        list.Add(new("ArcDockGroupView", typeof(ArcDockGroupView), ArcGalleryPage.Workspace, "Dock",
            "Single tabbed dock pane group with close/pin actions.", false,
            ctx => new ArcDockGroupView
            {
                GroupId = "g-demo",
                ActivePaneId = "p1",
                Focused = true,
                Panes =
                [
                    new("p1", "Main.cs", ArcIconName.FileCode, ContentText: "Console.WriteLine(\"Hello WowUI\");"),
                    new("p2", "Notes.md", ArcIconName.FileText, ContentText: "Hover charts for floating tooltips.")
                ],
                OnSelectPane = id => ctx.LogInteraction($"ArcDockGroupView select={id}"),
                OnClosePane = id => ctx.LogInteraction($"ArcDockGroupView close={id}")
            }));

        list.Add(new("ArcDockPane", typeof(ArcDockPane), ArcGalleryPage.Workspace, "Dock",
            "Standalone dockable tool window pane with pin & close chrome.", false,
            ctx =>
            {
                var pane = new ArcDockPane
                {
                    PaneId = "inspector",
                    Title = "GPU Inspector",
                    Subtitle = "Vulkan",
                    Icon = ArcIconName.Cpu,
                    OnPinToggle = (_, p) => ctx.LogInteraction($"ArcDockPane pinned={p}"),
                    OnClose = _ => ctx.LogInteraction("ArcDockPane close")
                };
                pane.SetSlot("default", TextSlot("Swapchain: FIFO/Mailbox | Active Nodes: Live"));
                return pane;
            }));

        list.Add(new("ArcDockTab", typeof(ArcDockTab), ArcGalleryPage.Workspace, "Dock",
            "Individual draggable IDE dock tab with modified dot.", false,
            ctx => new ArcDemoGroup(
            [
                new ArcDockTab { PaneId = "t1", Title = "Program.cs", Icon = ArcIconName.FileCode, Active = true, Modified = true, OnSelect = id => ctx.LogInteraction($"ArcDockTab select {id}"), OnClose = id => ctx.LogInteraction($"ArcDockTab close {id}") },
                new ArcDockTab { PaneId = "t2", Title = "ROADMAP.md", Icon = ArcIconName.FileText, Active = false, OnSelect = id => ctx.LogInteraction($"ArcDockTab select {id}") }
            ], horizontal: true)));

        list.Add(new("ArcDockAutoHide", typeof(ArcDockAutoHide), ArcGalleryPage.Workspace, "Dock",
            "Edge auto-hide tool strip with flyout panel.", false,
            ctx => new ArcDockAutoHide
            {
                Edge = ArcDockAutoHideEdge.Left,
                Panes =
                [
                    new("explorer", "Explorer", ArcIconName.Folder, ContentText: "Project files tree"),
                    new("debug", "Debugger", ArcIconName.Bug, ContentText: "No breakpoints hit")
                ],
                OnTogglePane = id => ctx.LogInteraction($"ArcDockAutoHide -> {id ?? "collapsed"}")
            }));

        list.Add(new("ArcDockPaneSwitcher", typeof(ArcDockPaneSwitcher), ArcGalleryPage.Workspace, "Dock",
            "Ctrl+Tab keyboard pane switcher overlay via Portal.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                ArcDockPaneSwitcher? sw = null;
                sw = new ArcDockPaneSwitcher
                {
                    Open = false,
                    OverlayManager = ctx.Overlays,
                    Panes =
                    [
                        new("app", "App.wowui", ArcIconName.FileCode),
                        new("grid", "ArcDataGrid.wowui", ArcIconName.Table),
                        new("chart", "ArcBarChart.wowui", ArcIconName.ChartBar)
                    ],
                    OnSelectPane = id =>
                    {
                        sw!.Open = false;
                        host?.SetStatus($"Switched to {id}");
                        ctx.LogInteraction($"ArcDockPaneSwitcher -> {id}");
                    }
                };
                host = new ArcOverlayDemoHost("Open Pane Switcher", "Ctrl+Tab style portal switcher", sw, () =>
                {
                    sw.Open = true;
                    ctx.LogInteraction("ArcDockPaneSwitcher opened");
                });
                return host;
            }));

        list.Add(new("ArcWorkflowCanvas", typeof(ArcWorkflowCanvas), ArcGalleryPage.Workspace, "Workflow",
            "Interactive GPU Bezier DAG canvas (drag nodes, pan, zoom!).", true,
            ctx => new ArcWorkflowCanvas
            {
                WidthPx = 620f,
                HeightPx = 230f,
                Nodes =
                [
                    new("n1", "OKLCH Seed", 24f, 40f, 150f, 60f, "8 Presets", ArcIconName.Sparkles, ArcWorkflowNodeKind.Trigger),
                    new("n2", "Layout & Style", 230f, 110f, 155f, 60f, "Flex/Grid", ArcIconName.SlidersHorizontal, ArcWorkflowNodeKind.Action),
                    new("n3", "Vulkan Impeller", 440f, 40f, 155f, 60f, "Native AOT", ArcIconName.Cpu, ArcWorkflowNodeKind.Output)
                ],
                Edges = [new("e1", "n1", "n2"), new("e2", "n2", "n3")],
                OnNodeSelect = id => ctx.LogInteraction($"ArcWorkflowCanvas selected {id ?? "none"}")
            }));

        list.Add(new("ArcWorkflowMinimap", typeof(ArcWorkflowMinimap), ArcGalleryPage.Workspace, "Workflow",
            "Bird's-eye workflow graph overview with click/drag pan.", false,
            ctx => new ArcWorkflowMinimap
            {
                WidthPx = 200f,
                HeightPx = 115f,
                Nodes = [new("n1", "Start", 20f, 30f), new("n2", "Process", 220f, 100f), new("n3", "End", 420f, 30f)],
                OnNavigate = (x, y) => ctx.LogInteraction($"ArcWorkflowMinimap pan=({x:0},{y:0})")
            }));

        list.Add(new("ArcWorkflowZoomControls", typeof(ArcWorkflowZoomControls), ArcGalleryPage.Workspace, "Workflow",
            "Zoom +/-, Fit, Auto-Arrange and Undo/Redo toolbar.", false,
            ctx =>
            {
                ArcWorkflowZoomControls? zc = null;
                zc = new ArcWorkflowZoomControls
                {
                    Zoom = 1.0f,
                    CanUndo = true,
                    CanRedo = true,
                    OnZoomIn = () => { zc!.Zoom = MathF.Min(2.5f, zc.Zoom + 0.15f); ctx.LogInteraction($"ArcWorkflowZoomControls {zc.Zoom:P0}"); },
                    OnZoomOut = () => { zc!.Zoom = MathF.Max(0.25f, zc.Zoom - 0.15f); ctx.LogInteraction($"ArcWorkflowZoomControls {zc.Zoom:P0}"); },
                    OnFitView = () => { zc!.Zoom = 1.0f; ctx.LogInteraction("ArcWorkflowZoomControls Fit"); },
                    OnAutoArrange = () => ctx.LogInteraction("ArcWorkflowZoomControls AutoArrange"),
                    OnUndo = () => ctx.LogInteraction("ArcWorkflowZoomControls Undo"),
                    OnRedo = () => ctx.LogInteraction("ArcWorkflowZoomControls Redo")
                };
                return zc;
            }));

        list.Add(new("ArcRibbon", typeof(ArcRibbon), ArcGalleryPage.Workspace, "Ribbon",
            "Office-style tabbed command ribbon with Quick Access bar.", true,
            ctx => new ArcRibbon
            {
                ActiveTabKey = "home",
                Compact = ctx.IsCompact,
                QuickAccessItems = [new("save", "Save", ArcIconName.Download), new("undo", "Undo", ArcIconName.Undo2)],
                Tabs =
                [
                    new("home", "Home",
                    [
                        new("clip", "Clipboard", [new("paste", "Paste", ArcIconName.ClipboardPaste, ArcRibbonButtonSize.Large), new("copy", "Copy", ArcIconName.Copy)]),
                        new("style", "Design", [new("theme", "Tokens", ArcIconName.Sparkles, ArcRibbonButtonSize.Large, Active: true)])
                    ]),
                    new("view", "View", [new("split", "Workspace", [new("cols", "Split", ArcIconName.Columns2, ArcRibbonButtonSize.Large)])])
                ],
                OnTabChange = k => ctx.LogInteraction($"ArcRibbon tab={k}"),
                OnCommand = item => ctx.LogInteraction($"ArcRibbon cmd={item.Label}")
            }));

        list.Add(new("ArcQuickAccessToolBar", typeof(ArcQuickAccessToolBar), ArcGalleryPage.Workspace, "Ribbon",
            "Compact top-left ribbon quick command strip.", false,
            ctx => new ArcQuickAccessToolBar
            {
                Items = [new("save", "Save", ArcIconName.Download), new("undo", "Undo", ArcIconName.Undo2), new("redo", "Redo", ArcIconName.Redo2)],
                OnItemClick = item => ctx.LogInteraction($"ArcQuickAccessToolBar -> {item.Label}")
            }));

        list.Add(new("ArcRibbonButton", typeof(ArcRibbonButton), ArcGalleryPage.Workspace, "Ribbon",
            "Large & compact ribbon command buttons.", false,
            ctx => new ArcDemoGroup(
            [
                new ArcRibbonButton { Label = "Build", Icon = ArcIconName.Zap, Size = ArcRibbonButtonSize.Large, OnClick = () => ctx.LogInteraction("ArcRibbonButton: Build") },
                new ArcRibbonButton { Label = "Sync", Icon = ArcIconName.RefreshCw, Size = ArcRibbonButtonSize.Small, Active = true, OnClick = () => ctx.LogInteraction("ArcRibbonButton: Sync") }
            ], horizontal: true)));

        list.Add(new("ArcRibbonGroup", typeof(ArcRibbonGroup), ArcGalleryPage.Workspace, "Ribbon",
            "Labeled command group inside a ribbon tab.", false,
            ctx =>
            {
                var grp = new ArcRibbonGroup { Title = "Actions" };
                grp.SetSlot("default", ChildSlot(() => new ArcRibbonButton { Label = "Export", Icon = ArcIconName.Download, OnClick = () => ctx.LogInteraction("ArcRibbonGroup Export") }));
                return grp;
            }));

        list.Add(new("ArcRibbonSeparator", typeof(ArcRibbonSeparator), ArcGalleryPage.Workspace, "Ribbon",
            "Vertical group divider inside ribbon strips.", false,
            _ => new ArcDemoGroup(
            [
                new ArcBadge { Text = "Group A" },
                new ArcRibbonSeparator(),
                new ArcBadge { Text = "Group B", Status = ArcStatus.Info }
            ], horizontal: true, gap: 10f)));

        list.Add(new("ArcRibbonTab", typeof(ArcRibbonTab), ArcGalleryPage.Workspace, "Ribbon",
            "Ribbon tab body hosting grouped commands.", false,
            ctx =>
            {
                var tab = new ArcRibbonTab { TabKey = "insert", Title = "Insert", Active = true };
                tab.SetSlot("default", ChildSlot(() => new ArcRibbonButton { Label = "Insert Chart", Icon = ArcIconName.ChartBar, OnClick = () => ctx.LogInteraction("ArcRibbonTab Insert Chart") }));
                return tab;
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 14. SPECIAL (28)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcActionMorph", typeof(ArcActionMorph), ArcGalleryPage.Special, "Special",
            "Multi-state Idle -> Running -> Done morphing action button.", false,
            ctx =>
            {
                ArcActionMorph? m = null;
                m = new ArcActionMorph
                {
                    OnTrigger = () =>
                    {
                        m!.State = m.State switch
                        {
                            ArcActionMorphState.Idle => ArcActionMorphState.Running,
                            ArcActionMorphState.Running => ArcActionMorphState.Done,
                            _ => ArcActionMorphState.Idle
                        };
                        ctx.LogInteraction($"ArcActionMorph -> {m.State}");
                    }
                };
                return m;
            }));

        list.Add(new("ArcActivityRings", typeof(ArcActivityRings), ArcGalleryPage.Special, "Special",
            "Hover any concentric GPU ring for metric & percentage tooltip.", false,
            _ => new ArcActivityRings
            {
                SizePx = 152f,
                Rings = [new("Core", 1.0, ValueText: "160"), new("Extended", 0.94, ValueText: "116"), new("AOT", 1.0, ValueText: "100%")]
            }));

        list.Add(new("ArcArmingSwitch", typeof(ArcArmingSwitch), ArcGalleryPage.Special, "Special",
            "Two-stage safety guard switch (Arm first, then Execute).", false,
            ctx => new ArcArmingSwitch
            {
                ArmLabel = "Arm Launch",
                FireLabel = "Deploy Now",
                OnFire = () => ctx.LogInteraction("ArcArmingSwitch FIRED!")
            }));

        list.Add(new("ArcBranchGraph", typeof(ArcBranchGraph), ArcGalleryPage.Special, "Special",
            "GPU vector Git DAG branch/commit graph with selection.", true,
            ctx => new ArcBranchGraph
            {
                WidthPx = 460f,
                HeightPx = 180f,
                Commits =
                [
                    new("c1a2b3", "Initial ArcDesign tokens", "main", 0),
                    new("d4e5f6", "Chart hover tooltips", "feat/tooltips", 1, ["c1a2b3"]),
                    new("a7b8c9", "276 component gallery", "main", 0, ["c1a2b3", "d4e5f6"])
                ],
                OnSelectCommit = sha => ctx.LogInteraction($"ArcBranchGraph commit {sha}")
            }));

        list.Add(new("ArcCelebrateButton", typeof(ArcCelebrateButton), ArcGalleryPage.Special, "Special",
            "Confetti-burst celebration action button.", false,
            ctx => new ArcCelebrateButton { Label = "Ship Release", OnCelebrate = () => ctx.LogInteraction("ArcCelebrateButton burst!") }));

        list.Add(new("ArcDotMatrixLoader", typeof(ArcDotMatrixLoader), ArcGalleryPage.Special, "Special",
            "Dot-matrix pulsing indicator.", false,
            _ => new ArcDotMatrixLoader { Label = "Compiling .wowui..." }));

        list.Add(new("ArcEmojiPicker", typeof(ArcEmojiPicker), ArcGalleryPage.Special, "Special",
            "Searchable categorized emoji picker with scrollable grid.", false,
            ctx => new ArcEmojiPicker { SelectedEmoji = "🚀", OnSelect = e => ctx.LogInteraction($"ArcEmojiPicker -> {e}") }));

        list.Add(new("ArcGlassCard", typeof(ArcGlassCard), ArcGalleryPage.Special, "Special",
            "Frosted translucent glassmorphism card surface.", false,
            _ =>
            {
                var gc = new ArcGlassCard { Title = "Frosted Glass", Subtitle = "Specular border & soft elevation", Hoverable = true };
                gc.SetSlot("default", TextSlot("Translucent ArcSpecialToken surface."));
                return gc;
            }));

        list.Add(new("ArcGlassMenu", typeof(ArcGlassMenu), ArcGalleryPage.Special, "Special",
            "Frosted glass command list menu.", false,
            ctx => new ArcGlassMenu
            {
                SelectedKey = "gpu",
                Items = [new("gpu", "Vulkan Impeller", ArcIconName.Cpu), new("aot", "Native AOT", ArcIconName.Zap), new("theme", "OKLCH Theme", ArcIconName.Sparkles)],
                OnSelect = k => ctx.LogInteraction($"ArcGlassMenu -> {k}")
            }));

        list.Add(new("ArcGlassSegmented", typeof(ArcGlassSegmented), ArcGalleryPage.Special, "Special",
            "Translucent glass segmented selector.", false,
            ctx => new ArcGlassSegmented { Options = ["Overview", "Metrics", "Trace"], SelectedIndex = 0, OnChange = i => ctx.LogInteraction($"ArcGlassSegmented -> {i}") }));

        list.Add(new("ArcGlassTabBar", typeof(ArcGlassTabBar), ArcGalleryPage.Special, "Special",
            "Glassmorphic pill tab bar.", false,
            ctx => new ArcGlassTabBar
            {
                ActiveKey = "home",
                Items = [new("home", "Home", ArcIconName.House), new("charts", "Charts", ArcIconName.ChartBar), new("ai", "AI", ArcIconName.Brain)],
                OnChange = k => ctx.LogInteraction($"ArcGlassTabBar -> {k}")
            }));

        list.Add(new("ArcHoloCard", typeof(ArcHoloCard), ArcGalleryPage.Special, "Special",
            "Holographic pointer-tilt iridescent card (hover across!).", false,
            _ =>
            {
                var hc = new ArcHoloCard { Title = "ArcDesign Pro", Subtitle = "276 Native GPU Components", Badge = "AOT" };
                hc.SetSlot("default", TextSlot("Move pointer across card for specular shimmer tilt."));
                return hc;
            }));

        list.Add(new("ArcKeycapKeyboard", typeof(ArcKeycapKeyboard), ArcGalleryPage.Special, "Special",
            "Tactile interactive mechanical keycap visualizer.", true,
            ctx => new ArcKeycapKeyboard { ActiveKeys = ["Ctrl", "K"], OnKeyTap = k => ctx.LogInteraction($"ArcKeycapKeyboard -> {k}") }));

        list.Add(new("ArcLightboxGallery", typeof(ArcLightboxGallery), ArcGalleryPage.Special, "Special",
            "Thumbnail photo gallery opening a full lightbox modal.", false,
            _ => new ArcLightboxGallery
            {
                Items =
                [
                    new("p1", "Vulkan Frame", "1280x820 Impeller snapshot"),
                    new("p2", "OKLCH Palette", "8 accent presets"),
                    new("p3", "Compact Density", "28px controls")
                ]
            }));

        list.Add(new("ArcLinkUnfurl", typeof(ArcLinkUnfurl), ArcGalleryPage.Special, "Special",
            "Rich URL metadata preview card.", false,
            ctx => new ArcLinkUnfurl
            {
                Url = "https://docs.tkcode.si/components",
                Title = "WowUI.ArcDesign Component Reference",
                Description = "Native GPU declarative UI kit with 276 components.",
                SiteName = "wowui.dev",
                OnOpen = u => ctx.LogInteraction($"ArcLinkUnfurl open {u}")
            }));

        list.Add(new("ArcLiquidTabBar", typeof(ArcLiquidTabBar), ArcGalleryPage.Special, "Special",
            "Spring-physics liquid pill tab bar.", false,
            ctx => new ArcLiquidTabBar
            {
                ActiveKey = "feed",
                Items = [new("feed", "Feed"), new("explore", "Explore"), new("saved", "Saved")],
                OnChange = k => ctx.LogInteraction($"ArcLiquidTabBar -> {k}")
            }));

        list.Add(new("ArcMagnifyDock", typeof(ArcMagnifyDock), ArcGalleryPage.Special, "Special",
            "macOS-style spring magnifying icon dock (hover icons!).", false,
            ctx => new ArcMagnifyDock
            {
                ActiveKey = "arc",
                Items =
                [
                    new("arc", "ArcDesign", ArcIconName.Sparkles),
                    new("code", "Editor", ArcIconName.Code),
                    new("flow", "Workflow", ArcIconName.GitBranch),
                    new("term", "Terminal", ArcIconName.Terminal),
                    new("ai", "AI", ArcIconName.Brain)
                ],
                OnItemClick = k => ctx.LogInteraction($"ArcMagnifyDock -> {k}")
            }));

        list.Add(new("ArcMorphLoader", typeof(ArcMorphLoader), ArcGalleryPage.Special, "Special",
            "Animated status-morphing loader pill.", false,
            _ => new ArcMorphLoader { Messages = ["Measuring layout...", "Building display list...", "Presenting Vulkan frame"] }));

        list.Add(new("ArcMorphNav", typeof(ArcMorphNav), ArcGalleryPage.Special, "Special",
            "Collapsible pill navigation bar.", false,
            ctx => new ArcMorphNav
            {
                ActiveKey = "docs",
                Expanded = true,
                Items = [new("docs", "Docs"), new("api", "API"), new("bench", "Benchmarks")],
                OnNavigate = k => ctx.LogInteraction($"ArcMorphNav -> {k}")
            }));

        list.Add(new("ArcPadlockToggle", typeof(ArcPadlockToggle), ArcGalleryPage.Special, "Special",
            "Animated lock/unlock security toggle switch.", false,
            ctx => new ArcPadlockToggle { Locked = true, OnLockChange = l => ctx.LogInteraction($"ArcPadlockToggle locked={l}") }));

        list.Add(new("ArcServerRack", typeof(ArcServerRack), ArcGalleryPage.Special, "Special",
            "Cluster server rack status & CPU/MEM bar monitor.", false,
            ctx => new ArcServerRack
            {
                Title = "Render Cluster",
                Units =
                [
                    new("u1", "impeller-vk-01", ArcServerUnitStatus.Online, 0.34, 0.42, "Vulkan", "win-x64"),
                    new("u2", "metal-m4-02", ArcServerUnitStatus.Online, 0.28, 0.36, "Metal", "osx-arm64"),
                    new("u3", "skwasm-edge-03", ArcServerUnitStatus.Degraded, 0.78, 0.65, "WebGL2", "wasm")
                ],
                OnSelectUnit = id => ctx.LogInteraction($"ArcServerRack -> {id}")
            }));

        list.Add(new("ArcSlideToConfirm", typeof(ArcSlideToConfirm), ArcGalleryPage.Special, "Special",
            "Drag thumb from left to right across track to confirm.", false,
            ctx => new ArcSlideToConfirm { Label = "Slide to publish", ConfirmedLabel = "Published!", OnConfirmed = () => ctx.LogInteraction("ArcSlideToConfirm confirmed!") }));

        list.Add(new("ArcTimeDial", typeof(ArcTimeDial), ArcGalleryPage.Special, "Special",
            "Polar GPU vector clock dial (drag handle to adjust time).", false,
            ctx => new ArcTimeDial { Hour = 10, Minute = 30, SizePx = 156f, Use24Hour = true, OnTimeChange = (h, m) => ctx.LogInteraction($"ArcTimeDial {h:00}:{m:00}") }));

        list.Add(new("ArcTocProgress", typeof(ArcTocProgress), ArcGalleryPage.Special, "Special",
            "Table-of-contents outline with reading progress rail.", false,
            ctx => new ArcTocProgress
            {
                ActiveId = "h2",
                ReadProgress = 0.62,
                Headings =
                [
                    new("h1", "1. Architecture", 1),
                    new("h2", "2. Design Tokens", 2),
                    new("h3", "3. Hover Tooltips", 2),
                    new("h4", "4. Native AOT", 1)
                ],
                OnSelect = id => ctx.LogInteraction($"ArcTocProgress -> {id}")
            }));

        list.Add(new("ArcToolDock", typeof(ArcToolDock), ArcGalleryPage.Special, "Special",
            "Canvas tool palette dock with active tool selection.", false,
            ctx => new ArcToolDock
            {
                Vertical = false,
                ActiveToolKey = "select",
                Tools =
                [
                    new("select", "Select", ArcIconName.Sparkles),
                    new("pen", "Pen", ArcIconName.Pencil),
                    new("layers", "Layers", ArcIconName.Layers),
                    new("zoom", "Zoom", ArcIconName.ZoomIn)
                ],
                OnToolSelect = k => ctx.LogInteraction($"ArcToolDock -> {k}")
            }));

        list.Add(new("ArcUndoToast", typeof(ArcUndoToast), ArcGalleryPage.Special, "Special",
            "Countdown undo banner with Undo action button.", false,
            ctx => new ArcUndoToast { Message = "3 items archived", Visible = true, OnUndo = () => ctx.LogInteraction("ArcUndoToast Undo clicked") }));

        list.Add(new("ArcVoiceOrb", typeof(ArcVoiceOrb), ArcGalleryPage.Special, "Special",
            "Animated GPU voice assistant orb (click to cycle state).", false,
            ctx =>
            {
                ArcVoiceOrb? orb = null;
                orb = new ArcVoiceOrb
                {
                    State = ArcVoiceOrbState.Listening,
                    Level = 0.68f,
                    SizePx = 96f,
                    OnClick = () =>
                    {
                        orb!.State = (ArcVoiceOrbState)(((int)orb.State + 1) % 4);
                        ctx.LogInteraction($"ArcVoiceOrb -> {orb.State}");
                    }
                };
                return orb;
            }));

        list.Add(new("ArcVoiceRecorder", typeof(ArcVoiceRecorder), ArcGalleryPage.Special, "Special",
            "Audio recording bar with Record/Pause/Stop controls.", false,
            ctx => new ArcVoiceRecorder { OnStopRecording = s => ctx.LogInteraction($"ArcVoiceRecorder stopped at {s:0.#}s") }));

        // ═══════════════════════════════════════════════════════════════════════
        // 15. AI SUITE (22)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcContextWindow", typeof(ArcContextWindow), ArcGalleryPage.Ai, "Ai",
            "Hover any segment of the token bar for floating budget tooltip!", false,
            ctx => new ArcContextWindow
            {
                MaxTokens = 128000,
                SystemTokens = 10000,
                HistoryTokens = 38000,
                ToolTokens = 22000,
                ResponseTokens = 14000,
                BarWidthPx = 340f,
                Compact = ctx.IsCompact
            }));

        list.Add(new("ArcAiCommandPalette", typeof(ArcAiCommandPalette), ArcGalleryPage.Ai, "Ai",
            "Ctrl+K searchable grouped AI command palette overlay.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var pal = new ArcAiCommandPalette
                {
                    Open = false,
                    Commands =
                    [
                        new("theme", "Toggle Dark Mode", "Appearance", "Switch Light/Dark", Shortcut: "Ctrl+D", Icon: ArcIconName.Moon),
                        new("charts", "Inspect Charts", "Navigation", "Open hover-tooltip charts", Icon: ArcIconName.ChartBar),
                        new("aot", "Run AOT Verify", "Build", "Zero IL warning check", Icon: ArcIconName.Zap)
                    ],
                    OnExecute = cmd =>
                    {
                        host?.SetStatus($"Executed: {cmd.Title}");
                        ctx.LogInteraction($"ArcAiCommandPalette ran '{cmd.Title}'");
                    },
                    OnOpenChange = o => { if (!o) host?.SetStatus("Closed"); }
                };
                host = new ArcOverlayDemoHost("Open Command Palette (Ctrl+K)", "Search, Up/Down, Enter, Esc", pal, () =>
                {
                    pal.Open = true;
                    ctx.LogInteraction("ArcAiCommandPalette opened");
                });
                return host;
            }));

        list.Add(new("ArcAgentPlan", typeof(ArcAgentPlan), ArcGalleryPage.Ai, "Ai",
            "Multi-step agent execution checklist with progress bar.", false,
            ctx => new ArcAgentPlan
            {
                Title = "ArcDesign Audit Plan",
                Compact = ctx.IsCompact,
                Steps =
                [
                    new("s1", "Audit 276 components", ArcAgentStepStatus.Done, "5 parallel batches", "research", 12),
                    new("s2", "Add 25 chart hover tooltips", ArcAgentStepStatus.Done, "Portal overlays", "charts", 18),
                    new("s3", "Verify Vulkan GPU & Native AOT", ArcAgentStepStatus.Running, "verify.ps1", "verify", 9)
                ],
                OnStepClick = s => ctx.LogInteraction($"ArcAgentPlan -> {s.Title}")
            }));

        list.Add(new("ArcAgentStatus", typeof(ArcAgentStatus), ArcGalleryPage.Ai, "Ai",
            "Live agent phase & active tool status pill.", false,
            ctx => new ArcAgentStatus
            {
                AgentName = "ArcVerifier",
                Phase = ArcAgentPhase.Running,
                ActivityText = "Verifying 276 components",
                ActiveTool = "verify.ps1",
                ElapsedMs = 4200,
                OnClick = () => ctx.LogInteraction("ArcAgentStatus clicked")
            }));

        list.Add(new("ArcAgentHandoff", typeof(ArcAgentHandoff), ArcGalleryPage.Ai, "Ai",
            "Multi-agent handoff transition card.", false,
            ctx => new ArcAgentHandoff
            {
                FromAgent = "Auditor",
                ToAgent = "Builder",
                Reason = "Apply chart hover tooltips & gallery catalog",
                Status = ArcAgentStepStatus.Done,
                ContextSummary = "276 components cataloged",
                OnInspect = () => ctx.LogInteraction("ArcAgentHandoff inspected")
            }));

        list.Add(new("ArcAgentTimeline", typeof(ArcAgentTimeline), ArcGalleryPage.Ai, "Ai",
            "Chronological Thought/Tool/Result agent trace log.", false,
            ctx => new ArcAgentTimeline
            {
                Compact = ctx.IsCompact,
                Events =
                [
                    new("e1", ArcAgentTraceKind.Thought, "Locate all 276 .wowui components", "Found 38 directories"),
                    new("e2", ArcAgentTraceKind.ToolCall, "Implement ArcChartHoverTooltipHost", "25 charts updated"),
                    new("e3", ArcAgentTraceKind.ToolResult, "Build & Test", "0 warnings, 0 errors")
                ],
                OnSelectEvent = e => ctx.LogInteraction($"ArcAgentTimeline -> {e.Title}")
            }));

        list.Add(new("ArcAiWorkflow", typeof(ArcAiWorkflow), ArcGalleryPage.Ai, "Ai",
            "Horizontal multi-stage AI pipeline stepper.", false,
            ctx => new ArcAiWorkflow
            {
                Title = "RAG Pipeline",
                ActiveStageIndex = 1,
                Running = true,
                Stages =
                [
                    new("s1", "Retrieve", ArcAgentStepStatus.Done, "12 docs"),
                    new("s2", "Rerank", ArcAgentStepStatus.Running, "Top 4"),
                    new("s3", "Generate", ArcAgentStepStatus.Pending, "Streaming")
                ],
                OnSelectStage = (st, _) => ctx.LogInteraction($"ArcAiWorkflow -> {st.Title}")
            }));

        list.Add(new("ArcDictationButton", typeof(ArcDictationButton), ArcGalleryPage.Ai, "Ai",
            "Toggle / push-to-talk speech dictation trigger with waveform.", false,
            ctx => new ArcDictationButton
            {
                Transcript = "Show all 276 ArcDesign components",
                OnListeningChange = l => ctx.LogInteraction($"ArcDictationButton listening={l}"),
                OnTranscriptCommit = t => ctx.LogInteraction($"ArcDictationButton commit='{t}'")
            }));

        list.Add(new("ArcGenerationStats", typeof(ArcGenerationStats), ArcGalleryPage.Ai, "Ai",
            "LLM throughput, TTFT, token & USD cost telemetry bar.", false,
            _ => new ArcGenerationStats { ModelLabel = "Gemini 2.5 Pro", TokensPerSecond = 132.4, TtftMs = 240, PromptTokens = 2048, CompletionTokens = 640, EstimatedCostUsd = 0.015 }));

        list.Add(new("ArcLlmCostCalculator", typeof(ArcLlmCostCalculator), ArcGalleryPage.Ai, "Ai",
            "Draggable slider rails & steppers computing single/daily/monthly spend.", true,
            ctx => new ArcLlmCostCalculator
            {
                InputTokens = 8000,
                OutputTokens = 2000,
                RequestsPerDay = 250,
                OnChange = (single, monthly) => ctx.LogInteraction($"ArcLlmCostCalculator ${single:0.000}/req, ${monthly:0.00}/mo")
            }));

        list.Add(new("ArcMeetingSummary", typeof(ArcMeetingSummary), ArcGalleryPage.Ai, "Ai",
            "Structured AI meeting recap with toggleable action items.", false,
            ctx => new ArcMeetingSummary
            {
                Title = "ArcDesign Polish Sync",
                DateLabel = "Today",
                Summary = "All 276 components audited and interactive hover tooltips added.",
                KeyDecisions = ["Use ambient PortalOverlayManager for tooltips", "Showcase all 276 components in ArcGallery"],
                ActionItems = [new("a1", "Verify Native AOT publish", "Joe", Completed: false), new("a2", "Inspect GPU screenshots", "Joe", Completed: true)],
                OnToggleActionItem = (a, done) => ctx.LogInteraction($"ArcMeetingSummary '{a.Text}'={done}")
            }));

        list.Add(new("ArcModelCard", typeof(ArcModelCard), ArcGalleryPage.Ai, "Ai",
            "Selectable LLM model spec card with context & pricing badges.", false,
            ctx =>
            {
                ArcModelCard? mc = null;
                mc = new ArcModelCard
                {
                    ModelName = "Gemini 2.5 Pro",
                    Provider = "Google",
                    Description = "High-reasoning multimodal coding model.",
                    ContextWindowLabel = "2M ctx",
                    CostLabel = "$1.25/1M",
                    LatencyLabel = "280ms",
                    Tags = ["Reasoning", "Code", "Vision"],
                    Selected = true,
                    OnSelect = () =>
                    {
                        mc!.Selected = !mc.Selected;
                        ctx.LogInteraction($"ArcModelCard selected={mc.Selected}");
                    }
                };
                return mc;
            }));

        list.Add(new("ArcPiiRedaction", typeof(ArcPiiRedaction), ArcGalleryPage.Ai, "Ai",
            "Click individual redacted pills or Reveal All to unmask PII.", false,
            ctx => new ArcPiiRedaction
            {
                Segments =
                [
                    new("1", "Contact "),
                    new("2", "alex@wowui.dev", true, "EMAIL"),
                    new("3", " or "),
                    new("4", "+1-555-0194", true, "PHONE")
                ],
                OnRevealAllChange = r => ctx.LogInteraction($"ArcPiiRedaction revealAll={r}"),
                OnToggleSegment = (s, rev) => ctx.LogInteraction($"ArcPiiRedaction {s.EntityType ?? s.Id}={rev}")
            }));

        list.Add(new("ArcPromptCache", typeof(ArcPromptCache), ArcGalleryPage.Ai, "Ai",
            "Prompt cache hit-rate bar & cost savings telemetry.", false,
            ctx => new ArcPromptCache { CachedTokens = 96000, UncachedTokens = 16000, SavedCostUsd = 0.24, Compact = ctx.IsCompact }));

        list.Add(new("ArcProviderKeys", typeof(ArcProviderKeys), ArcGalleryPage.Ai, "Ai",
            "API key vault with Reveal, Copy, Rotate & Revoke actions.", true,
            ctx => new ArcProviderKeys
            {
                Keys =
                [
                    new("k1", "Gemini", "Production", "AIza", "9f2a", "AIzaSyD...9f2a"),
                    new("k2", "OpenAI", "Staging", "sk-", "4c8e", "sk-proj...4c8e")
                ],
                OnCopy = k => ctx.LogInteraction($"ArcProviderKeys copied {k.Provider}"),
                OnRotate = k => ctx.LogInteraction($"ArcProviderKeys rotated {k.Provider}"),
                OnRevoke = k => ctx.LogInteraction($"ArcProviderKeys revoked {k.Provider}"),
                OnAddKey = () => ctx.LogInteraction("ArcProviderKeys Add Key")
            }));

        list.Add(new("ArcProviderStatus", typeof(ArcProviderStatus), ArcGalleryPage.Ai, "Ai",
            "Live multi-region AI provider health & latency matrix.", false,
            ctx => new ArcProviderStatus
            {
                Compact = ctx.IsCompact,
                Providers =
                [
                    new("p1", "Gemini API", "us-central1", ArcProviderHealthStatus.Operational, 48),
                    new("p2", "Embedding Edge", "eu-west1", ArcProviderHealthStatus.Degraded, 142)
                ],
                OnSelectProvider = p => ctx.LogInteraction($"ArcProviderStatus -> {p.Provider}")
            }));

        list.Add(new("ArcReasoningBlock", typeof(ArcReasoningBlock), ArcGalleryPage.Ai, "Ai",
            "Collapsible chain-of-thought reasoning drawer.", false,
            ctx => new ArcReasoningBlock
            {
                Title = "Architecture Reasoning",
                Content = "Mounted floating chart tooltips into PortalOverlayManager with IgnoreHitTest so tooltips never clip or cause pointer-leave flicker.",
                Expanded = true,
                DurationSeconds = 1.2,
                TokenCount = 248,
                OnExpandedChange = e => ctx.LogInteraction($"ArcReasoningBlock expanded={e}")
            }));

        list.Add(new("ArcResponseFeedback", typeof(ArcResponseFeedback), ArcGalleryPage.Ai, "Ai",
            "Thumbs up/down rating, quick tags, copy & regenerate bar.", false,
            ctx => new ArcResponseFeedback
            {
                FeedbackTags = ["Accurate", "Fast", "Clear UI"],
                OnRate = r => ctx.LogInteraction($"ArcResponseFeedback rating={r}"),
                OnCopy = () => ctx.LogInteraction("ArcResponseFeedback copied"),
                OnRegenerate = () => ctx.LogInteraction("ArcResponseFeedback regenerate")
            }));

        list.Add(new("ArcSourceCards", typeof(ArcSourceCards), ArcGalleryPage.Ai, "Ai",
            "Clickable RAG citation source cards.", false,
            ctx => new ArcSourceCards
            {
                Heading = "Citations",
                Sources =
                [
                    new("s1", "ARCHITECTURE.md", "docs/ARCHITECTURE.md", "Impeller & Layout IR"),
                    new("s2", "ROADMAP.md", "docs/ROADMAP.md", "276 component milestone")
                ],
                OnOpenSource = (s, _) => ctx.LogInteraction($"ArcSourceCards -> {s.Title}")
            }));

        list.Add(new("ArcStarterPrompts", typeof(ArcStarterPrompts), ArcGalleryPage.Ai, "Ai",
            "Clickable suggested prompt grid cards.", false,
            ctx => new ArcStarterPrompts
            {
                Prompts =
                [
                    new("p1", "Inspect Charts", "Hover all 23 charts to preview floating data tooltips", Icon: ArcIconName.ChartBar),
                    new("p2", "Switch Density", "Compare 36px Default vs 28px Compact ergonomics", Icon: ArcIconName.SlidersHorizontal)
                ],
                OnSelectPrompt = p => ctx.LogInteraction($"ArcStarterPrompts -> {p.Title}")
            }));

        list.Add(new("ArcToneTuner", typeof(ArcToneTuner), ArcGalleryPage.Ai, "Ai",
            "Interactive writing tone & length selector with live preview.", false,
            ctx => new ArcToneTuner
            {
                PreviewText = "WowUI.ArcDesign compiles 276 components natively with zero reflection.",
                OnToneChange = t => ctx.LogInteraction($"ArcToneTuner tone={t}"),
                OnLengthChange = l => ctx.LogInteraction($"ArcToneTuner length={l}")
            }));

        list.Add(new("ArcToolCall", typeof(ArcToolCall), ArcGalleryPage.Ai, "Ai",
            "Collapsible tool execution inspector with JSON args & result.", false,
            ctx => new ArcToolCall
            {
                ToolName = "verify_arcdesign_gpu",
                Status = ArcAgentStepStatus.Done,
                ArgumentsJson = "{\"components\":276,\"tooltips\":25,\"aot\":true}",
                ResultText = "PASS · 0 warnings · 0 errors",
                DurationMs = 18,
                Expanded = true,
                OnExpandedChange = e => ctx.LogInteraction($"ArcToolCall expanded={e}")
            }));
    }
}
