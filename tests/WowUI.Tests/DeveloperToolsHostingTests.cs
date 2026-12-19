using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.DevTools;
using WowUI.HotReload;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless verification of M25-03: <c>WowUI.Desktop</c> out-of-the-box Debug dual-path Hot Reload,
/// native in-app F12 DevTools panel, <c>Ctrl+Shift+C</c> element picker, multi-window isolation,
/// and Release / Native AOT feature-switch trimming contracts.
/// </summary>
public sealed class DeveloperToolsHostingTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 960;
        builder.Window.Height = 600;
        return builder;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate WowUI.slnx above AppContext.BaseDirectory.");
    }

    [Fact]
    public void FeatureSwitches_AndMsBuildTargets_MatchBuildConfiguration()
    {
        var root = FindRepoRoot();
        var targets = File.ReadAllText(Path.Combine(root, "src", "WowUI.Core", "buildTransitive", "WowUI.Core.targets"));
        Assert.Contains("WowUIEnableDevTools", targets, StringComparison.Ordinal);
        Assert.Contains("WowUI.DevTools.IsSupported", targets, StringComparison.Ordinal);
        Assert.Contains("Trim=\"true\"", targets, StringComparison.Ordinal);

#if DEBUG
        Assert.True(DevToolsFeature.IsSupported);
        Assert.True(HotReloadFeature.IsSupported);
#else
        Assert.False(DevToolsFeature.IsSupported);
        Assert.False(HotReloadFeature.IsSupported);
#endif
    }

    [Fact]
    public void Session_WithoutUseDeveloperTools_ExposesNullDeveloperTools()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var session = app.CreateSession<HotReloadProbeView>();

        Assert.Null(session.DeveloperTools);
        Assert.Null(session.TryGetDevToolsAgent());
        Assert.Null(session.TryGetDevToolsPanel());
    }

    [Fact]
    public void UseDeveloperTools_F12KeyToggle_MountsAndUnmountsInAppPanelWithZeroNodeLeak()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        builder.UseDeveloperTools();
        using var app = builder.Build();
        using var session = app.CreateSession<HotReloadProbeView>();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        _ = session.RenderFrame(16.0);
        var baselineNodes = session.Arena.ActiveCount;

#if DEBUG
        var devTools = session.DeveloperTools;
        Assert.NotNull(devTools);
        Assert.True(devTools!.IsDevToolsEnabled);
        Assert.False(devTools.IsDevToolsOpen);
        Assert.True(devTools.IsHotReloadEnabled);

        var agent = session.TryGetDevToolsAgent();
        var panel = session.TryGetDevToolsPanel();
        Assert.NotNull(agent);
        Assert.NotNull(panel);
        Assert.False(panel!.IsOpen);

        // Press F12 -> mounts in-app DevTools panel and enables layout bounds.
        window.SimulateKeyDown(VirtualKey.F12);
        _ = session.RenderFrame(16.0);

        Assert.True(devTools.IsDevToolsOpen);
        Assert.True(panel.IsOpen);
        Assert.True(agent!.Overlay.ShowLayoutBounds);
        Assert.Equal(panel.RootNode, agent.ExcludedSubtreeRoot);
        Assert.True(session.Arena.ActiveCount > baselineNodes);
        Assert.NotEmpty(panel.ElementRowTargetIds);

        // Press F12 again -> unmounts panel completely with 0 leaked nodes.
        window.SimulateKeyDown(VirtualKey.F12);
        _ = session.RenderFrame(16.0);

        Assert.False(devTools.IsDevToolsOpen);
        Assert.False(panel.IsOpen);
        Assert.False(agent.Overlay.ShowLayoutBounds);
        Assert.Equal(NodeId.None, agent.ExcludedSubtreeRoot);
        Assert.Equal(baselineNodes, session.Arena.ActiveCount);
#else
        Assert.Null(session.DeveloperTools);
        window.SimulateKeyDown(VirtualKey.F12);
        _ = session.RenderFrame(16.0);
        Assert.Equal(baselineNodes, session.Arena.ActiveCount);
#endif
    }

    [Fact]
    public void UseDeveloperTools_ElementPickerShortcut_SelectsTargetWithoutTriggeringAppClick()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseDeveloperTools();
        using var app = builder.Build();
        using var session = app.CreateSession<HotReloadProbeView>();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);
        var root = Assert.IsType<HotReloadProbeView>(session.RootComponent);
        _ = session.RenderFrame(16.0);

        // Normal click increments app counter.
        window.SimulateClick(30f, 30f);
        Assert.Equal(1, root.Clicks);

