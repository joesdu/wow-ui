using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Deterministic tests for M8-05 DevTools v2 (MemoryTrendRingBuffer, interactive commands,
/// WebSocket live push &amp; bidirectional command execution on ephemeral ports, and HTTP fallback).
/// </summary>
public sealed class DevToolsV2Tests
{
    private sealed class FakeTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class TimerTrackingTimeProvider : TimeProvider, IDisposable
    {
        private readonly TaskCompletionSource<bool> _firstTimerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _timerCreateCount;

        public int TimerCreateCount => Volatile.Read(ref _timerCreateCount);

        public async Task<bool> WaitForTimerCreationAsync(TimeSpan timeout, CancellationToken ct = default)
        {
            try
            {
                return await _firstTimerCreated.Task.WaitAsync(timeout, ct);
            }
            catch (TimeoutException)
            {
                return false;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _timerCreateCount);
            _firstTimerCreated.TrySetResult(true);
            return base.CreateTimer(callback, state, dueTime, period);
        }

        public void Dispose() => _firstTimerCreated.TrySetCanceled();
    }

    private sealed class DedicatedUiHost : IDisposable
    {
        private readonly AutoResetEvent _wake = new(false);
        private readonly ManualResetEventSlim _ready = new(false);
        private readonly Thread _thread;
        private volatile bool _stopping;
        private Exception? _initException;

        public NodeArena Arena { get; private set; } = null!;
        public ReactiveScheduler Scheduler { get; private set; } = null!;
        public FlexLayoutEngine Layout { get; private set; } = null!;
        public ImpellerRenderBackend Backend { get; private set; } = null!;
        public RenderFramePipeline Pipeline { get; private set; } = null!;
        public ConfigProvider Config { get; private set; } = null!;
        public DevToolsAgent Agent { get; private set; } = null!;
        public NodeId Root { get; private set; }
        public NodeId CardNode { get; private set; }
        public NodeId ButtonNode { get; private set; }
        public int UiThreadId { get; private set; }
        public int LastCommandThreadId { get; private set; }
        public DevToolsThemeUpdateRequest? LastThemeUpdate { get; private set; }

        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));

        public DedicatedUiHost()
        {
            _thread = new Thread(RunLoop) { IsBackground = true, Name = "DevToolsV2-TestUI" };
            _thread.Start();
            _ready.Wait();
            if (_initException is not null)
            {
                throw new InvalidOperationException("Dedicated UI host failed to initialize.", _initException);
            }
        }

        private void RunLoop()
        {
            try
            {
                UiThreadId = Environment.CurrentManagedThreadId;
                Scheduler = new ReactiveScheduler();
                using (Scheduler.EnterScope())
                {
                    Arena = new NodeArena();
                    Layout = new FlexLayoutEngine();
                    Backend = new ImpellerRenderBackend();
                    Pipeline = new RenderFramePipeline(Arena, Scheduler, Layout, Backend);
                    Config = new ConfigProvider(new ThemeConfig
                    {
                        Algorithms = [ThemeAlgorithm.Default],
                        Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
                    });

                    Root = Arena.CreateNode(ElementTag.Root, "Root");
                    CardNode = Arena.CreateNode(ElementTag.Div, "HeroCard");
                    ButtonNode = Arena.CreateNode(ElementTag.Button, "PrimaryAction");
                    Arena.SetText(ButtonNode, "+1 Click");
                    Arena.ToggleClass(CardNode, CssAtomRegistry.Intern("hero-card"), true);
                    Arena.ToggleClass(ButtonNode, CssAtomRegistry.Intern("primary-btn"), true);
                    Arena.AppendChild(Root, CardNode);
                    Arena.AppendChild(CardNode, ButtonNode);

                    var css = new StyleSheetBuilder(scopeId: 0);
                    css.Rule(".hero-card")
                        .Width(320f)
                        .Height(160f)
                        .Padding(12f)
                        .Background(ColorRgba.FromHex("#FFFFFF"))
                        .BorderRadius(8f);
                    css.Rule(".primary-btn")
                        .Width(180f)
                        .Height(40f)
                        .Background(ColorRgba.FromHex("#1677FF"))
                        .Color(ColorRgba.FromHex("#FFFFFF"))
                        .BorderRadius(6f)
                        .FontSize(14f);
                    StyleResolver.AddGlobalStyleSheet(Arena, css.Build());
                    StyleResolver.ResolveTree(Arena, Root);
                    _ = Pipeline.TickFrame(Root, 800f, 600f);

                    Agent = new DevToolsAgent(Arena, Pipeline, Backend, Scheduler, Config.StyleCache, () => Config.Theme.Value, Clock);
                    Agent.AttachOverlay(Root);
                    Agent.OnWakeRequested = () => _wake.Set();
                    Agent.OnCommandExecuted = (_, _) => LastCommandThreadId = Environment.CurrentManagedThreadId;
                    Agent.OnThemeUpdateRequested = req =>
                    {
                        LastThemeUpdate = req;
                        IReadOnlyList<IThemeAlgorithm> algorithms = req.Preset switch
                        {
                            "dark" => [ThemeAlgorithm.Dark],
                            "compact" => [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
                            _ => [ThemeAlgorithm.Default]
                        };
                        var patch = new SeedTokenPatch
                        {
                            ColorPrimary = !string.IsNullOrEmpty(req.PrimaryHex)
                                ? ColorRgba.FromHex(req.PrimaryHex)
                                : Config.Theme.Value.Alias.ColorPrimary,
                            Motion = req.Motion ?? Config.Theme.Value.Alias.Map.Seed.Motion
                        };
                        Config.UpdateTheme(new ThemeConfig { Algorithms = algorithms, Token = patch });
                    };
                }
            }
            catch (Exception ex)
            {
                _initException = ex;
            }
            finally
            {
                _ready.Set();
            }

            if (_initException is not null)
            {
                return;
            }

            using (Scheduler.EnterScope())
            {
                while (!_stopping)
                {
                    _wake.WaitOne(25);
                    if (_stopping) break;
                    _ = Pipeline.TickFrame(Root, 800f, 600f);
                }

                Backend.Dispose();
            }
        }

        public T InvokeOnUiThread<T>(Func<T> func)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Scheduler.PostToFrame(() =>
            {
                try
                {
                    tcs.TrySetResult(func());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            Pipeline.RequestFrame();
            _wake.Set();
            return tcs.Task.GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            _stopping = true;
            _wake.Set();
            _thread.Join(TimeSpan.FromSeconds(5));
            _wake.Dispose();
            _ready.Dispose();
        }
    }

    [Fact]
    public void MemoryTrendRingBuffer_BoundedSampling_PreservesOrderAndOverwritesOldest()
    {
        var ring = new MemoryTrendRingBuffer(capacity: 4);
        Assert.Equal(4, ring.Capacity);
        Assert.Equal(0, ring.Count);
        Assert.False(ring.TryGetLatest(out _));
        Assert.Empty(ring.Snapshot());

        var t0 = new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);
        for (var i = 1; i <= 6; i++)
        {
            var sample = new MemorySample(
                TimestampUtc: t0.AddSeconds(i),
                ManagedHeapBytes: i * 1024L,
                Gen0Collections: i,
                Gen1Collections: i / 2,
                Gen2Collections: 0,
                ArenaActiveNodes: 10 + i,
                GpuTextureMemoryBytes: i * 4096L,
                EstimatedGpuMemoryBytes: i * 8192L);
            ring.Push(in sample);
        }

        Assert.Equal(4, ring.Count);
        Assert.True(ring.TryGetLatest(out var latest));
        Assert.Equal(6 * 1024L, latest.ManagedHeapBytes);
        Assert.Equal(16, latest.ArenaActiveNodes);

        var snap = ring.Snapshot();
        Assert.Equal(4, snap.Length);
        Assert.Equal([3072L, 4096L, 5120L, 6144L], snap.Select(s => s.ManagedHeapBytes).ToArray());
        Assert.Equal([13, 14, 15, 16], snap.Select(s => s.ArenaActiveNodes).ToArray());

        var dtos = ring.SnapshotDtos();
        Assert.Equal(4, dtos.Length);
        Assert.Equal(6 * 4096L, dtos[3].GpuTextureMemoryBytes);
        Assert.Equal(t0.AddSeconds(3), dtos[0].TimestampUtc);

        ring.Clear();
        Assert.Equal(0, ring.Count);
        Assert.False(ring.TryGetLatest(out _));
    }

    [Fact]
    public void DevToolsAgent_InteractiveCommands_ApplyAndClearAllSupportedStyles_AndThemeAndOverlay()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF"), Motion = true }
        });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var box = arena.CreateNode(ElementTag.Button, "TargetBtn");
        arena.SetText(box, "Inspect Me");
        arena.ToggleClass(box, CssAtomRegistry.Intern("target-btn"), true);
        arena.AppendChild(root, box);

        var css = new StyleSheetBuilder(scopeId: 0);
        css.Rule(".target-btn")
            .Width(160f)
            .Height(40f)
            .Padding(6f)
            .Margin(4f)
            .Background(ColorRgba.FromHex("#1677FF"))
            .Color(ColorRgba.FromHex("#FFFFFF"))
            .BorderColor(ColorRgba.FromHex("#0958D9"))
            .BorderRadius(6f)
            .FontSize(14f);
        StyleResolver.AddGlobalStyleSheet(arena, css.Build());
        StyleResolver.ResolveTree(arena, root);
        _ = pipeline.TickFrame(root, 640f, 480f);

        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value, clock);
        devTools.AttachOverlay(root);

        DevToolsThemeUpdateRequest? receivedTheme = null;
        devTools.OnThemeUpdateRequested = req => receivedTheme = req;

        // 1. pickAt selects button at (40, 20)
        var pickRes = devTools.ExecuteCommand(new DevToolsCommandDto("pickAt", X: 40f, Y: 20f));
        Assert.True(pickRes.Success);
        Assert.Equal(box.RawValue, pickRes.SelectedNodeId);
        Assert.Equal(box, devTools.Overlay.SelectedNode);

        // 2. selectNode with invalid dead node fails cleanly
        var deadNode = arena.CreateNode(ElementTag.Div, "Temp");
        arena.DestroySubtree(deadNode);
        var deadSelect = devTools.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: deadNode.RawValue));
        Assert.False(deadSelect.Success);

        // 3. setInlineStyle across all 12 documented properties
        var edits = new (string Prop, string Val)[]
        {
            ("background", "#722ED1"),
            ("color", "#FFEE00"),
            ("borderColor", "#52C41A"),
            ("borderRadius", "18px"),
            ("fontSize", "22px"),
            ("opacity", "0.65"),
            ("width", "240px"),
            ("height", "72px"),
            ("padding", "14px"),
            ("margin", "8px"),
            ("translateX", "15px"),
            ("translateY", "-9")
        };

        foreach (var (prop, val) in edits)
        {
            var res = devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: box.RawValue, Property: prop, Value: val));
            Assert.True(res.Success, $"Expected success for {prop}={val}, got: {res.Message}");
        }

        var visualAfter = arena.GetVisualStyle(box);
        var layoutAfter = arena.GetLayoutSpec(box);
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, visualAfter.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#FFEE00").Packed, visualAfter.TextColorRgba);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, visualAfter.BorderColorRgba);
        Assert.Equal(18f, visualAfter.BorderRadius, precision: 3);
        Assert.Equal(22f, visualAfter.FontSize, precision: 3);
        Assert.Equal(0.65f, visualAfter.Opacity, precision: 3);
        Assert.Equal(15f, visualAfter.TranslateX, precision: 3);
        Assert.Equal(-9f, visualAfter.TranslateY, precision: 3);
        Assert.Equal(240f, layoutAfter.Width, precision: 3);
        Assert.Equal(72f, layoutAfter.Height, precision: 3);
        Assert.Equal(EdgeInsets.All(14f), layoutAfter.Padding);
        Assert.Equal(EdgeInsets.All(8f), layoutAfter.Margin);

        // Invalid style inputs fail gracefully (including negative/zero numeric and CSS length values)
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: box.RawValue, Property: "background", Value: "not-a-color")).Success);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: box.RawValue, Property: "unknownProp", Value: "1")).Success);
        var invalidNumericCases = new (string Prop, string Val)[]
        {
            ("borderRadius", "-5px"),
            ("borderRadius", "-1em"),
            ("borderRadius", "auto"),
            ("fontSize", "0px"),
            ("fontSize", "-12px"),
            ("fontSize", "0em"),
            ("fontSize", "-2rem"),
            ("width", "-10px"),
            ("width", "-25%"),
            ("height", "-20px"),
            ("height", "-10%"),
            ("padding", "-4px"),
            ("padding", "8px -4px"),
            ("padding", "auto")
        };
        foreach (var (prop, val) in invalidNumericCases)
        {
            var bad = devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: box.RawValue, Property: prop, Value: val));
            Assert.False(bad.Success, $"Expected rejection for {prop}={val}, got: {bad.Message}");
        }
        // Verify rejected edits did not mutate already-applied inline styles
        Assert.Equal(18f, arena.GetVisualStyle(box).BorderRadius, precision: 3);
        Assert.Equal(22f, arena.GetVisualStyle(box).FontSize, precision: 3);
        Assert.Equal(240f, arena.GetLayoutSpec(box).Width, precision: 3);
        Assert.Equal(72f, arena.GetLayoutSpec(box).Height, precision: 3);
        Assert.Equal(EdgeInsets.All(14f), arena.GetLayoutSpec(box).Padding);

        // 4. clearInlineStyle restores stylesheet values
        var clearRes = devTools.ExecuteCommand(new DevToolsCommandDto("clearInlineStyle", NodeId: box.RawValue));
        Assert.True(clearRes.Success);
        var visualRestored = arena.GetVisualStyle(box);
        var layoutRestored = arena.GetLayoutSpec(box);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, visualRestored.BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, visualRestored.TextColorRgba);
        Assert.Equal(1f, visualRestored.Opacity, precision: 3);
        Assert.Equal(0f, visualRestored.TranslateX, precision: 3);
        Assert.Equal(0f, visualRestored.TranslateY, precision: 3);
        Assert.Equal(160f, layoutRestored.Width, precision: 3);
        Assert.Equal(40f, layoutRestored.Height, precision: 3);

        // 5. updateTheme validates and forwards request
        var themeRes = devTools.ExecuteCommand(new DevToolsCommandDto("updateTheme", Preset: "dark+compact", PrimaryHex: "#13c2c2", Motion: false));
        Assert.True(themeRes.Success);
        Assert.NotNull(receivedTheme);
        Assert.Equal("compact", receivedTheme.Value.Preset);
        Assert.Equal("#13C2C2", receivedTheme.Value.PrimaryHex);
        Assert.False(receivedTheme.Value.Motion);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("updateTheme", Preset: "neon-invalid")).Success);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("updateTheme", PrimaryHex: "invalid")).Success);

        // 6. setOverlayFlags updates bounds, repaint boundaries, and clears selection
        var flagRes = devTools.ExecuteCommand(new DevToolsCommandDto("setOverlayFlags", ShowLayoutBounds: true, ShowRepaintBoundaries: true, ClearSelection: true));
        Assert.True(flagRes.Success);
        Assert.True(devTools.Overlay.ShowLayoutBounds);
        Assert.True(devTools.Overlay.ShowRepaintBoundaries);
        Assert.Equal(NodeId.None, devTools.Overlay.SelectedNode);

        // 7. Controllable clock reflected in snapshots and MemoryTrend
        var snap1 = devTools.CaptureFullSnapshot(root);
        clock.Advance(TimeSpan.FromSeconds(5));
        var snap2 = devTools.CaptureFullSnapshot(root);
        Assert.NotNull(snap2.MemoryTrend);
        Assert.Equal(2, snap2.MemoryTrend.Length);
        Assert.Equal(snap1.CapturedAtUtc.AddSeconds(5), snap2.CapturedAtUtc);
        Assert.Equal(snap1.CapturedAtUtc, snap2.MemoryTrend[0].TimestampUtc);
        Assert.Equal(snap2.CapturedAtUtc, snap2.MemoryTrend[1].TimestampUtc);

        // 8. Excluded subtree enforcement: selectNode / setInlineStyle / clearInlineStyle / pickAt reject excluded nodes
        var overlayPanel = arena.CreateNode(ElementTag.Overlay, "ExcludedPanel");
        var overlayBtn = arena.CreateNode(ElementTag.Button, "ExcludedBtn");
        arena.GetLayoutSpec(overlayPanel) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 200f };
        arena.GetLayoutSpec(overlayBtn) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 120f, Height = 40f };
        ref var panelExt = ref LayoutStyleTable.Edit(arena, overlayPanel);
        panelExt.Position = PositionType.Fixed;
        panelExt.SetZIndex(9000);
        panelExt.SetInset(LayoutLength.Px(0f), LayoutLength.Px(0f), LayoutLength.Auto, LayoutLength.Auto);
        arena.AppendChild(root, overlayPanel);
        arena.AppendChild(overlayPanel, overlayBtn);
        devTools.ExcludedSubtreeRoot = overlayPanel;
        _ = pipeline.TickFrame(root, 640f, 480f);

        // Select real app button first, then confirm excluded commands fail without altering selection or styles
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: box.RawValue)).Success);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: overlayPanel.RawValue)).Success);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("selectNode", NodeId: overlayBtn.RawValue)).Success);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: overlayBtn.RawValue, Property: "background", Value: "#FF0000")).Success);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("clearInlineStyle", NodeId: overlayBtn.RawValue)).Success);
        Assert.Equal(box, devTools.Overlay.SelectedNode);

        // pickAt landing inside the excluded overlay reports failure cleanly without falsely claiming previous node was picked
        var excludedBtnBox = arena.GetBoxModel(overlayBtn).BorderBox;
        var excludedPick = devTools.ExecuteCommand(new DevToolsCommandDto(
            "pickAt",
            X: excludedBtnBox.X + (excludedBtnBox.Width * 0.5f),
            Y: excludedBtnBox.Y + (excludedBtnBox.Height * 0.5f)));
        Assert.False(excludedPick.Success);
        Assert.Contains("excluded", excludedPick.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(box, devTools.Overlay.SelectedNode);
        Assert.Equal(box.RawValue, excludedPick.SelectedNodeId);
    }

    [Fact]
    public async Task DevToolsRemoteServer_WebSocketLivePush_AndBidirectionalCommands_OnEphemeralPort()
    {
        using var host = new DedicatedUiHost();
        using var server = new DevToolsRemoteServer(host.Agent, () => host.Root, port: 0, clock: host.Clock);
        server.PushInterval = TimeSpan.FromMinutes(10); // Deterministic push triggered explicitly below
        server.Start();

        Assert.True(server.Port is > 0 and not 9229);
        Assert.StartsWith($"http://127.0.0.1:{server.Port}/", server.EndpointUrl, StringComparison.Ordinal);
        Assert.Equal($"ws://127.0.0.1:{server.Port}/ws", server.WebSocketUrl);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token);

        // 1. Initial live snapshot pushed immediately on WebSocket connect
        var initialMsg = await ReceiveWsMessageAsync(ws, cts.Token);
        Assert.Equal("snapshot", initialMsg.Type);
        Assert.NotNull(initialMsg.Snapshot);
        Assert.NotNull(initialMsg.Snapshot.RootElement);
        Assert.NotNull(initialMsg.Snapshot.MemoryTrend);
        Assert.True(initialMsg.Snapshot.MemoryTrend.Length >= 1);

        // 2. selectNode over WebSocket executes on UI thread and updates Overlay.SelectedNode
        var selectMsg = await SendWsCommandAsync(ws, new DevToolsCommandDto("selectNode", RequestId: "req-1", NodeId: host.ButtonNode.RawValue), cts.Token);
        Assert.Equal("commandResult", selectMsg.Type);
        Assert.NotNull(selectMsg.Result);
        Assert.True(selectMsg.Result.Success);
        Assert.Equal("req-1", selectMsg.Result.RequestId);
        Assert.Equal(host.ButtonNode.RawValue, selectMsg.Result.SelectedNodeId);
        Assert.Equal(host.UiThreadId, host.LastCommandThreadId);
        Assert.Equal(host.ButtonNode, host.InvokeOnUiThread(() => host.Agent.Overlay.SelectedNode));

        // 3. setInlineStyle over WebSocket mutates style live and returns updated snapshot
        var styleBg = await SendWsCommandAsync(ws, new DevToolsCommandDto("setInlineStyle", RequestId: "req-2", NodeId: host.ButtonNode.RawValue, Property: "background", Value: "#722ED1"), cts.Token);
        Assert.True(styleBg.Result!.Success);
        var styleOp = await SendWsCommandAsync(ws, new DevToolsCommandDto("setInlineStyle", RequestId: "req-3", NodeId: host.ButtonNode.RawValue, Property: "opacity", Value: "0.75"), cts.Token);
        Assert.True(styleOp.Result!.Success);
        Assert.Equal(host.UiThreadId, host.LastCommandThreadId);

        var btnStyle = host.InvokeOnUiThread(() => host.Arena.GetVisualStyle(host.ButtonNode));
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, btnStyle.BackgroundRgba);
        Assert.Equal(0.75f, btnStyle.Opacity, precision: 3);

        // 4. clearInlineStyle over WebSocket restores stylesheet style
        var clearMsg = await SendWsCommandAsync(ws, new DevToolsCommandDto("clearInlineStyle", RequestId: "req-4", NodeId: host.ButtonNode.RawValue), cts.Token);
        Assert.True(clearMsg.Result!.Success);
        var restoredStyle = host.InvokeOnUiThread(() => host.Arena.GetVisualStyle(host.ButtonNode));
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, restoredStyle.BackgroundRgba);
        Assert.Equal(1f, restoredStyle.Opacity, precision: 3);

        // 5. updateTheme over WebSocket updates ConfigProvider on UI thread
        var themeMsg = await SendWsCommandAsync(ws, new DevToolsCommandDto("updateTheme", RequestId: "req-5", Preset: "compact", PrimaryHex: "#13C2C2", Motion: false), cts.Token);
        Assert.True(themeMsg.Result!.Success);
        Assert.NotNull(themeMsg.Snapshot);
        Assert.True(themeMsg.Snapshot.Theme.IsDark);
        Assert.True(themeMsg.Snapshot.Theme.IsCompact);
        Assert.Equal("#13C2C2", host.LastThemeUpdate!.Value.PrimaryHex);
        Assert.Equal("#13C2C2", host.InvokeOnUiThread(() => host.Config.Theme.Value.Alias.Map.Seed.ColorPrimary.ToHex()));
        var expectedDarkCompact = ThemeEngine.Resolve(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#13C2C2"), Motion = false }
        });
        Assert.Equal(expectedDarkCompact.Alias.ColorPrimary.ToHex(), themeMsg.Snapshot.Theme.ColorPrimary);
        Assert.False(themeMsg.Snapshot.Theme.Motion);

        // 6. setOverlayFlags over WebSocket updates bounds/repaint boundaries/clear selection
        var overlayMsg = await SendWsCommandAsync(ws, new DevToolsCommandDto("setOverlayFlags", RequestId: "req-6", ShowLayoutBounds: true, ShowRepaintBoundaries: true, ClearSelection: true), cts.Token);
        Assert.True(overlayMsg.Result!.Success);
        Assert.True(overlayMsg.Snapshot!.ShowLayoutBounds);
        Assert.True(overlayMsg.Snapshot.ShowRepaintBoundaries);
        Assert.Equal(0u, overlayMsg.Snapshot.SelectedNodeId);

        // 7. Explicit server broadcast pushes live snapshot over WebSocket
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        await server.BroadcastSnapshotAsync(cts.Token);
        var pushed = await ReceiveWsMessageAsync(ws, cts.Token);
        Assert.Equal("snapshot", pushed.Type);
        Assert.NotNull(pushed.Snapshot);
        Assert.True(pushed.Snapshot.MemoryTrend!.Length >= 2);

        // 8. HTTP fallback endpoints: HTML UI, GET /api/snapshot, POST /api/command, and 400 on malformed JSON
        using var http = new HttpClient { BaseAddress = new Uri(server.EndpointUrl) };
        var html = await http.GetStringAsync("/", cts.Token);
        Assert.Contains("/ws", html, StringComparison.Ordinal);
        Assert.Contains("flameCanvas", html, StringComparison.Ordinal);
        Assert.Contains("memCanvas", html, StringComparison.Ordinal);
        Assert.Contains("Live Inline Style Editor", html, StringComparison.Ordinal);
        Assert.Contains("Design Tokens &amp; Live Theme Editor", html, StringComparison.Ordinal);
        Assert.Contains("viewportCanvas", html, StringComparison.Ordinal);
        Assert.Contains("btnPicker", html, StringComparison.Ordinal);
        Assert.Contains("btnForceGc", html, StringComparison.Ordinal);
        Assert.Contains("btnTakeSnap", html, StringComparison.Ordinal);
        Assert.Contains("treeFilter", html, StringComparison.Ordinal);
        Assert.Contains("inlineOverrides", html, StringComparison.Ordinal);

        var snapJson = await http.GetStringAsync("/api/snapshot", cts.Token);
        var httpSnap = JsonSerializer.Deserialize(snapJson, DevToolsJsonContext.Default.DevToolsFullSnapshotDto);
        Assert.NotNull(httpSnap);
        Assert.NotNull(httpSnap.MemoryTrend);

        var cmdPayload = JsonSerializer.Serialize(
            new DevToolsCommandDto("selectNode", RequestId: "http-1", NodeId: host.CardNode.RawValue),
            DevToolsJsonContext.Default.DevToolsCommandDto);
        using var postContent = new StringContent(cmdPayload, Encoding.UTF8, "application/json");
        using var postResp = await http.PostAsync("/api/command", postContent, cts.Token);
        Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
        var postJson = await postResp.Content.ReadAsStringAsync(cts.Token);
        var postResult = JsonSerializer.Deserialize(postJson, DevToolsJsonContext.Default.DevToolsCommandResultDto);
        Assert.NotNull(postResult);
        Assert.True(postResult.Success);
        Assert.Equal(host.CardNode.RawValue, postResult.SelectedNodeId);

        using var badContent = new StringContent("{not valid json", Encoding.UTF8, "application/json");
        using var badResp = await http.PostAsync("/api/command", badContent, cts.Token);
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        // Non-WebSocket GET /ws returns 426 Upgrade Required; non-POST GET /api/command returns 405 Method Not Allowed
        using var nonWsResp = await http.GetAsync("/ws", cts.Token);
        Assert.Equal(HttpStatusCode.UpgradeRequired, nonWsResp.StatusCode);

        using var wrongMethodResp = await http.GetAsync("/api/command", cts.Token);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethodResp.StatusCode);
        Assert.Contains("POST", wrongMethodResp.Content.Headers.Allow);

        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", cts.Token);
    }

    [Fact]
    public async Task DevToolsRemoteServer_IdleWithZeroClients_DoesNotSpinTimersOrCaptureSnapshots()
    {
        using var host = new DedicatedUiHost();
        using var timerClock = new TimerTrackingTimeProvider();
        using var server = new DevToolsRemoteServer(host.Agent, () => host.Root, port: 0, clock: timerClock);
        server.PushInterval = TimeSpan.FromMilliseconds(20);
        server.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Verify the HTTP listener is actively serving while PushLoopAsync remains suspended with 0 WS clients.
        using var http = new HttpClient { BaseAddress = new Uri(server.EndpointUrl) };
        var html = await http.GetStringAsync("/", cts.Token);
        Assert.Contains("WowUI F12 DevTools v2", html, StringComparison.Ordinal);

        // PushLoopAsync must not create any Task.Delay timers or capture any snapshots while 0 clients are connected.
        Assert.Equal(0, server.ConnectedClientCount);
        Assert.Equal(0, timerClock.TimerCreateCount);
        Assert.Equal(0, host.Agent.MemoryTrend.Count);

        // Once a WebSocket client connects, PushLoopAsync wakes immediately and schedules its push timer.
        // Repeat connect/push/close cycles under 20ms push cadence to verify CloseQuietlyAsync never races PushLoopAsync.
        for (var cycle = 0; cycle < 8; cycle++)
        {
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token);
            var initial = await ReceiveWsMessageAsync(ws, cts.Token);
            Assert.Equal("snapshot", initial.Type);
            if (cycle == 0)
            {
                Assert.True(await timerClock.WaitForTimerCreationAsync(TimeSpan.FromSeconds(5), cts.Token));
                Assert.True(timerClock.TimerCreateCount >= 1);
                Assert.True(host.Agent.MemoryTrend.Count >= 1);
            }
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", cts.Token);
        }
    }

    [Fact]
    public void InAppDevToolsPanel_MountUnmountZeroLeak_SelfExclusion_Tabs_Selection_AndThemeButtons()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 14, 0, 0, TimeSpan.Zero));
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });

        var root = arena.CreateNode(ElementTag.Root, "AppRoot");
        var header = arena.CreateNode(ElementTag.Div, "HeaderCard");
        var actionBtn = arena.CreateNode(ElementTag.Button, "PlusOneButton");
        arena.SetText(actionBtn, "+1 Reactive Click");
        arena.SetBoundaries(header, NodeBoundaryFlags.RepaintBoundary);
        arena.GetLayoutSpec(header) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 320f, Height = 80f, Padding = EdgeInsets.All(10f) };
        arena.GetLayoutSpec(actionBtn) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 180f, Height = 36f };
        arena.AppendChild(root, header);
        arena.AppendChild(header, actionBtn);
        _ = pipeline.TickFrame(root, 960f, 540f);

        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value, clock);
        devTools.AttachOverlay(root);

        var themeRequests = new List<DevToolsThemeUpdateRequest>();
        devTools.OnThemeUpdateRequested = req =>
        {
            themeRequests.Add(req);
            IReadOnlyList<IThemeAlgorithm> algorithms = req.Preset switch
            {
                "dark" => [ThemeAlgorithm.Dark],
                "compact" => [ThemeAlgorithm.Dark, ThemeAlgorithm.Compact],
                _ => [ThemeAlgorithm.Default]
            };
            config.UpdateTheme(new ThemeConfig { Algorithms = algorithms, Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") } });
        };

        var baselineActiveNodes = arena.ActiveCount;
        var baselineEffects = scheduler.ActiveEffectsCount;

        using var panel = new InAppDevToolsPanel(devTools, () => root);
        Assert.False(panel.IsOpen);

        // 1. Mount & verify fixed high-z RepaintBoundary overlay + self-exclusion from Elements tree
        panel.Mount(arena, root);
        _ = pipeline.TickFrame(root, 960f, 540f);

        Assert.True(panel.IsOpen);
        Assert.Equal(panel.RootNode, devTools.ExcludedSubtreeRoot);
        Assert.True((arena.GetBoundaries(panel.RootNode) & NodeBoundaryFlags.RepaintBoundary) != 0);
        var panelExt = LayoutStyleTable.GetStyle(arena, panel.RootNode);
        Assert.Equal(PositionType.Fixed, panelExt.Position);
        Assert.True(panelExt.HasZIndex && panelExt.ZIndex >= 9000);
        Assert.True(arena.GetBoxModel(panel.RootNode).BorderBox.Width >= 300f);

        // Elements tree must contain AppRoot, HeaderCard, PlusOneButton, and NEVER any node from the panel itself
        Assert.Equal(3, panel.ElementRowNodes.Count);
        Assert.Contains(root.RawValue, panel.ElementRowTargetIds);
        Assert.Contains(header.RawValue, panel.ElementRowTargetIds);
        Assert.Contains(actionBtn.RawValue, panel.ElementRowTargetIds);
        Assert.DoesNotContain(panel.RootNode.RawValue, panel.ElementRowTargetIds);
        foreach (var targetRaw in panel.ElementRowTargetIds)
        {
            Assert.False(devTools.IsNodeExcluded(new NodeId(targetRaw)));
        }

        // 2. Clicking an element row selects it in DevToolsOverlayRenderer
        var btnRowIndex = panel.ElementRowTargetIds.ToList().IndexOf(actionBtn.RawValue);
        Assert.True(btnRowIndex >= 0);
        _ = arena.DispatchEvent(panel.ElementRowNodes[btnRowIndex], EventKind.Click);
        Assert.Equal(actionBtn, devTools.Overlay.SelectedNode);

        // Clicking -Opacity and Reset inline style buttons modifies and restores the selected element
        _ = arena.DispatchEvent(panel.OpacityDownButtonNode, EventKind.Click);
        Assert.Equal(0.80f, arena.GetVisualStyle(actionBtn).Opacity, precision: 2);
        _ = arena.DispatchEvent(panel.ResetStyleButtonNode, EventKind.Click);
        Assert.Equal(1.00f, arena.GetVisualStyle(actionBtn).Opacity, precision: 2);

        // Clicking Bounds & RB toggles flips Overlay flags
        _ = arena.DispatchEvent(panel.LayoutBoundsButtonNode, EventKind.Click);
        _ = arena.DispatchEvent(panel.RepaintBoundariesButtonNode, EventKind.Click);
        Assert.True(devTools.Overlay.ShowLayoutBounds);
        Assert.True(devTools.Overlay.ShowRepaintBoundaries);

        // 3. Tab switching across Tokens -> Perf -> Memory -> Elements
        _ = arena.DispatchEvent(panel.GetTabButtonNode(DevToolsTab.Tokens), EventKind.Click);
        Assert.Equal(DevToolsTab.Tokens, panel.ActiveTab);
        _ = pipeline.TickFrame(root, 960f, 540f);

        // Clicking live Dark & Dark+Compact theme buttons triggers OnThemeUpdateRequested
        _ = arena.DispatchEvent(panel.GetThemeButtonNode("dark"), EventKind.Click);
        Assert.Single(themeRequests);
        Assert.Equal("dark", themeRequests[0].Preset);
        Assert.True(config.Theme.Value.Alias.Map.IsDark);

        _ = arena.DispatchEvent(panel.GetThemeButtonNode("compact"), EventKind.Click);
        Assert.Equal(2, themeRequests.Count);
        Assert.Equal("compact", themeRequests[1].Preset);
        Assert.True(config.Theme.Value.Alias.Map.IsCompact);

        _ = arena.DispatchEvent(panel.GetTabButtonNode(DevToolsTab.Perf), EventKind.Click);
        Assert.Equal(DevToolsTab.Perf, panel.ActiveTab);
        _ = pipeline.TickFrame(root, 960f, 540f);

        _ = arena.DispatchEvent(panel.GetTabButtonNode(DevToolsTab.Memory), EventKind.Click);
        Assert.Equal(DevToolsTab.Memory, panel.ActiveTab);
        _ = pipeline.TickFrame(root, 960f, 540f);

        _ = arena.DispatchEvent(panel.GetTabButtonNode(DevToolsTab.Elements), EventKind.Click);
        Assert.Equal(DevToolsTab.Elements, panel.ActiveTab);

        // 4. Close button invokes OnCloseRequested & unmounting leaves zero leaked nodes/effects across 5 cycles
        var closeRequested = 0;
        panel.OnCloseRequested = () =>
        {
            closeRequested++;
            panel.Unmount(arena);
        };
        _ = arena.DispatchEvent(panel.CloseButtonNode, EventKind.Click);
        Assert.Equal(1, closeRequested);
        Assert.False(panel.IsOpen);
        Assert.Equal(NodeId.None, devTools.ExcludedSubtreeRoot);
        Assert.Equal(baselineActiveNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);

        for (var i = 0; i < 5; i++)
        {
            panel.Mount(arena, root);
            panel.SelectTab((DevToolsTab)(i % 4));
            _ = pipeline.TickFrame(root, 960f, 540f);
            panel.Unmount(arena);
            Assert.Equal(baselineActiveNodes, arena.ActiveCount);
            Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);
            Assert.Equal(NodeId.None, devTools.ExcludedSubtreeRoot);
        }
    }

    [Fact]
    public void DevToolsAgent_ChromeF12Commands_PickerHoverStatesClassesTextInlineRemovalAndForceGc()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 6, 0, 0, TimeSpan.Zero));
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var container = arena.CreateNode(ElementTag.Div, "Toolbar");
        var btn = arena.CreateNode(ElementTag.Button, "ActionBtn");
        arena.SetText(btn, "Initial");
        arena.ToggleClass(container, CssAtomRegistry.Intern("toolbar"), true);
        arena.ToggleClass(btn, CssAtomRegistry.Intern("action-btn"), true);
        arena.AppendChild(root, container);
        arena.AppendChild(container, btn);

        var css = new StyleSheetBuilder(scopeId: 0);
        css.Rule(".toolbar").Width(360f).Height(80f).Padding(8f).Gap(6f);
        css.Rule(".action-btn").Width(140f).Height(36f).Background(ColorRgba.FromHex("#1677FF")).Color(ColorRgba.FromHex("#FFFFFF"));
        css.Rule(".highlight-cls").Background(ColorRgba.FromHex("#52C41A"));
        StyleResolver.AddGlobalStyleSheet(arena, css.Build());
        StyleResolver.ResolveTree(arena, root);
        _ = pipeline.TickFrame(root, 800f, 600f);

        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value, clock);
        devTools.AttachOverlay(root);

        // 1. setPickerMode toggles Overlay.IsPickerActive and appears in snapshot
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setPickerMode", PickerMode: true)).Success);
        Assert.True(devTools.Overlay.IsPickerActive);
        var pickSnap = devTools.CaptureFullSnapshot(root);
        Assert.True(pickSnap.PickerMode);
        Assert.Equal(800f, pickSnap.ViewportWidth, precision: 1);
        Assert.Equal(600f, pickSnap.ViewportHeight, precision: 1);

        // 2. hoverNode & hoverAt update HoveredNode cleanly
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("hoverNode", NodeId: btn.RawValue)).Success);
        Assert.Equal(btn, devTools.Overlay.HoveredNode);
        var hoverSnap = devTools.CaptureFullSnapshot(root);
        Assert.Equal(btn.RawValue, hoverSnap.HoveredNodeId);

        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("hoverNode", NodeId: 0u)).Success);
        Assert.Equal(NodeId.None, devTools.Overlay.HoveredNode);

        var btnBox = arena.GetBoxModel(btn).BorderBox;
        var hoverAtRes = devTools.ExecuteCommand(new DevToolsCommandDto("hoverAt", X: btnBox.X + 10f, Y: btnBox.Y + 10f));
        Assert.True(hoverAtRes.Success);
        Assert.Equal(btn, devTools.Overlay.HoveredNode);

        // 3. Extended inline styles (borderWidth, gap, flexDirection, fontWeight, scale, rotate, paddingTop, marginLeft)
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: container.RawValue, Property: "flexDirection", Value: "row")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: container.RawValue, Property: "gap", Value: "14px")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: container.RawValue, Property: "justifyContent", Value: "center")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: container.RawValue, Property: "alignItems", Value: "center")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "borderWidth", Value: "3px")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "fontWeight", Value: "bold")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "scale", Value: "1.25")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "rotate", Value: "15deg")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "paddingTop", Value: "12px")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "marginLeft", Value: "10px")).Success);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setInlineStyle", NodeId: btn.RawValue, Property: "background", Value: "#EB2F96")).Success);

        _ = pipeline.TickFrame(root, 800f, 600f);

        Assert.True(arena.GetLayoutSpec(container).IsFlexRow);
        Assert.Equal(14f, arena.GetLayoutSpec(container).Gap, precision: 2);
        Assert.Equal(3f, arena.GetBoxModel(btn).Border.Top, precision: 2);
        Assert.Equal(700, StyleResolver.GetComputedStyle(arena, btn).FontWeight);
        Assert.Equal(1.25f, StyleResolver.GetCompositorTransform(arena, btn).ScaleX, precision: 2);
        Assert.Equal(15f, StyleResolver.GetCompositorTransform(arena, btn).RotationDeg, precision: 2);
        Assert.Equal(12f, arena.GetLayoutSpec(btn).Padding.Top, precision: 2);
        Assert.Equal(10f, arena.GetLayoutSpec(btn).Margin.Left, precision: 2);

        // 4. removeInlineProperty removes only the targeted property while keeping others
        var rmRes = devTools.ExecuteCommand(new DevToolsCommandDto("removeInlineProperty", NodeId: btn.RawValue, Property: "background"));
        Assert.True(rmRes.Success);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.Equal(3f, arena.GetLayoutSpec(btn).Border.Top, precision: 2);

        // 5. toggleState toggles :hover / :disabled cleanly and rejects invalid state names
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("toggleState", NodeId: btn.RawValue, StateName: "hover", Enabled: true)).Success);
        Assert.True((arena.GetState(btn) & ElementStateFlags.Hover) != 0);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("toggleState", NodeId: btn.RawValue, StateName: "hover")).Success);
        Assert.True((arena.GetState(btn) & ElementStateFlags.Hover) == 0);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("toggleState", NodeId: btn.RawValue, StateName: "disabled", Enabled: true)).Success);
        Assert.True((arena.GetState(btn) & ElementStateFlags.Disabled) != 0);
        Assert.False(devTools.ExecuteCommand(new DevToolsCommandDto("toggleState", NodeId: btn.RawValue, StateName: "unknown")).Success);

        // 6. toggleClass dynamically adds/removes classes and resolves styles
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("toggleClass", NodeId: btn.RawValue, ClassName: "highlight-cls", Enabled: true)).Success);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena.GetVisualStyle(btn).BackgroundRgba);
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("toggleClass", NodeId: btn.RawValue, ClassName: "highlight-cls", Enabled: false)).Success);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(btn).BackgroundRgba);

        // 7. setText updates live node text
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("setText", NodeId: btn.RawValue, Text: "Live Edited")).Success);
        Assert.Equal("Live Edited", arena.GetText(btn));

        // 8. forceGc succeeds & AOT source-generated JSON round-trip preserves all extended DTO fields
        Assert.True(devTools.ExecuteCommand(new DevToolsCommandDto("forceGc")).Success);
        var fullSnap = devTools.CaptureFullSnapshot(root);
        Assert.True(fullSnap.Memory.ProcessWorkingSetBytes > 0);
        Assert.InRange(fullSnap.Memory.GcMemoryLoadPercent, 0, 100);

        var json = JsonSerializer.Serialize(fullSnap, DevToolsJsonContext.Default.DevToolsFullSnapshotDto);
        var roundTripped = JsonSerializer.Deserialize(json, DevToolsJsonContext.Default.DevToolsFullSnapshotDto);
        Assert.NotNull(roundTripped);
        Assert.True(roundTripped.PickerMode);
        var rtBtn = roundTripped.RootElement!.Children[0].Children[0];
        Assert.Equal("Live Edited", rtBtn.Text);
        Assert.Equal(700, rtBtn.ComputedStyle.FontWeight);
        Assert.Equal(1.25f, rtBtn.ComputedStyle.ScaleX, precision: 2);
        Assert.Equal(15f, rtBtn.ComputedStyle.RotationDeg, precision: 2);
        Assert.NotNull(rtBtn.InlineOverrides);
        Assert.Contains(rtBtn.InlineOverrides, o => o.Property == "rotate");
    }

    [Fact]
    public void InAppDevToolsPanel_ChromeF12Controls_PickerDockToggleMemorySnapshotDiffAndZeroLeak()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 7, 0, 0, TimeSpan.Zero));
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        var root = arena.CreateNode(ElementTag.Root, "AppRoot");
        var btn = arena.CreateNode(ElementTag.Button, "SampleBtn");
        arena.SetText(btn, "Sample");
        arena.GetLayoutSpec(btn) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 140f, Height = 36f };
        arena.AppendChild(root, btn);
        _ = pipeline.TickFrame(root, 960f, 540f);

        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value, clock);
        devTools.AttachOverlay(root);

        var baselineNodes = arena.ActiveCount;
        var baselineEffects = scheduler.ActiveEffectsCount;

        using var panel = new InAppDevToolsPanel(devTools, () => root);
        panel.Mount(arena, root);
        _ = pipeline.TickFrame(root, 960f, 540f);

        // 1. Picker button toggles IsPickerActive
        Assert.False(devTools.Overlay.IsPickerActive);
        _ = arena.DispatchEvent(panel.PickerButtonNode, EventKind.Click);
        Assert.True(devTools.Overlay.IsPickerActive);
        _ = arena.DispatchEvent(panel.PickerButtonNode, EventKind.Click);
        Assert.False(devTools.Overlay.IsPickerActive);

        // 2. Dock toggle switches Right <-> Bottom
        Assert.Equal(DevToolsDockPosition.Right, panel.DockPosition);
        _ = arena.DispatchEvent(panel.DockToggleButtonNode, EventKind.Click);
        Assert.Equal(DevToolsDockPosition.Bottom, panel.DockPosition);
        _ = pipeline.TickFrame(root, 960f, 540f);
        _ = arena.DispatchEvent(panel.DockToggleButtonNode, EventKind.Click);
        Assert.Equal(DevToolsDockPosition.Right, panel.DockPosition);

        // 3. Memory tab: Take Snapshot captures baseline and Force GC runs cleanly
        panel.SelectTab(DevToolsTab.Memory);
        _ = pipeline.TickFrame(root, 960f, 540f);
        Assert.Null(panel.BaselineMemorySnapshot);
        _ = arena.DispatchEvent(panel.TakeMemorySnapshotButtonNode, EventKind.Click);
        Assert.NotNull(panel.BaselineMemorySnapshot);
        _ = arena.DispatchEvent(panel.ForceGcButtonNode, EventKind.Click);
        _ = pipeline.TickFrame(root, 960f, 540f);

        // 4. Unmount restores exact baseline node and effect counts
        panel.Unmount(arena);
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);
    }

    private static async Task<DevToolsWsMessageDto> SendWsCommandAsync(
        ClientWebSocket ws,
        DevToolsCommandDto command,
        CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(command, DevToolsJsonContext.Default.DevToolsCommandDto);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);

        // Drain any concurrent snapshot frames until the matching commandResult arrives.
        while (true)
        {
            var msg = await ReceiveWsMessageAsync(ws, ct);
            if (msg.Type == "commandResult" && msg.Result?.RequestId == command.RequestId)
            {
                return msg;
            }
        }
    }

    private static async Task<DevToolsWsMessageDto> ReceiveWsMessageAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await ws.ReceiveAsync(buffer, ct);
            Assert.NotEqual(WebSocketMessageType.Close, result.MessageType);
            if (result.Count > 0)
            {
                ms.Write(buffer, 0, result.Count);
            }
        }
        while (!result.EndOfMessage);

        var msg = JsonSerializer.Deserialize(ms.GetBuffer().AsSpan(0, (int)ms.Length), DevToolsJsonContext.Default.DevToolsWsMessageDto);
        Assert.NotNull(msg);
        return msg;
    }
}

