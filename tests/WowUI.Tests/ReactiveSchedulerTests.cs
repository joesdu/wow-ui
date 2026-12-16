using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Mvvm;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Reactive.Rx;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M1-02 (TD-02) and M1-01 addendum:
/// per-app/per-window scheduler instances, Batch(), thread affinity + PostToFrame marshalling,
/// and cross-scheduler dependency read guard.
/// </summary>
public sealed class ReactiveSchedulerTests
{
    private static Exception? RunOnBackgroundThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.Start();
        thread.Join();
        return captured;
    }

    private static string? FindTextByClass(NodeArena arena, NodeId node, string className)
    {
        var targetAtom = WowUI.Style.CssAtomRegistry.Intern(className);
        if (arena.GetClassAtoms(node).Contains(targetAtom))
        {
            return arena.GetText(node);
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindTextByClass(arena, child, className);
            if (found is not null) return found;
            child = arena.GetTopology(child).NextSibling;
        }

        return null;
    }

    private static void ThrowTestException() => throw new InvalidOperationException("unwind");

    [Fact]
    public void OwnerThreadId_And_CheckAccess_ReflectOwningThread()
    {
        var scheduler = new ReactiveScheduler();
        Assert.Equal(Environment.CurrentManagedThreadId, scheduler.OwnerThreadId);
        Assert.True(scheduler.CheckAccess());
        scheduler.VerifyAccess();

        bool? backgroundCheck = null;
        var verifyEx = RunOnBackgroundThread(() =>
        {
            backgroundCheck = scheduler.CheckAccess();
            scheduler.VerifyAccess();
        });

        Assert.False(backgroundCheck);
        Assert.IsType<InvalidOperationException>(verifyEx);
    }

    [Fact]
    public void CurrentScheduler_IsNotSharedGlobalSingletonAcrossThreads()
    {
        var mainCurrent = ReactiveScheduler.Current;
        ReactiveScheduler? workerCurrent = null;
        var workerThreadId = -1;

        var ex = RunOnBackgroundThread(() =>
        {
            workerThreadId = Environment.CurrentManagedThreadId;
            workerCurrent = ReactiveScheduler.Current;
        });

        Assert.Null(ex);
        Assert.NotNull(workerCurrent);
        Assert.NotSame(mainCurrent, workerCurrent);
        Assert.Equal(Environment.CurrentManagedThreadId, mainCurrent.OwnerThreadId);
        Assert.Equal(workerThreadId, workerCurrent!.OwnerThreadId);
    }

    [Fact]
    public void EnterScope_BindsAmbientCurrent_SupportsNesting_AndRestoresOnDisposeOrThrow()
    {
        var original = ReactiveScheduler.Current;
        var outer = new ReactiveScheduler();
        var inner = new ReactiveScheduler();

        using (var outerScope = outer.EnterScope())
        {
            Assert.Same(outer, ReactiveScheduler.Current);
            var sOuter = new Signal<int>(1);
            Assert.Same(outer, sOuter.Scheduler);

            using (inner.EnterScope())
            {
                Assert.Same(inner, ReactiveScheduler.Current);
                var sInner = new Signal<int>(2);
                Assert.Same(inner, sInner.Scheduler);
            }

            Assert.Same(outer, ReactiveScheduler.Current);

            Assert.Throws<InvalidOperationException>(() =>
            {
                using (inner.EnterScope())
                {
                    Assert.Same(inner, ReactiveScheduler.Current);
                    ThrowTestException();
                }
            });

            Assert.Same(outer, ReactiveScheduler.Current);

            // Idempotent dispose on manual call + using end
            outerScope.Dispose();
            Assert.Same(original, ReactiveScheduler.Current);
        }

        Assert.Same(original, ReactiveScheduler.Current);
    }

    [Fact]
    public void EnterScope_FromNonOwnerThread_ThrowsInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();

        var ex = RunOnBackgroundThread(() =>
        {
            using var scope = scheduler.EnterScope();
        });

        Assert.IsType<InvalidOperationException>(ex);
    }

    [Fact]
    public void TwoWindowSchedulers_IsolateCompiledWowUiComponents()
    {
        var scheduler1 = new ReactiveScheduler();
        var scheduler2 = new ReactiveScheduler();
        var arena1 = new NodeArena();
        var arena2 = new NodeArena();
        var root1 = arena1.CreateNode(ElementTag.Root, "Root1");
        var root2 = arena2.CreateNode(ElementTag.Root, "Root2");

        CounterCard card1;
        using (scheduler1.EnterScope())
        {
            card1 = new CounterCard { Heading = "Window 1" };
            card1.Mount(arena1, root1);
        }

        CounterCard card2;
        using (scheduler2.EnterScope())
        {
            card2 = new CounterCard { Heading = "Window 2" };
            card2.Mount(arena2, root2);
        }

        using (card1)
        using (card2)
        {
            Assert.Same(scheduler1, card1.ClickCount.Scheduler);
            Assert.Same(scheduler2, card2.ClickCount.Scheduler);
            Assert.True(scheduler1.ActiveEffectsCount > 0);
            Assert.Equal(scheduler1.ActiveEffectsCount, scheduler2.ActiveEffectsCount);

            card1.Increment();
            card2.Increment();

            // Flushing window 1 updates only window 1's counter text.
            scheduler1.FlushFrame();
            Assert.Equal("1", FindTextByClass(arena1, root1, "counter"));
            Assert.Equal("0", FindTextByClass(arena2, root2, "counter"));

            // Flushing window 2 updates window 2's counter text.
            scheduler2.FlushFrame();
            Assert.Equal("1", FindTextByClass(arena2, root2, "counter"));
        }

        Assert.Equal(0, scheduler1.ActiveEffectsCount);
        Assert.Equal(0, scheduler2.ActiveEffectsCount);
    }

    [Fact]
    public void Batch_MultipleWritesTriggerEffectOnlyOnceOnFlush()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(1, scheduler);
        var b = new Signal<int>(10, scheduler);
        var c = new Signal<int>(100, scheduler);
        var runs = 0;
        var snapshots = new List<int>();

        using var effect = new ReactiveEffect(() =>
        {
            runs++;
            snapshots.Add(a.Value + b.Value + c.Value);
        }, scheduler);

        Assert.Equal(1, runs);
        Assert.Equal(0, scheduler.TotalNotifications);

        scheduler.Batch(() =>
        {
            Assert.True(scheduler.IsBatching);
            a.Value = 2;
            a.Value = 3;
            b.Value = 20;
            b.Value = 30;
            c.Value = 200;
            c.Value = 300;
            Assert.Equal(1, runs);
        });

        Assert.False(scheduler.IsBatching);
        // Effect was coalesced into a single notification on batch commit, and has not run until FlushFrame.
        Assert.Equal(1, scheduler.TotalNotifications);
        Assert.Equal(1, runs);

        scheduler.FlushFrame();

        Assert.Equal(2, runs);
        Assert.Equal([111, 333], snapshots);
    }

    [Fact]
    public void Batch_NestedBatches_DeferFlushUntilOutermostBatchExits()
    {
        var scheduler = new ReactiveScheduler();
        var first = new Signal<string>("A", scheduler);
        var last = new Signal<string>("B", scheduler);
        var seen = new List<string>();

        using var effect = new ReactiveEffect(() => seen.Add($"{first.Value}-{last.Value}"), scheduler);
        Assert.Equal(["A-B"], seen);

        scheduler.Batch(() =>
        {
            first.Value = "X";
            scheduler.Batch(() =>
            {
                // A FlushFrame requested inside a nested batch must not expose torn state ("X-B").
                Assert.Equal(0, scheduler.FlushFrame());
                Assert.Single(seen);
                last.Value = "Y";
            });

            // Still inside outer batch: deferred flush must still wait for outer batch exit.
            Assert.True(scheduler.IsBatching);
            Assert.Single(seen);
            last.Value = "Z";
        });

        Assert.False(scheduler.IsBatching);
        // Deferred FlushFrame executed once on outermost batch exit with complete state ("X-Z").
        Assert.Equal(["A-B", "X-Z"], seen);
    }

    [Fact]
    public void Batch_GenericOverload_ReturnsResultAndComputedSeesLatestWrites()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(2, scheduler);
        var b = new Signal<int>(3, scheduler);
        using var sum = new Computed<int>(() => a.Value + b.Value, scheduler);
        var observed = new List<int>();
        using var effect = new ReactiveEffect(() => observed.Add(sum.Value), scheduler);

        var result = scheduler.Batch(() =>
        {
            a.Value = 10;
            Assert.Equal(13, sum.Value);
            b.Value = 20;
            return sum.Value;
        });

        Assert.Equal(30, result);
        Assert.Equal([5], observed);

        scheduler.FlushFrame();
        Assert.Equal([5, 30], observed);
    }

    [Fact]
    public void Batch_WhenActionThrows_RestoresBatchStateAndDoesNotMaskException()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(0, scheduler);
        var seen = new List<int>();
        using var effect = new ReactiveEffect(() => seen.Add(a.Value), scheduler);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            scheduler.Batch(() =>
            {
                a.Value = 5;
                scheduler.FlushFrame(); // deferred, must not throw/run during unwind
                throw new InvalidOperationException("batch failed");
            }));

        Assert.Equal("batch failed", ex.Message);
        Assert.False(scheduler.IsBatching);
        Assert.Equal([0], seen);

        // Mutations made before the exception remain scheduled for the next normal FlushFrame.
        scheduler.FlushFrame();
        Assert.Equal([0, 5], seen);
    }

    [Fact]
    public void Batch_InnerExceptionCaughtByOuterBatch_StillCommitsAtomically()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(1, scheduler);
        var b = new Signal<int>(2, scheduler);
        var runs = 0;
        var total = 0;
        using var effect = new ReactiveEffect(() => { runs++; total = a.Value + b.Value; }, scheduler);

        scheduler.Batch(() =>
        {
            a.Value = 10;
            try
            {
                scheduler.Batch(() =>
                {
                    b.Value = 20;
                    throw new InvalidOperationException("inner");
                });
            }
            catch (InvalidOperationException)
            {
                // Handled by outer batch
            }
            Assert.True(scheduler.IsBatching);
            b.Value = 30;
        });

        Assert.False(scheduler.IsBatching);
        Assert.Equal(1, runs);
        scheduler.FlushFrame();
        Assert.Equal(2, runs);
        Assert.Equal(40, total);
    }

    [Fact]
    public void Batch_InsidePostToFrameAction_CoalescesWithinSingleFlush()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(1, scheduler);
        var b = new Signal<int>(2, scheduler);
        var seen = new List<int>();
        using var effect = new ReactiveEffect(() => seen.Add(a.Value + b.Value), scheduler);

        var ex = RunOnBackgroundThread(() =>
            scheduler.PostToFrame(() =>
                scheduler.Batch(() =>
                {
                    a.Value = 10;
                    b.Value = 20;
                })));

        Assert.Null(ex);
        scheduler.FlushFrame();
        Assert.Equal([3, 30], seen);
    }

    [Fact]
    public void DirectWriteFromNonOwnerThread_ThrowsInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<int>(0, scheduler);

        var ex = RunOnBackgroundThread(() => signal.Value = 42);

        Assert.IsType<InvalidOperationException>(ex);
        Assert.Equal(0, signal.Peek());
    }

    [Fact]
    public void DirectSameValueWriteFromNonOwnerThread_StillThrowsInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<int>(7, scheduler);

        var ex = RunOnBackgroundThread(() => signal.Value = 7);

        Assert.IsType<InvalidOperationException>(ex);
    }

    [Fact]
    public void SchedulerAndObserverMutationsFromNonOwnerThread_ThrowInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<int>(1, scheduler);
        using var computed = new Computed<int>(() => signal.Value * 2, scheduler);
        using var effect = new ReactiveEffect(() => _ = signal.Value, scheduler);

        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => scheduler.FlushFrame()));
        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => scheduler.Batch(() => { })));
        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => scheduler.EnqueueObserver(effect)));
        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => _ = new ReactiveEffect(() => { }, scheduler)));
        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => effect.Dispose()));
        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => _ = computed.Value));
        Assert.IsType<InvalidOperationException>(RunOnBackgroundThread(() => computed.Dispose()));
    }

    [Fact]
    public void CrossThreadWriteViaPostToFrame_SucceedsAndFlushesOnOwnerThread()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<int>(0, scheduler);
        var observed = new List<int>();
        var effectThreadId = -1;
        using var effect = new ReactiveEffect(() =>
        {
            effectThreadId = Environment.CurrentManagedThreadId;
            observed.Add(signal.Value);
        }, scheduler);

        var ex = RunOnBackgroundThread(() => scheduler.PostToFrame(() => signal.Value = 99));
        Assert.Null(ex);

        Assert.Equal([0], observed);
        Assert.Equal(0, signal.Peek());

        var processed = scheduler.FlushFrame();

        Assert.True(processed >= 2);
        Assert.Equal(99, signal.Peek());
        Assert.Equal([0, 99], observed);
        Assert.Equal(scheduler.OwnerThreadId, effectThreadId);
    }

    [Fact]
    public void ConcurrentPostToFrameFromMultipleThreads_DeliversAllUpdatesOnOwnerThread()
    {
        var scheduler = new ReactiveScheduler();
        var counter = new Signal<int>(0, scheduler);
        var effectRuns = 0;
        var lastSeen = 0;
        using var effect = new ReactiveEffect(() =>
        {
            effectRuns++;
            lastSeen = counter.Value;
        }, scheduler);

        const int threadCount = 8;
        const int postsPerThread = 500;
        using var startGate = new ManualResetEventSlim(false);
        var threads = new Thread[threadCount];

        for (var t = 0; t < threadCount; t++)
        {
            threads[t] = new Thread(() =>
            {
                startGate.Wait();
                for (var i = 0; i < postsPerThread; i++)
                {
                    scheduler.PostToFrame(() => counter.Value++);
                }
            })
            {
                IsBackground = true
            };
            threads[t].Start();
        }

        startGate.Set();
        foreach (var thread in threads)
        {
            thread.Join();
        }

        scheduler.FlushFrame();

        Assert.Equal(threadCount * postsPerThread, counter.Peek());
        Assert.Equal(threadCount * postsPerThread, lastSeen);
        // All 4,000 posted increments flushed into a single effect run for the frame.
        Assert.Equal(2, effectRuns);
    }

    [Fact]
    public void UntrackedReadFromBackgroundThread_IsSafeForDiagnostics()
    {
        var scheduler = new ReactiveScheduler();
        var signal = new Signal<string>("Light", scheduler);
        string? readValue = null;

        var ex = RunOnBackgroundThread(() => readValue = signal.Value);

        Assert.Null(ex);
        Assert.Equal("Light", readValue);
    }

    [Fact]
    public void CrossSchedulerSignalRead_InsideEffect_ThrowsInvalidOperationException()
    {
        var schedulerA = new ReactiveScheduler();
        var schedulerB = new ReactiveScheduler();
        var signalA = new Signal<int>(1, schedulerA);
        var signalB = new Signal<int>(2, schedulerB);

        Assert.Throws<InvalidOperationException>(() =>
            new ReactiveEffect(() => _ = signalB.Value + signalA.Value, schedulerB));

        Assert.Equal(0, signalA.SubscriberCount);
        Assert.Equal(0, signalB.SubscriberCount);
        Assert.Equal(0, schedulerB.ActiveEffectsCount);

        // Tracking context was cleanly restored after the exception.
        var seen = 0;
        using var validEffect = new ReactiveEffect(() => seen = signalB.Value, schedulerB);
        Assert.Equal(2, seen);
        Assert.Equal(1, signalB.SubscriberCount);
    }

    [Fact]
    public void CrossSchedulerComputedRead_InsideEffect_ThrowsBeforeRecomputingForeignComputed()
    {
        var schedulerA = new ReactiveScheduler();
        var schedulerB = new ReactiveScheduler();
        var signalA = new Signal<int>(2, schedulerA);
        var foreignComputations = 0;
        using var computedA = new Computed<int>(() =>
        {
            foreignComputations++;
            return signalA.Value * 3;
        }, schedulerA);

        Assert.Throws<InvalidOperationException>(() =>
            new ReactiveEffect(() => _ = computedA.Value, schedulerB));

        Assert.Equal(0, foreignComputations);
        Assert.Equal(0, computedA.SubscriberCount);
        Assert.Equal(0, schedulerB.ActiveEffectsCount);
    }

    [Fact]
    public void CrossSchedulerSignalRead_InsideComputed_ThrowsInvalidOperationException()
    {
        var schedulerA = new ReactiveScheduler();
        var schedulerB = new ReactiveScheduler();
        var signalA = new Signal<int>(5, schedulerA);
        using var computedB = new Computed<int>(() => signalA.Value + 1, schedulerB);

        Assert.Throws<InvalidOperationException>(() => _ = computedB.Value);
        Assert.Equal(0, signalA.SubscriberCount);
    }

    [Fact]
    public void CrossSchedulerPeek_InsideEffect_IsAllowedWithoutTracking()
    {
        var schedulerA = new ReactiveScheduler();
        var schedulerB = new ReactiveScheduler();
        var signalA = new Signal<int>(10, schedulerA);
        var otherSignalA = new Signal<int>(5, schedulerA);
        using var computedA = new Computed<int>(() => otherSignalA.Value * 2, schedulerA);
        var seen = 0;

        using var effectB = new ReactiveEffect(() => seen = signalA.Peek() + computedA.Peek(), schedulerB);

        Assert.Equal(20, seen);
        Assert.Equal(0, signalA.SubscriberCount);
        Assert.Equal(0, computedA.SubscriberCount);
        Assert.Equal(0, effectB.DependencyCount);
    }

    [Fact]
    public void DefaultSchedulerScope_DisposeDoesNotClearAmbientCurrent()
    {
        var current = ReactiveScheduler.Current;
        var defaultScope = default(ReactiveSchedulerScope);
        defaultScope.Dispose();

        Assert.Same(current, ReactiveScheduler.Current);
    }

    [Fact]
    public void CrossThreadR3RxAndMvvmUpdates_MarshalSafelyViaPostToFrame()
    {
        var scheduler = new ReactiveScheduler();
        var disposables = new DisposableBag();

        using var r3Subject = new R3.Subject<string>();
        var r3Sig = r3Subject.ToSignal("init", ref disposables, scheduler);

        using var rxSubject = new System.Reactive.Subjects.Subject<int>();
        var rxSig = rxSubject.ToSignal(0, ref disposables, scheduler);

        var vm = new TestViewModel();
        var appliedLabel = "";
        disposables.Add(CompiledBinding.BindProperty(vm, nameof(vm.Label), static x => x.Label, v => appliedLabel = v, scheduler));

        var ex = RunOnBackgroundThread(() =>
        {
            r3Subject.OnNext("from-bg-r3");
            rxSubject.OnNext(77);
            vm.Label = "from-bg-vm";
        });

        Assert.Null(ex);
        Assert.Equal("init", r3Sig.Value);
        Assert.Equal(0, rxSig.Value);
        Assert.Equal("initial", appliedLabel);

        scheduler.FlushFrame();

        Assert.Equal("from-bg-r3", r3Sig.Value);
        Assert.Equal(77, rxSig.Value);
        Assert.Equal("from-bg-vm", appliedLabel);

        disposables.Dispose();
    }

    private sealed class TestViewModel : ObservableObject
    {
        private string _label = "initial";
        public string Label
        {
            get => _label;
            set => SetProperty(ref _label, value);
        }
    }
}