#if DEBUG
        var devTools = session.DeveloperTools!;
        var agent = session.TryGetDevToolsAgent()!;
        var panel = session.TryGetDevToolsPanel()!;

        // Ctrl+Shift+C opens F12 DevTools and activates element picker mode.
        window.SimulateKeyDown(VirtualKey.C, KeyModifiers.Control | KeyModifiers.Shift);
        _ = session.RenderFrame(16.0);
        Assert.True(devTools.IsDevToolsOpen);
        Assert.True(devTools.IsElementPickerActive);

        // Hovering over the button sets crosshair cursor and highlights it in the overlay.
        window.SimulatePointerMove(30f, 30f);
        Assert.Equal(CursorKind.Crosshair, window.Cursor);
        Assert.Equal(root.ButtonNode, agent.Overlay.HoveredNode);

        // Clicking locks selection into DevTools Elements tab WITHOUT firing the app button's Click handler.
        window.SimulateClick(30f, 30f);
        Assert.Equal(1, root.Clicks);
        Assert.False(devTools.IsElementPickerActive);
        Assert.Equal(root.ButtonNode, agent.Overlay.SelectedNode);
        Assert.Equal(DevToolsTab.Elements, panel.ActiveTab);
        Assert.Equal(CursorKind.Default, window.Cursor);

        // Pressing Escape cancels an active picker session.
        devTools.SetElementPickerActive(true);
        Assert.True(devTools.IsElementPickerActive);
        window.SimulateKeyDown(VirtualKey.Escape);
        Assert.False(devTools.IsElementPickerActive);

        devTools.CloseDevTools();
        Assert.False(devTools.IsDevToolsOpen);
#else
        Assert.Null(session.DeveloperTools);
