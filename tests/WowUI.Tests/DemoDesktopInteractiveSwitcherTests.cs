using WowUI.Core;
using WowUI.Demo.Desktop;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class DemoDesktopInteractiveSwitcherTests
{
    [Fact]
    public void RendererComparison_LabelsKeepTheirColorsAndSizesAfterStyleResolution()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root);
        using var backend = new HeadlessRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);
        RendererComparisonScene.Mount(arena, root, "WowUI.Gpu");
        _ = pipeline.TickFrame(root, 960f, 540f, 2f, 16.0);

        var header = arena.GetTopology(root).FirstChild;
        var card = arena.GetTopology(root).LastChild;
        Check(arena.GetTopology(header).FirstChild, "#FFFFFF", 24f);
        Check(arena.GetTopology(header).LastChild, "#91CAFF", 14f);
        Check(arena.GetTopology(card).FirstChild, "#95DE64", 18f);
        Check(arena.GetTopology(card).LastChild, "#D9D9D9", 14f);

        void Check(NodeId node, string color, float size)
        {
            Assert.Equal(ColorRgba.FromHex(color).Packed, arena.GetVisualStyle(node).TextColorRgba);
            Assert.Equal(size, arena.GetVisualStyle(node).FontSize);
        }
    }

    [Fact]
    public void DesktopSceneModeInfo_ParsesAllSceneAliasesAndFormatsLabels()
    {
        Assert.Equal(10, DesktopSceneModeInfo.AllModes.Length);
        foreach (var mode in DesktopSceneModeInfo.AllModes)
        {
            var slug = DesktopSceneModeInfo.GetSlug(mode);
            Assert.True(DesktopSceneModeInfo.TryParse(slug, out var parsed), $"Failed to parse slug '{slug}'.");
            Assert.Equal(mode, parsed);
            Assert.False(string.IsNullOrWhiteSpace(DesktopSceneModeInfo.GetShortLabel(mode)));
        }

        Assert.True(DesktopSceneModeInfo.TryParse("compat-showcase", out var compat) && compat == DesktopSceneMode.StyleCompat);
        Assert.True(DesktopSceneModeInfo.TryParse("text-typography", out var typo) && typo == DesktopSceneMode.Typography);
        Assert.True(DesktopSceneModeInfo.TryParse("rb", out var rb) && rb == DesktopSceneMode.RepaintBoundary);
        Assert.False(DesktopSceneModeInfo.TryParse("nonexistent-scene", out _));
    }

    [Fact]
    public void DesktopOptionSwitcherBar_DispatchesEveryOptionAcrossThemesWithZeroNodeLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var layout = new FlexLayoutEngine();
        using var backend = new HeadlessRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var styleCache = new StyleSheetCache();

        var bar = new DesktopOptionSwitcherBar();
        DesktopSceneMode? pickedScene = null;
        DesktopThemePreset? pickedTheme = null;
        FramePaceMode? pickedPace = null;
        var execToggles = 0;
        var fontLoads = 0;
        var f12Toggles = 0;
        var boundsToggles = 0;
        var rbToggles = 0;
        var notifyClicks = 0;
        var shotClicks = 0;

        bar.OnSelectScene = s => pickedScene = s;
        bar.OnSelectTheme = t => pickedTheme = t;
        bar.OnSelectPace = p => pickedPace = p;
        bar.OnToggleExecutionMode = () => execToggles++;
        bar.OnLoadEagerFonts = () => fontLoads++;
        bar.OnToggleF12 = () => f12Toggles++;
        bar.OnToggleBounds = () => boundsToggles++;
        bar.OnToggleRepaintBoundaries = () => rbToggles++;
        bar.OnSendNotification = () => notifyClicks++;
        bar.OnCaptureScreenshot = () => shotClicks++;

        bar.Mount(arena, root, pipeline);
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        bar.ApplyTheme(arena, in darkTheme, styleCache);
        _ = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);

        foreach (var mode in DesktopSceneModeInfo.AllModes)
        {
            var btn = bar.GetSceneButtonNode(mode);
            Assert.True(arena.GetBoxModel(btn).BorderBox.Width > 0f);
            Assert.True(arena.DispatchEvent(btn, EventKind.Click));
            Assert.Equal(mode, pickedScene);
        }

        DesktopThemePreset[] themes = [DesktopThemePreset.Light, DesktopThemePreset.Dark, DesktopThemePreset.DarkCompact];
        for (var i = 0; i < themes.Length; i++)
        {
            var btn = bar.GetThemeButtonNode(themes[i]);
            Assert.True(arena.DispatchEvent(btn, EventKind.Click));
            Assert.Equal(themes[i], pickedTheme);
        }

        FramePaceMode[] paces = [FramePaceMode.VSync, FramePaceMode.Fps120, FramePaceMode.Fps240, FramePaceMode.Uncapped];
        for (var i = 0; i < paces.Length; i++)
        {
            var btn = bar.GetPaceButtonNode(paces[i]);
            Assert.True(arena.DispatchEvent(btn, EventKind.Click));
            Assert.Equal(paces[i], pickedPace);
        }

        Assert.True(arena.DispatchEvent(bar.ExecutionModeButtonNode, EventKind.Click));
        Assert.True(arena.DispatchEvent(bar.FontsButtonNode, EventKind.Click));
        Assert.True(arena.DispatchEvent(bar.F12ButtonNode, EventKind.Click));
        Assert.True(arena.DispatchEvent(bar.BoundsButtonNode, EventKind.Click));
        Assert.True(arena.DispatchEvent(bar.RepaintOverlayButtonNode, EventKind.Click));
        Assert.True(arena.DispatchEvent(bar.NotifyButtonNode, EventKind.Click));
        Assert.True(arena.DispatchEvent(bar.ScreenshotButtonNode, EventKind.Click));

        Assert.Equal(1, execToggles);
        Assert.Equal(1, fontLoads);
        Assert.Equal(1, f12Toggles);
        Assert.Equal(1, boundsToggles);
        Assert.Equal(1, rbToggles);
        Assert.Equal(1, notifyClicks);
        Assert.Equal(1, shotClicks);

        bar.SetState(
            DesktopSceneMode.Effects,
            DesktopThemePreset.Light,
            FramePaceMode.Uncapped,
            RenderExecutionMode.SingleThreaded,
            fontsAllLoaded: true,
            registeredFonts: 14,
            f12Active: true,
            boundsActive: true,
            rbOverlayActive: true);
        bar.SetStatusText("Switched -> SingleThreaded");
        Assert.Equal("SingleThread", arena.GetText(bar.ExecutionModeButtonNode));
        Assert.Equal("Fonts: Eager (14)", arena.GetText(bar.FontsButtonNode));

        var lightTheme = ThemeEngine.Resolve();
        bar.ApplyTheme(arena, in lightTheme, styleCache);
        _ = pipeline.TickFrame(root, 1280f, 820f, 1f, 16.0);

        bar.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public void DesktopInteractiveSceneHost_CyclesAllSevenScenesHeadlessWithZeroNodeLeaks()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var host = arena.CreateNode(ElementTag.Div, "ContentHost");
        StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { FlexGrow = 1f });
        arena.AppendChild(root, host);
        var baselineNodes = arena.ActiveCount;

        var layout = new FlexLayoutEngine();
        using var backend = new HeadlessRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var scenes = new DesktopInteractiveSceneHost();
        pipeline.OverlayPaintHook = dl => scenes.OverlayPaint?.Invoke(dl);

        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var lightTheme = ThemeEngine.Resolve();

        DesktopSceneMode[] extraScenes =
        [
            DesktopSceneMode.TextMeasure,
            DesktopSceneMode.Typography,
            DesktopSceneMode.RepaintBoundary,
            DesktopSceneMode.Compositor,
            DesktopSceneMode.Effects,
            DesktopSceneMode.Images,
            DesktopSceneMode.Animation
        ];

        foreach (var mode in extraScenes)
        {
            scenes.Mount(mode, arena, host, pipeline, backend, in darkTheme);
            Assert.Equal(mode, scenes.ActiveMode);
            var m1 = pipeline.TickFrame(root, 1280f, 757f, 1f, 16.0);
            Assert.False(m1.Skipped);
            Assert.True(m1.DrawCommands > 5, $"Expected rendered commands for scene {mode}, got {m1.DrawCommands}.");

            scenes.Tick();
            scenes.ApplyTheme(in lightTheme);
            var m2 = pipeline.TickFrame(root, 1280f, 757f, 1f, 16.0);
            Assert.False(m2.Skipped);
        }

        scenes.Unmount();
        Assert.Null(scenes.ActiveMode);
        Assert.Null(scenes.OverlayPaint);
        Assert.Equal(baselineNodes, arena.ActiveCount);
    }
}