/// <summary>Zero-allocation steady-state verification for DevTools ring buffer and idle pipeline overhead.</summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class DevToolsZeroAllocTests
{
    [Fact]
    public void MemoryTrendRingBuffer_Push_AllocatesZeroBytesInSteadyState()
    {
        var ring = new MemoryTrendRingBuffer(capacity: 64);
        var ts = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        var sampleItem = new MemorySample(ts, 128_000, 1, 0, 0, 42, 4096, 8192);

        for (var i = 0; i < 128; i++)
        {
            ring.Push(in sampleItem);
        }

        var sample = SteadyAllocationMeasure.Sample(() =>
        {
            for (var i = 0; i < 2000; i++)
            {
                ring.Push(in sampleItem);
            }
        });

        Assert.Equal(0L, sample.Bytes);
        Assert.Equal(0, sample.Gen0);
        Assert.Equal(64, ring.Count);
    }

    [Fact]
    public void InAppDevToolsPanel_WhenClosed_SteadyStateTickFrameAllocatesZeroBytes()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ZeroAllocCountingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        arena.GetLayoutSpec(card) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 200f, Height = 80f };
        arena.AppendChild(root, card);

        var devTools = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        devTools.AttachOverlay(root);

        // Open, switch tabs, and close the in-app DevTools panel cleanly.
        using var panel = new InAppDevToolsPanel(devTools, () => root);
        panel.Mount(arena, root);
        panel.SelectTab(DevToolsTab.Perf);
        _ = pipeline.TickFrame(root, 800f, 600f);
        panel.Unmount(arena);
        _ = pipeline.TickFrame(root, 800f, 600f);

        for (var i = 0; i < 128; i++)
        {
            _ = pipeline.TickFrame(root, 800f, 600f);
        }

        var skipped = 0;
        var peakDelta = 0L;
        var steadySample = SteadyAllocationMeasure.Sample(() =>
        {
            skipped = 0;
            peakDelta = 0L;
            for (var i = 0; i < 200; i++)
            {
                var m = pipeline.TickFrame(root, 800f, 600f);
                if (m.Skipped) skipped++;
                if (m.ManagedAllocatedBytesDelta > peakDelta) peakDelta = m.ManagedAllocatedBytesDelta;
            }
        }, () => peakDelta == 0L);

        Assert.Equal(200, skipped);
        Assert.Equal(0L, peakDelta);
        Assert.Equal(0L, steadySample.Bytes);
        Assert.Equal(0, steadySample.Gen0);
    }

    private sealed class ZeroAllocCountingBackend : IRenderBackend
    {
        public string BackendName => nameof(ZeroAllocCountingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor) { }
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }
}