#endif
    }

    [Fact]
    public void UseDeveloperTools_DualPathHotReload_SupportsStyleAndTemplateFastPathAndStatefulFullRemount()
    {
        var hrSession = new HotReloadSession();
        var tempFile = Path.Combine(Path.GetTempPath(), $"wowui-m2503-{Guid.NewGuid():N}.wowui");

        const string initialWowUi = """
            @namespace WowUI.Tests
            <script>
            private int _v = 1;
            </script>
            <template>
              <div class="probe-root">
                <button class="probe-btn"><text class="probe-label">Hello v1</text></button>
              </div>
            </template>
            <style scoped token="AliasToken">
            .probe-root { flex-direction: column; padding: 8px; }
            .probe-btn { width: 140px; height: 48px; background: #1677FF; }
            .probe-label { color: #FFFFFF; }
            </style>
            """;

        const string styleEditedWowUi = """
            @namespace WowUI.Tests
            <script>
            private int _v = 1;
            </script>
            <template>
              <div class="probe-root">
                <button class="probe-btn"><text class="probe-label">Hello v1</text></button>
              </div>
            </template>
            <style scoped token="AliasToken">
            .probe-root { flex-direction: column; padding: 12px; }
            .probe-btn { width: 140px; height: 48px; background: #52C41A; }
            .probe-label { color: #FFFFFF; }
            </style>
            """;

        const string templateEditedWowUi = """
            @namespace WowUI.Tests
            <script>
            private int _v = 1;
            </script>
            <template>
              <div class="probe-root">
                <button class="probe-btn"><text class="probe-label">Hello FastPatch</text></button>
              </div>
            </template>
            <style scoped token="AliasToken">
            .probe-root { flex-direction: column; padding: 12px; }
            .probe-btn { width: 140px; height: 48px; background: #52C41A; }
            .probe-label { color: #FFFFFF; }
            </style>
            """;

        const string structuralEditedWowUi = """
            @namespace WowUI.Tests
            <script>
            private int _v = 2;
            </script>
            <template>
              <div class="probe-root">
                <button class="probe-btn"><text class="probe-label">Hello FastPatch</text></button>
              </div>
            </template>
            <style scoped token="AliasToken">
            .probe-root { flex-direction: column; padding: 12px; }
            .probe-btn { width: 140px; height: 48px; background: #52C41A; }
            .probe-label { color: #FFFFFF; }
            </style>
            """;

        File.WriteAllText(tempFile, initialWowUi);
        try
        {
            var reloadEvents = new List<HotReloadResult>();
            var builder = CreateHeadlessBuilder();
            builder.UseAntDesign();
            builder.UseDeveloperTools(opts =>
            {
                opts.HotReloadSession = hrSession;
                opts.EnableFileSystemWatcher = false;
                opts.OpenDevToolsOnStartup = true;
                opts.WatchWowUiFile(tempFile, HotReloadProbeView.StyleKey);
                opts.CaptureRootState = (comp, bag) =>
                {
                    if (comp is HotReloadProbeView v) bag.Set("CustomTag", v.CustomTag);
                };
                opts.RestoreRootState = (comp, bag) =>
                {
                    if (comp is HotReloadProbeView v && bag.TryGet<string>("CustomTag", out var tag)) v.CustomTag = tag;
                };
                opts.OnHotReloaded = reloadEvents.Add;
            });

            using var app = builder.Build();
            using var session = app.CreateSession<HotReloadProbeView>();
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);
            _ = session.RenderFrame(16.0);

#if DEBUG
            var devTools = session.DeveloperTools!;
            Assert.True(devTools.IsDevToolsOpen, "OpenDevToolsOnStartup should mount the F12 panel automatically.");
            Assert.True(devTools.IsHotReloadEnabled);

            var initialView = Assert.IsType<HotReloadProbeView>(session.RootComponent);
            var initialRootNode = initialView.RootNode;
            initialView.CustomTag = "preserved-across-remount";
            window.SimulateClick(30f, 30f);
            window.SimulateClick(30f, 30f);
            Assert.Equal(2, initialView.Clicks);

            // 1. Sub-100ms style-only fast path swaps stylesheet in-place without rebuilding nodes or losing state.
            var styleKind = session.TryProcessHotReloadSourceChange(tempFile, styleEditedWowUi);
            Assert.Equal(WowUiChangeClassification.StyleOnly, styleKind);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);

            Assert.Equal(1, devTools.StyleSwapGeneration);
            Assert.Equal(0, devTools.HotReloadGeneration);
            Assert.Same(initialView, session.RootComponent);
            Assert.Equal(initialRootNode, initialView.RootNode);
            Assert.Equal(2, initialView.Clicks);
            Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, session.Arena.GetVisualStyle(initialView.ButtonNode).BackgroundRgba);

            // 2. Sub-100ms template fast path patches static text in-place without full remount.
            _ = session.TryProcessHotReloadSourceChange(tempFile, templateEditedWowUi);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);

            Assert.Equal(1, devTools.TemplatePatchGeneration);
            Assert.Equal(0, devTools.HotReloadGeneration);
            Assert.Same(initialView, session.RootComponent);
            Assert.Equal("Hello FastPatch", session.Arena.GetText(initialView.LabelNode));

            // 3. Structural edit clears remount suppression, then MetadataUpdateHandler remounts root preserving state & keeping F12 open.
            var structuralKind = session.TryProcessHotReloadSourceChange(tempFile, structuralEditedWowUi);
            Assert.Equal(WowUiChangeClassification.Structural, structuralKind);

            hrSession.NotifyClearCache([typeof(HotReloadProbeView)]);
            hrSession.NotifyUpdateApplication([typeof(HotReloadProbeView)]);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);

            Assert.Equal(1, devTools.HotReloadGeneration);
            var reloadedView = Assert.IsType<HotReloadProbeView>(session.RootComponent);
            Assert.NotSame(initialView, reloadedView);
            Assert.True(initialView.Disposed);
            Assert.Equal(2, reloadedView.Clicks);
            Assert.Equal("preserved-across-remount", reloadedView.CustomTag);
            Assert.True(devTools.IsDevToolsOpen, "In-app F12 DevTools must stay open across full Hot Reload remount.");
            Assert.Contains(reloadEvents, static r => r.Kind == HotReloadKind.StyleFastPath && r.Succeeded);
            Assert.Contains(reloadEvents, static r => r.Kind == HotReloadKind.TemplateFastPath && r.Succeeded);
            Assert.Contains(reloadEvents, static r => r.Kind == HotReloadKind.FullRemount && r.Succeeded);
#else
            Assert.Null(session.DeveloperTools);
            Assert.Equal(WowUiChangeClassification.Unchanged, session.TryProcessHotReloadSourceChange(tempFile, styleEditedWowUi));
            Assert.Equal(WowUiChangeClassification.Unchanged, session.TryProcessHotReloadSourceChange(tempFile, templateEditedWowUi));
            Assert.Equal(WowUiChangeClassification.Unchanged, session.TryProcessHotReloadSourceChange(tempFile, structuralEditedWowUi));
