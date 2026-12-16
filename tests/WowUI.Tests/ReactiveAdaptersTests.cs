using System.Reactive.Linq;
using R3;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Reactive.R3;
using WowUI.Reactive.Rx;
using Xunit;
using DisposableBag = WowUI.Core.DisposableBag;
using RxLinq = System.Reactive.Linq.Observable;

namespace WowUI.Tests;

/// <summary>
/// Deterministic acceptance tests for M1-06 (R3 and Rx.NET adapter layer hardening):
/// per-window ReactiveScheduler scoping, controllable TimeProvider/FrameProvider Throttle &amp; Debounce,
/// cross-thread PostToFrame marshalling, and automatic unmount unsubscription with zero leaks.
/// </summary>
public sealed class ReactiveAdaptersTests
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

    [Fact]
    public void R3_Debounce_WithFakeTimeProvider_EmitsOnlyAfterQuietWindow()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var disposables = new DisposableBag();
        using var subject = new R3.Subject<string>();

        var sig = subject
            .Debounce(TimeSpan.FromMilliseconds(100), fakeTime)
            .ToSignal("init", ref disposables, scheduler);

        var observed = new List<string>();
        using var effect = new ReactiveEffect(() => observed.Add(sig.Value), scheduler);

        subject.OnNext("a");
        fakeTime.Advance(TimeSpan.FromMilliseconds(60));
        subject.OnNext("ab");
        fakeTime.Advance(TimeSpan.FromMilliseconds(60));
        subject.OnNext("abc");

        // Quiet window kept resetting; nothing emitted yet.
        scheduler.FlushFrame();
        Assert.Equal(["init"], observed);

        fakeTime.Advance(TimeSpan.FromMilliseconds(99));
        scheduler.FlushFrame();
        Assert.Equal(["init"], observed);

        fakeTime.Advance(TimeSpan.FromMilliseconds(1));
        scheduler.FlushFrame();
        Assert.Equal(["init", "abc"], observed);

        disposables.Dispose();
        Assert.Equal(0, fakeTime.ActiveTimerCount);
    }

    [Fact]
    public void R3_ThrottleFirst_WithFakeTimeProvider_EmitsLeadingAndSuppressesWithinWindow()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var disposables = new DisposableBag();
        using var subject = new R3.Subject<int>();

        var sig = subject
            .ThrottleFirst(TimeSpan.FromMilliseconds(100), fakeTime)
            .ToSignal(0, ref disposables, scheduler);

        var observed = new List<int>();
        using var effect = new ReactiveEffect(() => observed.Add(sig.Value), scheduler);

        subject.OnNext(1);
        scheduler.FlushFrame();
        Assert.Equal([0, 1], observed);

        // Emissions within 100ms window are suppressed.
        fakeTime.Advance(TimeSpan.FromMilliseconds(40));
        subject.OnNext(2);
        fakeTime.Advance(TimeSpan.FromMilliseconds(59));
        subject.OnNext(3);
        scheduler.FlushFrame();
        Assert.Equal([0, 1], observed);

        // Once the window elapses, the next emission passes through immediately.
        fakeTime.Advance(TimeSpan.FromMilliseconds(1));
        subject.OnNext(4);
        scheduler.FlushFrame();
        Assert.Equal([0, 1, 4], observed);

        disposables.Dispose();
        Assert.Equal(0, fakeTime.ActiveTimerCount);
    }

    [Fact]
    public void R3_ThrottleLast_WithFakeTimeProvider_EmitsLatestAtWindowEnd()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var disposables = new DisposableBag();
        using var subject = new R3.Subject<int>();

        var sig = subject
            .ThrottleLast(TimeSpan.FromMilliseconds(100), fakeTime)
            .ToSignal(0, ref disposables, scheduler);

        var observed = new List<int>();
        using var effect = new ReactiveEffect(() => observed.Add(sig.Value), scheduler);

        subject.OnNext(10);
        fakeTime.Advance(TimeSpan.FromMilliseconds(50));
        subject.OnNext(20);
        scheduler.FlushFrame();
        Assert.Equal([0], observed);

        fakeTime.Advance(TimeSpan.FromMilliseconds(50));
        scheduler.FlushFrame();
        Assert.Equal([0, 20], observed);

        disposables.Dispose();
        Assert.Equal(0, fakeTime.ActiveTimerCount);
    }

    [Fact]
    public void R3FrameProvider_ExecutesWorkItemsInFifoOrder_AndDefersReentrantRegistrationsToNextFrame()
    {
        var scheduler = new ReactiveScheduler();
        var provider = new WowUiR3FrameProvider(scheduler);
        var order = new List<string>();

        provider.Register(new DelegateWorkItem(frame =>
        {
            order.Add($"first:{frame}");
            // Registering during frame 1 must execute on frame 2, never during frame 1.
            provider.Register(new DelegateWorkItem(nextFrame =>
            {
                order.Add($"nested:{nextFrame}");
                return false;
            }));
            return false;
        }));

        provider.Register(new DelegateWorkItem(frame =>
        {
            order.Add($"second:{frame}");
            return false;
        }));

        Assert.Equal(2, provider.ActiveWorkItemCount);

        provider.AdvanceFrame();
        Assert.Equal(1, provider.GetFrameCount());
        Assert.Equal(["first:1", "second:1"], order);
        Assert.Equal(1, provider.ActiveWorkItemCount);

        provider.AdvanceFrame();
        Assert.Equal(2, provider.GetFrameCount());
        Assert.Equal(["first:1", "second:1", "nested:2"], order);
        Assert.Equal(0, provider.ActiveWorkItemCount);
    }

    [Fact]
    public void R3FrameProvider_DebounceFrame_And_ThrottleFirstFrame_StepDeterministically()
    {
        var scheduler = new ReactiveScheduler();
        var frameProvider = new WowUiR3FrameProvider(scheduler);
        var disposables = new DisposableBag();

        using var debounceSrc = new R3.Subject<string>();
        var debounced = debounceSrc
            .DebounceFrame(3, frameProvider)
            .ToSignal("init", ref disposables, scheduler);

        using var throttleSrc = new R3.Subject<int>();
        var throttled = throttleSrc
            .ThrottleFirstFrame(3, frameProvider)
            .ToSignal(0, ref disposables, scheduler);

        debounceSrc.OnNext("v1");
        frameProvider.AdvanceFrames(2);
        scheduler.FlushFrame();
        Assert.Equal("init", debounced.Value);

        // Reset debounce window before 3rd frame elapses.
        debounceSrc.OnNext("v2");
        frameProvider.AdvanceFrames(2);
        scheduler.FlushFrame();
        Assert.Equal("init", debounced.Value);

        frameProvider.AdvanceFrame();
        scheduler.FlushFrame();
        Assert.Equal("v2", debounced.Value);

        // ThrottleFirstFrame emits immediately, then ignores emissions until 3 frames pass.
        throttleSrc.OnNext(1);
        scheduler.FlushFrame();
        Assert.Equal(1, throttled.Value);

        throttleSrc.OnNext(2);
        frameProvider.AdvanceFrames(2);
        throttleSrc.OnNext(3);
        scheduler.FlushFrame();
        Assert.Equal(1, throttled.Value);

        frameProvider.AdvanceFrame();
        throttleSrc.OnNext(4);
        scheduler.FlushFrame();
        Assert.Equal(4, throttled.Value);

        disposables.Dispose();
        frameProvider.AdvanceFrame();
        Assert.Equal(0, frameProvider.ActiveWorkItemCount);
    }

    [Fact]
    public void R3FrameProvider_RespectsPerWindowSchedulerScope_AndEnforcesOwnerThread()
    {
        var windowScheduler = new ReactiveScheduler();
        WowUiR3FrameProvider provider;
        using (windowScheduler.EnterScope())
        {
            provider = new WowUiR3FrameProvider();
        }

        Assert.Same(windowScheduler, provider.Scheduler);

        ReactiveScheduler? seenAmbient = null;
        provider.Register(new DelegateWorkItem(_ =>
        {
            seenAmbient = ReactiveScheduler.Current;
            return false;
        }));

        // Advancing from a non-owner thread must fail thread affinity.
        var wrongThreadEx = RunOnBackgroundThread(() => provider.AdvanceFrame());
        Assert.IsType<InvalidOperationException>(wrongThreadEx);

        // Advancing on owner thread runs callbacks inside the window scheduler's ambient scope.
        provider.AdvanceFrame();
        Assert.Same(windowScheduler, seenAmbient);
    }

    [Fact]
    public void R3FrameProvider_ConcurrentCrossThreadRegister_ExecutesAllItemsOnOwnerThread()
    {
        var scheduler = new ReactiveScheduler();
        var provider = new WowUiR3FrameProvider(scheduler);
        const int threadsCount = 8;
        const int itemsPerThread = 100;
        var executed = 0;
        var allOnOwnerThread = true;

        using var startGate = new ManualResetEventSlim(false);
        var threads = new Thread[threadsCount];
        for (var t = 0; t < threadsCount; t++)
        {
            threads[t] = new Thread(() =>
            {
                startGate.Wait();
                for (var i = 0; i < itemsPerThread; i++)
                {
                    provider.Register(new DelegateWorkItem(_ =>
                    {
                        if (Environment.CurrentManagedThreadId != scheduler.OwnerThreadId)
                        {
                            allOnOwnerThread = false;
                        }
                        executed++;
                        return false;
                    }));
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

        Assert.Equal(threadsCount * itemsPerThread, provider.ActiveWorkItemCount);
        provider.AdvanceFrame();
        Assert.Equal(threadsCount * itemsPerThread, executed);
        Assert.True(allOnOwnerThread);
        Assert.Equal(0, provider.ActiveWorkItemCount);
    }

    [Fact]
    public void Rx_ThrottleDebounce_WithFakeTimeProvider_EmitsAfterQuietWindowInSameFlush()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var rxScheduler = new WowUiRxFrameScheduler(scheduler, fakeTime);
        var disposables = new DisposableBag();
        using var subject = new System.Reactive.Subjects.Subject<string>();

        // In Rx.NET, Observable.Throttle is a trailing debounce operator.
        var sig = RxLinq.Throttle(subject, TimeSpan.FromMilliseconds(100), rxScheduler)
            .ToSignal("init", ref disposables, scheduler);

        var observed = new List<string>();
        using var effect = new ReactiveEffect(() => observed.Add(sig.Value), scheduler);

        subject.OnNext("x");
        fakeTime.Advance(TimeSpan.FromMilliseconds(50));
        subject.OnNext("xy");
        fakeTime.Advance(TimeSpan.FromMilliseconds(50));
        subject.OnNext("xyz");

        scheduler.FlushFrame();
        Assert.Equal(["init"], observed);

        fakeTime.Advance(TimeSpan.FromMilliseconds(99));
        scheduler.FlushFrame();
        Assert.Equal(["init"], observed);

        // Advancing the final 1ms triggers the timer; a single FlushFrame updates signal and effect immediately.
        fakeTime.Advance(TimeSpan.FromMilliseconds(1));
        scheduler.FlushFrame();
        Assert.Equal(["init", "xyz"], observed);
        Assert.Equal(0, fakeTime.ActiveTimerCount);

        disposables.Dispose();
    }

    [Fact]
    public void Rx_SampleThrottle_WithFakeTimeProvider_EmitsPeriodicSnapshotsAndCleansUpTimers()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var rxScheduler = new WowUiRxFrameScheduler(scheduler, fakeTime);
        var disposables = new DisposableBag();
        using var subject = new System.Reactive.Subjects.Subject<int>();

        var sig = RxLinq.Sample(subject, TimeSpan.FromMilliseconds(100), rxScheduler)
            .ToSignal(0, ref disposables, scheduler);

        var observed = new List<int>();
        using var effect = new ReactiveEffect(() => observed.Add(sig.Value), scheduler);

        subject.OnNext(1);
        subject.OnNext(2);
        subject.OnNext(3);
        scheduler.FlushFrame();
        Assert.Equal([0], observed);

        fakeTime.Advance(TimeSpan.FromMilliseconds(100));
        scheduler.FlushFrame();
        Assert.Equal([0, 3], observed);

        subject.OnNext(4);
        subject.OnNext(5);
        fakeTime.Advance(TimeSpan.FromMilliseconds(100));
        scheduler.FlushFrame();
        Assert.Equal([0, 3, 5], observed);

        disposables.Dispose();
        Assert.Equal(0, fakeTime.ActiveTimerCount);
    }

    [Fact]
    public void RxFrameScheduler_RespectsPerWindowSchedulerScope_AndCancelsDelayedTimersCleanly()
    {
        var windowScheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();

        WowUiRxFrameScheduler rxScheduler;
        using (windowScheduler.EnterScope())
        {
            rxScheduler = new WowUiRxFrameScheduler(timeProvider: fakeTime);
        }

        Assert.Same(windowScheduler, rxScheduler.ReactiveScheduler);
        Assert.Same(fakeTime, rxScheduler.TimeProvider);
        Assert.Equal(fakeTime.GetUtcNow(), rxScheduler.Now);

        ReactiveScheduler? ambientInImmediate = null;
        ReactiveScheduler? ambientInDelayed = null;
        var cancelledRan = false;

        using var immediateSub = rxScheduler.Schedule("imm", (_, _) =>
        {
            ambientInImmediate = ReactiveScheduler.Current;
            return System.Reactive.Disposables.Disposable.Empty;
        });

        using var delayedSub = rxScheduler.Schedule("del", TimeSpan.FromMilliseconds(50), (_, _) =>
        {
            ambientInDelayed = ReactiveScheduler.Current;
            return System.Reactive.Disposables.Disposable.Empty;
        });

        var cancelledSub = rxScheduler.Schedule("cancel", TimeSpan.FromMilliseconds(50), (_, _) =>
        {
            cancelledRan = true;
            return System.Reactive.Disposables.Disposable.Empty;
        });
        Assert.Equal(2, fakeTime.ActiveTimerCount);

        cancelledSub.Dispose();
        Assert.Equal(1, fakeTime.ActiveTimerCount);

        windowScheduler.FlushFrame();
        Assert.Same(windowScheduler, ambientInImmediate);
        Assert.Null(ambientInDelayed);

        fakeTime.Advance(TimeSpan.FromMilliseconds(50));
        Assert.Equal(0, fakeTime.ActiveTimerCount);

        windowScheduler.FlushFrame();
        Assert.Same(windowScheduler, ambientInDelayed);
        Assert.False(cancelledRan);
    }

    [Fact]
    public void R3AndRx_BackgroundThreadEmissionsAndTimers_MarshalSafelyViaPostToFrame()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var rxScheduler = new WowUiRxFrameScheduler(scheduler, fakeTime);
        var disposables = new DisposableBag();

        using var r3Subject = new R3.Subject<string>();
        using var rxSubject = new System.Reactive.Subjects.Subject<int>();

        var r3Sig = r3Subject
            .Debounce(TimeSpan.FromMilliseconds(50), fakeTime)
            .ToSignal("init", ref disposables, scheduler);
        var rxSig = RxLinq.Throttle(rxSubject, TimeSpan.FromMilliseconds(50), rxScheduler)
            .ToSignal(0, ref disposables, scheduler);

        var effectThreadId = -1;
        var snapshot = "";
        using var effect = new ReactiveEffect(() =>
        {
            effectThreadId = Environment.CurrentManagedThreadId;
            snapshot = $"{r3Sig.Value}:{rxSig.Value}";
        }, scheduler);

        Assert.Equal("init:0", snapshot);

        var bgEx = RunOnBackgroundThread(() =>
        {
            r3Subject.OnNext("bg-r3");
            rxSubject.OnNext(42);
            fakeTime.Advance(TimeSpan.FromMilliseconds(50));
        });

        Assert.Null(bgEx);
        // Nothing mutated directly on the background thread before FlushFrame.
        Assert.Equal("init:0", snapshot);

        scheduler.FlushFrame();
        Assert.Equal("bg-r3:42", snapshot);
        Assert.Equal(scheduler.OwnerThreadId, effectThreadId);

        disposables.Dispose();
        Assert.Equal(0, fakeTime.ActiveTimerCount);
    }

    [Fact]
    public void TwoWindowSchedulers_IsolateR3AndRxAdaptersViaEnterScope()
    {
        var scheduler1 = new ReactiveScheduler();
        var scheduler2 = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var bag1 = new DisposableBag();
        var bag2 = new DisposableBag();

        using var r3Src1 = new R3.Subject<string>();
        using var r3Src2 = new R3.Subject<string>();
        using var rxSrc1 = new System.Reactive.Subjects.Subject<int>();
        using var rxSrc2 = new System.Reactive.Subjects.Subject<int>();

        IReadOnlySignal<string> r3Sig1;
        IReadOnlySignal<int> rxSig1;
        using (scheduler1.EnterScope())
        {
            var rxSched1 = new WowUiRxFrameScheduler(timeProvider: fakeTime);
            r3Sig1 = r3Src1.ToSignal("w1", ref bag1);
            rxSig1 = RxLinq.Throttle(rxSrc1, TimeSpan.FromMilliseconds(20), rxSched1).ToSignal(1, ref bag1);
        }

        IReadOnlySignal<string> r3Sig2;
        IReadOnlySignal<int> rxSig2;
        using (scheduler2.EnterScope())
        {
            var rxSched2 = new WowUiRxFrameScheduler(timeProvider: fakeTime);
            r3Sig2 = r3Src2.ToSignal("w2", ref bag2);
            rxSig2 = RxLinq.Throttle(rxSrc2, TimeSpan.FromMilliseconds(20), rxSched2).ToSignal(2, ref bag2);
        }

        r3Src1.OnNext("w1-next");
        r3Src2.OnNext("w2-next");
        rxSrc1.OnNext(10);
        rxSrc2.OnNext(20);
        fakeTime.Advance(TimeSpan.FromMilliseconds(20));

        // Flushing Window 1 updates only Window 1 signals.
        scheduler1.FlushFrame();
        Assert.Equal("w1-next", r3Sig1.Value);
        Assert.Equal(10, rxSig1.Value);
        Assert.Equal("w2", r3Sig2.Value);
        Assert.Equal(2, rxSig2.Value);

        // Flushing Window 2 updates Window 2 signals.
        scheduler2.FlushFrame();
        Assert.Equal("w2-next", r3Sig2.Value);
        Assert.Equal(20, rxSig2.Value);

        bag1.Dispose();
        bag2.Dispose();
        Assert.Equal(0, fakeTime.ActiveTimerCount);
    }

    [Fact]
    public void R3ToSignal_QueuedWriteBeforeDispose_IsDroppedAfterDispose()
    {
        var scheduler = new ReactiveScheduler();
        var disposables = new DisposableBag();
        using var subject = new R3.Subject<string>();
        var sig = subject.ToSignal("init", ref disposables, scheduler);

        subject.OnNext("stale-before-unmount");
        disposables.Dispose();

        scheduler.FlushFrame();
        Assert.Equal("init", sig.Value);
    }

    [Fact]
    public void RxToSignal_QueuedWriteBeforeDispose_IsDroppedAfterDispose()
    {
        var scheduler = new ReactiveScheduler();
        var disposables = new DisposableBag();
        using var subject = new System.Reactive.Subjects.Subject<int>();
        var sig = subject.ToSignal(0, ref disposables, scheduler);

        subject.OnNext(99);
        disposables.Dispose();

        scheduler.FlushFrame();
        Assert.Equal(0, sig.Value);
    }

    [Fact]
    public void ComponentUnmount_AutoUnsubscribesR3AndRxStreams_WithZeroLeakedSubscriptionsTimersAndEffects()
    {
        var scheduler = new ReactiveScheduler();
        var fakeTime = new ControllableTimeProvider();
        var frameProvider = new WowUiR3FrameProvider(scheduler);
        var rxScheduler = new WowUiRxFrameScheduler(scheduler, fakeTime);
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        using var r3Subject = new R3.Subject<string>();
        using var r3FrameSubject = new R3.Subject<string>();
        using var rxThrottleSubject = new System.Reactive.Subjects.Subject<int>();
        using var rxSampleSubject = new System.Reactive.Subjects.Subject<int>();

        var r3ActiveSubs = 0;
        var r3FrameActiveSubs = 0;
        var rxThrottleActiveSubs = 0;
        var rxSampleActiveSubs = 0;

        var trackedR3Time = R3.Observable.Create<string>(observer =>
        {
            r3ActiveSubs++;
            var sub = r3Subject.Debounce(TimeSpan.FromMilliseconds(100), fakeTime).Subscribe(observer);
            return R3.Disposable.Create(() =>
            {
                r3ActiveSubs--;
                sub.Dispose();
            });
        });

        var trackedR3Frame = R3.Observable.Create<string>(observer =>
        {
            r3FrameActiveSubs++;
            var sub = r3FrameSubject.DebounceFrame(2, frameProvider).Subscribe(observer);
            return R3.Disposable.Create(() =>
            {
                r3FrameActiveSubs--;
                sub.Dispose();
            });
        });

        var trackedRxThrottle = RxLinq.Create<int>(observer =>
        {
            rxThrottleActiveSubs++;
            var sub = RxLinq.Throttle(rxThrottleSubject, TimeSpan.FromMilliseconds(100), rxScheduler).Subscribe(observer);
            return System.Reactive.Disposables.Disposable.Create(() =>
            {
                rxThrottleActiveSubs--;
                sub.Dispose();
            });
        });

        var trackedRxSample = RxLinq.Create<int>(observer =>
        {
            rxSampleActiveSubs++;
            var sub = RxLinq.Sample(rxSampleSubject, TimeSpan.FromMilliseconds(50), rxScheduler).Subscribe(observer);
            return System.Reactive.Disposables.Disposable.Create(() =>
            {
                rxSampleActiveSubs--;
                sub.Dispose();
            });
        });

        using var component = new ReactiveStreamComponent(
            trackedR3Time,
            trackedR3Frame,
            trackedRxThrottle,
            trackedRxSample);

        using (scheduler.EnterScope())
        {
            component.Mount(arena, root);
        }

        Assert.Equal(1, r3ActiveSubs);
        Assert.Equal(1, r3FrameActiveSubs);
        Assert.Equal(1, rxThrottleActiveSubs);
        Assert.Equal(1, rxSampleActiveSubs);
        Assert.Equal(1, scheduler.ActiveEffectsCount);

        // Drive live updates across all 4 streams and verify rendered node text.
        r3Subject.OnNext("search");
        r3FrameSubject.OnNext("frame-ok");
        rxThrottleSubject.OnNext(7);
        rxSampleSubject.OnNext(11);

        fakeTime.Advance(TimeSpan.FromMilliseconds(100));
        frameProvider.AdvanceFrames(2);
        scheduler.FlushFrame();

        Assert.Equal("search|frame-ok|7|11", arena.GetText(component.TextNode));

        // Queue in-flight emissions right before unmount; they must be ignored after unmount.
        r3Subject.OnNext("stale-r3");
        rxThrottleSubject.OnNext(999);
        fakeTime.Advance(TimeSpan.FromMilliseconds(100));

        component.Unmount(arena);

        Assert.True(component.UnmountedCalled);
        Assert.Equal(0, r3ActiveSubs);
        Assert.Equal(0, r3FrameActiveSubs);
        Assert.Equal(0, rxThrottleActiveSubs);
        Assert.Equal(0, rxSampleActiveSubs);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
        Assert.Equal(0, fakeTime.ActiveTimerCount);
        Assert.Equal(1, arena.ActiveCount); // Only root remains alive.

        // Flushing queued pre-unmount callbacks and advancing timers/frames must leave signals untouched
        // and clean up any lazily removed R3 FrameProvider work items.
        scheduler.FlushFrame();
        frameProvider.AdvanceFrame();
        Assert.Equal(0, frameProvider.ActiveWorkItemCount);
        Assert.Equal("search", component.R3TimeSignal!.Value);
        Assert.Equal(7, component.RxThrottleSignal!.Value);

        // Further upstream emissions after unmount cause zero updates and zero leaks.
        r3Subject.OnNext("after-unmount");
        r3FrameSubject.OnNext("after-unmount");
        rxThrottleSubject.OnNext(1234);
        rxSampleSubject.OnNext(5678);
        fakeTime.Advance(TimeSpan.FromMilliseconds(200));
        frameProvider.AdvanceFrames(3);
        scheduler.FlushFrame();

        Assert.Equal("search", component.R3TimeSignal.Value);
        Assert.Equal("frame-ok", component.R3FrameSignal!.Value);
        Assert.Equal(7, component.RxThrottleSignal.Value);
        Assert.Equal(11, component.RxSampleSignal!.Value);
        Assert.Equal(0, fakeTime.ActiveTimerCount);
        Assert.Equal(0, frameProvider.ActiveWorkItemCount);
    }

    private sealed class ReactiveStreamComponent(
        R3.Observable<string> r3TimeStream,
        R3.Observable<string> r3FrameStream,
        IObservable<int> rxThrottleStream,
        IObservable<int> rxSampleStream) : WowComponent
    {
        public IReadOnlySignal<string>? R3TimeSignal { get; private set; }
        public IReadOnlySignal<string>? R3FrameSignal { get; private set; }
        public IReadOnlySignal<int>? RxThrottleSignal { get; private set; }
        public IReadOnlySignal<int>? RxSampleSignal { get; private set; }
        public NodeId TextNode { get; private set; } = NodeId.None;
        public bool UnmountedCalled { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var container = ctx.CreateElement(ElementTag.Div, "StreamHost");
            TextNode = ctx.CreateText(container, "", "StreamText");

            R3TimeSignal = r3TimeStream.ToSignal("init", ref disposables);
            R3FrameSignal = r3FrameStream.ToSignal("init", ref disposables);
            RxThrottleSignal = rxThrottleStream.ToSignal(0, ref disposables);
            RxSampleSignal = rxSampleStream.ToSignal(0, ref disposables);

            var arena = ctx.Arena;
            var textNode = TextNode;
            var s1 = R3TimeSignal;
            var s2 = R3FrameSignal;
            var s3 = RxThrottleSignal;
            var s4 = RxSampleSignal;
            disposables.Add(new ReactiveEffect(() =>
                arena.SetText(textNode, $"{s1.Value}|{s2.Value}|{s3.Value}|{s4.Value}")));

            return container;
        }

        protected override void OnUnmounting()
        {
            UnmountedCalled = true;
        }
    }

    private sealed class DelegateWorkItem(Func<long, bool> callback) : IFrameRunnerWorkItem
    {
        public bool MoveNext(long frameCount) => callback(frameCount);
    }

    /// <summary>
    /// Zero-dependency controllable <see cref="TimeProvider"/> for deterministic timer tests
    /// without real wall-clock waits. Tracks live timers to assert zero leaks on disposal.
    /// </summary>
    private sealed class ControllableTimeProvider : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = new();
        private long _nowTicks = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).Ticks;
        private long _nextSeq;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public int ActiveTimerCount
        {
            get
            {
                lock (_gate)
                {
                    return _timers.Count;
                }
            }
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return new DateTimeOffset(_nowTicks, TimeSpan.Zero);
            }
        }

        public override long GetTimestamp()
        {
            lock (_gate)
            {
                return _nowTicks;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            var timer = new ManualTimer(this, callback, state);
            lock (_gate)
            {
                _timers.Add(timer);
            }
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);

            long targetTicks;
            lock (_gate)
            {
                targetTicks = _nowTicks + delta.Ticks;
            }

            while (true)
            {
                ManualTimer? next = null;
                long fireAt = 0;

                lock (_gate)
                {
                    for (var i = 0; i < _timers.Count; i++)
                    {
                        var candidate = _timers[i];
                        if (!candidate.IsArmed || candidate.DueTicks > targetTicks) continue;
                        if (next is null ||
                            candidate.DueTicks < next.DueTicks ||
                            (candidate.DueTicks == next.DueTicks && candidate.Sequence < next.Sequence))
                        {
                            next = candidate;
                        }
                    }

                    if (next is null)
                    {
                        _nowTicks = targetTicks;
                        return;
                    }

                    fireAt = next.DueTicks;
                    _nowTicks = fireAt;
                    next.OnBeforeFire(fireAt, ++_nextSeq);
                }

                next.InvokeCallback();
            }
        }

        private void RemoveTimer(ManualTimer timer)
        {
            lock (_gate)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer(
            ControllableTimeProvider owner,
            TimerCallback callback,
            object? state) : ITimer
        {
            private bool _disposed;
            private long _periodTicks = Timeout.Infinite;

            public bool IsArmed { get; private set; }
            public long DueTicks { get; private set; }
            public long Sequence { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._gate)
                {
                    if (_disposed) return false;

                    if (dueTime == Timeout.InfiniteTimeSpan)
                    {
                        IsArmed = false;
                        _periodTicks = Timeout.Infinite;
                        return true;
                    }

                    ArgumentOutOfRangeException.ThrowIfLessThan(dueTime, TimeSpan.Zero);
                    IsArmed = true;
                    DueTicks = owner._nowTicks + dueTime.Ticks;
                    _periodTicks = period == Timeout.InfiniteTimeSpan || period <= TimeSpan.Zero
                        ? Timeout.Infinite
                        : period.Ticks;
                    Sequence = ++owner._nextSeq;
                    return true;
                }
            }

            public void OnBeforeFire(long firedAtTicks, long nextSeq)
            {
                if (_periodTicks > 0)
                {
                    DueTicks = firedAtTicks + _periodTicks;
                    Sequence = nextSeq;
                    IsArmed = true;
                }
                else
                {
                    IsArmed = false;
                }
            }

            public void InvokeCallback()
            {
                lock (owner._gate)
                {
                    if (_disposed) return;
                }
                callback(state);
            }

            public void Dispose()
            {
                lock (owner._gate)
                {
                    if (_disposed) return;
                    _disposed = true;
                    IsArmed = false;
                }
                owner.RemoveTimer(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
