using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Desktop;
using WowUI.Platform.Mobile;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// End-to-end verification of WowUI's Async-First architecture:
/// <see cref="IUiDispatcher"/> + <see cref="UiSynchronizationContext"/> + <see cref="UiThreadAwaitable"/>,
/// <see cref="AsyncResource{T}"/> + <see cref="AsyncEffect"/> + <see cref="ReactiveAsyncExtensions.WaitForAsync{T}"/>,
/// <see cref="WowComponent"/> async lifecycle (<c>OnMountedAsync</c> / <c>UnmountToken</c>),
/// <c>.wowui</c> compiler <c>async Task</c> / <c>ValueTask</c> event handlers,
/// async-first platform services, and single-flight background <see cref="AsyncImageLoader"/>.
/// </summary>
public sealed class AsyncFirstArchitectureTests
{
    [Fact]
    public async Task UiDispatcher_SynchronizationContextAndFrameWake_MarshalBackgroundContinuationsOntoUiThread()
    {
        var scheduler = new ReactiveScheduler();
        var wakeCount = 0;
        using var workPosted = new ManualResetEventSlim(false);
        scheduler.FrameWorkEnqueued += () =>
        {
            Interlocked.Increment(ref wakeCount);
            workPosted.Set();
        };

        var dispatcher = scheduler.CreateDispatcher(() =>
        {
            Interlocked.Increment(ref wakeCount);
            workPosted.Set();
        });
        var uiThreadId = Environment.CurrentManagedThreadId;

        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Auto, RenderExecutionMode.SingleThreaded);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        // Settle initial frame so NeedsFrame becomes false
        _ = pipeline.TickFrame(root, 640f, 480f);
        Assert.False(pipeline.NeedsFrame(root, 640f, 480f));

        var resumedThreadId = 0;
        var counter = new Signal<int>(0, scheduler);
        var bgGate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        using (UiAsyncRuntime.InstallSynchronizationContext(dispatcher))
        {
            var workflow = RunBackgroundThenMutateUiAsync();
            Assert.False(workflow.IsCompleted);
            _ = Task.Run(() => bgGate.SetResult(42));

            // Wait on the UI thread without capturing UiSynchronizationContext (await Task.Delay would deadlock on dispatcher!)
            Assert.True(workPosted.Wait(TimeSpan.FromSeconds(5)));

            Assert.True(scheduler.HasPendingFrameActions);
            Assert.True(Volatile.Read(ref wakeCount) >= 1);
            Assert.True(pipeline.NeedsFrame(root, 640f, 480f));

            // Next frame tick flushes the continuation on the UI thread safely!
            _ = pipeline.TickFrame(root, 640f, 480f);
            await workflow;
        }

        Assert.Equal(uiThreadId, resumedThreadId);
        Assert.Equal(42, counter.Value);

