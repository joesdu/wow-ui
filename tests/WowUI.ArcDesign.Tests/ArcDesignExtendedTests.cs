using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Demo.ArcGallery;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive Wave 2 verification suite covering all 116 extended <see cref="WowUI.ArcDesign"/>
/// C+D components (AdvancedCharts, DataGrid, IDE Dock, Workflow, Ribbon, Code/Diff/RichText Editors,
/// VT100 Terminal, PDF/Audio/Video, GradientMesh, A2UI, Pixel Theme, Special 28, AI/Agent 22,
/// Page Blocks &amp; Screens 16, Touch-First Mobile 16) plus multi-page Gallery snapshots.
/// </summary>
public sealed class ArcDesignExtendedTests
{
    [Fact]
    public void All116ExtendedArcComponents_MountThemeLayoutAndUnmountWithZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Wave2SmokeRoot");
        var layout = new FlexLayoutEngine();
        var cache = new StyleSheetCache();
        var light = ArcThemeConfig.LightDefault.Resolve();
        var dark = ArcThemeConfig.DarkDefault.Resolve();
        var compact = ArcThemeConfig.DarkCompact.Resolve();
        var pixel = ArcPixelTheme.CreateConfig(ArcAppearance.Dark, ArcAccentPreset.Violet, ArcDensity.Compact).Resolve();

