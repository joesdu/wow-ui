using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Gallery;
using WowUI.Layout;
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