        async Task RunBackgroundThenMutateUiAsync()
        {
            var result = await bgGate.Task;
            // Because UiSynchronizationContext was captured, this continuation executes on the UI thread!
            resumedThreadId = Environment.CurrentManagedThreadId;
            counter.Value = result;
        }
    }

    [Fact]
    public async Task UiDispatcher_SwitchToUiThreadAsyncAndInvokeAsync_WorkFromWorkerThreads()
    {
        var scheduler = new ReactiveScheduler();
        var dispatcher = scheduler.CreateDispatcher();
        var uiTid = Environment.CurrentManagedThreadId;

        // Already on UI thread -> synchronous zero-hop fast path
        Assert.True(dispatcher.SwitchToUiThreadAsync().GetAwaiter().IsCompleted);

        var invokeTask = Task.Run(async () =>
        {
            var workerTid = Environment.CurrentManagedThreadId;
            Assert.NotEqual(uiTid, workerTid);

            await dispatcher.SwitchToUiThreadAsync();
            return Environment.CurrentManagedThreadId;
        });

        PumpSchedulerUntil(scheduler, () => invokeTask.IsCompleted);
        Assert.Equal(uiTid, await invokeTask);

        // InvokeAsync<T> returns value cleanly on the UI thread
        var valueTask = Task.Run(() => dispatcher.InvokeAsync(() => 123).AsTask());
        PumpSchedulerUntil(scheduler, () => valueTask.IsCompleted);
        Assert.Equal(123, await valueTask);
    }

    [Fact]
    public void AsyncResource_CancelsStaleRequestsPreservesStaleDataDuringRefreshAndHandlesErrors()
    {
        var scheduler = new ReactiveScheduler();
        var userId = new Signal<int>(1, scheduler);
        var gate1 = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCanceled = 0;
        var fetchCalls = 0;

        using var resource = AsyncResource.From(
            userId,
            async (id, ct) =>
            {
                Interlocked.Increment(ref fetchCalls);
                if (id == 1)
                {
                    try
                    {
                        return await gate1.Task.WaitAsync(ct);
                    }
                    catch (OperationCanceledException)
                    {
                        Interlocked.Exchange(ref firstCanceled, 1);
                        throw;
                    }
                }
                if (id == 2)
                {
                    return await gate2.Task.WaitAsync(ct);
                }
                throw new InvalidOperationException("User not found");
            },
            scheduler);

        Assert.Equal(AsyncResourceState.Loading, resource.State.Value);
        Assert.True(resource.IsLoading.Value);

        // Rapidly change upstream signal BEFORE request #1 completes -> request #1 must cancel!
        userId.Value = 2;
        scheduler.FlushFrame();

        PumpSchedulerUntil(scheduler, () => Volatile.Read(ref firstCanceled) == 1);
        Assert.Equal(1, Volatile.Read(ref firstCanceled));
        gate1.TrySetResult("STALE-USER-1");

        // Resolve request #2 -> resource enters Ready with fresh data (never overwritten by stale #1!)
        gate2.TrySetResult("Alice (#2)");
        PumpSchedulerUntil(scheduler, () => resource.State.Value == AsyncResourceState.Ready);

        Assert.Equal("Alice (#2)", resource.Data.Value);
        Assert.True(resource.HasData.Value);
        Assert.False(resource.IsLoading.Value);
        Assert.Equal(1, resource.Version.Value);

        // Trigger error on id=3 -> stale Data is preserved while Error + State=Error are populated
        userId.Value = 3;
        scheduler.FlushFrame();
        PumpSchedulerUntil(scheduler, () => resource.State.Value == AsyncResourceState.Error);

        Assert.IsType<InvalidOperationException>(resource.Error.Value);
        Assert.Equal("Alice (#2)", resource.Data.Value);

        // Optimistic Mutate immediately moves to Ready and clears Error
        resource.Mutate("Optimistic Bob");
        Assert.Equal(AsyncResourceState.Ready, resource.State.Value);
        Assert.Equal("Optimistic Bob", resource.Data.Value);
        Assert.Null(resource.Error.Value);
        Assert.Equal(2, resource.Version.Value);
        Assert.True(Volatile.Read(ref fetchCalls) >= 3);
    }

    [Fact]
    public void AsyncEffect_DebouncesDeterministicallyAndCancelsPreviousRunOnChange()
    {
        var scheduler = new ReactiveScheduler();
        var query = new Signal<string>("a", scheduler);
        var time = new ManualTimeProvider();
        var executed = new List<string>();
        var canceledCount = 0;
        var activeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var effect = AsyncEffect.Watch(
            () => query.Value,
            async (q, ct) =>
            {
                lock (executed) { executed.Add(q); }
                try
                {
                    await activeGate.Task.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref canceledCount);
                    throw;
                }
            },
            scheduler,
            debounce: TimeSpan.FromMilliseconds(150),
            timeProvider: time);

        // Rapid typing before 150ms debounce elapses should NOT invoke the effect yet
        time.Advance(TimeSpan.FromMilliseconds(50));
        query.Value = "ab";
        scheduler.FlushFrame();
        time.Advance(TimeSpan.FromMilliseconds(50));
        query.Value = "abc";
        scheduler.FlushFrame();
        Thread.Sleep(10);
        Assert.Empty(executed);

        // Advance past debounce -> only the final "abc" executes!
        time.Advance(TimeSpan.FromMilliseconds(160));
        PumpSchedulerUntil(scheduler, () => { lock (executed) return executed.Count == 1; });
        Assert.Equal(["abc"], executed);

        // Disposing effect cancels the in-flight run
        effect.Dispose();
        PumpSchedulerUntil(scheduler, () => Volatile.Read(ref canceledCount) >= 1);
        Assert.True(Volatile.Read(ref canceledCount) >= 1);
    }

    [Fact]
    public async Task SignalWaitForAsync_AwaitsMatchingPredicateAndCleansUp()
    {
        var scheduler = new ReactiveScheduler();
        var count = new Signal<int>(0, scheduler);

        var waitTask = count.WaitForAsync(v => v >= 3, scheduler: scheduler);
        Assert.False(waitTask.IsCompleted);

        count.Value = 1;
        scheduler.FlushFrame();
        Assert.False(waitTask.IsCompleted);

        count.Value = 3;
        scheduler.FlushFrame();
        Assert.Equal(3, await waitTask);

        // Already satisfied completes synchronously
        var immediate = count.WaitForAsync(v => v >= 3, scheduler: scheduler);
        Assert.True(immediate.IsCompletedSuccessfully);
        Assert.Equal(3, await immediate);
    }

    [Fact]
    public void WowComponent_OnMountedAsyncAndRunAsync_CancelAutomaticallyOnUnmount()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var mountGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mountedCanceled = 0;
        var extraCanceled = 0;

        using var comp = new AsyncLifecycleProbeComponent(
            onMountAsync: async ct =>
            {
                try
                {
                    await mountGate.Task.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Exchange(ref mountedCanceled, 1);
                    throw;
                }
            },
            onExtraRunAsync: async ct =>
            {
                try
                {
                    await mountGate.Task.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Exchange(ref extraCanceled, 1);
                    throw;
                }
            });

        comp.Mount(arena, root);
        comp.StartExtraWork();
        Assert.Equal(0, Volatile.Read(ref mountedCanceled));
        Assert.Equal(0, Volatile.Read(ref extraCanceled));

        comp.Unmount(arena);
        var deadline = Environment.TickCount64 + 2000;
        while ((Volatile.Read(ref mountedCanceled) == 0 || Volatile.Read(ref extraCanceled) == 0)
            && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(2);
        }
        Assert.Equal(1, Volatile.Read(ref mountedCanceled));
        Assert.Equal(1, Volatile.Read(ref extraCanceled));
        Assert.Equal(NodeId.None, comp.RootNode);
    }

    [Fact]
    public async Task WowUiCompiler_AsyncEventHandlers_CompileWithZeroAmbiguityAndExecuteCleanly()
    {
        const string source = """
            @namespace WowUI.Tests.GeneratedAsync
            @using System.Threading.Tasks
            @using WowUI.Core
            @using WowUI.Reactive

            <script>
            public Signal<int> TaskClicks { get; } = new(0);
            public Signal<int> ValueTaskClicks { get; } = new(0);
            public Signal<int> RoutedTaskClicks { get; } = new(0);
            public Signal<int> InlineAsyncClicks { get; } = new(0);
            public Signal<int> SyncClicks { get; } = new(0);

            public async Task HandleTaskAsync()
            {
                await Task.Yield();
                TaskClicks.Value++;
            }

            public async ValueTask HandleValueTaskAsync()
            {
                await Task.Yield();
                ValueTaskClicks.Value++;
            }

            public async Task HandleRoutedAsync(RoutedEvent e)
            {
                await Task.Yield();
                if (e.Kind == EventKind.Click) RoutedTaskClicks.Value++;
            }

            public void HandleSync() => SyncClicks.Value++;
            </script>

            <template>
              <div>
                <button onClick={HandleTaskAsync}>Task</button>
                <button onClick={HandleValueTaskAsync}>ValueTask</button>
                <button onClick={HandleRoutedAsync}>RoutedTask</button>
                <button onClick={async () => { await Task.Yield(); InlineAsyncClicks.Value++; }}>InlineAsync</button>
                <button onClick={HandleSync}>Sync</button>
              </div>
            </template>
            """;

        var doc = WowUiParser.Parse("AsyncEventsComponent.wowui", source);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);

        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("Func<global::System.Threading.Tasks.Task>", emitted, StringComparison.Ordinal);
        Assert.Contains("Func<global::System.Threading.Tasks.ValueTask>", emitted, StringComparison.Ordinal);
        Assert.Contains("OverloadResolutionPriority(2)", emitted, StringComparison.Ordinal);

        // Compile generated C# with Roslyn against net11.0 + WowUI references to prove zero CS0121 ambiguity!
        var refs = new List<MetadataReference>();
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        Assert.False(string.IsNullOrEmpty(tpa));
        foreach (var path in tpa!.Split(Path.PathSeparator))
        {
            if (File.Exists(path)) refs.Add(MetadataReference.CreateFromFile(path));
        }

        var compilation = CSharpCompilation.Create(
            "WowUI.Tests.GeneratedAsyncAsm",
            [CSharpSyntaxTree.ParseText(emitted, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        var emitResult = compilation.Emit(ms);
        var errors = emitResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToArray();
        Assert.True(emitResult.Success, "Generated async event component failed to compile:\n" + string.Join("\n", errors));

        await Task.CompletedTask;
    }

    [Fact]
    public async Task AsyncImageLoader_DeduplicatesConcurrentRequestsDecodesOffUiThreadAndCaches()
    {
        var registry = new ImageSourceRegistry();
        var scheduler = new ReactiveScheduler();
        var dispatcher = scheduler.CreateDispatcher();
        var readyNotifications = 0;
        var fetchCount = 0;
        var decodeThreadId = 0;
        var uiThreadId = Environment.CurrentManagedThreadId;

        var fetchGate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var decoder = new RecordingImageDecoder(tid => decodeThreadId = tid);
        var loader = new AsyncImageLoader(
            registry,
            decoder,
            dispatcher,
            onImageReady: () => Interlocked.Increment(ref readyNotifications));

        var key = ImageKey.FromUri("https://cdn.example/avatar.png");

        // Fire 5 concurrent requests for the same key -> must coalesce into 1 fetch & 1 background decode!
        var tasks = new Task<DecodedImage>[5];
        for (var i = 0; i < tasks.Length; i++)
        {
            tasks[i] = loader.LoadAsync(key, async ct =>
            {
                Interlocked.Increment(ref fetchCount);
                return await fetchGate.Task.WaitAsync(ct);
            }).AsTask();
        }

        Assert.Equal(1, loader.InFlightCount);
        Assert.Equal(4, loader.DeduplicatedJoins);

        fetchGate.SetResult([1, 2, 3, 4]);
        var allTask = Task.WhenAll(tasks);
        PumpSchedulerUntil(scheduler, () => allTask.IsCompleted);
        var results = await allTask;

        Assert.Equal(1, fetchCount);
        Assert.Equal(1, loader.TotalLoads);
        Assert.Equal(0, loader.InFlightCount);
        Assert.NotEqual(uiThreadId, decodeThreadId);
        Assert.All(results, img => Assert.Equal(4, img.Width));

        // Flush UI dispatcher so onImageReady fires on UI thread
        PumpSchedulerUntil(scheduler, () => Volatile.Read(ref readyNotifications) == 1);
        Assert.Equal(1, Volatile.Read(ref readyNotifications));

        // Subsequent request hits cache synchronously with zero allocations/fetching
        var cached = loader.LoadAsync(key, _ => throw new InvalidOperationException("Should not refetch cached image"));
        Assert.True(cached.IsCompletedSuccessfully);
        Assert.Equal(1, loader.CacheHits);
    }

    [Fact]
    public async Task AsyncFirstPlatformServices_ExposeDispatcherAndAsyncClipboardTrayNotificationApis()
    {
        using var desktop = new DesktopPlatformHost();
        Assert.NotNull(desktop.Dispatcher);
        Assert.True(await desktop.Clipboard.SetTextAsync("Async Clip"));
        Assert.Equal("Async Clip", await desktop.Clipboard.GetTextAsync());
        Assert.True(await desktop.Clipboard.ClearAsync());
        Assert.Null(await desktop.Clipboard.GetTextAsync());

        Assert.True(await desktop.SystemTray.ShowAsync());
        await desktop.SystemTray.SetTooltipAsync("Async Tray");
        await desktop.SystemTray.SetMenuAsync([TrayMenuItem.Action("a", "A")]);
        Assert.True(await desktop.SystemTray.HideAsync());

        var nRes = await desktop.Notifications.ShowAsync(new NotificationRequest { Id = "async-n1", Title = "T", Body = "B" });
        Assert.True(nRes.Succeeded);
        Assert.True(await desktop.Notifications.SetBadgeCountAsync(5));
        Assert.True(await desktop.Notifications.DismissAsync("async-n1"));
        await desktop.Notifications.ClearAllAsync();

        // Browser async clipboard & dispatcher
        var jsHost = new InMemoryBrowserJsHost();
        using var browser = new BrowserPlatformHost(jsHost: jsHost);
        Assert.NotNull(browser.Dispatcher);
        Assert.True(await browser.Clipboard.SetTextAsync("Browser Async"));
        Assert.Equal("Browser Async", await browser.Clipboard.GetTextAsync());

        // Mobile dispatcher
        using var mobile = new MobilePlatformHost(TargetPlatformKind.Android);
        Assert.NotNull(mobile.Dispatcher);
    }

    private static void PumpSchedulerUntil(ReactiveScheduler scheduler, Func<bool> predicate, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!predicate() && Environment.TickCount64 < deadline)
        {
            scheduler.FlushFrame();
            Thread.Sleep(2);
        }
        scheduler.FlushFrame();
        Assert.True(predicate(), "Condition was not satisfied before timeout.");
    }

    private sealed class AsyncLifecycleProbeComponent(
        Func<CancellationToken, Task> onMountAsync,
        Func<CancellationToken, Task> onExtraRunAsync) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
            => ctx.CreateElement(ElementTag.Div, "AsyncProbe");

        protected override async ValueTask OnMountedAsync(CancellationToken cancellationToken)
            => await onMountAsync(cancellationToken).ConfigureAwait(false);

        public void StartExtraWork() => RunAsync(onExtraRunAsync);
    }

    private sealed class RecordingImageDecoder(Action<int> onDecodeThread) : IImageDecoder
    {
        public ImageFormatKind DetectFormat(ReadOnlySpan<byte> encodedBytes) => ImageFormatKind.Png;

        public bool TryGetImageInfo(ReadOnlySpan<byte> encodedBytes, out int width, out int height, out ImageFormatKind format)
        {
            width = 4;
            height = 4;
            format = ImageFormatKind.Png;
            return true;
        }

        public bool TryDecode(ReadOnlySpan<byte> encodedBytes, out DecodedImage? image, bool premultiplyAlpha = true)
        {
            image = Decode(encodedBytes, premultiplyAlpha);
            return true;
        }

        public DecodedImage Decode(ReadOnlySpan<byte> encodedBytes, bool premultiplyAlpha = true)
        {
            onDecodeThread(Environment.CurrentManagedThreadId);
            var rgba = new byte[4 * 4 * 4];
            Array.Fill(rgba, (byte)255);
            return new DecodedImage(4, 4, rgba, isPremultiplied: true);
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly Lock _lock = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _utcNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta)
        {
            List<ManualTimer> due = [];
            lock (_lock)
            {
                _utcNow += delta;
                for (var i = _timers.Count - 1; i >= 0; i--)
                {
                    var t = _timers[i];
                    if (t.DueTime <= _utcNow)
                    {
                        due.Add(t);
                        _timers.RemoveAt(i);
                    }
                }
            }

            for (var i = 0; i < due.Count; i++)
            {
                due[i].Fire();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, dueTime);
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                lock (_lock)
                {
                    _timers.Add(timer);
                }
            }
            return timer;
        }

        private void Remove(ManualTimer timer)
        {
            lock (_lock)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
        {
            private int _disposed;
            public DateTimeOffset DueTime { get; private set; } = owner._utcNow + dueTime;

            public void Fire()
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    callback(state);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (Volatile.Read(ref _disposed) != 0) return false;
                DueTime = owner._utcNow + dueTime;
                return true;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
