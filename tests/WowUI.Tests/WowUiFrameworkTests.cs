using System.Reactive.Subjects;
using R3;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.DevTools;
using WowUI.LanguageServer;
using WowUI.Layout;
using WowUI.Mvvm;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Reactive.Rx;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class WowUiFrameworkTests
{
    [Fact]
    public void RoslynCompiledWowUiComponent_Mounts_Reacts_AndSwitchesAntdTheme()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var configProvider = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var card = new CounterCard { Heading = "Hello WowUI" };
        card.Mount(arena, root);
        card.ApplyTheme(arena, configProvider.Theme.Value, configProvider.StyleCache);

        var frame1 = pipeline.TickFrame(root, 800, 600);
        Assert.True(frame1.NodesLaidOut >= 4);
        Assert.True(frame1.DrawCommands >= 3);

        // Verify computed card width from compiled <style> (360px)
        var cardBox = arena.GetBoxModel(card.RootNode);
        Assert.Equal(360f, cardBox.BorderBox.Width);
        Assert.Equal(16f, cardBox.Padding.Left);

        // Trigger live AntD Dark + Compact theme switch
        configProvider.UpdateTheme(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
        });
        card.ApplyTheme(arena, configProvider.Theme.Value, configProvider.StyleCache);
        pipeline.TickFrame(root, 800, 600);

        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(card.RootNode).BackgroundRgba);
        Assert.Equal(12f, arena.GetBoxModel(card.RootNode).Padding.Left); // Compact PaddingMD = 12px
    }

    [Fact]
    public void StyleSheetCache_EvaluatesAntdButtonStyleOnlyOncePerTheme()
    {
        var provider = new ConfigProvider();
        var first = provider.UseButtonStyle(out var token1);
        for (var i = 0; i < 1000; i++)
        {
            var handle = provider.UseButtonStyle(out _);
            Assert.Equal(first, handle);
        }

        Assert.Equal(1, provider.StyleCache.CachedSheetCount);
        Assert.Equal(1, provider.StyleCache.CacheMisses);
        Assert.Equal(1000, provider.StyleCache.CacheHits);
        Assert.Equal(32f, token1.ControlHeight);
    }

    [Fact]
    public void ReactiveGraph_Signals_R3_RxNet_And_Mvvm_FlushCleanlyOnFrame()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(2, scheduler);
        var doubled = new Computed<int>(() => a.Value * 2, scheduler);
        var effectRuns = 0;
        var observed = 0;
        using var effect = new ReactiveEffect(() => { effectRuns++; observed = doubled.Value; }, scheduler);

        Assert.Equal(4, observed);
        Assert.Equal(1, effectRuns);

        // Batch multiple updates before single frame flush
        a.Value = 5;
        a.Value = 10;
        scheduler.FlushFrame();
        Assert.Equal(20, observed);
        Assert.Equal(2, effectRuns);

        // Verify R3 + Rx.NET + MVVM bindings all marshal into ReactiveScheduler
        var disposables = new WowUI.Core.DisposableBag();
        var r3Subject = new R3.Subject<string>();
        var r3Sig = r3Subject.ToSignal("init", ref disposables, scheduler);
        r3Subject.OnNext("r3-live");

        var rxSubject = new System.Reactive.Subjects.Subject<int>();
        var rxSig = rxSubject.ToSignal(0, ref disposables, scheduler);
        rxSubject.OnNext(42);

        var vm = new CounterViewModel();
        var boundTitle = "";
        disposables.Add(CompiledBinding.BindProperty(vm, nameof(vm.Title), static x => x.Title, v => boundTitle = v, scheduler));
        vm.Title = "Updated VM";

        scheduler.FlushFrame();
        Assert.Equal("r3-live", r3Sig.Value);
        Assert.Equal(42, rxSig.Value);
        Assert.Equal("Updated VM", boundTitle);

        disposables.Dispose();
    }

    [Fact]
    public void WebGpuRenderBackend_EncodesCompactBinaryDisplayList()
    {
        var dl = new DisplayList();
        dl.DrawRRect(new LayoutRect(10, 20, 200, 80), 8f, ColorRgba.FromHex("#1677FF").Packed);
        dl.DrawText(new LayoutRect(24, 40, 160, 20), "Hello WASM", 14f, ColorRgba.FromHex("#FFFFFF").Packed);

        using var webBackend = new WebGpuRenderBackend();
        webBackend.SubmitFrame(dl, 1280, 720, 2f);

        Assert.True(webBackend.LastEncodedFrame.Length > 20);
        Assert.Equal((byte)'W', webBackend.LastEncodedFrame[0]);
        Assert.Equal((byte)'O', webBackend.LastEncodedFrame[1]);
        Assert.Equal((byte)'W', webBackend.LastEncodedFrame[2]);
        Assert.Equal(RenderExecutionMode.SingleThreaded, webBackend.ExecutionMode);
    }

    [Fact]
    public void DevToolsAgent_CapturesBoxModel_FrameMetrics_Memory_AndOverlay()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var panel = arena.CreateNode(ElementTag.Div, "InspectorPanel");
        arena.GetLayoutSpec(panel) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            HasExplicitHeight = true,
            Width = 300f,
            Height = 120f,
            Margin = EdgeInsets.All(10f),
            Padding = EdgeInsets.All(16f)
        };
        arena.AppendChild(root, panel);

        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        devTools.AttachOverlay(root);
        pipeline.TickFrame(root, 1024, 768);

        // Pick element inside panel (margin 10..310)
        var picked = devTools.PickElementAt(root, 50f, 50f);
        Assert.Equal(panel, picked);

        // Next frame should emit extra overlay draw commands (4 box-model layers)
        var frameWithOverlay = pipeline.TickFrame(root, 1024, 768);
        Assert.True(frameWithOverlay.DrawCommands >= 4);

        var json = devTools.CaptureSnapshotJson(root);
        Assert.Contains("InspectorPanel", json);
        Assert.Contains("managedHeapBytes", json);
        Assert.Contains("NImpeller", json);
    }

    [Fact]
    public void LanguageServer_ReportsDiagnostics_Completions_AndHoverForWowUi()
    {
        var lsp = new WowUiLanguageService();

        // Missing <template> should produce WOW002 error
        var diags = lsp.UpdateDocument("file:///Broken.wowui", "@namespace Test\n<script>int x = 1;</script>");
        Assert.Contains(diags, d => d.Code == "WOW002" && d.Severity == 1);

        // Valid .wowui with token interpolation should offer Design Token completions & hover
        var validSrc = "@namespace Test\n<template><div></div></template>\n<style scoped token=\"AliasToken\">\n.a { color: {token.ColorPrimary}; }\n</style>";
        var validDiags = lsp.UpdateDocument("file:///Valid.wowui", validSrc);
        Assert.Empty(validDiags);

        var completions = lsp.GetCompletions("file:///Valid.wowui", new LspPosition(3, 20));
        Assert.Contains(completions, c => c.Label == "token.ColorPrimary");

        var hover = lsp.GetHover("file:///Valid.wowui", new LspPosition(3, 20));
        Assert.NotNull(hover);
        Assert.Contains("ColorPrimary", hover!.Contents);
    }

    [Fact]
    public void VirtualListEngine_ComputesConstantWindowFor100kItems()
    {
        var range = VirtualListEngine.ComputeRange(totalItems: 100_000, itemHeight: 40f, scrollOffsetY: 20_000f, viewportHeight: 600f, overscan: 2);
        Assert.Equal(498, range.StartIndex);
        Assert.Equal(518, range.EndIndexExclusive);
        Assert.Equal(498 * 40f, range.TopSpacerHeight);
    }
}