        ArcComponentBase[] extendedComponents =
        [
            // AdvancedCharts (9)
            new ArcBeeswarm { Title = "Latency", Items = [new("A", 12, "API"), new("B", 18, "API"), new("C", 15, "DB")] },
            new ArcChordDiagram { Title = "Traffic", Labels = ["Web", "API", "DB"], Matrix = [[0, 30, 10], [20, 0, 40], [5, 15, 0]] },
            new ArcFunnelChart { Title = "Funnel", Stages = [new("Visit", 1000), new("Signup", 400), new("Paid", 120)] },
            new ArcRaceBarChart { Title = "Race", Frames = [new("2025", [new("C#", 80), new("Rust", 65)]), new("2026", [new("C#", 95), new("Rust", 78)])] },
            new ArcRadarChart { Title = "Radar", Axes = ["Speed", "AOT", "GPU", "UX", "A11y"], Series = [new("WowUI", [95, 98, 96, 92, 90])] },
            new ArcRealtimeStream { Title = "FPS", Unit = "fps" },
            new ArcSankeyFlow { Title = "Sankey", Nodes = [new("a", "In", 0), new("b", "Out", 1)], Links = [new("a", "b", 50)] },
            new ArcSunburst { Title = "Sunburst", Root = new ArcSunburstNode("All", 0, [new("Core", 60), new("Ext", 40)]) },
            new ArcWindRoseChart { Title = "Wind", Sectors = [new("N", 40), new("E", 65), new("S", 30), new("W", 55)] },

            // DataGrid (1)
            new ArcDataGrid
            {
                Columns = [new("k", "Key"), new("v", "Value", Numeric: true)],
                Rows = [new("1", new Dictionary<string, string> { ["k"] = "Radius", ["v"] = "6" })]
            },

            // IDE Dock (6)
            new ArcDockLayout { Groups = [new("g1", [new("p1", "Editor")], "p1")] },
            new ArcDockGroupView { GroupId = "g1", Panes = [new("p1", "Editor")], ActivePaneId = "p1" },
            new ArcDockPane { PaneId = "p1", Title = "Output" },
            new ArcDockTab { PaneId = "p1", Title = "Main.cs", Active = true },
            new ArcDockAutoHide { Panes = [new("p2", "Toolbox")] },
            new ArcDockPaneSwitcher { Panes = [new("p1", "Main.cs"), new("p2", "Tokens.cs")] },

            // Workflow (3)
            new ArcWorkflowCanvas { Nodes = [new("n1", "Start", 20f, 30f), new("n2", "End", 240f, 30f)], Edges = [new("e1", "n1", "n2")] },
            new ArcWorkflowMinimap { Nodes = [new("n1", "Start", 20f, 30f)] },
            new ArcWorkflowZoomControls { Zoom = 1.0f },

            // Ribbon (6)
            new ArcRibbon { Tabs = [new("home", "Home", [new("g1", "Edit", [new("copy", "Copy", ArcIconName.Copy)])])] },
            new ArcRibbonTab { TabKey = "home", Title = "Home", Active = true },
            new ArcRibbonGroup { Title = "Format" },
            new ArcRibbonButton { Label = "Save", Icon = ArcIconName.Download },
            new ArcRibbonSeparator(),
            new ArcQuickAccessToolBar { Items = [new("save", "Save", ArcIconName.Download)] },

            // EditorsPro + Terminal + Media + GradientMesh + A2UI (9)
            new ArcCodeEditor { Code = "public sealed class App { }", Language = ArcSyntaxLanguage.CSharp },
            new ArcDiffEditor { OriginalCode = "a\nb", ModifiedCode = "a\nc" },
            new ArcRichTextEditor { MarkdownValue = "# Title\nHello **Arc**" },
            new ArcTerminalView { Title = "Shell" },
            new ArcPdfViewer { DocumentTitle = "Spec.pdf", Pages = [new(1, "Intro", "WowUI ArcDesign")] },
            new ArcAudioPlayer { Title = "Track 01", DurationSeconds = 120.0, WaveformPeaks = [0.2f, 0.7f, 0.5f, 0.9f] },
            new ArcVideoPlayer { Title = "Demo.mp4", DurationSeconds = 60.0 },
            new ArcGradientMesh { WidthPx = 280f, HeightPx = 140f },
            new ArcA2UiRenderer { ProtocolJson = "{\"type\":\"card\",\"title\":\"Hi\",\"children\":[{\"type\":\"text\",\"text\":\"A2UI\"}]}" },
            new ArcWebView { Html = "<html><head><title>Spec</title></head><body>Hi</body></html>" },
            new ArcPrintPreview { DocumentTitle = "Order.pdf" },

            // Special (28)
            new ArcGlassCard { Title = "Glass" },
            new ArcGlassMenu { Items = [new("a", "Open"), new("b", "Save")] },
            new ArcGlassSegmented { Options = ["Day", "Week"] },
            new ArcGlassTabBar { Items = [new("t1", "Home"), new("t2", "Settings")] },
            new ArcHoloCard { Title = "Holo" },
            new ArcMagnifyDock { Items = [new("k1", "App", ArcIconName.Sparkles)] },
            new ArcLiquidTabBar { Items = [new("t1", "Feed"), new("t2", "Explore")] },
            new ArcToolDock { Tools = [new("pen", "Pen", ArcIconName.Pencil)] },
            new ArcMorphNav { Items = [new("n1", "Docs"), new("n2", "API")] },
            new ArcTocProgress { Headings = [new("h1", "Intro", 1), new("h2", "Tokens", 2)], ReadProgress = 0.5f },
            new ArcActionMorph(),
            new ArcArmingSwitch(),
            new ArcCelebrateButton { Label = "Launch" },
            new ArcPadlockToggle(),
            new ArcSlideToConfirm(),
            new ArcEmojiPicker(),
            new ArcUndoToast { Message = "Archived", Visible = true },
            new ArcKeycapKeyboard(),
            new ArcActivityRings { Rings = [new("Move", 0.8), new("Focus", 0.65)] },
            new ArcBranchGraph { Commits = [new("a1b2c3d", "Init", "main", 0), new("d4e5f6a", "Feat", "main", 0, ["a1b2c3d"])] },
            new ArcServerRack { Units = [new("s1", "node-01", ArcServerUnitStatus.Online, 0.35, 0.45)] },
            new ArcDotMatrixLoader { Label = "Syncing" },
            new ArcMorphLoader { Messages = ["Loading", "Ready"] },
            new ArcTimeDial { Hour = 10, Minute = 30 },
            new ArcLightboxGallery { Items = [new("p1", "Photo 1")] },
            new ArcLinkUnfurl { Url = "https://docs.tkcode.si/components", Title = "TKCode.Arc" },
            new ArcVoiceOrb { State = ArcVoiceOrbState.Listening, Level = 0.6f },
            new ArcVoiceRecorder(),

            // Special.Ai (22)
            new ArcAiCommandPalette { Commands = [new("c1", "Switch Theme")], Open = true },
            new ArcAgentPlan { Steps = [new("s1", "Plan", ArcAgentStepStatus.Done)] },
            new ArcAgentStatus { AgentName = "ArcBot", Phase = ArcAgentPhase.Running },
            new ArcAgentTimeline { Events = [new("e1", ArcAgentTraceKind.Thought, "Analyzing")] },
            new ArcAgentHandoff { FromAgent = "Planner", ToAgent = "Builder", Reason = "Build UI" },
            new ArcReasoningBlock { Content = "Thinking step...", Expanded = true },
            new ArcToolCall { ToolName = "build_ui", Status = ArcAgentStepStatus.Done, ArgumentsJson = "{}" },
            new ArcContextWindow { MaxTokens = 128000, SystemTokens = 4000, HistoryTokens = 16000 },
            new ArcModelCard { ModelName = "Gemini Pro", Provider = "Google" },
            new ArcSourceCards { Sources = [new("s1", "Docs", "docs.tkcode.si")] },
            new ArcStarterPrompts { Prompts = [new("p1", "Migrate UI", "Convert components")] },
            new ArcResponseFeedback(),
            new ArcGenerationStats { TokensPerSecond = 120.5, PromptTokens = 512, CompletionTokens = 256 },
            new ArcLlmCostCalculator { InputTokens = 10000, OutputTokens = 2000 },
            new ArcPromptCache { CachedTokens = 8000, UncachedTokens = 2000 },
            new ArcPiiRedaction { Segments = [new("1", "Email: "), new("2", "dev@example.com", true, "EMAIL")] },
            new ArcProviderKeys { Keys = [new("k1", "OpenAI", "Prod", "sk-", "9f2a", "sk-...9f2a")] },
            new ArcProviderStatus { Providers = [new("p1", "Primary", "us-east", ArcProviderHealthStatus.Operational, 42)] },
            new ArcMeetingSummary { Title = "Sync", Summary = "Shipped ArcDesign", ActionItems = [new("a1", "Verify AOT")] },
            new ArcToneTuner { PreviewText = "Hello team" },
            new ArcAiWorkflow { Stages = [new("st1", "Retrieve", ArcAgentStepStatus.Done)] },
            new ArcDictationButton(),

            // Blocks & Screens (16)
            new ArcSignInBlock(),
            new ArcSignUpBlock(),
            new ArcAccountSettingsBlock(),
            new ArcAiChatScreen(),
            new ArcAgentWorkspaceScreen(),
            new ArcModelComparisonBlock(),
            new ArcAnalyticsDashboardScreen(),
            new ArcKpiOverviewBlock(),
            new ArcBillingCheckoutBlock(),
            new ArcAppShellBlock(),
            new ArcProjectBoardScreen(),
            new ArcInboxSupportScreen(),
            new ArcTeamMembersBlock(),
            new ArcHeroSectionBlock(),
            new ArcPricingTableBlock(),
            new ArcPageHeaderBlock { Title = "Overview", BreadcrumbPath = "Home / ArcDesign" },

            // Mobile (16)
            new ArcMobilePage { Title = "Mobile" },
            new ArcMobileNavbar { Title = "Settings" },
            new ArcMobileTabbar { Items = [new("h", "Home", ArcIconName.House)] },
            new ArcMobileActionSheet { Title = "Share" },
            new ArcMobileSheet { Title = "Filter" },
            new ArcMobileSideDrawer { Title = "Menu" },
            new ArcMobileListGroup { Header = "General" },
            new ArcMobileListItem { Title = "Appearance", TrailingText = "Dark" },
            new ArcMobileSwipeableRow(),
            new ArcMobilePullToRefresh(),
            new ArcMobilePinInput { Value = "1234" },
            new ArcMobileWheelPicker { Options = ["AntD", "Compact", "Square"] },
            new ArcMobileSearchbar(),
            new ArcMobileNumberStepper { Value = 2 },
            new ArcMobileToolbar { Items = [new("add", "Add", ArcIconName.Plus)] },
            new ArcMobileBannerNotification { Visible = true, Title = "Update", Message = "ArcDesign ready" }
        ];

