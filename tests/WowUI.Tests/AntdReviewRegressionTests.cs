using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for defects found while reviewing the usability audit changes: inherited token patches, sider and splitter
/// remounting, scroll-driven visibility, popup menus, late empty text, nested form items, image errors, and focus stealing.
/// </summary>
public sealed class AntdReviewRegressionTests
{
    // Valid 1x1 red opaque PNG.
    private const string TinyPngDataUri =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public void AntConfigProvider_StandaloneUpdateTheme_SettlesInOneFlush()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var provider = new AntConfigProvider { Theme = new ThemeConfig() };
        provider.Mount(arena, root);
        scheduler.FlushFrame();
        var lightHash = provider.ActiveProvider.Theme.Value.ThemeHash;

        // Used to re-dirty its own effect until the scheduler gave up with a re-entrancy exception.
        provider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        scheduler.FlushFrame();

        Assert.NotEqual(lightHash, provider.ActiveProvider.Theme.Value.ThemeHash);
        provider.Unmount(arena);
    }

    [Fact]
    public void AntConfigProvider_NestedProvider_KeepsInheritedComponentPatches_WhenOuterThemeChanges()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var innerButton = new AntButton { Text = "Inner" };
        var inner = new AntConfigProvider
        {
            Theme = new ThemeConfig(),
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) => c.MountChild(innerButton, p, ref d, b)
        };
        var patches = new AntdComponentTokenPatches { Space = new SpaceTokenPatch { GapMiddle = 20f } };
        var outer = new AntConfigProvider
        {
            Theme = new ThemeConfig(),
            ComponentPatches = patches,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) => c.MountChild(inner, p, ref d, b)
        };
        outer.Mount(arena, root);
        scheduler.FlushFrame();

        var innerContext = AntConfigContext.TryGetForNode(arena, innerButton.RootNode);
        Assert.NotNull(innerContext);
        Assert.NotSame(outer.ActiveProvider, innerContext!.Provider);
        Assert.Equal(20f, innerContext.Provider.ResolveSpaceToken().GapMiddle);

        outer.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] }, in patches);
        scheduler.FlushFrame();

        Assert.Equal(20f, innerContext.Provider.ResolveSpaceToken().GapMiddle);
        outer.Unmount(arena);
    }

    [Fact]
    public void AntLayoutSider_Unmount_RestoresVerticalLayoutOfParent()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var hasSider = CssAtomRegistry.Intern("ant-layout-has-sider");

        var layout = new AntLayout();
        var layoutNode = layout.Mount(arena, root);
        Assert.False(arena.HasClassAtom(layoutNode, hasSider));

        var first = new AntLayoutSider();
        var second = new AntLayoutSider();
        first.Mount(arena, layoutNode);
        second.Mount(arena, layoutNode);
        Assert.True(arena.HasClassAtom(layoutNode, hasSider));

        first.Unmount(arena);
        Assert.True(arena.HasClassAtom(layoutNode, hasSider));
        second.Unmount(arena);
        Assert.False(arena.HasClassAtom(layoutNode, hasSider));

        layout.Unmount(arena);
    }

    [Fact]
    public void AntSplitter_SlotPanels_AreRenderedAgain_OnRemount()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var slotRuns = 0;
        var splitter = new AntSplitter
        {
            ContainerSize = 606f,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                slotRuns++;
                c.MountChild(new AntSplitterPanel(), p, ref d, b);
                c.MountChild(new AntSplitterPanel(), p, ref d, b);
            }
        };

        splitter.Mount(arena, root);
        Assert.Equal(1, slotRuns);
        Assert.Equal(2, splitter.Panels.Count);
        var firstPanel = splitter.Panels[0];
        splitter.Unmount(arena);

        splitter.Mount(arena, root);
        Assert.Equal(2, slotRuns);
        Assert.Equal(2, splitter.Panels.Count);
        Assert.NotSame(firstPanel, splitter.Panels[0]);
        Assert.True(arena.IsAlive(splitter.Panels[0].RootNode));
        Assert.True(arena.IsAlive(splitter.Panels[1].RootNode));
        splitter.Unmount(arena);
    }

    [Fact]
    public void AntAffix_MeasuredAnchor_PinsOnlyAfterItsPositionIsScrolledPast()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var layout = new FlexLayoutEngine();

        var scrollNode = CreateSizedBox(arena, root, 300f, 200f);
        using var scroller = new ScrollViewController(arena, scrollNode);
        _ = CreateSizedBox(arena, scrollNode, 300f, 500f);
        var affix = new AntAffix
        {
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag _) =>
            {
                var bar = c.CreateElement(ElementTag.Div, "Toolbar");
                StyleResolver.SetInlineStyle(c.Arena, bar, new StyleDeclaration { Width = 300f, Height = 40f });
                c.AttachChild(p, bar, b);
            }
        };
        affix.Mount(arena, scrollNode);
        _ = CreateSizedBox(arena, scrollNode, 300f, 2000f);
        Assert.False(affix.IsAffixed);

        _ = layout.ComputeLayout(arena, root, 300f, 200f);
        scheduler.FlushFrame();
        Assert.False(affix.IsAffixed);

        _ = scroller.ScrollTo(0f, 700f);
        Assert.True(affix.IsAffixed);

        _ = scroller.ScrollTo(0f, 100f);
        Assert.False(affix.IsAffixed);

        affix.Unmount(arena);
    }

    [Fact]
    public void AntBackTop_TracksPlainOverflowContainer_WithoutRelayout()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var container = CreateSizedBox(arena, root, 300f, 200f);
        LayoutStyleTable.Edit(arena, container).SetOverflow(OverflowMode.Scroll);
        _ = CreateSizedBox(arena, container, 300f, 4000f);

        var backTop = new AntBackTop { VisibilityHeight = 400f };
        backTop.Mount(arena, container);
        _ = new FlexLayoutEngine().ComputeLayout(arena, root, 300f, 200f);
        scheduler.FlushFrame();
        Assert.False(backTop.IsVisible);

        // No layout pass follows a wheel scroll, so visibility must come from the offset change itself.
        Assert.True(LayoutStyleTable.ScrollBy(arena, container, 0f, 1200f));
        Assert.True(backTop.IsVisible);
        Assert.True(LayoutStyleTable.ScrollBy(arena, container, 0f, -1000f));
        Assert.False(backTop.IsVisible);

        backTop.Unmount(arena);
        Assert.True(LayoutStyleTable.ScrollBy(arena, container, 0f, 1200f));
        Assert.False(backTop.IsVisible);
    }

    [Fact]
    public void AntMenu_VerticalOpenKeys_ShowPopup_AndKeyboardEntersAndLeavesIt()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var focus = new FocusManager(arena);
        using var overlays = PortalOverlayManager.Create(arena, root, focus);

        AntMenuItem[] items = [AntMenuItem.SubMenu("grp", "Group", [new AntMenuItem("child", "Child entry")])];

        // 1. Initially open keys render their children in a popup.
        var openMenu = new AntMenu { Mode = AntMenuMode.Vertical, Items = items, OpenKeys = ["grp"] };
        openMenu.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(1, overlays.Count);
        Assert.Contains("Child entry", CollectSubtreeTexts(arena, overlays.Topmost!.ContentNode));
        openMenu.Unmount(arena);
        Assert.Equal(0, overlays.Count);

        // 2. Down focuses the title, Right opens the popup and moves focus into it, Left returns.
        var menu = new AntMenu { Mode = AntMenuMode.Vertical, Items = items };
        var menuNode = menu.Mount(arena, root);
        scheduler.FlushFrame();
        PressKey(arena, menuNode, VirtualKey.Down);
        var title = focus.FocusedNode;
        Assert.True(IsInside(arena, title, menuNode));

        PressKey(arena, title, VirtualKey.Right);
        scheduler.FlushFrame();
        Assert.Equal("grp", Assert.Single(menu.OpenKeys));
        Assert.Equal(1, overlays.Count);
        Assert.True(IsInside(arena, focus.FocusedNode, overlays.Topmost!.ContentNode));

        PressKey(arena, focus.FocusedNode, VirtualKey.Left);
        scheduler.FlushFrame();
        Assert.Empty(menu.OpenKeys);
        Assert.Equal(0, overlays.Count);
        menu.Unmount(arena);
    }

    [Fact]
    public void AntListAndAntTable_EmptyTextSetAfterMount_ReplacesLocaleDefault()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var list = new AntList<string, string>
        {
            Items = [],
            KeySelector = static s => s,
            TextSelector = static s => s
        };
        list.Mount(arena, root);
        scheduler.FlushFrame();
        list.EmptyText = "No orders yet";
        scheduler.FlushFrame();
        Assert.Equal("No orders yet", arena.GetText(list.EmptyNode));
        list.EmptyText = "Nothing left";
        scheduler.FlushFrame();
        Assert.Equal("Nothing left", arena.GetText(list.EmptyNode));
        list.Unmount(arena);

        var table = new AntTable<string, string>
        {
            KeySelector = static s => s,
            Columns = [new AntTableColumn<string> { Key = "name", Title = "Name", TextSelector = static s => s }]
        };
        table.Mount(arena, root);
        scheduler.FlushFrame();
        table.EmptyText = "No orders yet";
        scheduler.FlushFrame();
        Assert.Equal("No orders yet", arena.GetText(table.EmptyNode));
        table.Unmount(arena);
    }

    [Fact]
    public void AntFormItem_NestedItem_KeepsItsOwnErrorStatus()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var innerInput = new AntInput(string.Empty);
        var outerInput = new AntInput("filled");
        var innerItem = new AntFormItem<string>
        {
            Name = "inner",
            ValueGetter = () => innerInput.EditModel.Text,
            Rules = [FormRules.Required<string>("Required")],
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) => c.MountChild(innerInput, p, ref d, b)
        };
        var outerItem = new AntFormItem<string>
        {
            Name = "outer",
            ValueGetter = () => outerInput.EditModel.Text,
            Rules = [FormRules.Required<string>("Required")],
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(outerInput, p, ref d, b);
                c.MountChild(innerItem, p, ref d, b);
            }
        };
        using var form = new AntForm
        {
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) => c.MountChild(outerItem, p, ref d, b)
        };
        form.Mount(arena, root);

        Assert.False(form.Submit());
        Assert.Equal(AntFormStatus.Error, innerInput.Status);
        Assert.NotEqual(AntFormStatus.Error, outerInput.Status);

        // Validating only the outer field again must not wipe the inner error.
        _ = outerItem.Validate();
        Assert.Equal(AntFormStatus.Error, innerInput.Status);
        form.Unmount(arena);
    }

    [Fact]
    public void AntColorPicker_ControlledValue_KeepsHueWhenDraggedThroughWhite()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var overlays = PortalOverlayManager.Create(arena, root, new FocusManager(arena));

        AntColorPicker? picker = null;
        picker = new AntColorPicker
        {
            Value = AntColorPicker.HsbToRgba(120f, 1f, 1f),
            OnChange = (color, _) => picker!.Value = color
        };
        picker.Mount(arena, root);
        scheduler.FlushFrame();
        picker.SetHsb(215f, 1f, 1f);
        scheduler.FlushFrame();
        picker.OpenPanel();
        scheduler.FlushFrame();

        var panel = FindByClass(arena, overlays.Topmost!.ContentNode, "ant-color-picker-panel");
        var pad = arena.GetTopology(panel).FirstChild;

        // Top-left corner is white (no hue left in the RGB value), top-right is the pure hue again.
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, pad) { PointerButton = 0, PointerId = 1, PointerX = -10_000f, PointerY = -10_000f });
        scheduler.FlushFrame();
        Assert.Equal(new ColorRgba(255, 255, 255, 255).Packed, picker.CurrentColor.Packed);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, pad) { PointerId = 1, PointerX = 10_000f, PointerY = -10_000f });
        scheduler.FlushFrame();
        Assert.Equal(AntColorPicker.HsbToRgba(215f, 1f, 1f).Packed, picker.CurrentColor.Packed);

        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, pad) { PointerId = 1, PointerX = 10_000f, PointerY = -10_000f });
        picker.Unmount(arena);
    }

    [Fact]
    public void Web3NftImageAndAdmImage_EnterErrorState_WhenLoadingFails()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        // The arena only keeps a weak reference to its pipeline, so this local must stay alive until the end of the test.
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), new HeadlessRenderBackend());
        pipeline.SetImageLoader(new AsyncImageLoader(
            pipeline.Images,
            decoder: null,
            dispatcher: null,
            onImageReady: null,
            httpFetcher: static (_, _) => ValueTask.FromException<byte[]>(new IOException("404")),
            diskCache: null));

        var nftErrors = 0;
        var nft = new Web3NftImage
        {
            ImageUrl = "https://example.invalid/missing.png",
            FallbackText = "Artwork offline",
            OnError = () => nftErrors++
        };
        var admErrors = 0;
        var adm = new AdmImage
        {
            Src = "https://example.invalid/missing-too.png",
            Fallback = "Unavailable",
            OnError = () => admErrors++
        };
        nft.Mount(arena, root);
        adm.Mount(arena, root);
        PumpFramesUntil(scheduler, () => nft.HasError && adm.HasError);

        Assert.True(nft.HasError);
        Assert.True(nft.IsShowingFallback);
        Assert.Equal(1, nftErrors);
        Assert.True(adm.HasError);
        Assert.Equal(1, admErrors);
        Assert.Contains("Unavailable", CollectSubtreeTexts(arena, adm.RootNode));

        // A failed address must not block the next one.
        nft.ImageUrl = TinyPngDataUri;
        PumpFramesUntil(scheduler, () => !nft.LoadedImageKey.IsNone);
        Assert.False(nft.HasError);
        Assert.False(nft.LoadedImageKey.IsNone);

        nft.Unmount(arena);
        adm.Unmount(arena);
        GC.KeepAlive(pipeline);
    }

    [Fact]
    public void TextInputs_ProgrammaticClearAndToggle_DoNotStealFocus()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var focus = new FocusManager(arena);
        using var overlays = PortalOverlayManager.Create(arena, root, focus);

        var other = arena.CreateNode(ElementTag.Input, "OtherInput");
        arena.SetTabIndex(other, 0);
        arena.AppendChild(root, other);

        var textArea = new AntTextArea { DefaultValue = "draft" };
        var search = new AntInputSearch { DefaultValue = "query" };
        var password = new AntInputPassword { DefaultValue = "secret" };
        var sender = new XSender();
        textArea.Mount(arena, root);
        search.Mount(arena, root);
        password.Mount(arena, root);
        sender.Mount(arena, root);
        sender.TextValue = "message";
        scheduler.FlushFrame();
        Assert.True(focus.Focus(other));

        textArea.Clear();
        search.Clear();
        password.ToggleVisibility();
        sender.Clear();
        scheduler.FlushFrame();

        Assert.Equal(string.Empty, textArea.TextValue);
        Assert.Equal(string.Empty, search.Query);
        Assert.True(password.IsVisible);
        Assert.Equal(string.Empty, sender.TextValue);
        Assert.Equal(other, focus.FocusedNode);

        textArea.Unmount(arena);
        search.Unmount(arena);
        password.Unmount(arena);
        sender.Unmount(arena);
    }

    [Fact]
    public void TextEditModel_PointHitTest_FollowsSoftWrappedLines()
    {
        var model = new TextEditModel(isMultiline: true);
        model.SetText("alpha beta gamma delta epsilon zeta eta theta");
        var measurer = EstimatedTextMeasurer.Instance;

        var first = model.HitTestCaretIndexAtPoint(measurer, x: 0f, y: 10f, fontSize: 14f, lineHeightPx: 20f, maxWidth: 90f);
        var second = model.HitTestCaretIndexAtPoint(measurer, x: 0f, y: 30f, fontSize: 14f, lineHeightPx: 20f, maxWidth: 90f);
        var third = model.HitTestCaretIndexAtPoint(measurer, x: 0f, y: 50f, fontSize: 14f, lineHeightPx: 20f, maxWidth: 90f);
        Assert.Equal(0, first);
        Assert.True(second > first, $"Second visual line resolved to {second}.");
        Assert.True(third > second, $"Third visual line resolved to {third}.");

        // Hard line breaks keep working without a wrap width.
        model.SetText("alpha\nbeta");
        Assert.Equal("alpha\n".Length, model.HitTestCaretIndexAtPoint(measurer, x: 0f, y: 30f, fontSize: 14f, lineHeightPx: 20f));
    }

    [Fact]
    public void AntAutoComplete_ArrowKeys_KeepHighlightedOptionInView()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 800;
        builder.Window.Height = 700;
        builder.UseAntDesign();
        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var options = new AntAutoCompleteOption[20];
            for (var i = 0; i < options.Length; i++)
            {
                options[i] = new AntAutoCompleteOption($"option-{i:00}");
            }

            var complete = new AntAutoComplete { Options = options };
            complete.Mount(arena, session.Context.Root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            _ = session.Context.Focus.Focus(complete.InputNode);
            complete.OpenDropdown();
            _ = session.RenderFrame(16.0);
            Assert.True(complete.IsDropdownOpen);

            for (var i = 0; i < 14; i++)
            {
                PressKey(arena, complete.InputNode, VirtualKey.Down);
                _ = session.RenderFrame(16.0);
                _ = session.RenderFrame(16.0);
            }

            var content = session.Context.Overlays.Topmost!.ContentNode;
            var dropdown = OverlayPositioner.ComputeNodeViewportRect(arena, FindByClass(arena, content, "ant-autocomplete-dropdown"));
            var active = OverlayPositioner.ComputeNodeViewportRect(arena, FindByClass(arena, content, "ant-autocomplete-option-active"));
            Assert.True(active.Height > 0f);
            Assert.True(
                active.Y >= dropdown.Y - 1f && active.Y + active.Height <= dropdown.Y + dropdown.Height + 1f,
                $"Highlighted option {active} is outside the dropdown {dropdown}.");

            complete.Unmount(arena);
            return 0;
        });
        Assert.Equal(0, exitCode);
    }

    private static NodeId CreateSizedBox(NodeArena arena, NodeId parent, float width, float height)
    {
        var node = arena.CreateNode(ElementTag.Div, "Box");
        StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration { Width = width, Height = height });
        ref var style = ref LayoutStyleTable.Edit(arena, node);
        style.HasFlexDirection = true;
        style.FlexDirection = FlexDirection.Column;
        arena.AppendChild(parent, node);
        return node;
    }

    private static void PressKey(NodeArena arena, NodeId node, VirtualKey key)
        => arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, node) { KeyCode = (ushort)key });

    private static bool IsInside(NodeArena arena, NodeId node, NodeId ancestor)
    {
        var current = node;
        while (!current.IsNone && arena.IsAlive(current))
        {
            if (current == ancestor) return true;
            current = arena.GetTopology(current).Parent;
        }
        return false;
    }

    private static NodeId FindByClass(NodeArena arena, NodeId root, string className)
    {
        var atom = CssAtomRegistry.Intern(className);
        var pending = new Stack<NodeId>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (arena.HasClassAtom(node, atom)) return node;
            for (var child = arena.GetTopology(node).FirstChild; !child.IsNone; child = arena.GetTopology(child).NextSibling)
            {
                pending.Push(child);
            }
        }
        Assert.Fail($"No node with class '{className}' was found.");
        return NodeId.None;
    }

    private static List<string> CollectSubtreeTexts(NodeArena arena, NodeId root)
    {
        var texts = new List<string>();
        var pending = new Stack<NodeId>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (arena.GetText(node) is { Length: > 0 } text) texts.Add(text);
            for (var child = arena.GetTopology(node).FirstChild; !child.IsNone; child = arena.GetTopology(child).NextSibling)
            {
                pending.Push(child);
            }
        }
        return texts;
    }

    /// <summary>
    /// Image completions are posted to the scheduler from a worker thread. Waits for that signal instead of sleeping;
    /// the timeout only keeps a broken build from hanging.
    /// </summary>
    private static void PumpFramesUntil(ReactiveScheduler scheduler, Func<bool> condition)
    {
        using var workEnqueued = new ManualResetEventSlim();
        void OnWorkEnqueued() => workEnqueued.Set();
        scheduler.FrameWorkEnqueued += OnWorkEnqueued;
        try
        {
            scheduler.FlushFrame();
            while (!condition())
            {
                Assert.True(workEnqueued.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "No frame work was posted by the image loader.");
                workEnqueued.Reset();
                scheduler.FlushFrame();
            }
        }
        finally
        {
            scheduler.FrameWorkEnqueued -= OnWorkEnqueued;
        }
    }
}