#endif
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void UseDeveloperTools_MultiWindow_IsolatesF12PanelsAndHotReloadsBothWindows()
    {
        var hrSession = new HotReloadSession();
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        builder.UseDeveloperTools(opts => opts.HotReloadSession = hrSession);
        using var app = builder.Build();
        using var main = app.CreateSession<HotReloadProbeView>();
        var secondary = app.Windows.OpenWindow<HotReloadProbeView>(new WowUIWindowOpenOptions
        {
            Title = "Secondary",
            Width = 500,
            Height = 400
        });

        _ = main.RenderFrame(16.0);
        _ = app.Windows.TickSecondaryWindows(16.0);

#if DEBUG
        var mainDev = main.DeveloperTools!;
        var secDev = secondary.DeveloperTools!;
        Assert.NotSame(mainDev, secDev);
        Assert.False(mainDev.IsDevToolsOpen);
        Assert.False(secDev.IsDevToolsOpen);

        // Pressing F12 on secondary opens ONLY secondary's F12 DevTools panel.
        ((HeadlessDesktopWindow)secondary.Window).SimulateKeyDown(VirtualKey.F12);
        _ = app.Windows.TickSecondaryWindows(16.0);
        Assert.False(mainDev.IsDevToolsOpen);
        Assert.True(secDev.IsDevToolsOpen);

        var mainBefore = Assert.IsType<HotReloadProbeView>(main.RootComponent);
        var secBefore = Assert.IsType<HotReloadProbeView>(secondary.RootComponent);
        ((HeadlessDesktopWindow)main.Window).SimulateClick(30f, 30f);
        Assert.Equal(1, mainBefore.Clicks);

        // Broadcasting a Hot Reload update remounts BOTH primary and secondary windows on their own isolated schedulers.
        hrSession.NotifyClearCache([typeof(HotReloadProbeView)]);
        hrSession.NotifyUpdateApplication([typeof(HotReloadProbeView)]);
        main.Scheduler.FlushFrame();
        secondary.Scheduler.FlushFrame();

        Assert.Equal(1, mainDev.HotReloadGeneration);
        Assert.Equal(1, secDev.HotReloadGeneration);
        var mainAfter = Assert.IsType<HotReloadProbeView>(main.RootComponent);
        var secAfter = Assert.IsType<HotReloadProbeView>(secondary.RootComponent);
        Assert.NotSame(mainBefore, mainAfter);
        Assert.NotSame(secBefore, secAfter);
        Assert.Equal(1, mainAfter.Clicks);
        Assert.True(secDev.IsDevToolsOpen);
#else
        Assert.Null(main.DeveloperTools);
        Assert.Null(secondary.DeveloperTools);
#endif

        secondary.Dispose();
    }

    private sealed class HotReloadProbeView : WowComponent, IHotReloadState
    {
        public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("WowUI.Tests.HotReloadProbeView");
        private static readonly ushort ClassRoot = CssAtomRegistry.Intern("probe-root");
        private static readonly ushort ClassBtn = CssAtomRegistry.Intern("probe-btn");
        private static readonly ushort ClassLabel = CssAtomRegistry.Intern("probe-label");

        public NodeId ButtonNode { get; private set; } = NodeId.None;
        public NodeId LabelNode { get; private set; } = NodeId.None;
        public int Clicks { get; private set; }
        public string CustomTag { get; set; } = "initial";
        public bool Disposed { get; private set; }

        public void CaptureHotReloadState(HotReloadStateBag state) => state.Set("Probe.Clicks", Clicks);

        public void RestoreHotReloadState(HotReloadStateBag state)
        {
            if (state.TryGet<int>("Probe.Clicks", out var clicks)) Clicks = clicks;
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "probe-root");
            ctx.Arena.ToggleClass(root, ClassRoot, true);
            StyleResolver.SetNodeScope(ctx.Arena, root, StyleKey.ScopeId);

            ButtonNode = ctx.CreateElement(ElementTag.Button, "probe-btn");
            ctx.Arena.ToggleClass(ButtonNode, ClassBtn, true);
            StyleResolver.SetNodeScope(ctx.Arena, ButtonNode, StyleKey.ScopeId);
            StyleResolver.SetInlineStyle(ctx.Arena, ButtonNode, new StyleDeclaration { Width = 140f, Height = 48f });
            ctx.AttachChild(root, ButtonNode);

            LabelNode = ctx.CreateElement(ElementTag.Text, "probe-label");
            ctx.Arena.ToggleClass(LabelNode, ClassLabel, true);
            StyleResolver.SetNodeScope(ctx.Arena, LabelNode, StyleKey.ScopeId);
            ctx.Arena.SetText(LabelNode, "Hello v1");
            ctx.AttachChild(ButtonNode, LabelNode);

            ctx.Arena.AddEventListener(ButtonNode, EventKind.Click, _ => Clicks++);
            return root;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