        Assert.Equal(118, extendedComponents.Length);
        Assert.Equal(ArcFullThemeRegistry.TotalComponentCount, 164 + extendedComponents.Length);

        foreach (var component in extendedComponents)
        {
            component.Mount(arena, root);
            Assert.False(component.RootNode.IsNone, $"{component.GetType().Name} did not produce a RootNode.");
            component.ApplyTheme(arena, in light, cache);
            component.ApplyTheme(arena, in dark, cache);
            component.ApplyTheme(arena, in compact, cache);
            component.ApplyTheme(arena, in pixel, cache);
            layout.ComputeLayout(arena, root, 1280f, 820f);
            component.Unmount(arena);
            scheduler.FlushFrame();
            Assert.Equal(1, arena.ActiveCount);
        }
    }

    [Fact]
    public void ExtendedFeatures_DataGridDockWorkflowEditorsTerminalA2UiPixelAndMobileBehaveCorrectly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Wave2FeatureRoot");
        var cache = new StyleSheetCache();
        var light = ArcThemeConfig.LightDefault.Resolve();

        // 1. ArcDataGrid editing, FillDown, sorting, CSV/TSV export
        var grid = new ArcDataGrid
        {
            Columns = [new("name", "Name"), new("val", "Val", Numeric: true)],
            Rows =
            [
                new("r1", new Dictionary<string, string> { ["name"] = "Beta", ["val"] = "20" }),
                new("r2", new Dictionary<string, string> { ["name"] = "Alpha", ["val"] = "10" })
            ]
        };
        grid.Mount(arena, root);
        grid.SelectRange(0, 1, 1, 1);
        grid.BeginEdit(0, 1);
        grid.CommitEdit("99");
        grid.FillDown();
        var csv = grid.ExportCsv();
        Assert.Contains("99", csv, StringComparison.Ordinal);
        Assert.Contains("\t", grid.ExportTsv(), StringComparison.Ordinal);
        grid.Unmount(arena);

        // 2. ArcDockLayout AOT JSON snapshot save/load round-trip
        var dock = new ArcDockLayout
        {
            Groups =
            [
                new("left", [new("p1", "Code.cs"), new("p2", "Style.less")], "p1"),
                new("right", [new("p3", "Inspector")], "p3")
            ],
            SplitRatio = 0.6f
        };
        dock.Mount(arena, root);
        var json = dock.SaveLayoutJson();
        Assert.Contains("Code.cs", json, StringComparison.Ordinal);
        Assert.True(dock.LoadLayoutJson(json));
        dock.Unmount(arena);

        // 3. ArcWorkflowCanvas auto-arrange + move + undo/redo + GPU VectorPath edges
        var wf = new ArcWorkflowCanvas
        {
            Nodes = [new("a", "Input", 10f, 10f), new("b", "Process", 10f, 10f)],
            Edges = [new("e1", "a", "b")]
        };
        wf.Mount(arena, root);
        wf.ApplyTheme(arena, in light, cache);
        Assert.True(VectorPathTable.For(arena).Count > 0);
        wf.AutoArrange();
        wf.MoveNode("b", 320f, 140f);
        Assert.True(wf.CanUndo);
        Assert.True(wf.Undo());
        Assert.True(wf.CanRedo);
        Assert.True(wf.Redo());
        wf.Unmount(arena);
        Assert.Equal(0, VectorPathTable.For(arena).Count);

        // 4. Pure C# SyntaxHighlighter + DiffEditor + VT100 Terminal + A2UI Renderer
        var tokens = ArcSyntaxHighlighter.TokenizeLine("public sealed class Foo // comment", ArcSyntaxLanguage.CSharp);
        Assert.Contains(tokens, t => t.Kind == ArcSyntaxTokenKind.Keyword && t.Text == "public");
        Assert.Contains(tokens, t => t.Kind == ArcSyntaxTokenKind.Comment);

        var diff = new ArcDiffEditor { OriginalCode = "line1\nold\nline3", ModifiedCode = "line1\nnew\nline3\nextra" };
        diff.Mount(arena, root);
        Assert.Equal(2, diff.AddedCount);
        Assert.Equal(1, diff.RemovedCount);
        diff.Unmount(arena);

        var term = new ArcTerminalView();
        term.Mount(arena, root);
        term.WriteOutput("\x1b[32mPASS\x1b[0m build succeeded");
        term.SubmitCommand("dotnet test");
        Assert.Equal(1, term.HistoryCount);
        term.Unmount(arena);

        var a2ui = new ArcA2UiRenderer
        {
            ProtocolJson = "{\"type\":\"column\",\"children\":[{\"type\":\"heading\",\"text\":\"Hi\"},{\"type\":\"button\",\"text\":\"Go\",\"action\":\"run\"}]}"
        };
        a2ui.Mount(arena, root);
        Assert.Null(a2ui.ParseError);
        Assert.True(a2ui.RenderedNodeCount >= 2);
        a2ui.Unmount(arena);

        // 5. ArcPixelTheme enforces 0px square corners & 2px crisp border
        var pixelToken = ArcPixelTheme.ResolveArcToken(ArcAppearance.Dark, ArcAccentPreset.Violet, ArcDensity.Default);
        Assert.Equal(0f, pixelToken.RadiusControl);
        Assert.Equal(0f, pixelToken.RadiusPanel);
        Assert.Equal(0f, pixelToken.RadiusPill);
        Assert.Equal(2f, pixelToken.EdgeWidth);

        // 6. Touch-first Mobile token ergonomics (44px default / 36px compact) + PinInput + Stepper
        var lightAlias = light.Alias;
        var compactAlias = ArcThemeConfig.LightCompact.Resolve().Alias;
        Assert.Equal(44f, ArcMobileToken.FromAlias(in lightAlias).TouchTargetHeight);
        Assert.Equal(36f, ArcMobileToken.FromAlias(in compactAlias).TouchTargetHeight);

        var completedPin = string.Empty;
        var pin = new ArcMobilePinInput { Length = 4, OnComplete = p => completedPin = p };
        pin.Mount(arena, root);
        pin.AppendDigit('1');
        pin.AppendDigit('2');
        pin.AppendDigit('3');
        pin.AppendDigit('4');
        Assert.Equal("1234", completedPin);
        pin.Unmount(arena);

        // 7. Special & AI interactive states
        var arming = new ArcArmingSwitch();
        arming.Mount(arena, root);
        arming.Arm();
        Assert.True(arming.Armed);
        arming.Fire();
        Assert.True(arming.Fired);
        arming.Unmount(arena);

        var cost = new ArcLlmCostCalculator
        {
            InputTokens = 1_000_000,
            OutputTokens = 500_000,
            InputPricePerMillion = 2.0,
            OutputPricePerMillion = 6.0
        };
        cost.Mount(arena, root);
        Assert.Equal(5.0, cost.SingleRequestCostUsd, precision: 4);
        cost.Unmount(arena);

        // 8. All 9 AdvancedCharts emit live GPU VectorPath layers and clean up on unmount
        ArcComponentBase[] advCharts =
        [
            new ArcBeeswarm { Items = [new("A", 10), new("B", 20)] },
            new ArcChordDiagram { Labels = ["A", "B"], Matrix = [[0, 10], [5, 0]] },
            new ArcFunnelChart { Stages = [new("S1", 100), new("S2", 50)] },
            new ArcRaceBarChart { Frames = [new("F1", [new("X", 40), new("Y", 25)])] },
            new ArcRadarChart { Axes = ["A", "B", "C"], Series = [new("S", [80, 60, 90])] },
            new ArcRealtimeStream(),
            new ArcSankeyFlow { Nodes = [new("a", "A", 0), new("b", "B", 1)], Links = [new("a", "b", 25)] },
            new ArcSunburst { Root = new ArcSunburstNode("R", 0, [new("C1", 60), new("C2", 40)]) },
            new ArcWindRoseChart { Sectors = [new("N", 40), new("E", 70), new("S", 30), new("W", 50)] }
        ];
        ((ArcRealtimeStream)advCharts[5]).PushSample(42.0);
        ((ArcRealtimeStream)advCharts[5]).PushSample(68.0);
        var vecTable = VectorPathTable.For(arena);
        foreach (var chart in advCharts)
        {
            chart.Mount(arena, root);
            chart.ApplyTheme(arena, in light, cache);
            Assert.True(vecTable.Count > 0, $"{chart.GetType().Name} emitted no GPU VectorPath layers.");
            chart.Unmount(arena);
            Assert.Equal(0, vecTable.Count);
        }

        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void ArcGalleryShowcase_AllSixPagesRenderRichPixelSnapshots()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "MultiPageRoot");
        var layout = new FlexLayoutEngine();
        using var backend = new SkiaWasmRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

        var config = new ArcConfigProvider(ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Violet }, scheduler);
        var showcase = new ArcGalleryShowcase
        {
            Config = config,
            TelemetryText = "WowUI.ArcDesign 276-Component Multi-Page Gallery"
        };
        showcase.Mount(arena, root);

        var dirInfo = new DirectoryInfo(AppContext.BaseDirectory);
        while (dirInfo is not null && !File.Exists(Path.Combine(dirInfo.FullName, "WowUI.slnx")))
        {
            dirInfo = dirInfo.Parent;
        }
        var outDir = Path.Combine(dirInfo!.FullName, "artifacts", "verify", "arcdesign");
        Directory.CreateDirectory(outDir);

        var theme = config.Theme.Value;
        var alias = theme.Alias;
        var arcToken = ArcGlobalToken.FromAlias(in alias);
        pipeline.ClearColorRgba = arcToken.Background.Packed;

        foreach (var page in Enum.GetValues<ArcGalleryPage>())
        {
            showcase.ActivePage = page;
            scheduler.FlushFrame();
            ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
            showcase.ApplyTheme(arena, config);
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 1280f, Height = 820f, Background = arcToken.Background });
            StyleResolver.SetInlineStyle(arena, showcase.RootNode, new StyleDeclaration { Width = 1280f, Height = 820f });
            StyleResolver.ResolveTree(arena, root);
            arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);

            _ = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);
            StyleResolver.ResolveTree(arena, root);
            arena.MarkDirty(root, DirtyFlags.Layout | DirtyFlags.Paint);
            var metrics = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);

            Assert.True(metrics.DrawCommands > 50, $"Page {page} produced too few draw commands ({metrics.DrawCommands}).");
            var path = Path.Combine(outDir, $"arc-page-{page.ToString().ToLowerInvariant()}.png");
            Assert.True(backend.SaveSnapshotPng(path), $"Failed to save {path}.");
        }

        showcase.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void ArcAuditRegressions_SinglePassPercent_BindValueIncremental_DarkTokens_ColorPicker_SelectPortal_AndOverlays()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        var lightCfg = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var darkCfg = new ArcConfigProvider(ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Violet }, scheduler);

        // 1. Single-pass first-frame layout for percentage-width components (zero collapse without second ResolveTree)
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var host = arena.CreateNode(ElementTag.Div, "Host");
            arena.AppendChild(root, host);

            var progress = new ArcProgress { Value = 76f, ShowLabel = true, Label = "Build", Config = lightCfg };
            var hero = new ArcHeroSectionBlock { Config = lightCfg };
            var radioCards = new ArcRadioCards<string>
            {
                Options = [new("a", "Standard", "Default"), new("b", "Compact", "Dense")],
                Value = "a",
                Config = lightCfg
            };
            var nav = new ArcMobileNavbar { Title = "Settings", Config = lightCfg };
            var avatar = new ArcAvatar { Name = "Ada Lovelace", Size = ArcAvatarSize.LG, StatusDot = ArcPresenceStatus.Online, Config = lightCfg };
            var sep = new ArcRibbonSeparator { Config = lightCfg };

            progress.Mount(arena, host);
            hero.Mount(arena, host);
            radioCards.Mount(arena, host);
            nav.Mount(arena, host);
            avatar.Mount(arena, host);
            sep.Mount(arena, host);

            var theme = lightCfg.Theme.Value;
            ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, lightCfg.StyleCache, lightCfg);
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 900f, Height = 800f });
            StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { IsFlexRow = false, FlexGrow = 1f });
            StyleResolver.ResolveTree(arena, root);
            layout.ComputeLayout(arena, root, 900f, 800f);

            Assert.True(arena.GetBoxModel(hero.RootNode).BorderBox.Width > 800f, "ArcHeroSectionBlock collapsed on Frame 1.");
            Assert.True(arena.GetBoxModel(radioCards.RootNode).BorderBox.Width > 800f, "ArcRadioCards collapsed on Frame 1.");
            Assert.True(arena.GetBoxModel(nav.RootNode).BorderBox.Width > 800f, "ArcMobileNavbar collapsed on Frame 1.");
            Assert.Equal(avatar.EffectiveSizePx, arena.GetBoxModel(avatar.RootNode).BorderBox.Width, precision: 1);
            Assert.True(arena.GetBoxModel(sep.RootNode).BorderBox.Height >= 18f, "ArcRibbonSeparator collapsed to 0 height.");

            progress.Unmount(arena);
            hero.Unmount(arena);
            radioCards.Unmount(arena);
            nav.Unmount(arena);
            avatar.Unmount(arena);
            sep.Unmount(arena);
        }

        // 2. Dark mode GlassTrackBg contrast & standalone dark ArcIcon visibility
        {
            var darkGlobal = ArcThemeConfig.DarkCompact.ResolveArcToken();
            var specialToken = ArcSpecialToken.FromGlobal(in darkGlobal);
            Assert.True(specialToken.GlassTrackBg.R < 60 && specialToken.GlassTrackBg.G < 60 && specialToken.GlassTrackBg.B < 60,
                $"Dark GlassTrackBg should be dark neutral, got #{specialToken.GlassTrackBg.R:X2}{specialToken.GlassTrackBg.G:X2}{specialToken.GlassTrackBg.B:X2}.");

            var darkOverlay = ArcOverlayToken.FromGlobal(in darkGlobal);
            Assert.True(darkOverlay.TooltipBg.R < 80 && darkOverlay.TooltipBg.G < 80 && darkOverlay.TooltipBg.B < 80,
                $"Dark TooltipBg should use elevated dark surface, got #{darkOverlay.TooltipBg.R:X2}{darkOverlay.TooltipBg.G:X2}{darkOverlay.TooltipBg.B:X2}.");
            Assert.True(darkOverlay.TooltipForeground.R > 180 && darkOverlay.TooltipForeground.G > 180 && darkOverlay.TooltipForeground.B > 180,
                "Dark TooltipForeground should use high-contrast light text.");

            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var icon = new ArcIcon { Name = ArcIconName.Sparkles, Size = 20f, Config = darkCfg };
            icon.Mount(arena, root);
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, darkCfg);
            Assert.True(VectorPathTable.For(arena).TryGet(arena, icon.RootNode, out var spec) && spec?.Layers is { Length: 1 });
            var stroke = ColorRgba.FromPacked(spec!.Layers![0].StrokeRgba);
            Assert.False(spec.Layers[0].UseCurrentColorForStroke);
            Assert.True(stroke.R > 180 && stroke.G > 180 && stroke.B > 180, "Standalone dark ArcIcon should use bright foreground stroke.");
            icon.Unmount(arena);
        }

        // 3. ArcColorPicker 2D SV gradient overlay + hue spectrum + clean unmount
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var picker = new ArcColorPicker { Value = ColorRgba.FromHex("#7747FF"), Open = true, Config = lightCfg };
            picker.Mount(arena, root);
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, lightCfg);
            var vecTable = VectorPathTable.For(arena);
            Assert.True(vecTable.Count >= 2, $"Expected both Hue and 2D SV gradient path layers, got {vecTable.Count}.");
            picker.Unmount(arena);
            Assert.Equal(0, vecTable.Count);
        }

        // 4. Compiled .wowui bind:value incremental typing & Backspace across ArcCombobox + ArcSelect Portal search
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var focus = new FocusManager(arena);
            using var overlays = WowUI.Controls.PortalOverlayManager.Create(arena, root, focus);

            var combo = new ArcCombobox
            {
                Open = true,
                Options = [new("a", "Apple"), new("b", "Banana")],
                Config = lightCfg
            };
            combo.Mount(arena, root);
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, lightCfg);
            foreach (var ch in "Ban")
            {
                arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, combo.InputNode) { Text = ch.ToString(), IsIncrementalTextInput = true });
            }
            scheduler.FlushFrame();
            Assert.Equal("Ban", combo.Query);
            arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, combo.InputNode) { KeyCode = (ushort)VirtualKey.Backspace });
            scheduler.FlushFrame();
            Assert.Equal("Ba", combo.Query);
            combo.Unmount(arena);

            var sel = new ArcSelect<string>
            {
                Open = true,
                Searchable = true,
                OverlayManager = overlays,
                Options = [new("1", "Alpha", "First", ArcIconName.Star), new("2", "Beta", "Second", ArcIconName.Check)],
                Config = lightCfg
            };
            sel.Mount(arena, root);
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, lightCfg);
            Assert.True(overlays.Count == 1);
            var portalSearch = FindFirstByTag(arena, overlays.OverlayLayerRoot, ElementTag.Input);
            Assert.False(portalSearch.IsNone, "ArcSelect Portal mode must render Searchable <input>.");
            arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, portalSearch) { Text = "Be", IsIncrementalTextInput = true });
            scheduler.FlushFrame();
            Assert.Equal("Be", sel.SearchQuery);
            sel.Unmount(arena);
        }

        // 5. Viewport-anchored ArcDrawer fills full 1280x760 height + PendingAnchorReposition snaps initial open DropdownMenu
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var host = arena.CreateNode(ElementTag.Div, "Host");
            arena.AppendChild(root, host);
            var focus = new FocusManager(arena);
            using var overlays = WowUI.Controls.PortalOverlayManager.Create(arena, root, focus);

            var drawer = new ArcDrawer { Open = true, Title = "Inspector", SizePx = 380f, OverlayManager = overlays, Config = lightCfg };
            drawer.Mount(arena, host);
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 1280f, Height = 760f });
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, lightCfg);
            layout.ComputeLayout(arena, root, 1280f, 760f);
            Assert.Equal(760f, arena.GetBoxModel(drawer.DrawerNode).BorderBox.Height, precision: 1);
            drawer.Unmount(arena);

            var menu = new ArcDropdownMenu
            {
                Open = true,
                TriggerLabel = "Actions",
                OverlayManager = overlays,
                Items = [new("1", "New")],
                Config = lightCfg
            };
            StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { Padding = new EdgeInsets(120f, 0f, 0f, 200f) });
            menu.Mount(arena, host);
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, lightCfg);
            Assert.True(overlays.HasPendingAnchorReposition);
            layout.ComputeLayout(arena, root, 1280f, 760f);
            var repositioned = overlays.SyncPendingAnchors(new LayoutRect(0f, 0f, 1280f, 760f));
            Assert.Equal(1, repositioned);
            Assert.False(overlays.HasPendingAnchorReposition);
            layout.ComputeLayout(arena, root, 1280f, 760f);
            var triggerBox = arena.GetBoxModel(menu.TriggerNode).BorderBox;
            var popupBox = arena.GetBoxModel(overlays.Topmost!.ContentNode).BorderBox;
            Assert.True(popupBox.X >= triggerBox.X - 2f && popupBox.Y >= triggerBox.Y + triggerBox.Height,
                $"Expected popup below trigger ({triggerBox.X},{triggerBox.Y + triggerBox.Height}), got ({popupBox.X},{popupBox.Y}).");
            menu.Unmount(arena);
        }

        // 6. ArcTimePicker clamps width and auto-scrolls to initial 14:30:45
        {
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var tp = new ArcTimePicker { Open = true, ShowSeconds = true, Value = new TimeOnly(14, 30, 45), Config = lightCfg };
            tp.Mount(arena, root);
            StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 800f, Height = 500f });
            ArcFullThemeRegistry.ApplyFullTheme(arena, root, lightCfg);
            layout.ComputeLayout(arena, root, 800f, 500f);
            var firstScroll = FindFirstByTag(arena, tp.RootNode, ElementTag.ScrollView);
            Assert.False(firstScroll.IsNone);
            Assert.True(LayoutStyleTable.GetScrollState(arena, firstScroll).ScrollOffsetY > 0f, "Hour column should scroll to hour 14.");
            tp.Unmount(arena);
        }
    }

    [Fact]
    public void ArcGalleryShowcase_UiParameterSwitchers_CoverAllThemesAccentsCornersAndRuntimeControls()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "ArcSwitcherRoot");
        var layout = new FlexLayoutEngine();
        using var backend = new SkiaWasmRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var themeChanges = 0;
        var fpsCycles = 0;
        var execToggles = 0;

        var showcase = new ArcGalleryShowcase
        {
            Config = config,
            ShowRuntimeControls = true,
            TargetFpsLabel = "VSync",
            ExecutionModeLabel = "DualThread",
            ThemeChanged = () => themeChanges++,
            OnCycleTargetFps = () => fpsCycles++,
            OnToggleExecutionMode = () => execToggles++
        };
        showcase.Mount(arena, root);
        var theme = config.Theme.Value;
        ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
        showcase.ApplyTheme(arena, config);
        _ = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);

        // Theme appearance & density switches
        showcase.SelectDark();
        Assert.Equal(ArcAppearance.Dark, config.CurrentConfig.Appearance);
        showcase.SelectCompactDensity();
        Assert.Equal(ArcDensity.Compact, config.CurrentConfig.Density);
        showcase.SelectDefaultDensity();
        Assert.Equal(ArcDensity.Default, config.CurrentConfig.Density);
        showcase.SelectLight();
        Assert.Equal(ArcAppearance.Light, config.CurrentConfig.Appearance);

        // All 8 accent presets
        foreach (var preset in Enum.GetValues<ArcAccentPreset>())
        {
            showcase.SelectAccent(preset);
            Assert.Equal(preset, config.CurrentConfig.Accent);
            Assert.Equal(preset, showcase.ActiveAccent);
        }

        // All 4 corner styles
        ArcCornerStyle[] corners =
        [
            ArcCornerStyle.AntD,
            ArcCornerStyle.Compact,
            ArcCornerStyle.Square,
            ArcCornerStyle.ArcOriginal
        ];
        string[] expectedCornerLabels = ["AntD", "Compact", "Square", "Original"];
        for (var i = 0; i < corners.Length; i++)
        {
            showcase.SelectCornerStyle(corners[i]);
            Assert.Equal(corners[i], config.CurrentConfig.CornerStyle);
            Assert.Equal(corners[i], showcase.ActiveCornerStyle);
            Assert.Equal(expectedCornerLabels[i], ArcGalleryShowcase.FormatCornerStyle(corners[i]));
        }

        // Runtime FPS & execution mode controls
        showcase.HandleCycleTargetFps();
        showcase.TargetFpsLabel = "120 FPS";
        showcase.IsCustomFps = true;
        showcase.HandleToggleExecutionMode();
        showcase.ExecutionModeLabel = "SingleThread";
        showcase.IsSingleThreaded = true;
        Assert.Equal(1, fpsCycles);
        Assert.Equal(1, execToggles);

        // Reset restores LightDefault (Light / Default / Neutral / AntD)
        showcase.ResetThemeOptions();
        Assert.Equal(ArcAppearance.Light, config.CurrentConfig.Appearance);
        Assert.Equal(ArcDensity.Default, config.CurrentConfig.Density);
        Assert.Equal(ArcAccentPreset.Neutral, config.CurrentConfig.Accent);
        Assert.Equal(ArcCornerStyle.AntD, config.CurrentConfig.CornerStyle);
        Assert.True(themeChanges >= 17);

        scheduler.FlushFrame();
        var updatedTheme = config.Theme.Value;
        ArcFullThemeRegistry.RegisterAllSheets(arena, in updatedTheme, config.StyleCache, config);
        showcase.ApplyTheme(arena, config);
        var metrics = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);
        Assert.True(metrics.DrawCommands > 50);

        showcase.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    private static NodeId FindFirstByTag(NodeArena arena, NodeId node, ElementTag tag)
    {
        if (!arena.IsAlive(node)) return NodeId.None;
        if (arena.GetTag(node) == tag) return node;
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstByTag(arena, child, tag);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }
}
