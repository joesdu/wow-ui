using System.Text;
using SkiaSharp;
using Xunit;

namespace WowUI.PreviewHost.Tests;

public sealed class PreviewHostTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WowUI.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate WowUI.slnx above AppContext.BaseDirectory.");
    }

    private static (byte R, byte G, byte B, byte A) SamplePngPixel(string base64Png, int x, int y)
    {
        var bytes = Convert.FromBase64String(base64Png);
        Assert.True(bytes.Length > 64);
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal((byte)'P', bytes[1]);
        Assert.Equal((byte)'N', bytes[2]);
        Assert.Equal((byte)'G', bytes[3]);

        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        var c = bitmap!.GetPixel(x, y);
        return (c.Red, c.Green, c.Blue, c.Alpha);
    }

    [Fact]
    public async Task LivePreview_RendersShowcase_HandlesClick_SwitchesTheme_AndHotPatchesStylesPreservingState()
    {
        var root = FindRepoRoot();
        var showcasePath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "ShowcaseApp.wowui");
        var source = await File.ReadAllTextAsync(showcasePath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();
        var lightFrame = await manager.OpenAsync(
            new PreviewOpenParams(
                "t-live",
                showcasePath,
                source,
                root,
                new PreviewOptions(Theme: "light", Width: 900, Height: 560, Scale: 1f, Mode: "auto")),
            allowBackgroundBuild: false);

        Assert.Equal("live", lightFrame.Mode);
        Assert.Equal("ShowcaseApp", lightFrame.ComponentName);
        Assert.True(lightFrame.NodeCount >= 12);

        // Light background near corner should be bright neutral (#F5F5F5)
        var lightBg = SamplePngPixel(lightFrame.PngBase64, 4, 4);
        Assert.True(lightBg.R > 220 && lightBg.G > 220 && lightBg.B > 220);

        // Inspect "+1 Reactive Click" button and verify 1-based source mapping
        var inspect = await manager.InspectAtAsync(new PreviewInspectAtParams("t-live", 80f, 140f, Reveal: true));
        Assert.True(inspect.Hit);
        Assert.NotNull(inspect.Box);
        Assert.NotNull(inspect.Source);
        Assert.Equal(Path.GetFullPath(showcasePath), Path.GetFullPath(inspect.Source!.FilePath), ignoreCase: true);
        Assert.InRange(inspect.Source.Line, 28, 44);

        // Click button center and confirm live state updates visually (counter 0 -> 1)
        var cx = inspect.Box!.X + (inspect.Box.Width / 2f);
        var cy = inspect.Box.Y + (inspect.Box.Height / 2f);
        var beforeClickPng = lightFrame.PngBase64;
        await manager.PointerEventAsync(new PreviewPointerEventParams("t-live", "down", cx, cy, Button: 0));
        var afterClick = await manager.PointerEventAsync(new PreviewPointerEventParams("t-live", "up", cx, cy, Button: 0));
        Assert.NotNull(afterClick);
        Assert.NotEqual(beforeClickPng, afterClick!.PngBase64);

        // Switch theme to Dark + Purple and verify dark background pixel
        var darkFrame = await manager.SetOptionsAsync(new PreviewSetOptionsParams(
            "t-live",
            new PreviewOptions(Theme: "dark", PrimaryColor: "#722ED1", Width: 900, Height: 560, Scale: 1f, Mode: "auto")));
        Assert.NotNull(darkFrame);
        Assert.Equal("dark", darkFrame!.Theme);
        var darkBg = SamplePngPixel(darkFrame.PngBase64, 4, 4);
        Assert.True(darkBg.R < 40 && darkBg.G < 40 && darkBg.B < 40);

        // Style-only edit hot-patches in place (< 100ms, no rebuild)
        var styleEdited = source.Replace("border-radius: {token.BorderRadiusLG};", "border-radius: 18px;", StringComparison.Ordinal);
        var hotStyleFrame = await manager.UpdateDocumentAsync(new PreviewUpdateDocumentParams("t-live", showcasePath, styleEdited, TriggerRebuild: false));
        Assert.NotNull(hotStyleFrame);
        Assert.Equal("hot-patched", hotStyleFrame!.Mode);

        // Static text edit hot-patches in place without losing live session
        var textEdited = styleEdited.Replace("+1 Reactive Click", "+1 Live Patched", StringComparison.Ordinal);
        var hotTextFrame = await manager.UpdateDocumentAsync(new PreviewUpdateDocumentParams("t-live", showcasePath, textEdited, TriggerRebuild: false));
        Assert.NotNull(hotTextFrame);
        Assert.Equal("hot-patched", hotTextFrame!.Mode);
        Assert.NotEqual(hotStyleFrame.PngBase64, hotTextFrame.PngBase64);
    }

    [Fact]
    public async Task WowPreviewAttribute_DiscoversClassAndFactoryScenarios_AndSwitchesLive()
    {
        var root = FindRepoRoot();
        var fixturePath = Path.Combine(root, "tests", "WowUI.PreviewHost.Tests", "Fixtures", "PreviewFixtureCard.wowui");
        var source = await File.ReadAllTextAsync(fixturePath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();
        var initial = await manager.OpenAsync(
            new PreviewOpenParams("t-scenarios", fixturePath, source, root, new PreviewOptions(Width: 500, Height: 300)),
            allowBackgroundBuild: false);

        Assert.Equal("live", initial.Mode);
        Assert.Contains(initial.Scenarios, static s => s.Id == "default");
        Assert.Contains(initial.Scenarios, static s => s.Name == "Compact Dark Fixture" && s.Kind == "classAttribute");
        Assert.Contains(initial.Scenarios, static s => s.Name == "Preloaded Count 42" && s.Kind == "factoryMethod");
        Assert.Contains(initial.Scenarios, static s => s.Name == "Companion Mobile" && s.Kind == "factoryMethod");

        var preloadedScenario = initial.Scenarios.Single(static s => s.Name == "Preloaded Count 42");
        var switched = await manager.SetOptionsAsync(new PreviewSetOptionsParams(
            "t-scenarios",
            new PreviewOptions(Width: 500, Height: 300, ScenarioId: preloadedScenario.Id)));

        Assert.NotNull(switched);
        Assert.Equal("live", switched!.Mode);
        Assert.Equal(preloadedScenario.Id, switched.ActiveScenarioId);
        Assert.NotEqual(initial.PngBase64, switched.PngBase64);

        var darkScenario = initial.Scenarios.Single(static s => s.Name == "Compact Dark Fixture");
        var darkSwitched = await manager.SetOptionsAsync(new PreviewSetOptionsParams(
            "t-scenarios",
            new PreviewOptions(ScenarioId: darkScenario.Id)));

        Assert.NotNull(darkSwitched);
        Assert.Equal("dark-compact", darkSwitched!.Theme);
        Assert.Equal(420, darkSwitched.LogicalWidth);
        Assert.Equal(260, darkSwitched.LogicalHeight);
    }

    [Fact]
    public async Task StaticAstFallback_ExpandsLocalImportsAndSlots_MapsExactSourceLines_AndHandlesBrokenSyntax()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "wowui-preview-static-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var badgePath = Path.Combine(tmpDir, "ChildBadge.wowui");
            await File.WriteAllTextAsync(badgePath, """
@component ChildBadge(string Text = "Default Badge") {
  return (
    <div class="badge-box">
      <text class="badge-label">{Text}</text>
      <slot />
    </div>
  );
}
<style scoped token="AliasToken">
.badge-box { padding: 8px; background: {token.ColorPrimaryBg}; border-radius: 6px; }
.badge-label { font-size: 14px; color: {token.ColorPrimary}; }
</style>
""", TestContext.Current.CancellationToken);

            var pagePath = Path.Combine(tmpDir, "StandalonePage.wowui");
            var pageSource = """
@import Badge = "./ChildBadge.wowui";

@component StandalonePage {
  public Signal<string> Subtitle { get; } = new("Parentheses (OK)");

  return (
    <div class="page">
      <text class="heading">{Subtitle.Value}</text>
      <Badge Text="Imported Pill">
        <text class="slot-child">Projected Content</text>
      </Badge>
    </div>
  );
}

<style scoped lang="less" token="AliasToken">
@pad: 16px;
.page {
  flex-direction: column;
  padding: @pad;
  gap: 10px;
  background: {token.ColorBgContainer};
  .heading { font-size: 20px; color: {token.ColorText}; }
}
</style>
""";
            await File.WriteAllTextAsync(pagePath, pageSource, TestContext.Current.CancellationToken);

            using var manager = new PreviewSessionManager();
            var frame = await manager.OpenAsync(
                new PreviewOpenParams("t-static", pagePath, pageSource, tmpDir, new PreviewOptions(Width: 520, Height: 260, Mode: "auto")),
                allowBackgroundBuild: false);

            Assert.Equal("static-ast", frame.Mode);
            Assert.True(frame.NodeCount >= 5);
            var pixel = SamplePngPixel(frame.PngBase64, 24, 24);
            Assert.Equal(255, pixel.A);

            // Reverse source line highlight finds the heading element
            var highlighted = await manager.HighlightSourceAsync(new PreviewHighlightSourceParams("t-static", pagePath, 8));
            Assert.NotNull(highlighted);
            Assert.NotNull(highlighted!.InspectHighlight);
            Assert.Equal(8, highlighted.InspectHighlight!.Line);

            // Broken syntax does not throw and surfaces diagnostics cleanly
            var brokenSource = """
@component StandalonePage {
  return (
    <div class="page" broken={>
      <text>Still Alive</text>
    </div>
  );
}
""";
            var brokenFrame = await manager.UpdateDocumentAsync(new PreviewUpdateDocumentParams("t-static", pagePath, brokenSource, TriggerRebuild: false));
            Assert.NotNull(brokenFrame);
            Assert.Equal("static-ast", brokenFrame!.Mode);
            Assert.NotEmpty(brokenFrame.Diagnostics);
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task StdioServer_HandlesLeadingUtf8Bom_AndCompletesFullJsonRpcRoundTrip()
    {
        var root = FindRepoRoot();
        var showcasePath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "ShowcaseApp.wowui");
        var escapedPath = showcasePath.Replace("\\", "\\\\", StringComparison.Ordinal);

        var messages = new[]
        {
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"preview/initialize\",\"params\":{}}",
            $"{{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"preview/open\",\"params\":{{\"sessionId\":\"stdio-1\",\"filePath\":\"{escapedPath}\",\"options\":{{\"theme\":\"light\",\"width\":640,\"height\":400,\"mode\":\"static\"}}}}}}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"preview/close\",\"params\":{\"sessionId\":\"stdio-1\"}}",
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"shutdown\",\"params\":null}",
            "{\"jsonrpc\":\"2.0\",\"method\":\"exit\",\"params\":null}"
        };

        using var input = new MemoryStream();
        // Prepend UTF-8 BOM (EF BB BF) to reproduce .NET Framework / Visual Studio / PowerShell pipe hosts
        input.Write([0xEF, 0xBB, 0xBF], 0, 3);
        foreach (var msg in messages)
        {
            var body = Encoding.UTF8.GetBytes(msg);
            var hdr = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            input.Write(hdr, 0, hdr.Length);
            input.Write(body, 0, body.Length);
        }
        input.Position = 0;

        using var output = new MemoryStream();
        var exitCode = await PreviewStdioServer.RunAsync(input, output);
        Assert.Equal(0, exitCode);

        var rawOut = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains("\"name\":\"wowui-preview-host\"", rawOut, StringComparison.Ordinal);
        Assert.Contains("\"id\":2", rawOut, StringComparison.Ordinal);
        Assert.Contains("\"mode\":\"static-ast\"", rawOut, StringComparison.Ordinal);
        Assert.Contains("\"id\":4", rawOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IdlePointerMove_SkipsRedundantRender_And_OpenDoesNotDuplicateFrameNotification()
    {
        var root = FindRepoRoot();
        var showcasePath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "ShowcaseApp.wowui");
        var source = await File.ReadAllTextAsync(showcasePath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();
        var pushedFrames = 0;
        manager.FrameProduced += _ => Interlocked.Increment(ref pushedFrames);

        var frame = await manager.OpenAsync(
            new PreviewOpenParams("t-perf", showcasePath, source, root, new PreviewOptions(Width: 800, Height: 500, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.NotNull(frame);
        Assert.Equal(0, pushedFrames); // Returned via RPC result; no duplicate notification

        // First move onto empty area establishes hovered node; subsequent moves inside the same empty area must skip rendering
        await manager.PointerEventAsync(new PreviewPointerEventParams("t-perf", "move", 700f, 450f));
        var beforeIdleMoves = pushedFrames;
        var idle1 = await manager.PointerEventAsync(new PreviewPointerEventParams("t-perf", "move", 705f, 450f));
        var idle2 = await manager.PointerEventAsync(new PreviewPointerEventParams("t-perf", "move", 710f, 450f));
        Assert.Null(idle1);
        Assert.Null(idle2);
        Assert.Equal(beforeIdleMoves, pushedFrames);

        // Moving onto the primary button triggers hover change and emits exactly one updated frame
        var hoverFrame = await manager.PointerEventAsync(new PreviewPointerEventParams("t-perf", "move", 80f, 140f));
        Assert.NotNull(hoverFrame);
        Assert.Equal(beforeIdleMoves + 1, pushedFrames);
    }

    private static bool ContainsPixelMatching(string base64Png, Func<byte, byte, byte, bool> predicate)
    {
        var bytes = Convert.FromBase64String(base64Png);
        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        for (var y = 0; y < bitmap!.Height; y += 2)
        {
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                var c = bitmap.GetPixel(x, y);
                if (predicate(c.Red, c.Green, c.Blue))
                {
                    return true;
                }
            }
        }
        return false;
    }

    [Fact]
    public async Task ComponentDesign_CustomTokenButtons_RenderAccuratelyInLiveStaticAndHotPatchModes()
    {
        var root = FindRepoRoot();
        var antBtnPath = Path.Combine(root, "src", "WowUI.AntDesign", "Components", "Basic", "AntButton.wowui");
        var antBtnSource = await File.ReadAllTextAsync(antBtnPath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();

        // 1. AntButton in Live mode discovers auto-variant scenarios (Primary / Danger / Disabled / Loading)
        //    and renders centered at intrinsic width with readable "Button" label instead of a 640px blank bar.
        var antDefault = await manager.OpenAsync(
            new PreviewOpenParams("t-antbtn", antBtnPath, antBtnSource, root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", antDefault.Mode);
        Assert.Empty(antDefault.Diagnostics);
        Assert.Contains(antDefault.Scenarios, static s => s.Id == "auto:Type=Primary");
        Assert.Contains(antDefault.Scenarios, static s => s.Id == "auto:Danger=true");

        var inspectCenter = await manager.InspectAtAsync(new PreviewInspectAtParams("t-antbtn", 320f, 180f, Reveal: false));
        Assert.True(inspectCenter.Hit);
        Assert.NotNull(inspectCenter.Box);
        Assert.InRange(inspectCenter.Box!.Width, 24f, 220f); // Intrinsic button width, NOT stretched to 640px

        // Switch to auto-discovered Primary scenario -> renders real AntD blue (#1677FF) primary button
        var antPrimary = await manager.SetOptionsAsync(new PreviewSetOptionsParams(
            "t-antbtn",
            new PreviewOptions(Width: 640, Height: 360, Mode: "auto", ScenarioId: "auto:Type=Primary")));
        Assert.NotNull(antPrimary);
        Assert.Equal("live", antPrimary!.Mode);
        Assert.True(ContainsPixelMatching(antPrimary.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60),
            "Expected AntButton Primary scenario to render Ant Design primary blue pixels.");

        // Switch to auto-discovered Danger scenario -> renders real AntD red (#FF4D4F) danger button
        var antDanger = await manager.SetOptionsAsync(new PreviewSetOptionsParams(
            "t-antbtn",
            new PreviewOptions(Width: 640, Height: 360, Mode: "auto", ScenarioId: "auto:Danger=true")));
        Assert.NotNull(antDanger);
        Assert.True(ContainsPixelMatching(antDanger!.PngBase64, static (r, g, b) => r > 210 && g < 110 && b < 110),
            "Expected AntButton Danger scenario to render Ant Design danger red pixels.");

        // Live style edit on a custom-token component (token="ButtonToken") hot-patches in place with 0 errors
        var editedStyle = antBtnSource.Replace("border-radius: {token.BorderRadius};", "border-radius: 16px;", StringComparison.Ordinal);
        var hotPatched = await manager.UpdateDocumentAsync(new PreviewUpdateDocumentParams("t-antbtn", antBtnPath, editedStyle, TriggerRebuild: false));
        Assert.NotNull(hotPatched);
        Assert.Equal("hot-patched", hotPatched!.Mode);
        Assert.Empty(hotPatched.Diagnostics);

        // 2. Static AST mode on TokenButtonDemo (token="ButtonToken") resolves ButtonToken without WOWHR04
        //    and renders a blue rounded button centered at intrinsic width.
        var tokenBtnPath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "TokenButtonDemo.wowui");
        var tokenBtnSource = await File.ReadAllTextAsync(tokenBtnPath, TestContext.Current.CancellationToken);
        var tokenBtnStatic = await manager.OpenAsync(
            new PreviewOpenParams("t-tokenbtn", tokenBtnPath, tokenBtnSource, root, new PreviewOptions(Width: 640, Height: 360, Mode: "static")),
            allowBackgroundBuild: false);
        Assert.Equal("static-ast", tokenBtnStatic.Mode);
        Assert.Empty(tokenBtnStatic.Diagnostics);
        Assert.True(ContainsPixelMatching(tokenBtnStatic.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60),
            "Expected TokenButtonDemo in static-ast mode to resolve ButtonToken and render blue primary fill.");

        // 3. Static AST mode on ArcButton (token="ArcButtonToken") evaluates @if (Loading) cleanly as false
        //    instead of spuriously rendering loading/trailing <ArcIcon> placeholders.
        var arcBtnPath = Path.Combine(root, "src", "WowUI.ArcDesign", "Components", "Buttons", "ArcButton.wowui");
        var arcBtnSource = await File.ReadAllTextAsync(arcBtnPath, TestContext.Current.CancellationToken);
        var arcBtnStatic = await manager.OpenAsync(
            new PreviewOpenParams("t-arcbtn", arcBtnPath, arcBtnSource, root, new PreviewOptions(Width: 640, Height: 360, Mode: "static")),
            allowBackgroundBuild: false);
        Assert.Equal("static-ast", arcBtnStatic.Mode);
        Assert.Empty(arcBtnStatic.Diagnostics);
        Assert.True(arcBtnStatic.NodeCount <= 5, $"Expected false @if branches omitted in ArcButton static preview, got {arcBtnStatic.NodeCount} nodes.");
    }

    [Fact]
    public async Task ComponentDesign_BrandNewUncompiledButton_SupportsRealTimeTypingHoverAndDataVariant()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "wowui-preview-design-btn-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var btnPath = Path.Combine(tmpDir, "CustomDesignButton.wowui");
            var v1Source = """
@component CustomDesignButton(
  string Text = "Deploy Now",
  string Variant = "primary",
  bool Disabled = false
) {
  return (
    <button class="my-btn" class:is-disabled={Disabled} data-variant={Variant}>
      <slot><text class="my-btn-text">{Text}</text></slot>
    </button>
  );
}

<style scoped lang="less" token="MyCustomBtnToken">
.my-btn {
  display: flex;
  flex-direction: row;
  align-items: center;
  justify-content: center;
  min-width: 120px;
  height: {token.ControlHeight};
  padding: 0px {token.PaddingInline};
  border-radius: {token.BorderRadius};
  border: 1px solid {token.DefaultBorder};
  background: {token.DefaultBg};
  color: {token.DefaultColor};
  box-shadow: 0 2px 6px rgba(0, 0, 0, 0.12);

  &[data-variant="primary"] {
    background: #1677FF;
    border-color: #1677FF;
    color: #FFFFFF;

    &:hover {
      background: #4096FF;
    }
  }

  &[data-variant="danger"] {
    background: #FF4D4F;
    border-color: #FF4D4F;
    color: #FFFFFF;
  }

  &.is-disabled {
    opacity: 0.45;
  }
}
</style>
""";
            await File.WriteAllTextAsync(btnPath, v1Source, TestContext.Current.CancellationToken);

            using var manager = new PreviewSessionManager();
            var frame1 = await manager.OpenAsync(
                new PreviewOpenParams("t-newbtn", btnPath, v1Source, tmpDir, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
                allowBackgroundBuild: false);

            Assert.Equal("static-ast", frame1.Mode);
            // Primary variant matched via evaluated data-variant={Variant} -> blue fill at center
            Assert.True(ContainsPixelMatching(frame1.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60));

            // Centered intrinsic sizing: outer <button class="my-btn"> respects min-width: 120px (not stretched to 640px)
            var btnHighlighted = await manager.HighlightSourceAsync(new PreviewHighlightSourceParams("t-newbtn", btnPath, 7));
            Assert.NotNull(btnHighlighted?.InspectHighlight?.Box);
            Assert.InRange(btnHighlighted!.InspectHighlight!.Box!.Width, 118f, 260f);

            var hit = await manager.InspectAtAsync(new PreviewInspectAtParams("t-newbtn", 320f, 180f, Reveal: false));
            Assert.True(hit.Hit);
            Assert.NotNull(hit.Box);
            Assert.InRange(hit.Box!.Width, 40f, 260f);

            // Hover over button center triggers :hover style update live even in zero-build Static AST mode
            var hoverFrame = await manager.PointerEventAsync(new PreviewPointerEventParams("t-newbtn", "move", 320f, 180f));
            Assert.NotNull(hoverFrame);
            Assert.NotEqual(frame1.PngBase64, hoverFrame!.PngBase64);

            // Real-time typing edit changing Variant default to "danger" immediately updates visual fill to red
            var v2Source = v1Source.Replace("string Variant = \"primary\"", "string Variant = \"danger\"", StringComparison.Ordinal);
            var frame2 = await manager.UpdateDocumentAsync(new PreviewUpdateDocumentParams("t-newbtn", btnPath, v2Source, TriggerRebuild: false));
            Assert.NotNull(frame2);
            Assert.True(ContainsPixelMatching(frame2!.PngBase64, static (r, g, b) => r > 210 && g < 110 && b < 110),
                "Expected real-time Variant='danger' edit to match [data-variant=\"danger\"] and render red fill.");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task HybridStaticAst_And_DiGenericHydration_RenderMainViewLayoutGridEditorCardAndAntSelect()
    {
        var root = FindRepoRoot();
        using var manager = new PreviewSessionManager();

        // 1. MainView.wowui (DI constructor: GreetingService, ConfigProvider) boots into LIVE mode
        var mainViewPath = Path.Combine(root, "samples", "WowUI.Demo.QuickStart", "MainView.wowui");
        var mainViewSrc = await File.ReadAllTextAsync(mainViewPath, TestContext.Current.CancellationToken);
        var mainLive = await manager.OpenAsync(
            new PreviewOpenParams("t-main-live", mainViewPath, mainViewSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", mainLive.Mode);
        Assert.Empty(mainLive.Diagnostics);
        Assert.True(ContainsPixelMatching(mainLive.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60),
            "Expected live MainView to render blue primary AntButton.");

        // 2. MainView.wowui in pure static mode Hybrid-mounts real <AntButton Type={AntButtonType.Primary} />
        var mainStatic = await manager.OpenAsync(
            new PreviewOpenParams("t-main-static", mainViewPath, mainViewSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "static")),
            allowBackgroundBuild: false);
        Assert.Equal("static-ast", mainStatic.Mode);
        Assert.Empty(mainStatic.Diagnostics);
        Assert.True(ContainsPixelMatching(mainStatic.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60),
            "Expected static-ast MainView to hybrid-mount real blue primary AntButton.");

        // 3. LayoutShowcaseDemo.wowui in static mode evaluates CSS Grid, box-shadow, margin:auto, and nested WowButton[data-variant="primary"]
        var layoutPath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "LayoutShowcaseDemo.wowui");
        var layoutSrc = await File.ReadAllTextAsync(layoutPath, TestContext.Current.CancellationToken);
        var layoutStatic = await manager.OpenAsync(
            new PreviewOpenParams("t-layout-static", layoutPath, layoutSrc, root, new PreviewOptions(Width: 640, Height: 480, Mode: "static")),
            allowBackgroundBuild: false);
        Assert.Equal("static-ast", layoutStatic.Mode);
        Assert.Empty(layoutStatic.Diagnostics);
        // Bottom nested <WowButton Variant="primary" /> (y > 380) renders blue primary fill
        var layoutBytes = Convert.FromBase64String(layoutStatic.PngBase64);
        using (var bmp = SKBitmap.Decode(layoutBytes))
        {
            Assert.NotNull(bmp);
            var foundBlueNestedBtn = false;
            for (var y = 380; y < bmp!.Height; y += 2)
            {
                for (var x = 20; x < bmp.Width - 20; x += 4)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.Blue > 200 && px.Green > 90 && px.Red < 60)
                    {
                        foundBlueNestedBtn = true;
                        break;
                    }
                }
                if (foundBlueNestedBtn) break;
            }
            Assert.True(foundBlueNestedBtn, "Expected nested <WowButton Variant='primary'> in LayoutShowcaseDemo static preview to render blue.");
        }

        // 4. EditorCard.wowui (required IReadOnlySignal<OwnerText> / IReadOnlySignal<bool>) hydrates cleanly into LIVE mode
        var editorCardPath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "Interop", "Pages", "Owner", "EditorCard.wowui");
        var editorCardSrc = await File.ReadAllTextAsync(editorCardPath, TestContext.Current.CancellationToken);
        var editorLive = await manager.OpenAsync(
            new PreviewOpenParams("t-editor", editorCardPath, editorCardSrc, root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", editorLive.Mode);
        Assert.Empty(editorLive.Diagnostics);

        // 5. Generic AntSelect<T> resolves CLR backtick arity and closes generic type into LIVE mode
        var selectPath = Path.Combine(root, "src", "WowUI.AntDesign", "Components", "Form", "AntSelect.wowui");
        var selectSrc = await File.ReadAllTextAsync(selectPath, TestContext.Current.CancellationToken);
        var selectLive = await manager.OpenAsync(
            new PreviewOpenParams("t-select", selectPath, selectSrc, root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", selectLive.Mode);
        Assert.Empty(selectLive.Diagnostics);
    }

    private static int CountDistinctSampledColors(string base64Png)
    {
        var bytes = Convert.FromBase64String(base64Png);
        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        var colors = new HashSet<uint>();
        for (var y = 0; y < bitmap!.Height; y += 2)
        {
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                var c = bitmap.GetPixel(x, y);
                colors.Add(((uint)c.Alpha << 24) | ((uint)c.Red << 16) | ((uint)c.Green << 8) | c.Blue);
            }
        }
        return colors.Count;
    }

    [Fact]
    public async Task SmartHydration_RendersModalsEnumSelectorsTablesR3MobilePagesAndEmptySlotContainers()
    {
        var root = FindRepoRoot();
        using var manager = new PreviewSessionManager();

        // 1. Sequential tab switch on the SAME session from MainView (0 open overlays) -> AntModal -> ArcDialog
        //    verifies both auto-opened PortalOverlayManager modals AND RepaintBoundary layer cache invalidation across arenas.
        var mainViewPath = Path.Combine(root, "samples", "WowUI.Demo.QuickStart", "MainView.wowui");
        var mainViewSrc = await File.ReadAllTextAsync(mainViewPath, TestContext.Current.CancellationToken);
        var fMain = await manager.OpenAsync(
            new PreviewOpenParams("tab-switch", mainViewPath, mainViewSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fMain.Mode);

        // Template edit on MainView (which contains <AntButton /> children) hot-patches in place without dropping out of live state!
        var patchedMainSrc = mainViewSrc.Replace("Hello, WowUI.Desktop", "Hello, Hot-Patched Designer", StringComparison.Ordinal);
        var fPatchedMain = await manager.UpdateDocumentAsync(
            new PreviewUpdateDocumentParams("tab-switch", mainViewPath, patchedMainSrc, TriggerRebuild: false));
        Assert.NotNull(fPatchedMain);
        Assert.Equal("hot-patched", fPatchedMain!.Mode);
        Assert.NotEqual(fMain.PngBase64, fPatchedMain.PngBase64);

        var antModalPath = Path.Combine(root, "src", "WowUI.AntDesign", "Components", "Feedback", "AntModal.wowui");
        var antModalSrc = await File.ReadAllTextAsync(antModalPath, TestContext.Current.CancellationToken);
        var fModal = await manager.OpenAsync(
            new PreviewOpenParams("tab-switch", antModalPath, antModalSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fModal.Mode);
        Assert.True(CountDistinctSampledColors(fModal.PngBase64) > 8, "Expected AntModal portal dialog to render visibly on stage.");

        // Code-behind empty shell promotion in Static mode also renders AntModal visibly
        var fModalStatic = await manager.OpenAsync(
            new PreviewOpenParams("tab-switch-static", antModalPath, antModalSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "static")),
            allowBackgroundBuild: false);
        Assert.Equal("static-ast", fModalStatic.Mode);
        Assert.True(CountDistinctSampledColors(fModalStatic.PngBase64) > 8, "Expected AntModal in static mode to hybrid-promote and render visibly.");

        var arcDialogPath = Path.Combine(root, "src", "WowUI.ArcDesign", "Components", "Overlays", "ArcDialog.wowui");
        var arcDialogSrc = await File.ReadAllTextAsync(arcDialogPath, TestContext.Current.CancellationToken);
        var fDialog = await manager.OpenAsync(
            new PreviewOpenParams("tab-switch", arcDialogPath, arcDialogSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fDialog.Mode);
        Assert.True(CountDistinctSampledColors(fDialog.PngBase64) > 8, "Expected ArcDialog portal dialog to render visibly after tab switch.");

        // 2. Generic `where TEnum : struct, Enum` constraint closes with PreviewSampleOption
        var enumSelPath = Path.Combine(root, "src", "WowUI.ArcDesign", "Components", "Toggles", "ArcEnumSelector.wowui");
        var enumSelSrc = await File.ReadAllTextAsync(enumSelPath, TestContext.Current.CancellationToken);
        var fEnumSel = await manager.OpenAsync(
            new PreviewOpenParams("t-enumsel", enumSelPath, enumSelSrc, root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fEnumSel.Mode);
        Assert.True(CountDistinctSampledColors(fEnumSel.PngBase64) > 4);

        // 3. Required delegate synthesis (`KeySelector`) + collection seeding (`Columns`, `DataSource`) on AntTable
        var tablePath = Path.Combine(root, "src", "WowUI.AntDesign", "Components", "DataDisplay", "AntTable.wowui");
        var tableSrc = await File.ReadAllTextAsync(tablePath, TestContext.Current.CancellationToken);
        var fTable = await manager.OpenAsync(
            new PreviewOpenParams("t-table", tablePath, tableSrc, root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fTable.Mode);
        Assert.True(CountDistinctSampledColors(fTable.PngBase64) > 4);

        // 4. Abstract singleton synthesis (`TimeProvider.System`) on R3ArcWorkbench + shared scheduler on MobileControlsPage
        var r3Path = Path.Combine(root, "samples", "WowUI.Demo.R3Arc", "R3ArcWorkbench.wowui");
        var r3Src = await File.ReadAllTextAsync(r3Path, TestContext.Current.CancellationToken);
        var fR3 = await manager.OpenAsync(
            new PreviewOpenParams("t-r3", r3Path, r3Src, root, new PreviewOptions(Width: 960, Height: 640, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fR3.Mode);
        Assert.True(CountDistinctSampledColors(fR3.PngBase64) > 10);

        var mobHomePath = Path.Combine(root, "samples", "WowUI.Demo.Mobile", "Pages", "MobileHomePage.wowui");
        var mobCtrlPath = Path.Combine(root, "samples", "WowUI.Demo.Mobile", "Pages", "MobileControlsPage.wowui");
        var fMob1 = await manager.OpenAsync(
            new PreviewOpenParams("t-mob-1", mobHomePath, await File.ReadAllTextAsync(mobHomePath, TestContext.Current.CancellationToken), root, new PreviewOptions(Width: 420, Height: 760, Mode: "auto")),
            allowBackgroundBuild: false);
        var fMob2 = await manager.OpenAsync(
            new PreviewOpenParams("t-mob-2", mobCtrlPath, await File.ReadAllTextAsync(mobCtrlPath, TestContext.Current.CancellationToken), root, new PreviewOptions(Width: 420, Height: 760, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fMob1.Mode);
        Assert.Equal("live", fMob2.Mode);

        // 5. 0px-collapsed slot container rescue (AntWatermark & PageShell)
        var watermarkPath = Path.Combine(root, "src", "WowUI.AntDesign", "Components", "Feedback", "AntWatermark.wowui");
        var fWatermark = await manager.OpenAsync(
            new PreviewOpenParams("t-wm", watermarkPath, await File.ReadAllTextAsync(watermarkPath, TestContext.Current.CancellationToken), root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", fWatermark.Mode);
        Assert.True(CountDistinctSampledColors(fWatermark.PngBase64) > 4);
    }

    [Fact]
    public async Task VectorInspectOverlay_EmitsZeroPngFramesOnHoverAndToggle_WithFullFourLayerBoxModel()
    {
        var root = FindRepoRoot();
        var showcasePath = Path.Combine(root, "samples", "WowUI.Demo.Shared", "ShowcaseApp.wowui");
        var source = await File.ReadAllTextAsync(showcasePath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();
        var pngFramesEmitted = 0;
        PreviewInspectHighlightNotification? lastHighlight = null;
        manager.FrameProduced += _ => Interlocked.Increment(ref pngFramesEmitted);
        manager.InspectHighlightChanged += h => lastHighlight = h;

        var initial = await manager.OpenAsync(
            new PreviewOpenParams(
                "t-vec-inspect",
                showcasePath,
                source,
                root,
                new PreviewOptions(Width: 900, Height: 560, Mode: "auto", InspectEnabled: false, VectorInspectOverlay: true)),
            allowBackgroundBuild: false);
        Assert.Equal("live", initial.Mode);
        Assert.Equal(0, pngFramesEmitted);

        // Enabling Inspect mode with VectorInspectOverlay=true skips PNG re-render
        var toggledOn = await manager.SetOptionsAsync(new PreviewSetOptionsParams(
            "t-vec-inspect",
            new PreviewOptions(Width: 900, Height: 560, Mode: "auto", InspectEnabled: true, VectorInspectOverlay: true)));
        Assert.NotNull(toggledOn);
        Assert.Equal("crosshair", toggledOn!.Cursor);
        Assert.Equal(0, pngFramesEmitted);

        // Hovering across interactive elements emits lightweight vector highlight notifications with 0 PNG frames!
        var moveResult = await manager.PointerEventAsync(new PreviewPointerEventParams("t-vec-inspect", "move", 80f, 140f));
        Assert.Null(moveResult);
        Assert.Equal(0, pngFramesEmitted);
        Assert.NotNull(lastHighlight?.InspectHighlight?.Box);
        Assert.True(lastHighlight!.InspectHighlight!.Box!.Width > 50f);
        Assert.True(lastHighlight.InspectHighlight.Box.ContentWidth > 0f);
    }

    [Fact]
    public async Task InProcessRoslynHotCompiler_CompilesUnsavedScriptAndTemplateEdits_PreservesLiveState_AndSupportsZeroCsprojLive()
    {
        var root = FindRepoRoot();
        var mainViewPath = Path.Combine(root, "samples", "WowUI.Demo.QuickStart", "MainView.wowui");
        var mainViewSrc = await File.ReadAllTextAsync(mainViewPath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();

        // 1. Open MainView in LIVE mode and mutate ClickCount Signal to 7
        var initial = await manager.OpenAsync(
            new PreviewOpenParams("t-roslyn", mainViewPath, mainViewSrc, root, new PreviewOptions(Width: 640, Height: 420, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", initial.Mode);
        Assert.NotNull(initial.Props);

        var afterSetCount = await manager.SetPropAsync(new PreviewSetPropParams("t-roslyn", "ClickCount", "7"));
        Assert.NotNull(afterSetCount);
        Assert.Contains(afterSetCount!.Props!, static p => p.Name == "ClickCount" && p.Value == "7" && p.IsModified);

        // 2. Unsaved structural + C# <script> edit (adds a new Signal<string> & C# method & new button WITHOUT disk save!)
        var v2Source = mainViewSrc
            .Replace(
                "public Signal<int> ClickCount { get; } = new(0);",
                "public Signal<int> ClickCount { get; } = new(0);\npublic Signal<string> HotTag { get; } = new(\"ROSLYN-V2\");\npublic void BoostByTen() { ClickCount.Value += 10; }",
                StringComparison.Ordinal)
            .Replace(
                "<text class=\"title\">Hello, WowUI.Desktop</text>",
                "<text class=\"title\">Hello, Roslyn Hot Compile</text>\n      <button class=\"boost-btn\" onClick={BoostByTen}>{HotTag.Value}</button>",
                StringComparison.Ordinal);

        var hotCompiledV2 = await manager.UpdateDocumentAsync(
            new PreviewUpdateDocumentParams("t-roslyn", mainViewPath, v2Source, TriggerRebuild: false));
        Assert.NotNull(hotCompiledV2);
        Assert.True(
            hotCompiledV2!.Mode == "live",
            $"Expected live mode, got '{hotCompiledV2.Mode}' ({hotCompiledV2.StatusMessage}): " +
            string.Join(" | ", hotCompiledV2.Diagnostics.Select(static d => $"[{d.Code}] {d.Message} ({d.FilePath}:{d.Line})")));
        Assert.Contains("Roslyn", hotCompiledV2.StatusMessage, StringComparison.OrdinalIgnoreCase);
        // Live ClickCount == 7 state survived the C# recompile, AND the newly declared HotTag Signal is live in Props!
        Assert.Contains(hotCompiledV2.Props!, static p => p.Name == "ClickCount" && p.Value == "7");
        Assert.Contains(hotCompiledV2.Props!, static p => p.Name == "HotTag" && p.Value == "ROSLYN-V2");

        // 3. Second consecutive unsaved edit hits the stateful incremental Roslyn cache!
        var v3Source = v2Source.Replace("ROSLYN-V2", "ROSLYN-INCREMENTAL-V3", StringComparison.Ordinal);
        var hotCompiledV3 = await manager.UpdateDocumentAsync(
            new PreviewUpdateDocumentParams("t-roslyn", mainViewPath, v3Source, TriggerRebuild: false));
        Assert.NotNull(hotCompiledV3);
        Assert.Equal("live", hotCompiledV3!.Mode);
        Assert.Contains("Roslyn incremental", hotCompiledV3.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(hotCompiledV3.Props!, static p => p.Name == "HotTag" && p.Value == "ROSLYN-INCREMENTAL-V3");

        // 4. Click the newly hot-compiled <button class="boost-btn" onClick={BoostByTen}> and verify BoostByTen() runs (+10 -> 17)!
        var boostHighlight = await manager.HighlightSourceAsync(new PreviewHighlightSourceParams("t-roslyn", mainViewPath, 40));
        Assert.NotNull(boostHighlight?.InspectHighlight?.Box);
        var bx = boostHighlight!.InspectHighlight!.Box!.X + (boostHighlight.InspectHighlight.Box.Width / 2f);
        var by = boostHighlight.InspectHighlight.Box.Y + (boostHighlight.InspectHighlight.Box.Height / 2f);
        await manager.PointerEventAsync(new PreviewPointerEventParams("t-roslyn", "down", bx, by, Button: 0));
        var afterBoostClick = await manager.PointerEventAsync(new PreviewPointerEventParams("t-roslyn", "up", bx, by, Button: 0));
        Assert.NotNull(afterBoostClick);
        Assert.Contains(afterBoostClick!.Props!, static p => p.Name == "ClickCount" && p.Value == "17");

        // 5. Standalone zero-.csproj .wowui file in temp folder compiles to LIVE interactive mode when Mode="live"!
        var tmpDir = Path.Combine(Path.GetTempPath(), "wowui-roslyn-standalone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var standalonePath = Path.Combine(tmpDir, "LiveScratchCounter.wowui");
            var standaloneSource = """
@using WowUI.Reactive;

@component LiveScratchCounter(string Label = "Standalone Live") {
  public Signal<int> Taps { get; } = new(0);
  private void Tap() => Taps.Value++;

  return (
    <button class="tap-btn" onClick={Tap}>
      <text>{Label}: {Taps.Value}</text>
    </button>
  );
}

<style scoped token="AliasToken">
.tap-btn {
  padding: 12px 20px;
  background: {token.ColorPrimary};
  color: #FFFFFF;
  border-radius: 8px;
}
</style>
""";
            await File.WriteAllTextAsync(standalonePath, standaloneSource, TestContext.Current.CancellationToken);

            var liveStandalone = await manager.OpenAsync(
                new PreviewOpenParams("t-standalone-live", standalonePath, standaloneSource, tmpDir, new PreviewOptions(Width: 480, Height: 260, Mode: "live")),
                allowBackgroundBuild: false);
            Assert.Equal("live", liveStandalone.Mode);
            Assert.Contains(liveStandalone.Props!, static p => p.Name == "Label" && p.Value == "Standalone Live");
            Assert.Contains(liveStandalone.Props!, static p => p.Name == "Taps" && p.Value == "0");

            // Click centered standalone button (240, 130) -> Taps increments 0 -> 1 in pure in-memory compiled component!
            await manager.PointerEventAsync(new PreviewPointerEventParams("t-standalone-live", "down", 240f, 130f, Button: 0));
            var tappedFrame = await manager.PointerEventAsync(new PreviewPointerEventParams("t-standalone-live", "up", 240f, 130f, Button: 0));
            Assert.NotNull(tappedFrame);
            Assert.Contains(tappedFrame!.Props!, static p => p.Name == "Taps" && p.Value == "1");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task InteractivePropsPanel_MutatesAndResetsEnumBoolStringSignalAndStaticAstProps()
    {
        var root = FindRepoRoot();
        var antBtnPath = Path.Combine(root, "src", "WowUI.AntDesign", "Components", "Basic", "AntButton.wowui");
        var antBtnSrc = await File.ReadAllTextAsync(antBtnPath, TestContext.Current.CancellationToken);

        using var manager = new PreviewSessionManager();
        var initial = await manager.OpenAsync(
            new PreviewOpenParams("t-props", antBtnPath, antBtnSrc, root, new PreviewOptions(Width: 640, Height: 360, Mode: "auto")),
            allowBackgroundBuild: false);
        Assert.Equal("live", initial.Mode);
        Assert.NotNull(initial.Props);

        var typeProp = Assert.Single(initial.Props!, static p => p.Name == "Type");
        Assert.Equal("enum", typeProp.EditorKind);
        Assert.NotNull(typeProp.EnumOptions);
        Assert.Contains("Primary", typeProp.EnumOptions!);
        Assert.Contains(initial.Props!, static p => p.Name == "Danger" && p.EditorKind == "bool");

        // 1. Set Type = Primary via Props RPC -> renders Ant Design Primary Blue (#1677FF)
        var primaryFrame = await manager.SetPropAsync(new PreviewSetPropParams("t-props", "Type", "Primary"));
        Assert.NotNull(primaryFrame);
        Assert.Contains(primaryFrame!.Props!, static p => p.Name == "Type" && p.Value == "Primary" && p.IsModified);
        Assert.True(ContainsPixelMatching(primaryFrame.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60));

        // 2. Combine Danger = true on top of Type = Primary -> renders Ant Design Danger Red (#FF4D4F)
        var dangerFrame = await manager.SetPropAsync(new PreviewSetPropParams("t-props", "Danger", "true"));
        Assert.NotNull(dangerFrame);
        Assert.Contains(dangerFrame!.Props!, static p => p.Name == "Danger" && p.Value == "true" && p.IsModified);
        Assert.True(ContainsPixelMatching(dangerFrame.PngBase64, static (r, g, b) => r > 210 && g < 110 && b < 110));

        // 3. Single-prop reset (`Danger` only) keeps `Type = Primary` blue!
        var resetDangerOnly = await manager.ResetPropsAsync(new PreviewResetPropsParams("t-props", Name: "Danger"));
        Assert.NotNull(resetDangerOnly);
        Assert.Contains(resetDangerOnly!.Props!, static p => p.Name == "Danger" && !p.IsModified);
        Assert.Contains(resetDangerOnly.Props!, static p => p.Name == "Type" && p.Value == "Primary" && p.IsModified);
        Assert.True(ContainsPixelMatching(resetDangerOnly.PngBase64, static (r, g, b) => b > 200 && g > 90 && r < 60));

        // 4. Reset all (`Name: null`) clears all overrides
        var resetAll = await manager.ResetPropsAsync(new PreviewResetPropsParams("t-props", Name: null));
        Assert.NotNull(resetAll);
        Assert.DoesNotContain(resetAll!.Props!, static p => p.IsModified);

        // 5. Static AST mode Props mutation works without any compiled assembly
        var staticSrc = """
@component StaticPropChip(string Variant = "default", string Label = "Hello") {
  return (
    <button class="chip" data-variant={Variant}>
      <text>{Label}</text>
    </button>
  );
}
<style scoped token="AliasToken">
.chip { padding: 8px 16px; background: #E5E7EB; border-radius: 6px; }
.chip[data-variant="danger"] { background: #FF4D4F; color: #FFFFFF; }
</style>
""";
        var tmpFile = Path.Combine(Path.GetTempPath(), "StaticPropChip-" + Guid.NewGuid().ToString("N") + ".wowui");
        try
        {
            var staticOpen = await manager.OpenAsync(
                new PreviewOpenParams("t-static-props", tmpFile, staticSrc, null, new PreviewOptions(Width: 400, Height: 220, Mode: "static")),
                allowBackgroundBuild: false);
            Assert.Equal("static-ast", staticOpen.Mode);
            Assert.Contains(staticOpen.Props!, static p => p.Name == "Variant" && p.Value == "default");

            var staticDanger = await manager.SetPropAsync(new PreviewSetPropParams("t-static-props", "Variant", "danger"));
            Assert.NotNull(staticDanger);
            Assert.Contains(staticDanger!.Props!, static p => p.Name == "Variant" && p.Value == "danger" && p.IsModified);
            Assert.True(ContainsPixelMatching(staticDanger.PngBase64, static (r, g, b) => r > 210 && g < 110 && b < 110));
        }
        finally
        {
            try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
        }
    }

    [Fact]
    public async Task PreviewExpressionEvaluator_HandlesTernaryInsideInterpolatedStrings_AndRawStringLiterals()
    {
        var staticSrc = """"
@component StaticInterpTernaryChip(bool IsDanger = true, string Label = """hello "raw" world""") {
  return (
    <button class="chip" data-variant={$"{(IsDanger ? "danger" : "default")}"}>
      <text>{Label}</text>
    </button>
  );
}
<style scoped token="AliasToken">
.chip { padding: 8px 16px; background: #E5E7EB; border-radius: 6px; }
.chip[data-variant="danger"] { background: #FF4D4F; color: #FFFFFF; }
</style>
"""";
        var tmpFile = Path.Combine(Path.GetTempPath(), "StaticInterpTernaryChip-" + Guid.NewGuid().ToString("N") + ".wowui");
        try
        {
            using var manager = new PreviewSessionManager();
            var frame = await manager.OpenAsync(
                new PreviewOpenParams("t-interp-ternary", tmpFile, staticSrc, null, new PreviewOptions(Width: 400, Height: 220, Mode: "static")),
                allowBackgroundBuild: false);
            Assert.Equal("static-ast", frame.Mode);
            Assert.Contains(frame.Props!, static p => p.Name == "Label" && p.Value == "hello \"raw\" world");
            Assert.True(ContainsPixelMatching(frame.PngBase64, static (r, g, b) => r > 210 && g < 110 && b < 110),
                "Expected interpolated ternary data-variant={$'{(IsDanger ? \"danger\" : \"default\")}'} to evaluate to 'danger' and match red background.");
        }
        finally
        {
            try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
        }
    }
}
