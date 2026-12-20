using WowUI.AntDesign;
using WowUI.AntDesign.Charts;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Gallery;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class GalleryDemoTests
{
    private sealed class NullRenderBackend : IRenderBackend
    {
        public string BackendName => "NullTestBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private long _ticks = TimeSpan.FromHours(10).Ticks;
        public override long GetTimestamp() => _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
    }

    private static (NodeArena Arena, NodeId Root, ReactiveScheduler Scheduler, FlexLayoutEngine Layout, RenderFramePipeline Pipeline, FocusManager Focus, PortalOverlayManager Overlays, AnimationController Animations, FakeTimeProvider Clock, NullRenderBackend Backend) CreateHarness()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        var backend = new NullRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        pipeline.Animations = animations;
        var root = arena.CreateNode(ElementTag.Root, "TestGalleryRoot");
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
        var focus = new FocusManager(arena);
        var overlays = PortalOverlayManager.Create(arena, root, focus);
        var clock = new FakeTimeProvider();
        return (arena, root, scheduler, layout, pipeline, focus, overlays, animations, clock, backend);
    }

    [Fact]
    public void GalleryApp_AllSevenPages_MountLayoutThemeAndDisposeCleanly()
    {
        var (arena, root, scheduler, _, pipeline, focus, overlays, animations, clock, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;

        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, clock);
        gallery.UpdateViewport(1360f, 840f);

        GalleryPage[] allPages =
        [
            GalleryPage.Overview,
            GalleryPage.General,
            GalleryPage.Layout,
            GalleryPage.Navigation,
            GalleryPage.DataEntry,
            GalleryPage.DataDisplay,
            GalleryPage.Feedback
        ];

        GalleryThemeMode[] modes = [GalleryThemeMode.Light, GalleryThemeMode.Dark, GalleryThemeMode.DarkCompact];

        foreach (var page in allPages)
        {
            gallery.NavigateTo(page);
            Assert.Equal(page, gallery.ActivePage);

            foreach (var mode in modes)
            {
                gallery.SetTheme(mode, mode == GalleryThemeMode.DarkCompact ? ColorRgba.FromHex("#722ED1") : ColorRgba.FromHex("#1677FF"), motion: mode != GalleryThemeMode.DarkCompact);
                var metrics = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
                gallery.SyncAfterLayout();
                Assert.True(metrics.DrawCommands > 0, $"Expected draw commands on page {page} in mode {mode}.");
            }

            if (page == GalleryPage.Overview)
            {
                Assert.NotNull(gallery.VirtualTable);
                Assert.Equal(10_000, gallery.VirtualTable!.ProcessedRows.Count);
                var mounted = gallery.VirtualTable.VirtualList?.MountedItemCount ?? 0;
                Assert.InRange(mounted, 6, 20);
            }
        }

        Assert.Equal(0, overlays.Count);
        gallery.Dispose();
        Assert.Equal(NodeId.None, gallery.ShellNode);
    }

    [Fact]
    public void GalleryApp_InteractiveFlowsAcrossAllPages_Succeed()
    {
        var (arena, root, scheduler, _, pipeline, focus, overlays, animations, clock, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;
        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, clock);
        gallery.UpdateViewport(1360f, 840f);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

        // 1. Overview: Form submit + Modal + Drawer + Tour + AntApp.UseApp()
        Assert.NotNull(gallery.DemoForm);
        Assert.True(gallery.DemoForm!.Submit());

        gallery.Modal!.Open = true;
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        Assert.True(overlays.HasOpenOverlays);
        Assert.True(overlays.HandleKeyDown(VirtualKey.Escape));
        Assert.False(gallery.Modal.Open);

        gallery.Drawer!.Open = true;
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        Assert.True(overlays.HasOpenOverlays);
        Assert.True(overlays.HandleKeyDown(VirtualKey.Escape));

        gallery.Tour!.Open = true;
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        Assert.True(gallery.Tour.IsActive);
        gallery.Tour.Next();
        gallery.Tour.Next();
        gallery.Tour.Next();
        Assert.False(gallery.Tour.IsActive);

        var appCtx = AntAppContext.UseApp(arena);
        var confirmHandle = appCtx.Modal.Confirm("Deploy?", "Verify imperative AntApp modal.");
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        Assert.True(confirmHandle.IsOpen);
        confirmHandle.Destroy();
        Assert.False(confirmHandle.IsOpen);

        // 2. Layout: Splitter drag & collapse
        gallery.NavigateTo(GalleryPage.Layout);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        Assert.NotNull(gallery.Splitter);
        var initialLeft = gallery.Splitter!.PanelSizes[0];
        Assert.True(gallery.Splitter.BeginDrag(0, 210f));
        gallery.Splitter.UpdateDrag(260f);
        gallery.Splitter.EndDrag();
        Assert.True(gallery.Splitter.PanelSizes[0] > initialLeft);
        gallery.Splitter.ToggleCollapse(0);
        Assert.Equal(0f, gallery.Splitter.PanelSizes[0]);
        gallery.Splitter.ToggleCollapse(0);
        Assert.True(gallery.Splitter.PanelSizes[0] > 0f);

        // 3. Navigation: Dropdown, DropdownButton, Steps, Pagination, Tabs, Anchor
        gallery.NavigateTo(GalleryPage.Navigation);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.Dropdown!.SetOpen(true);
        Assert.True(gallery.Dropdown.IsOpen);
        Assert.True(overlays.HasOpenOverlays);
        gallery.Dropdown.SetOpen(false);

        Assert.NotNull(gallery.DropdownButton?.DropdownRef);
        gallery.DropdownButton!.DropdownRef!.SetOpen(true);
        Assert.True(overlays.HasOpenOverlays);
        gallery.DropdownButton.DropdownRef.SetOpen(false);

        gallery.Steps!.Current = 2;
        gallery.Pagination!.GoToPage(4);
        Assert.Equal(4, gallery.Pagination!.ActiveCurrent);
        gallery.DataTabs!.ActiveKey = "t2";
        Assert.Equal("t2", gallery.DataTabs.ActiveKey);

        // 4. DataEntry: Pickers, Cascader, TreeSelect, Transfer, Upload, Slider, Rate
        gallery.NavigateTo(GalleryPage.DataEntry);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.DatePicker!.OpenPanel();
        Assert.True(gallery.DatePicker.IsPanelOpen);
        Assert.True(overlays.HasOpenOverlays);
        gallery.DatePicker.ClosePanel();

        gallery.TimePicker!.OpenPanel();
        Assert.True(gallery.TimePicker.IsPanelOpen);
        gallery.TimePicker.ClosePanel();

        gallery.ColorPicker!.OpenPanel();
        Assert.True(gallery.ColorPicker.IsPanelOpen);
        gallery.ColorPicker.SetColor(ColorRgba.FromHex("#722ED1"));
        Assert.Equal("#722ED1", gallery.ColorPicker.FormattedColor);
        gallery.ColorPicker.ClosePanel();

        gallery.Cascader!.OpenDropdown();
        Assert.True(gallery.Cascader.IsDropdownOpen);
        gallery.Cascader.CloseDropdown();

        gallery.TreeSelect!.OpenDropdown();
        Assert.True(gallery.TreeSelect.IsDropdownOpen);
        gallery.TreeSelect.CloseDropdown();

        gallery.Transfer!.ToggleSourceSelect("tokens");
        gallery.Transfer.MoveToTarget();
        Assert.Contains("tokens", gallery.Transfer.TargetKeys);

        var countBefore = gallery.Upload!.FileList.Count;
        Assert.True(gallery.Upload.AddFile(new AntUploadFile("test-1", "report.pdf", 1024)));
        Assert.Equal(countBefore + 1, gallery.Upload.FileList.Count);

        gallery.Slider!.SetValue(80f);
        Assert.Equal(80f, gallery.Slider.CurrentValue);
        gallery.Rate!.SetValue(3.5f);
        Assert.Equal(3.5f, gallery.Rate.CurrentValue);

        // 5. DataDisplay: Calendar, Tree check cascade, Collapse, Carousel, Image preview
        gallery.NavigateTo(GalleryPage.DataDisplay);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.Calendar!.NextMonth();
        Assert.Equal(2027, gallery.Calendar.PanelDate.Year);
        Assert.Equal(1, gallery.Calendar.PanelDate.Month);

        gallery.Tree!.ToggleCheck("antd");
        Assert.Contains("src", gallery.Tree.CheckedKeys);

        gallery.Collapse!.ToggleKey("c2");
        Assert.Equal(["c2"], gallery.Collapse.ActiveKeys);

        gallery.Carousel!.Next();
        Assert.Equal(1, gallery.Carousel.CurrentIndex);

        gallery.PreviewImage!.OpenPreview();
        Assert.True(gallery.PreviewImage.IsPreviewOpen);
        Assert.True(overlays.HasOpenOverlays);
        gallery.PreviewImage.ZoomIn();
        gallery.PreviewImage.RotateRight();
        gallery.PreviewImage.ClosePreview();

        // 6. Feedback: Popconfirm, Scroll + BackTop visibility
        gallery.NavigateTo(GalleryPage.Feedback);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.Popconfirm!.SetOpen(true);
        Assert.True(gallery.Popconfirm.IsOpen);
        Assert.True(overlays.HasOpenOverlays);
        gallery.Popconfirm.Confirm();
        Assert.False(gallery.Popconfirm.IsOpen);

        Assert.False(gallery.BackTop!.IsVisible);
        gallery.ContentScrollView!.ScrollTo(0f, 360f, animated: false);
        gallery.SyncAfterScroll();
        Assert.True(gallery.BackTop.IsVisible);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        // Popconfirm.Confirm() triggered an AntMessage toast overlay; verify and clear it cleanly.
        Assert.Equal(OverlayKind.Toast, overlays.Topmost?.Kind);
        gallery.MessageHost!.Clear();
        Assert.Equal(0, overlays.Count);
    }

    [Fact]
    public void AntWatermark_IgnoreHitTest_AllowsClickThroughToWrappedButton()
    {
        var (arena, root, scheduler, layout, pipeline, focus, overlays, animations, clock, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;
        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, clock, initialPage: GalleryPage.Feedback);
        gallery.UpdateViewport(1360f, 840f);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

        gallery.ContentScrollView!.ScrollTo(0f, 360f, animated: false);
        gallery.SyncAfterLayout();
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

        var btn = gallery.WatermarkInnerButton!;
        var btnViewportRect = OverlayPositioner.ComputeNodeViewportRect(arena, btn.RootNode);
        Assert.True(btnViewportRect.Width > 40f && btnViewportRect.Height > 16f);

        var cx = btnViewportRect.X + btnViewportRect.Width * 0.5f;
        var cy = btnViewportRect.Y + btnViewportRect.Height * 0.5f;
        var hit = layout.HitTest(arena, root, cx, cy);
        Assert.False(hit.IsNone);

        // Hit node must be the button or one of its descendants, never the watermark overlay.
        var isButtonOrDescendant = false;
        var cur = hit;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == btn.RootNode)
            {
                isButtonOrDescendant = true;
                break;
            }
            cur = arena.GetTopology(cur).Parent;
        }
        Assert.True(isButtonOrDescendant, $"Expected hit on wrapped AntButton, got '{arena.GetDebugName(hit)}'.");
    }

    [Fact]
    public void AntProgressAndAntSkeleton_PercentWidths_ComputePositiveLayoutRectsInLightAndDark()
    {
        var (arena, root, scheduler, layout, pipeline, _, _, _, _, backend) = CreateHarness();
        using var _b = backend;

        ConfigProvider config;
        var container = arena.CreateNode(ElementTag.Div, "Container");
        ref var cSpec = ref arena.GetLayoutSpec(container);
        cSpec.Width = 500f;
        cSpec.HasExplicitWidth = true;
        arena.AppendChild(root, container);

        AntProgress progress;
        AntSkeleton skeleton;
        using (scheduler.EnterScope())
        {
            config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            progress = new AntProgress { Type = AntProgressType.Line, Percent = 60f, Config = config };
            skeleton = new AntSkeleton { Loading = true, Avatar = true, Title = true, Paragraph = true, ParagraphRows = 3, Config = config };
            progress.Mount(arena, container);
            skeleton.Mount(arena, container);
            scheduler.FlushFrame();
        }

        AntdFullThemeRegistry.ApplyFullTheme(arena, root, config.Theme.Value, config.StyleCache, config);
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 16.0);

        // Verify .ant-progress-bg has ~60% of .ant-progress-inner width (> 150px) and 8px height
        var fillNode = FindFirstNodeWithClass(arena, progress.RootNode, CssAtomRegistry.Intern("ant-progress-bg"));
        var trackNode = FindFirstNodeWithClass(arena, progress.RootNode, CssAtomRegistry.Intern("ant-progress-inner"));
        Assert.False(fillNode.IsNone);
        Assert.False(trackNode.IsNone);
        var trackBox = arena.GetBoxModel(trackNode).BorderBox;
        var fillBox = arena.GetBoxModel(fillNode).BorderBox;
        Assert.True(trackBox.Width > 300f, $"Track width was {trackBox.Width}");
        Assert.InRange(fillBox.Width / trackBox.Width, 0.55f, 0.65f);
        Assert.Equal(8f, fillBox.Height, precision: 1);

        // Verify AntSkeleton title (38%) and 3 paragraph bars (100%, 100%, 61%) have positive widths & 16px heights
        var titleNode = FindFirstNodeWithClass(arena, skeleton.RootNode, CssAtomRegistry.Intern("ant-skeleton-title"));
        Assert.False(titleNode.IsNone);
        var titleBox = arena.GetBoxModel(titleNode).BorderBox;
        Assert.True(titleBox.Width > 100f && titleBox.Height >= 15f, $"Skeleton title box: {titleBox.Width}x{titleBox.Height}");

        var lines = new List<NodeId>();
        CollectNodesWithClass(arena, skeleton.RootNode, CssAtomRegistry.Intern("ant-skeleton-line"), lines);
        Assert.Equal(3, lines.Count);
        var line0Box = arena.GetBoxModel(lines[0]).BorderBox;
        var line2Box = arena.GetBoxModel(lines[2]).BorderBox;
        Assert.True(line0Box.Width > 300f && line0Box.Height >= 15f);
        Assert.InRange(line2Box.Width / line0Box.Width, 0.58f, 0.64f);
    }

    [Fact]
    public void OverlayComponents_ForwardExternalOverlayManagerAndPreserveDarkTheme()
    {
        var (arena, root, scheduler, _, pipeline, focus, overlays, _, _, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;

        ConfigProvider darkConfig;
        AntDatePicker? datePicker = null;
        AntRangePicker? rangePicker = null;
        AntTimeRangePicker? timeRangePicker = null;
        AntDropdownButton? dropdownButton = null;
        AntButton? darkReferenceButton = null;

        using (scheduler.EnterScope())
        {
            darkConfig = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
            var provider = new AntConfigProvider
            {
                Provider = darkConfig,
                DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                {
                    darkReferenceButton = new AntButton { Text = "Ref", Type = AntButtonType.Default };
                    darkReferenceButton.Mount(ctx.Arena, parent, before);

                    datePicker = new AntDatePicker { OverlayManager = overlays };
                    datePicker.Mount(ctx.Arena, parent, before);

                    rangePicker = new AntRangePicker { OverlayManager = overlays };
                    rangePicker.Mount(ctx.Arena, parent, before);

                    timeRangePicker = new AntTimeRangePicker { OverlayManager = overlays };
                    timeRangePicker.Mount(ctx.Arena, parent, before);

                    dropdownButton = new AntDropdownButton
                    {
                        OverlayManager = overlays,
                        Text = "Split",
                        MenuItems = [new AntMenuItem("a", "Action A")]
                    };
                    dropdownButton.Mount(ctx.Arena, parent, before);
                }
            };
            provider.Mount(arena, root);
            scheduler.FlushFrame();
        }

        AntdFullThemeRegistry.ApplyFullTheme(arena, root, darkConfig.Theme.Value, darkConfig.StyleCache, darkConfig);
        _ = pipeline.TickFrame(root, 1280f, 800f, 1f, 16.0);
        var darkBtnBgBefore = arena.GetVisualStyle(darkReferenceButton!.RootNode).BackgroundRgba;

        // Open DatePicker WITHOUT explicit Config property set on DatePicker -> must NOT clobber dark AntButton stylesheet!
        datePicker!.OpenPanel();
        Assert.Equal(1, overlays.Count);
        StyleResolver.ResolveTree(arena, root);
        var darkBtnBgAfter = arena.GetVisualStyle(darkReferenceButton.RootNode).BackgroundRgba;
        Assert.Equal(darkBtnBgBefore, darkBtnBgAfter);
        datePicker.ClosePanel();

        // AntDropdownButton must forward external OverlayManager to its inner AntDropdown
        dropdownButton!.DropdownRef!.SetOpen(true);
        Assert.Equal(1, overlays.Count);
        dropdownButton.DropdownRef.SetOpen(false);
        Assert.Equal(0, overlays.Count);
    }

    [Fact]
    public void M11InputComponents_LiveIncrementalTypingAndBackspace_UpdateValues()
    {
        var (arena, root, scheduler, _, _, _, overlays, _, _, _) = CreateHarness();
        using var _o = overlays;

        var ta = new AntTextArea { MaxLength = 12 };
        var pwd = new AntInputPassword();
        var search = new AntInputSearch();
        var otp = new AntInputOtp { Length = 4 };
        var ac = new AntAutoComplete { OverlayManager = overlays, Options = [new AntAutoCompleteOption("wow@ui.dev")] };
        var mentions = new AntMentions { OverlayManager = overlays, Options = [new AntMentionOption("impeller")] };

        using (scheduler.EnterScope())
        {
            ta.Mount(arena, root);
            pwd.Mount(arena, root);
            search.Mount(arena, root);
            otp.Mount(arena, root);
            ac.Mount(arena, root);
            mentions.Mount(arena, root);
            scheduler.FlushFrame();
        }

        void TypeChars(NodeId target, string chars)
        {
            foreach (var ch in chars)
            {
                arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, target) { Text = ch.ToString() });
            }
        }
        void PressBackspace(NodeId target)
            => arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, target) { KeyCode = (ushort)VirtualKey.Backspace });

        var taInput = FindFirstTag(arena, ta.RootNode, ElementTag.Input);
        TypeChars(taInput, "Hello");
        PressBackspace(taInput);
        Assert.Equal("Hell", ta.TextValue);

        var pwdInput = FindFirstTag(arena, pwd.RootNode, ElementTag.Input);
        TypeChars(pwdInput, "abc");
        PressBackspace(pwdInput);
        Assert.Equal("ab", pwd.PasswordValue);
        Assert.Equal("••", pwd.DisplayValue);

        var searchInput = FindFirstTag(arena, search.RootNode, ElementTag.Input);
        TypeChars(searchInput, "gpu");
        PressBackspace(searchInput);
        Assert.Equal("gp", search.Query);

        TypeChars(otp.RootNode, "12345");
        Assert.Equal("1234", otp.OtpValue);
        PressBackspace(otp.RootNode);
        Assert.Equal("123", otp.OtpValue);

        var acInput = FindFirstTag(arena, ac.RootNode, ElementTag.Input);
        TypeChars(acInput, "wow");
        Assert.Equal("wow", ac.TextValue);
        Assert.True(ac.IsDropdownOpen);
        PressBackspace(acInput);
        Assert.Equal("wo", ac.TextValue);

        var mInput = FindFirstTag(arena, mentions.RootNode, ElementTag.Input);
        TypeChars(mInput, "@imp");
        Assert.Equal("@imp", mentions.TextValue);
        Assert.True(mentions.IsPopupOpen);
        PressBackspace(mInput);
        Assert.Equal("@im", mentions.TextValue);
    }

    [Fact]
    public void GalleryInputRouter_LivePointerClicksDragsTypingAndOverlays_AllRespond()
    {
        var (arena, root, scheduler, layout, pipeline, focus, overlays, animations, clock, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;

        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, clock);
        gallery.UpdateViewport(1360f, 840f);

        GalleryInputRouter? router = null;
        var isCaptured = false;
        router = new GalleryInputRouter(
            arena,
            root,
            layout,
            pipeline,
            focus,
            overlays,
            gallery,
            capturePointer: () => isCaptured = true,
            // Reproduce Win32 ReleaseCapture() synchronously firing WM_CAPTURECHANGED -> OnPointerCaptureLost!
            releasePointer: () =>
            {
                if (isCaptured)
                {
                    isCaptured = false;
                    router!.OnPointerCaptureLost();
                }
            });

        void Tick(int frames = 2)
        {
            for (var i = 0; i < frames; i++)
            {
                gallery.Tick(16.0);
                _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
                gallery.SyncAfterLayout();
            }
        }

        (float X, float Y) CenterOf(NodeId node)
        {
            var r = OverlayPositioner.ComputeNodeViewportRect(arena, node);
            Assert.True(r.Width > 0f && r.Height > 0f, $"Node '{arena.GetDebugName(node)}' had empty rect {r.Width}x{r.Height}.");
            return (r.X + r.Width * 0.5f, r.Y + r.Height * 0.5f);
        }

        void ClickAt(float x, float y)
        {
            router!.OnPointerMoved(x, y);
            router.OnPointerDown(x, y);
            router.OnPointerUp(x, y);
            Tick();
        }

        void ClickNode(NodeId node)
        {
            var (x, y) = CenterOf(node);
            ClickAt(x, y);
        }

        NodeId FindNodeByText(NodeId scope, string text)
        {
            if (scope.IsNone || !arena.IsAlive(scope)) return NodeId.None;
            if (string.Equals(arena.GetText(scope), text, StringComparison.Ordinal)) return scope;
            var ch = arena.GetTopology(scope).FirstChild;
            while (!ch.IsNone)
            {
                var found = FindNodeByText(ch, text);
                if (!found.IsNone) return found;
                ch = arena.GetTopology(ch).NextSibling;
            }
            return NodeId.None;
        }

        Tick();

        // 1. Top Theme Editor Bar clicks (Light / Dark / Dark + Compact / Motion Switch)
        ClickNode(gallery.DarkThemeButton!.RootNode);
        Assert.Equal(GalleryThemeMode.Dark, gallery.ThemeMode);

        ClickNode(gallery.CompactThemeButton!.RootNode);
        Assert.Equal(GalleryThemeMode.DarkCompact, gallery.ThemeMode);

        ClickNode(gallery.LightThemeButton!.RootNode);
        Assert.Equal(GalleryThemeMode.Light, gallery.ThemeMode);

        ClickNode(gallery.MotionSwitch!.RootNode);
        Assert.False(gallery.MotionEnabled);
        ClickNode(gallery.MotionSwitch.RootNode);
        Assert.True(gallery.MotionEnabled);

        // 2. Left sidebar AntMenu clicks switching ALL 7 pages + Sider collapse button
        (string Label, GalleryPage Expected)[] navTargets =
        [
            ("General & Other", GalleryPage.General),
            ("Layout", GalleryPage.Layout),
            ("Navigation", GalleryPage.Navigation),
            ("Data Entry", GalleryPage.DataEntry),
            ("Data Display", GalleryPage.DataDisplay),
            ("Feedback", GalleryPage.Feedback),
            ("Overview", GalleryPage.Overview)
        ];
        foreach (var (label, expected) in navTargets)
        {
            var menuTextNode = FindNodeByText(gallery.NavMenu!.RootNode, label);
            Assert.False(menuTextNode.IsNone, $"Could not find sidebar menu text '{label}'.");
            ClickNode(menuTextNode);
            Assert.Equal(expected, gallery.ActivePage);
        }

        var siderTrigger = FindFirstNodeWithClass(arena, gallery.Sider!.RootNode, CssAtomRegistry.Intern("ant-layout-sider-trigger"));
        Assert.False(siderTrigger.IsNone);
        ClickNode(siderTrigger);
        Assert.True(gallery.Sider.IsCollapsed);
        ClickNode(siderTrigger);
        Assert.False(gallery.Sider.IsCollapsed);

        // 3. Overview interactive clicks: Tabs, Modal (+ Confirm inside Modal), Drawer (+ Close inside Drawer), Popover (+ click outside), Select (+ option inside dropdown), Input typing
        var catalogTab = FindNodeByText(gallery.DataTabs!.RootNode, "AntD 70 Catalog");
        Assert.False(catalogTab.IsNone);
        ClickNode(catalogTab);
        Assert.Equal("categories", gallery.DataTabs.ActiveKey);

        var modalBtn = FindNodeByText(gallery.ShellNode, "Modal");
        Assert.False(modalBtn.IsNone);
        ClickNode(modalBtn);
        Assert.True(gallery.Modal!.Open);
        Assert.True(overlays.HasOpenOverlays);
        var confirmBtn = FindNodeByText(overlays.OverlayLayerRoot, "Confirm");
        Assert.False(confirmBtn.IsNone);
        ClickNode(confirmBtn);
        Assert.False(gallery.Modal.Open);
        gallery.MessageHost!.Clear();
        Tick();

        var drawerBtn = FindNodeByText(gallery.ShellNode, "Drawer");
        Assert.False(drawerBtn.IsNone);
        ClickNode(drawerBtn);
        Assert.True(gallery.Drawer!.Open);
        var drawerClose = FindFirstNodeWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-drawer-close"));
        Assert.False(drawerClose.IsNone);
        ClickNode(drawerClose);
        Assert.False(gallery.Drawer.Open);
        gallery.MessageHost.Clear();
        Tick();

        var popoverBtn = FindNodeByText(gallery.ShellNode, "Popover");
        Assert.False(popoverBtn.IsNone);
        ClickNode(popoverBtn);
        Assert.True(gallery.Popover!.Open);
        ClickAt(8f, 8f); // click outside dismisses popover
        Assert.False(gallery.Popover.Open);

        ClickNode(gallery.BackendSelect!.RootNode);
        Assert.True(gallery.BackendSelect.IsOpen);
        var metalOpt = FindNodeByText(overlays.OverlayLayerRoot, "Metal (macOS / iOS)");
        Assert.False(metalOpt.IsNone);
        ClickNode(metalOpt);
        Assert.Equal("metal", gallery.BackendSelect.Value);

        ClickNode(gallery.ProjectInput!.InputNode);
        var beforeVal = gallery.ProjectInput.Value;
        router.OnTextInput("!");
        Assert.Equal(beforeVal + "!", gallery.ProjectInput.Value);
        router.OnVirtualKeyDown(VirtualKey.Backspace, KeyModifiers.None);
        Assert.Equal(beforeVal, gallery.ProjectInput.Value);

        // 4. Layout: drag AntSplitter bar via real pointer down/move/up
        ClickNode(FindNodeByText(gallery.NavMenu!.RootNode, "Layout"));
        Assert.Equal(GalleryPage.Layout, gallery.ActivePage);
        var barNode = FindFirstNodeWithClass(arena, gallery.Splitter!.RootNode, CssAtomRegistry.Intern("ant-splitter-bar"));
        Assert.False(barNode.IsNone);
        var (bx, by) = CenterOf(barNode);
        var leftBefore = gallery.Splitter.PanelSizes[0];
        router.OnPointerDown(bx, by);
        router.OnPointerMoved(bx + 40f, by);
        router.OnPointerUp(bx + 40f, by);
        Tick();
        Assert.True(gallery.Splitter.PanelSizes[0] > leftBefore + 25f, $"Expected splitter drag to widen left pane from {leftBefore}, got {gallery.Splitter.PanelSizes[0]}.");

        // 5. Navigation: click Dropdown trigger + option inside popup, click Steps item, click Pagination page
        ClickNode(FindNodeByText(gallery.NavMenu.RootNode, "Navigation"));
        Assert.Equal(GalleryPage.Navigation, gallery.ActivePage);
        ClickNode(FindNodeByText(gallery.ShellNode, "Click Dropdown ▾"));
        Assert.True(gallery.Dropdown!.IsOpen);
        var profileOpt = FindNodeByText(overlays.OverlayLayerRoot, "Profile Settings");
        Assert.False(profileOpt.IsNone);
        ClickNode(profileOpt);
        Assert.False(gallery.Dropdown.IsOpen);
        gallery.MessageHost.Clear();

        var stepWaiting = FindNodeByText(gallery.Steps!.RootNode, "Waiting");
        Assert.False(stepWaiting.IsNone);
        ClickNode(stepWaiting);
        Assert.Equal(2, gallery.Steps.Current);

        gallery.ContentScrollView?.ScrollTo(0f, 160f, animated: false);
        Tick();
        var page4Btn = FindNodeByText(gallery.Pagination!.RootNode, "4");
        Assert.False(page4Btn.IsNone);
        ClickNode(page4Btn);
        Assert.Equal(4, gallery.Pagination.ActiveCurrent);

        // 6. Data Entry: click DatePicker + Today inside popup, click ColorPicker + swatch inside popup, click & drag Slider
        ClickNode(FindNodeByText(gallery.NavMenu.RootNode, "Data Entry"));
        Assert.Equal(GalleryPage.DataEntry, gallery.ActivePage);

        ClickNode(gallery.DatePicker!.RootNode);
        Assert.True(gallery.DatePicker.IsPanelOpen);
        var todayBtn = FindNodeByText(overlays.OverlayLayerRoot, "Today");
        Assert.False(todayBtn.IsNone);
        ClickNode(todayBtn);
        Assert.False(gallery.DatePicker.IsPanelOpen);

        ClickNode(gallery.ColorPicker!.RootNode);
        Assert.True(gallery.ColorPicker.IsPanelOpen);
        var swatch = FindFirstNodeWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-color-picker-preset-dot"));
        Assert.False(swatch.IsNone);
        ClickNode(swatch);
        ClickAt(8f, 8f);
        Assert.False(gallery.ColorPicker.IsPanelOpen);

        var (sx, sy) = CenterOf(gallery.Slider!.SliderNode);
        router.OnPointerDown(sx + 60f, sy);
        router.OnPointerMoved(sx + 75f, sy);
        router.OnPointerUp(sx + 75f, sy);
        Tick();
        Assert.True(gallery.Slider.CurrentValue > 75f);

        // 7. Data Display: scroll down to reveal Collapse & Carousel, click Collapse 2nd panel, click Carousel Next, scroll back and click Calendar
        ClickNode(FindNodeByText(gallery.NavMenu.RootNode, "Data Display"));
        Assert.Equal(GalleryPage.DataDisplay, gallery.ActivePage);

        var nextMonthBtn = FindFirstNodeWithClass(arena, gallery.Calendar!.RootNode, CssAtomRegistry.Intern("ant-calendar-nav-btn"));
        Assert.False(nextMonthBtn.IsNone);
        var yearBefore = gallery.Calendar.PanelDate.Year;
        ClickNode(nextMonthBtn); // PrevYear button
        Assert.Equal(yearBefore - 1, gallery.Calendar.PanelDate.Year);

        router.OnMouseWheel(new MouseWheelEvent(600f, 400f, 0f, -8f, -960, false));
        Tick(20);
        ClickNode(FindNodeByText(gallery.Collapse!.RootNode, "Is Native AOT reflection-free?"));
        Assert.Equal(["c2"], gallery.Collapse.ActiveKeys);

        var carouselNext = FindFirstNodeWithClass(arena, gallery.Carousel!.RootNode, CssAtomRegistry.Intern("ant-carousel-next"));
        Assert.False(carouselNext.IsNone);
        ClickNode(carouselNext);
        Assert.Equal(1, gallery.Carousel.CurrentIndex);

        // 8. Feedback: mouse wheel scroll -> BackTop appears -> click BackTop -> scrolls back to top; click Popconfirm -> OK
        ClickNode(FindNodeByText(gallery.NavMenu.RootNode, "Feedback"));
        Assert.Equal(GalleryPage.Feedback, gallery.ActivePage);

        var popconfirmBtn = FindNodeByText(gallery.ShellNode, "Popconfirm");
        Assert.False(popconfirmBtn.IsNone);
        ClickNode(popconfirmBtn);
        Assert.True(gallery.Popconfirm!.IsOpen);
        var okBtn = FindNodeByText(overlays.OverlayLayerRoot, "OK");
        Assert.False(okBtn.IsNone);
        ClickNode(okBtn);
        Assert.False(gallery.Popconfirm.IsOpen);
        gallery.MessageHost.Clear();

        // Scroll via MouseWheel over content area
        router.OnMouseWheel(new MouseWheelEvent(600f, 400f, 0f, -6f, -720, false));
        Tick(20);
        Assert.True(gallery.ContentScrollView!.ScrollOffsetY > 120f, $"Expected scroll > 120px, got {gallery.ContentScrollView.ScrollOffsetY}");
        Assert.True(gallery.BackTop!.IsVisible);

        // Click through AntWatermark onto wrapped button
        ClickNode(gallery.WatermarkInnerButton!.RootNode);
        Assert.Equal(OverlayKind.Toast, overlays.Topmost?.Kind);
        gallery.MessageHost.Clear();

        // Click BackTop button to return to top
        ClickNode(gallery.BackTop.RootNode);
        Tick(30);
        Assert.True(gallery.ContentScrollView.ScrollOffsetY < 5f, $"Expected BackTop to return to top, got {gallery.ContentScrollView.ScrollOffsetY}");
    }

    [Fact]
    public void RenderFramePipeline_PaintsOverlayLayerAboveShell_AndCentersModalAndFullHeightDrawer()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        DisplayList? capturedFrame = null;
        using var backend = new CaptureDisplayListBackend(dl => capturedFrame = dl);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        pipeline.Animations = animations;
        var root = arena.CreateNode(ElementTag.Root, "OverlayOrderRoot");
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
        var focus = new FocusManager(arena);
        // Intentionally mount OverlayLayerRoot as child #0 BEFORE GalleryShell (child #1)
        using var overlays = PortalOverlayManager.Create(arena, root, focus);
        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline);
        gallery.UpdateViewport(1360f, 840f);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

        // 1. Open Modal -> verify OverlayLayerRoot DrawLayer is emitted AFTER GalleryShell background,
        // and dialog is vertically centered near Y=420 with backdrop dismissal above it.
        gallery.Modal!.Open = true;
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        Assert.NotNull(capturedFrame);
        var overlayDrawIdx = -1;
        var lastShellRectIdx = -1;
        for (var i = 0; i < capturedFrame!.Commands.Count; i++)
        {
            var cmd = capturedFrame.Commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawLayer && cmd.LayerId == overlays.OverlayLayerRoot.RawValue)
            {
                overlayDrawIdx = i;
            }
            else if (cmd.Kind is DisplayListCommandKind.DrawRect or DisplayListCommandKind.DrawRRect)
            {
                lastShellRectIdx = i;
            }
        }
        Assert.True(overlayDrawIdx > lastShellRectIdx, $"Expected OverlayLayerRoot DrawLayer ({overlayDrawIdx}) after shell draw commands ({lastShellRectIdx}).");

        var dialogBox = arena.GetBoxModel(gallery.Modal.DialogNode).BorderBox;
        Assert.InRange(dialogBox.Y, 200f, 450f);
        Assert.InRange(dialogBox.X, 380f, 460f);

        // Verify Modal's Cancel, Confirm, and × buttons emit horizontally & vertically centered DrawText styles.
        var centeredLabelsFound = new HashSet<string>(StringComparer.Ordinal);
        void ScanDisplayList(DisplayList dl)
        {
            for (var i = 0; i < dl.Commands.Count; i++)
            {
                var c = dl.Commands[i];
                if (c.Kind == DisplayListCommandKind.DrawLayer
                    && capturedFrame!.TryGetLayer(c.LayerId, out var nested)
                    && nested is not null)
                {
                    ScanDisplayList(nested);
                }
                else if (c.Kind == DisplayListCommandKind.DrawText
                    && c.Text is "Cancel" or "Confirm" or "×")
                {
                    Assert.NotNull(c.TextStyle);
                    Assert.Equal(TextAlignment.Center, c.TextStyle!.Alignment);
                    Assert.Equal(TextBaselineAlignment.Middle, c.TextStyle.BaselineAlignment);
                    centeredLabelsFound.Add(c.Text);
                }
            }
        }
        Assert.True(capturedFrame!.TryGetLayer(overlays.OverlayLayerRoot.RawValue, out var overlayLayer) && overlayLayer is not null);
        ScanDisplayList(overlayLayer!);
        Assert.Contains("Cancel", centeredLabelsFound);
        Assert.Contains("Confirm", centeredLabelsFound);
        Assert.Contains("×", centeredLabelsFound);

        // Clicking backdrop directly ABOVE the centered dialog must dismiss it (not be trapped by wrapper).
        Assert.True(overlays.HandlePointerDown(dialogBox.X + dialogBox.Width * 0.5f, 40f));
        Assert.False(gallery.Modal.Open);

        // 2. Open Drawer -> verify panel fills full viewport height (840px)
        gallery.Drawer!.Open = true;
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        var drawerPanel = FindFirstNodeWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-drawer-content"));
        Assert.False(drawerPanel.IsNone);
        var drawerBox = arena.GetBoxModel(drawerPanel).BorderBox;
        Assert.Equal(840f, drawerBox.Height, precision: 1);
        Assert.Equal(360f, drawerBox.Width, precision: 1);
        gallery.Drawer.Open = false;
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

        // 3. Open TimePicker on DataEntry -> verify 60 minute cells preserve non-shrunk >=20px height
        gallery.NavigateTo(GalleryPage.DataEntry);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.TimePicker!.OpenPanel();
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        var cells = new List<NodeId>();
        CollectNodesWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-time-cell"), cells);
        Assert.True(cells.Count >= 144);
        Assert.True(arena.GetBoxModel(cells[0]).BorderBox.Height >= 20f, $"Expected non-squished time cell height >= 20px, got {arena.GetBoxModel(cells[0]).BorderBox.Height}");
        gallery.TimePicker.ClosePanel();
    }

    [Fact]
    public void GalleryOverlays_InteractiveOpenSelectCloseAndClickOutside_AllFixedRegressionsPass()
    {
        var (arena, root, scheduler, layout, pipeline, focus, overlays, animations, clock, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;

        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, clock, initialPage: GalleryPage.DataEntry);
        gallery.UpdateViewport(1360f, 840f);

        GalleryInputRouter? router = null;
        var isCaptured = false;
        router = new GalleryInputRouter(
            arena,
            root,
            layout,
            pipeline,
            focus,
            overlays,
            gallery,
            capturePointer: () => isCaptured = true,
            releasePointer: () =>
            {
                if (isCaptured)
                {
                    isCaptured = false;
                    router!.OnPointerCaptureLost();
                }
            });

        void Tick(int frames = 2)
        {
            for (var i = 0; i < frames; i++)
            {
                gallery.Tick(16.0);
                _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
                gallery.SyncAfterLayout();
            }
        }

        void ClickAt(float x, float y)
        {
            router!.OnPointerMoved(x, y);
            router.OnPointerDown(x, y);
            router.OnPointerUp(x, y);
            Tick();
        }

        void ClickNode(NodeId node)
        {
            var r = OverlayPositioner.ComputeNodeViewportRect(arena, node);
            Assert.True(r.Width > 0f && r.Height > 0f);
            ClickAt(r.X + r.Width * 0.5f, r.Y + r.Height * 0.5f);
        }

        NodeId FindByText(NodeId scope, string text)
        {
            if (scope.IsNone || !arena.IsAlive(scope)) return NodeId.None;
            if (string.Equals(arena.GetText(scope), text, StringComparison.Ordinal)) return scope;
            var ch = arena.GetTopology(scope).FirstChild;
            while (!ch.IsNone)
            {
                var found = FindByText(ch, text);
                if (!found.IsNone) return found;
                ch = arena.GetTopology(ch).NextSibling;
            }
            return NodeId.None;
        }

        Tick();

        // 1. AntTimePicker: clicking a cell updates selected highlight class & wheel scrolls column
        ClickNode(gallery.TimePicker!.RootNode);
        Assert.True(gallery.TimePicker.IsPanelOpen);
        var cols = new List<NodeId>();
        CollectNodesWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-time-col"), cols);
        Assert.Equal(3, cols.Count);
        var hour15Text = FindByText(cols[0], "15");
        var hour15Btn = arena.GetTopology(hour15Text).Parent;
        ClickNode(hour15Text);
        Assert.Equal(15, gallery.TimePicker.CurrentTime?.Hour);
        Assert.Contains(CssAtomRegistry.Intern("ant-time-cell-selected"), arena.GetClassAtoms(hour15Btn));
        var minRect = OverlayPositioner.ComputeNodeViewportRect(arena, cols[1]);
        var beforeScroll = LayoutStyleTable.GetScrollState(arena, cols[1]).ScrollOffsetY;
        router!.OnMouseWheel(new MouseWheelEvent(minRect.X + minRect.Width * 0.5f, minRect.Y + minRect.Height * 0.5f, 0f, -2f, -240, false));
        Tick();
        Assert.True(LayoutStyleTable.GetScrollState(arena, cols[1]).ScrollOffsetY > beforeScroll);
        ClickAt(1320f, 110f);
        Assert.False(gallery.TimePicker.IsPanelOpen);

        // 2. AntTreeSelect (TreeCheckable): clicking row text label toggles check state & keeps dropdown open
        ClickNode(gallery.TreeSelect!.RootNode);
        Assert.True(gallery.TreeSelect.IsDropdownOpen);
        Assert.Contains("core", gallery.TreeSelect.PopupTree!.HalfCheckedKeys);
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Reactive Signals"));
        Assert.True(gallery.TreeSelect.IsDropdownOpen);
        Assert.Contains("signals", gallery.TreeSelect.SelectedKeys);
        ClickAt(1320f, 110f);
        Assert.False(gallery.TreeSelect.IsDropdownOpen);

        // 3. AntAutoComplete: pick option closes dropdown (no focus-restore reopen), clicking already-focused input reopens
        var autoInput = FindFirstTag(arena, gallery.AutoComplete!.RootNode, ElementTag.Input);
        ClickNode(autoInput);
        Assert.True(gallery.AutoComplete.IsDropdownOpen);
        router.OnTextInput("gpu");
        Tick();
        ClickNode(FindByText(overlays.OverlayLayerRoot, "gpu@wowui.dev"));
        Assert.Equal("gpu@wowui.dev", gallery.AutoComplete.TextValue);
        Assert.False(gallery.AutoComplete.IsDropdownOpen);
        ClickNode(autoInput);
        Assert.True(gallery.AutoComplete.IsDropdownOpen);
        ClickAt(1320f, 110f);
        Assert.False(gallery.AutoComplete.IsDropdownOpen);

        // 4. AntColorPicker: preset click updates color & readout; Escape & click-outside dismiss
        ClickNode(gallery.ColorPicker!.RootNode);
        Assert.True(gallery.ColorPicker.IsPanelOpen);
        var dots = new List<NodeId>();
        CollectNodesWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-color-picker-preset-dot"), dots);
        Assert.True(dots.Count >= 2);
        ClickNode(dots[1]);
        Assert.Equal(ColorRgba.FromHex("#52C41A"), gallery.ColorPicker.CurrentColor);
        ClickAt(1320f, 110f);
        Assert.False(gallery.ColorPicker.IsPanelOpen);

        // 5. AntTour: Finish resets uncontrolled step to 0 on reopen
        gallery.NavigateTo(GalleryPage.DataDisplay);
        Tick();
        ClickNode(FindByText(gallery.ShellNode, "Launch Tour"));
        Assert.True(gallery.Tour!.Open);
        Assert.Equal(0, gallery.Tour.ActiveCurrent);
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Next"));
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Next"));
        Assert.Equal(2, gallery.Tour.ActiveCurrent);
        ClickNode(FindByText(overlays.OverlayLayerRoot, "Finish"));
        Assert.False(gallery.Tour.Open);
        ClickNode(FindByText(gallery.ShellNode, "Launch Tour"));
        Assert.True(gallery.Tour.Open);
        Assert.Equal(0, gallery.Tour.ActiveCurrent);
        router.OnVirtualKeyDown(VirtualKey.Escape, KeyModifiers.None);
        Tick();
        Assert.False(gallery.Tour.Open);

        // 6. AntImage & AntImagePreviewGroup: full lightbox dimensions, zoom/rotate readout, group prev/next & backdrop close
        gallery.ContentScrollView?.ScrollTo(0f, 600f, animated: false);
        Tick();
        ClickNode(gallery.PreviewImage!.RootNode);
        Assert.True(gallery.PreviewImage.IsPreviewOpen);
        var wrap = FindFirstNodeWithClass(arena, overlays.OverlayLayerRoot, CssAtomRegistry.Intern("ant-image-preview-wrap"));
        var wrapBox = arena.GetBoxModel(wrap).BorderBox;
        Assert.Equal(720f, wrapBox.Width, precision: 1);
        Assert.Equal(480f, wrapBox.Height, precision: 1);
        ClickAt(40f, 40f);
        Assert.False(gallery.PreviewImage.IsPreviewOpen);

        ClickNode(FindByText(gallery.PreviewImageGroup!.RootNode, "Image 2"));
        Assert.True(gallery.PreviewImageGroup.IsPreviewOpen);
        Assert.Equal(1, gallery.PreviewImageGroup.CurrentIndex);
        gallery.PreviewImageGroup.Next();
        Assert.Equal(2, gallery.PreviewImageGroup.CurrentIndex);
        ClickAt(40f, 40f);
        Assert.False(gallery.PreviewImageGroup.IsPreviewOpen);
    }

    private sealed class CaptureDisplayListBackend(Action<DisplayList> onSubmit) : IRenderBackend
    {
        public string BackendName => "CaptureTestBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            var copy = new DisplayList();
            copy.CopyFrom(displayList);
            onSubmit(copy);
        }
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void Win32InputDecoder_DecodesAllVirtualKeysAndModifiers()
    {
        Assert.True(Win32InputDecoder.TryDecodeVirtualKey((nuint)VirtualKey.Backspace, out var k1));
        Assert.Equal(VirtualKey.Backspace, k1);
        Assert.True(Win32InputDecoder.TryDecodeVirtualKey((nuint)VirtualKey.Tab, out var k2));
        Assert.Equal(VirtualKey.Tab, k2);
        Assert.True(Win32InputDecoder.TryDecodeVirtualKey((nuint)VirtualKey.Left, out var k3));
        Assert.Equal(VirtualKey.Left, k3);
        Assert.True(Win32InputDecoder.TryDecodeVirtualKey((nuint)VirtualKey.A, out var k4));
        Assert.Equal(VirtualKey.A, k4);
        Assert.True(Win32InputDecoder.TryDecodeVirtualKey((nuint)VirtualKey.F12, out var k5));
        Assert.Equal(VirtualKey.F12, k5);
        Assert.False(Win32InputDecoder.TryDecodeVirtualKey(0xFFFF, out _));

        var mods = Win32InputDecoder.DecodeKeyModifiers(ctrlDown: true, shiftDown: true, altDown: false, metaDown: true);
        Assert.Equal(KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Meta, mods);
    }

    [Fact]
    public async Task GalleryApp_EcosystemPages_ChartsWeb3AndX_MountThemeInteractAndDisposeZeroLeak()
    {
        var (arena, root, scheduler, layout, pipeline, focus, overlays, animations, clock, backend) = CreateHarness();
        using var _b = backend;
        using var _o = overlays;

        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, clock);
        gallery.UpdateViewport(1360f, 840f);
        var router = new GalleryInputRouter(arena, root, layout, pipeline, focus, overlays, gallery);

        void Tick(int frames = 2)
        {
            for (var i = 0; i < frames; i++)
            {
                gallery.Tick(16.0);
                _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
                gallery.SyncAfterLayout();
            }
        }

        NodeId FindNodeByText(NodeId scope, string text)
        {
            if (scope.IsNone || !arena.IsAlive(scope)) return NodeId.None;
            if (string.Equals(arena.GetText(scope), text, StringComparison.Ordinal)) return scope;
            var ch = arena.GetTopology(scope).FirstChild;
            while (!ch.IsNone)
            {
                var found = FindNodeByText(ch, text);
                if (!found.IsNone) return found;
                ch = arena.GetTopology(ch).NextSibling;
            }
            return NodeId.None;
        }

        void ClickNode(NodeId node)
        {
            var r = OverlayPositioner.ComputeNodeViewportRect(arena, node);
            Assert.True(r.Width > 0f && r.Height > 0f, $"Empty rect for '{arena.GetDebugName(node)}'.");
            var cx = r.X + r.Width * 0.5f;
            var cy = r.Y + r.Height * 0.5f;
            router.OnPointerMoved(cx, cy);
            router.OnPointerDown(cx, cy);
            router.OnPointerUp(cx, cy);
            Tick();
        }

        Tick();

        // 0. Verify top-level EcosystemTabs & CoreCategoryTabs click switching + two-way sync with NavMenu
        Assert.NotNull(gallery.EcosystemTabs);
        Assert.NotNull(gallery.CoreCategoryTabs);
        Assert.Equal("core", gallery.EcosystemTabs!.ActiveKey);
        Assert.Equal("overview", gallery.CoreCategoryTabs!.ActiveKey);

        ClickNode(gallery.CoreCategoryTabs.GetTabHeaderNode("data-entry"));
        Assert.Equal(GalleryPage.DataEntry, gallery.ActivePage);
        Assert.Equal(["data-entry"], gallery.NavMenu!.SelectedKeys);

        // 1. Switch to Charts via top EcosystemTabs click and verify all 4 tabs (42 charts + ChartContainer)
        ClickNode(gallery.EcosystemTabs.GetTabHeaderNode("charts"));
        Assert.Equal(GalleryPage.Charts, gallery.ActivePage);
        Assert.Equal("charts", gallery.EcosystemTabs.ActiveKey);
        Assert.Null(gallery.CoreCategoryTabs);
        Assert.Equal(["charts"], gallery.NavMenu.SelectedKeys);
        Assert.NotNull(gallery.ChartsTabs);
        Assert.NotNull(gallery.ChartLine);
        Assert.NotNull(gallery.ChartColumn);
        Assert.NotNull(gallery.ChartBar);
        Assert.NotNull(gallery.ChartArea);

        // Verify live chart legend toggle + pointer hover tooltip routing
        using (scheduler.EnterScope())
        {
            Assert.True(gallery.ChartLine!.ToggleSeries("Alpha"));
            Assert.Contains("Alpha", gallery.ChartLine.HiddenSeries);
            gallery.ChartLine.ClearHiddenSeries();
            scheduler.FlushFrame();
        }
        Tick();
        Assert.NotEmpty(gallery.ChartLine!.HitRegions);
        var lineBox = arena.GetBoxModel(gallery.ChartLine.CanvasNode).ContentBox;
        var hr = gallery.ChartLine.HitRegions[0];
        router.OnPointerMoved(lineBox.X + hr.X + hr.Width * 0.5f, lineBox.Y + hr.Y + hr.Height * 0.5f);
        Tick();
        Assert.NotNull(gallery.ChartLine.ActiveTooltip.Value);

        // Cycle remaining 3 Charts sub-tabs via real pointer clicks + Light/Dark themes
        string[] chartTabKeys = ["stats", "tiny", "graphs"];
        foreach (var tabKey in chartTabKeys)
        {
            ClickNode(gallery.ChartsTabs!.GetTabHeaderNode(tabKey));
            Assert.Equal(tabKey, gallery.ChartsTabs.ActiveKey);
        }
        Assert.NotNull(gallery.ChartLiquid);
        Assert.NotNull(gallery.ChartTinyUnified);
        Assert.NotNull(gallery.FlowDirectionChart);
        Assert.NotNull(gallery.ChartDotMap);

        gallery.SetTheme(GalleryThemeMode.Dark, ColorRgba.FromHex("#722ED1"));
        Tick();
        Assert.True(gallery.ChartDotMap!.ChartToken.IsDark);
        gallery.SetTheme(GalleryThemeMode.Light, ColorRgba.FromHex("#1677FF"));
        Tick();

        // 2. Navigate to Web3 via top EcosystemTabs click and verify all 12 Web3 components + sibling provider isolation
        ClickNode(gallery.EcosystemTabs.GetTabHeaderNode("web3"));
        Assert.Equal(GalleryPage.Web3, gallery.ActivePage);
        Assert.Equal("web3", gallery.EcosystemTabs.ActiveKey);
        Assert.Equal(["web3"], gallery.NavMenu.SelectedKeys);

        Assert.NotNull(gallery.Web3EvmProvider);
        Assert.NotNull(gallery.Web3SolanaProvider);
        Assert.NotNull(gallery.Web3EvmConnector);
        Assert.NotNull(gallery.Web3SolanaConnector);
        Assert.NotNull(gallery.Web3StandaloneModal);
        Assert.NotNull(gallery.Web3AddressDemo);
        Assert.NotNull(gallery.Web3LinkDemo);
        Assert.NotNull(gallery.Web3PriceDemo);
        Assert.NotNull(gallery.Web3TokenSelectDemo);
        Assert.NotNull(gallery.Web3CryptoInputDemo);
        Assert.NotNull(gallery.Web3SwapDemo);
        Assert.NotNull(gallery.Web3PayPanelDemo);
        Assert.NotNull(gallery.Web3NftImageDemo);
        Assert.NotNull(gallery.Web3NftCardDemo);

        var acct = await gallery.Web3EvmConnector!.ConnectWithWalletAsync(Web3Wallets.MetaMask);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.NotNull(acct);
        Assert.True(gallery.Web3EvmConnector.ConnectButton!.IsConnected);
        Assert.False(gallery.Web3SolanaConnector!.ConnectButton!.IsConnected);

        var nextChain = await gallery.Web3EvmConnector.SwitchChainAsync(Web3Chains.Polygon.Id);
        using (scheduler.EnterScope()) { scheduler.FlushFrame(); }
        Assert.Equal(Web3Chains.Polygon, nextChain);

        Assert.NotNull(gallery.Web3StandaloneModal!.ActiveQrCode?.Matrix);

        using (scheduler.EnterScope())
        {
            Assert.True(gallery.Web3CryptoInputDemo!.FillMax());
            Assert.Equal("2.5", gallery.Web3CryptoInputDemo.Value);

            gallery.Web3SwapDemo!.FlipTokens();
            Assert.Equal(Web3Tokens.USDC, gallery.Web3SwapDemo.FromToken);

            gallery.Web3PayPanelDemo!.SelectChain(Web3Chains.Solana);
            Assert.StartsWith("solana:", gallery.Web3PayPanelDemo.PaymentUri, StringComparison.Ordinal);
            scheduler.FlushFrame();
        }
        var paid = await gallery.Web3PayPanelDemo!.ExecutePaymentAsync();
        using (scheduler.EnterScope())
        {
            scheduler.FlushFrame();
            Assert.True(paid);
            Assert.Equal(Web3PaymentStatus.Confirmed, gallery.Web3PayPanelDemo.Status);

            gallery.Web3NftImageDemo!.SimulateLoadError();
            Assert.True(gallery.Web3NftImageDemo.HasError);
            gallery.Web3NftImageDemo.ResetError();
            Assert.False(gallery.Web3NftImageDemo.HasError);
            scheduler.FlushFrame();
        }
        gallery.SetTheme(GalleryThemeMode.Dark);
        Tick();
        gallery.SetTheme(GalleryThemeMode.Light);
        gallery.MessageHost?.Clear();
        Tick();

        // 3. Navigate to Ant Design X via top EcosystemTabs click and verify XProvider + all 16 AI components + live XChatController
        ClickNode(gallery.EcosystemTabs.GetTabHeaderNode("x"));
        Assert.Equal(GalleryPage.AntDesignX, gallery.ActivePage);
        Assert.Equal("x", gallery.EcosystemTabs.ActiveKey);
        Assert.Equal(["x"], gallery.NavMenu.SelectedKeys);

        Assert.NotNull(gallery.XProviderDemo);
        Assert.NotNull(gallery.XChat);
        Assert.NotNull(gallery.XConversationsDemo);
        Assert.NotNull(gallery.XBubbleListDemo);
        Assert.NotNull(gallery.XSenderDemo);
        Assert.NotNull(gallery.XSuggestionDemo);
        Assert.NotNull(gallery.XAttachmentsDemo);
        Assert.NotNull(gallery.XThinkDemo);
        Assert.NotNull(gallery.XThoughtChainDemo);
        Assert.NotNull(gallery.XSourcesDemo);
        Assert.NotNull(gallery.XActionsDemo);
        Assert.NotNull(gallery.XNotificationDemo);
        Assert.NotNull(gallery.XCodeHighlighterDemo);
        Assert.NotNull(gallery.XMermaidDemo);
        Assert.NotNull(gallery.XTypingBubbleDemo);

        var initialMsgCount = gallery.XChat!.Messages.Value.Count;
        await gallery.XChat.SendAsync("Explain AOT");
        using (scheduler.EnterScope())
        {
            scheduler.FlushFrame();
            Assert.Equal(initialMsgCount + 2, gallery.XChat.Messages.Value.Count);

            Assert.True(gallery.XSuggestionDemo!.EvaluateInput("/d"));
            Assert.True(gallery.XSuggestionDemo.IsOpen);
            Assert.True(gallery.XSuggestionDemo.FilteredItems.Count >= 1);

            gallery.XMermaidDemo!.ZoomIn();
            Assert.Equal(1.25f, gallery.XMermaidDemo.Zoom);
            gallery.XMermaidDemo.ToggleViewMode();
            Assert.Equal(XMermaidViewMode.Code, gallery.XMermaidDemo.ViewMode);
            gallery.XMermaidDemo.ToggleViewMode();
            Assert.Equal(XMermaidViewMode.Diagram, gallery.XMermaidDemo.ViewMode);
            scheduler.FlushFrame();
        }
        gallery.SetTheme(GalleryThemeMode.DarkCompact, ColorRgba.FromHex("#722ED1"), motion: false);
        Tick();
        Assert.True(gallery.XProviderDemo!.ActiveXToken.Alias.Map.IsDark);

        // 3b. Clicking Core ecosystem tab restores last visited Core category (DataEntry), and clicking Overview returns to Overview
        ClickNode(gallery.EcosystemTabs.GetTabHeaderNode("core"));
        Assert.Equal(GalleryPage.DataEntry, gallery.ActivePage);
        Assert.NotNull(gallery.CoreCategoryTabs);
        Assert.Equal("data-entry", gallery.CoreCategoryTabs!.ActiveKey);
        ClickNode(gallery.CoreCategoryTabs.GetTabHeaderNode("overview"));
        Assert.Equal(GalleryPage.Overview, gallery.ActivePage);

        // 4. Dispose cleanly with zero leaked overlays or VectorPathTable entries
        gallery.MessageHost?.Clear();
        gallery.Dispose();
        Assert.Equal(0, overlays.Count);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
    }

    private static NodeId FindFirstNodeWithClass(NodeArena arena, NodeId node, ushort classAtom)
    {
        if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
        if (arena.GetClassAtoms(node).Contains(classAtom)) return node;
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstNodeWithClass(arena, child, classAtom);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static void CollectNodesWithClass(NodeArena arena, NodeId node, ushort classAtom, List<NodeId> dest)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        if (arena.GetClassAtoms(node).Contains(classAtom)) dest.Add(node);
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            CollectNodesWithClass(arena, child, classAtom, dest);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static NodeId FindFirstTag(NodeArena arena, NodeId node, ElementTag tag)
    {
        if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
        if (arena.GetTag(node) == tag) return node;
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstTag(arena, child, tag);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }
}
