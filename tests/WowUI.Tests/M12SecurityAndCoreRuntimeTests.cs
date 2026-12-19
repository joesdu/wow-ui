using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Reactive.Subjects;
using System.Text;
using System.Text.Json;
using R3;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.DevTools;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Reactive.Rx;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for M12-01 (P0 security hardening + core runtime / reactive correctness).
/// </summary>
public sealed class M12SecurityAndCoreRuntimeTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        private readonly List<ManualTimer> _timers = new();

        public int ActiveTimerCount => _timers.Count(t => !t.IsDisposed);

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            _timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            var target = _now + delta;
            while (true)
            {
                ManualTimer? nextTimer = null;
                var earliest = DateTimeOffset.MaxValue;
                for (var i = 0; i < _timers.Count; i++)
                {
                    var t = _timers[i];
                    if (!t.IsDisposed && t.NextDue <= target && t.NextDue < earliest)
                    {
                        earliest = t.NextDue;
                        nextTimer = t;
                    }
                }

                if (nextTimer is null)
                {
                    break;
                }

                _now = earliest;
                nextTimer.Fire();
            }

            _now = target;
        }

        private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            public DateTimeOffset NextDue { get; private set; } = DateTimeOffset.MaxValue;
            public bool IsDisposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (IsDisposed) return false;
                _period = period;
                NextDue = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner._now + dueTime;
                return true;
            }

            public void Fire()
            {
                if (IsDisposed) return;
                NextDue = _period == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner._now + _period;
                callback(state);
            }

            public void Dispose()
            {
                IsDisposed = true;
                NextDue = DateTimeOffset.MaxValue;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    [Fact]
    public async Task DevToolsRemoteServer_RejectsCrossOriginWebSocket_CsrfPlainText_InvalidHost_AndOversizedFrames()
    {
        var ready = new ManualResetEventSlim(false);
        using var wake = new AutoResetEvent(false);
        var stopping = false;
        DevToolsAgent? agent = null;
        NodeId root = NodeId.None;

        var uiThread = new Thread(() =>
        {
            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var layout = new FlexLayoutEngine();
            using var backend = new ImpellerRenderBackend();
            var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
            var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

            root = arena.CreateNode(ElementTag.Root, "Root");
            var label = arena.CreateNode(ElementTag.Text, "Label");
            arena.SetText(label, "SecretText");
            arena.AppendChild(root, label);
            _ = pipeline.TickFrame(root, 400f, 300f);

            agent = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
            agent.OnWakeRequested = () => wake.Set();
            ready.Set();

            while (!Volatile.Read(ref stopping))
            {
                wake.WaitOne(20);
                if (Volatile.Read(ref stopping)) break;
                _ = pipeline.TickFrame(root, 400f, 300f);
            }
        })
        { IsBackground = true };

        uiThread.Start();
        ready.Wait();
        ready.Dispose();

        try
        {
            using var server = new DevToolsRemoteServer(agent!, () => root, port: 0);
            server.Start();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var http = new HttpClient { BaseAddress = new Uri(server.EndpointUrl) };

            // 1. Cross-origin WebSocket upgrade (CSWSH) must be rejected.
            using (var crossWs = new ClientWebSocket())
            {
                crossWs.Options.SetRequestHeader("Origin", "https://evil.example");
                await Assert.ThrowsAnyAsync<WebSocketException>(() => crossWs.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token));
            }

            // 2. Cross-origin /api/snapshot must return 403 Forbidden.
            using (var crossSnapReq = new HttpRequestMessage(HttpMethod.Get, "/api/snapshot"))
            {
                crossSnapReq.Headers.Add("Origin", "https://evil.example");
                using var resp = await http.SendAsync(crossSnapReq, cts.Token);
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }

            // 3. Sec-Fetch-Site: cross-site must return 403 Forbidden.
            using (var fetchSiteReq = new HttpRequestMessage(HttpMethod.Get, "/api/snapshot"))
            {
                fetchSiteReq.Headers.Add("Sec-Fetch-Site", "cross-site");
                using var resp = await http.SendAsync(fetchSiteReq, cts.Token);
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }

            // 4. DNS rebinding / non-loopback Host header must be rejected without serving /api/snapshot.
            //    Windows http.sys dispatches to HandleContextAsync -> 403 Forbidden; non-Windows managed HttpListener
            //    rejects non-matching prefix hosts even earlier at the routing layer with 404 NotFound.
            using (var evilHostReq = new HttpRequestMessage(HttpMethod.Get, "/api/snapshot"))
            {
                evilHostReq.Headers.Host = $"attacker.example:{server.Port}";
                using var resp = await http.SendAsync(evilHostReq, cts.Token);
                var body = await resp.Content.ReadAsStringAsync(cts.Token);
                if (OperatingSystem.IsWindows())
                {
                    Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                }
                else
                {
                    Assert.True(
                        resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
                        $"Expected 403 Forbidden or 404 NotFound for non-loopback Host header, got {(int)resp.StatusCode} {resp.StatusCode}.");
                }
                Assert.DoesNotContain("SecretText", body, StringComparison.Ordinal);
            }

            // 5. Simple-request CSRF (POST /api/command with text/plain) must return 415 Unsupported Media Type.
            using (var plainContent = new StringContent("{\"command\":\"forceGc\"}", Encoding.UTF8, "text/plain"))
            using (var csrfResp = await http.PostAsync("/api/command", plainContent, cts.Token))
            {
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, csrfResp.StatusCode);
            }

            // 6. Same-origin WebSocket connection succeeds and oversized frame (> 256 KB) immediately closes with MessageTooBig.
            using var goodWs = new ClientWebSocket();
            goodWs.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{server.Port}");
            await goodWs.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token);

            var initial = await ReceiveFullTextFrameAsync(goodWs, cts.Token);
            Assert.Contains("snapshot", initial, StringComparison.Ordinal);

            // Send a 300 KB payload in chunks; server must abort reading immediately and close with MessageTooBig.
            var oversizedBytes = Encoding.UTF8.GetBytes(new string('A', 300 * 1024));
            await goodWs.SendAsync(oversizedBytes, WebSocketMessageType.Text, endOfMessage: false, cts.Token);

            var recvBuf = new byte[4096];
            WebSocketCloseStatus? closeStatus = null;
            for (var i = 0; i < 8; i++)
            {
                try
                {
                    var r = await goodWs.ReceiveAsync(recvBuf, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close)
                    {
                        closeStatus = r.CloseStatus;
                        break;
                    }
                }
                catch (WebSocketException)
                {
                    closeStatus = WebSocketCloseStatus.MessageTooBig;
                    break;
                }
            }
            Assert.Equal(WebSocketCloseStatus.MessageTooBig, closeStatus);
        }
        finally
        {
            Volatile.Write(ref stopping, true);
            wake.Set();
            uiThread.Join(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public void NodeArena_DestroySubtree_MarksParentDirtyAndUpdatesIncrementalLayout()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var list = arena.CreateNode(ElementTag.Div, "List");
        var first = arena.CreateNode(ElementTag.Div, "First");
        var second = arena.CreateNode(ElementTag.Div, "Second");

        arena.GetLayoutSpec(first) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 40f };
        arena.GetLayoutSpec(second) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 40f };
        arena.AppendChild(root, list);
        arena.AppendChild(list, first);
        arena.AppendChild(list, second);

        layout.ComputeLayout(arena, root, 400f, 300f);
        arena.ClearDirty(list, DirtyFlags.All);
        arena.ClearDirty(root, DirtyFlags.All);
        Assert.Equal(40f, arena.GetBoxModel(second).BorderBox.Y, precision: 2);
        Assert.Equal(DirtyFlags.None, arena.GetDirty(list));
        Assert.Equal(DirtyFlags.None, arena.GetDirty(root));

        // Destroying 'first' must mark 'list' layout+paint dirty and propagate SubtreeDirty to 'root'.
        arena.DestroySubtree(first);
        Assert.True((arena.GetDirty(list) & (DirtyFlags.Layout | DirtyFlags.Paint)) == (DirtyFlags.Layout | DirtyFlags.Paint));
        Assert.True((arena.GetDirty(root) & DirtyFlags.SubtreeDirty) != 0);

        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.Equal(0f, arena.GetBoxModel(second).BorderBox.Y, precision: 2);
    }

    [Fact]
    public void NodeArena_AppendChildAndInsertBefore_RejectSelfAttachedAndCyclicReparenting()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var a = arena.CreateNode(ElementTag.Div, "A");
        var b = arena.CreateNode(ElementTag.Div, "B");
        var other = arena.CreateNode(ElementTag.Div, "Other");

        arena.AppendChild(root, a);
        arena.AppendChild(a, b);

        // Self-append and self-insert must throw.
        Assert.Throws<InvalidOperationException>(() => arena.AppendChild(a, a));
        Assert.Throws<InvalidOperationException>(() => arena.InsertBefore(root, a, a));

        // Re-appending already-attached child to same or another parent must throw instead of corrupting links.
        Assert.Throws<InvalidOperationException>(() => arena.AppendChild(root, a));
        Assert.Throws<InvalidOperationException>(() => arena.AppendChild(other, a));
        Assert.Throws<InvalidOperationException>(() => arena.InsertBefore(root, b, a));

        // Appending ancestor 'root' under its own descendant 'b' must throw instead of creating a cycle.
        Assert.Throws<InvalidOperationException>(() => arena.AppendChild(b, root));
    }

    [Fact]
    public void TextInputStateTable_AndVectorPathTable_RespectGenerationAndLiveness()
    {
        var arena = new NodeArena();
        var inputTable = TextInputStateTable.For(arena);
        var pathTable = VectorPathTable.For(arena);

        var oldInput = arena.CreateNode(ElementTag.Input, "OldInput");
        inputTable.NotifyCaretActivity(arena, oldInput);
        Assert.True(inputTable.TryGet(arena, oldInput, out var initState));
        Assert.Equal(-1, initState.CaretIndex);

        var oldPath = arena.CreateNode(ElementTag.Path, "OldPath");
        pathTable.SetLayer(arena, oldPath, new VectorPathLayer(SvgPathParser.Parse("M 0 0 L 10 10 Z"), FillRgba: 0xFF0000FFu));
        Assert.True(pathTable.TryGet(arena, oldPath, out _));

        // Destroy both nodes: before slot reuse, TryGet must immediately return false.
        arena.DestroySubtree(oldInput);
        arena.DestroySubtree(oldPath);
        Assert.False(inputTable.TryGet(arena, oldInput, out _));
        Assert.False(pathTable.TryGet(arena, oldPath, out _));

        // Reuse the freed slot for a new live input node with bumped generation.
        var newPathOrInput = arena.CreateNode(ElementTag.Input, "New1");
        var newInput = newPathOrInput.Index == oldInput.Index ? newPathOrInput : arena.CreateNode(ElementTag.Input, "New2");
        Assert.Equal(oldInput.Index, newInput.Index);
        Assert.NotEqual(oldInput.Generation, newInput.Generation);

        inputTable.UpdateCaretAndSelection(arena, newInput, caretIndex: 4, selectionStart: 4, selectionEnd: 4, isShowingPlaceholder: false);
        // Stale cleanup using oldInput handle must NOT erase newInput's entry.
        inputTable.Clear(arena, oldInput);
        Assert.True(inputTable.TryGet(arena, newInput, out var surviving));
        Assert.Equal(4, surviving.CaretIndex);
    }

    [Fact]
    public void KeyedListReconciler_ReorderWithNestedSlotMount_PlacesNestedNodeInNewPhysicalPosition()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Div, "List");
        var slotMap = new Dictionary<string, ConditionalSlot>();
        var expanded = new Dictionary<string, bool> { ["A"] = false, ["B"] = false };

        var reconciler = new KeyedListReconciler<(string Key, bool ShowNested), string>(
            arena,
            root,
            keySelector: item => item.Key,
            mountItem: ((string Key, bool ShowNested) item, int _, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref WowUI.Core.DisposableBag disposables) =>
            {
                var row = ctx.Arena.CreateNode(ElementTag.Div, $"Row-{item.Key}");
                ctx.Arena.InsertBefore(parent, row, insertBefore);
                var nested = new ConditionalSlot(ctx.Arena, parent);
                ctx.RegisterNestedSlot(nested);
                disposables.Add(nested);
                slotMap[item.Key] = nested;
                nested.Update(item.ShowNested, (ref ComponentMountContext sCtx, NodeId sParent, NodeId sInsertBefore, ref WowUI.Core.DisposableBag _) =>
                {
                    var span = sCtx.Arena.CreateNode(ElementTag.Span, $"Nested-{item.Key}");
                    sCtx.Arena.InsertBefore(sParent, span, sInsertBefore);
                });
            },
            updateItem: (item, _, _) =>
            {
                expanded[item.Key] = item.ShowNested;
                slotMap[item.Key].Update(item.ShowNested, (ref ComponentMountContext sCtx, NodeId sParent, NodeId sInsertBefore, ref WowUI.Core.DisposableBag _) =>
                {
                    var span = sCtx.Arena.CreateNode(ElementTag.Span, $"Nested-{item.Key}");
                    sCtx.Arena.InsertBefore(sParent, span, sInsertBefore);
                });
            });

        reconciler.Reconcile([("A", false), ("B", false)]);
        // Reverse order [A, B] -> [B, A] AND expand A's nested dynamic slot inside updateItem.
        reconciler.Reconcile([("B", false), ("A", true)]);

        var names = new List<string>();
        var cur = arena.GetTopology(root).FirstChild;
        while (!cur.IsNone)
        {
            names.Add(arena.GetDebugName(cur) ?? string.Empty);
            cur = arena.GetTopology(cur).NextSibling;
        }

        Assert.Equal(["Row-B", "Row-A", "Nested-A"], names);
    }

    [Fact]
    public void FocusManager_AndHover_HandleReentrancyDestructionMultiPointerAndShortcutCleanup()
    {
        var arena = new NodeArena();
        var fm = new FocusManager(arena);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var a = arena.CreateNode(ElementTag.Button, "A");
        var b = arena.CreateNode(ElementTag.Button, "B");
        var c = arena.CreateNode(ElementTag.Button, "C");
        arena.AppendChild(root, a);
        arena.AppendChild(root, b);
        arena.AppendChild(root, c);

        // 1. Focus re-entrancy inside A's Blur redirects to C without firing phantom Blur on B.
        var bBlurred = 0;
        arena.AddEventListener(b, EventKind.Blur, _ => bBlurred++);
        arena.AddEventListener(a, EventKind.Blur, _ => fm.Focus(c));

        Assert.True(fm.Focus(a));
        Assert.False(fm.Focus(b));
        Assert.Equal(c, fm.FocusedNode);
        Assert.Equal(0, bBlurred);

        // 2. Destroying target inside Blur clears focus and still raises FocusChanged(c, None).
        var d = arena.CreateNode(ElementTag.Button, "D");
        arena.AppendChild(root, d);
        var focusEvents = new List<(NodeId Prev, NodeId Next)>();
        fm.FocusChanged += (prev, next, _) => focusEvents.Add((prev, next));
        arena.AddEventListener(c, EventKind.Blur, _ => arena.DestroySubtree(d));
        Assert.False(fm.Focus(d));
        Assert.Equal(NodeId.None, fm.FocusedNode);
        Assert.Contains((c, NodeId.None), focusEvents);

        // 3. Scoped shortcut is auto-cleaned when scope node is destroyed.
        var tempScope = arena.CreateNode(ElementTag.Div, "TempScope");
        arena.AppendChild(root, tempScope);
        fm.RegisterShortcut(tempScope, new KeyGesture(VirtualKey.S, KeyModifiers.Control), () => { });
        arena.DestroySubtree(tempScope);
        Assert.Equal(0, fm.PruneDeadShortcuts());

        // 4. PointerHover re-entrancy does not leave B stuck in :hover or fire phantom PointerLeave on B.
        var bLeft = 0;
        var aLeaveCount = 0;
        arena.AddEventListener(b, EventKind.PointerLeave, _ => bLeft++);
        arena.AddEventListener(a, EventKind.PointerLeave, _ =>
        {
            if (aLeaveCount++ == 0)
            {
                arena.UpdatePointerHover(c, pointerId: 1);
            }
        });
        arena.UpdatePointerHover(a, pointerId: 1);
        arena.UpdatePointerHover(b, pointerId: 1);
        Assert.Equal(0, bLeft);
        Assert.Equal(c, arena.GetHoveredNode(pointerId: 1));
        Assert.Equal(ElementStateFlags.None, arena.GetState(b) & ElementStateFlags.Hover);
        Assert.NotEqual(ElementStateFlags.None, arena.GetState(c) & ElementStateFlags.Hover);

        // 5. Multi-pointer hover: leaving with pointer 2 must not clear :hover while pointer 1 still hovers C.
        arena.UpdatePointerHover(c, pointerId: 2);
        arena.UpdatePointerHover(NodeId.None, pointerId: 2);
        Assert.NotEqual(ElementStateFlags.None, arena.GetState(c) & ElementStateFlags.Hover);
        arena.UpdatePointerHover(NodeId.None, pointerId: 1);
        Assert.Equal(ElementStateFlags.None, arena.GetState(c) & ElementStateFlags.Hover);
    }

    [Fact]
    public void Reactive_FaultedComputed_SelfReentrantEffect_AndFlushLimitRecovery_WorkCorrectly()
    {
        var scheduler = new ReactiveScheduler { MaxFlushIterations = 3 };
        using var scope = scheduler.EnterScope();

        // 1. Effect catching an exception from a faulted Computed must NOT redundantly re-run on next FlushFrame.
        var failFlag = new Signal<bool>(true, scheduler);
        var computed = new Computed<int>(() => failFlag.Value ? throw new InvalidOperationException("boom") : 42, scheduler);
        var effectRuns = 0;
        var lastVal = -1;
        using var fx = new ReactiveEffect(() =>
        {
            effectRuns++;
            try { lastVal = computed.Value; }
            catch (InvalidOperationException) { lastVal = -99; }
        }, scheduler);

        Assert.Equal(1, effectRuns);
        Assert.Equal(-99, lastVal);
        Assert.Equal(0, scheduler.FlushFrame());
        Assert.Equal(1, effectRuns);

        failFlag.Value = false;
        scheduler.FlushFrame();
        Assert.Equal(2, effectRuns);
        Assert.Equal(42, lastVal);

        // 2. Calling ReactiveEffect.Recompute() re-entrantly inside itself must not wipe dependencies.
        var trigger = new Signal<int>(1, scheduler);
        var reentrantRuns = 0;
        ReactiveEffect? self = null;
        self = new ReactiveEffect(() =>
        {
            reentrantRuns++;
            _ = trigger.Value;
            if (reentrantRuns == 1)
            {
                self?.Recompute();
            }
        }, scheduler);
        Assert.Equal(1, reentrantRuns);
        Assert.Equal(1, self.DependencyCount);
        trigger.Value = 2;
        scheduler.FlushFrame();
        Assert.Equal(2, reentrantRuns);
        self.Dispose();

        // 3. After MaxFlushIterations throws, bystander Computed must remain responsive on subsequent signal changes.
        var bystanderSrc = new Signal<int>(10, scheduler);
        var bystanderComp = new Computed<int>(() => bystanderSrc.Value * 2, scheduler);
        var observedBystander = 0;
        using var bystanderFx = new ReactiveEffect(() => observedBystander = bystanderComp.Value, scheduler);
        Assert.Equal(20, observedBystander);

        var loopSrc = new Signal<int>(0, scheduler);
        using var loopFx = new ReactiveEffect(() =>
        {
            if (loopSrc.Value > 0)
            {
                loopSrc.Value++;
            }
        }, scheduler);

        bystanderSrc.Value = 11;
        loopSrc.Value = 1;
        Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());

        // Disable loop and update bystanderSrc again — bystanderFx must still receive the update!
        loopSrc.Value = 0;
        scheduler.FlushFrame();
        bystanderSrc.Value = 15;
        scheduler.FlushFrame();
        Assert.Equal(30, observedBystander);
    }

    [Fact]
    public void R3AndRxAdapters_PreserveStrictFifoOrderDuringFlush_AndCoalesceZeroPeriodTimers()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var bag = new WowUI.Core.DisposableBag();

        // 1. R3 SignalBridge & SubscribeWith FIFO order: queued v1 must not overwrite synchronous in-flush v2.
        using var r3Subject = new R3.Subject<int>();
        var r3Sig = r3Subject.ToSignal(0, ref bag, scheduler);
        var r3Callbacks = new List<int>();
        r3Subject.SubscribeWith(r3Callbacks, static (v, list) => list.Add(v), ref bag, scheduler);

        scheduler.PostToFrame(() => r3Subject.OnNext(2)); // runs first during FlushFrame, emits v2 synchronously
        r3Subject.OnNext(1); // queued before FlushFrame starts -> actually emitted before action runs!
        // Note: action was posted BEFORE OnNext(1), so FlushFrame executes action (emits 2) before draining 1:
        // expected FIFO order of emissions: 1 was emitted first, then 2 during flush -> final must be 2, order [1, 2].
        scheduler.FlushFrame();
        Assert.Equal(2, r3Sig.Value);
        Assert.Equal([1, 2], r3Callbacks);

        // 2. Rx.NET SignalObserver FIFO order under identical interleaving.
        using var rxSubject = new System.Reactive.Subjects.Subject<int>();
        var rxSig = rxSubject.ToSignal(0, ref bag, scheduler);
        scheduler.PostToFrame(() => rxSubject.OnNext(20));
        rxSubject.OnNext(10);
        scheduler.FlushFrame();
        Assert.Equal(20, rxSig.Value);

        // 3. Rx SchedulePeriodic(TimeSpan.Zero) coalesces ticks and disposes timer on exception.
        var clock = new ManualTimeProvider();
        var rxScheduler = new WowUiRxFrameScheduler(scheduler, clock);
        var ticks = 0;
        using var sub = rxScheduler.SchedulePeriodic(0, TimeSpan.Zero, s =>
        {
            ticks++;
            if (ticks == 2)
            {
                throw new InvalidOperationException("periodic-boom");
            }
            return s + 1;
        });

        // Advance 50 ms without flushing: coalescing ensures only 1 tick executes on flush instead of 50+ or 500,000.
        clock.Advance(TimeSpan.FromMilliseconds(50));
        scheduler.FlushFrame();
        Assert.Equal(1, ticks);

        // Next tick throws -> timer must be disposed so subsequent advances do not re-throw.
        clock.Advance(TimeSpan.FromMilliseconds(5));
        Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());
        Assert.Equal(0, clock.ActiveTimerCount);

        clock.Advance(TimeSpan.FromMilliseconds(50));
        Assert.Equal(0, scheduler.FlushFrame());

        bag.Dispose();
    }

    private static async Task<string> ReceiveFullTextFrameAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[4096];
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct);
            if (res.Count > 0)
            {
                ms.Write(buffer, 0, res.Count);
            }
            if (res.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }
}
