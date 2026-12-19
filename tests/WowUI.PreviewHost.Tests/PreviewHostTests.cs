using System.Text;
using SkiaSharp;
using WowUI.Core;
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
        var cx = inspect.Box!.X + inspect.Box.Width / 2f;
        var cy = inspect.Box.Y + inspect.Box.Height / 2f;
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
}
