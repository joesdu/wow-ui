using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M1-01 (TD-01): dependency tracking must be rebuilt on every recompute,
/// links must be bidirectional, and disposal must release every subscription.
/// </summary>
public sealed class ReactiveTrackingTests
{
    [Fact]
    public void Effect_ConditionalDependency_SwitchesSubscriptions()
    {
        var scheduler = new ReactiveScheduler();
        var useA = new Signal<bool>(true, scheduler);
        var a = new Signal<int>(1, scheduler);
        var b = new Signal<int>(10, scheduler);
        var runs = 0;
        var seen = 0;

        using var effect = new ReactiveEffect(() =>
        {
            runs++;
            seen = useA.Value ? a.Value : b.Value;
        }, scheduler);

        Assert.Equal(1, a.SubscriberCount);
        Assert.Equal(0, b.SubscriberCount);

        useA.Value = false;
        scheduler.FlushFrame();
        Assert.Equal(2, runs);
        Assert.Equal(10, seen);

        // The stale dependency on `a` must have been dropped.
        Assert.Equal(0, a.SubscriberCount);
        Assert.Equal(1, b.SubscriberCount);

        a.Value = 2;
        scheduler.FlushFrame();
        Assert.Equal(2, runs);

        b.Value = 20;
        scheduler.FlushFrame();
        Assert.Equal(3, runs);
        Assert.Equal(20, seen);
    }

    [Fact]
    public void Computed_ConditionalDependency_SwitchesSubscriptions()
    {
        var scheduler = new ReactiveScheduler();
        var useA = new Signal<bool>(true, scheduler);
        var a = new Signal<int>(1, scheduler);
        var b = new Signal<int>(10, scheduler);
        var computeCount = 0;
        using var selected = new Computed<int>(() =>
        {
            computeCount++;
            return useA.Value ? a.Value : b.Value;
        }, scheduler);

        var seen = 0;
        using var effect = new ReactiveEffect(() => seen = selected.Value, scheduler);
        Assert.Equal(1, a.SubscriberCount);

        useA.Value = false;
        scheduler.FlushFrame();
        Assert.Equal(10, seen);
        Assert.Equal(0, a.SubscriberCount);
        Assert.Equal(1, b.SubscriberCount);

        var before = computeCount;
        a.Value = 99;
        scheduler.FlushFrame();
        Assert.Equal(before, computeCount);
        Assert.Equal(10, seen);
    }

    [Fact]
    public void Diamond_IsGlitchFree_AndEachNodeRecomputesOncePerChange()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(1, scheduler);
        int bRuns = 0, cRuns = 0, dRuns = 0;
        using var b = new Computed<int>(() => { bRuns++; return a.Value + 1; }, scheduler);
        using var c = new Computed<int>(() => { cRuns++; return a.Value * 2; }, scheduler);
        using var d = new Computed<int>(() => { dRuns++; return b.Value + c.Value; }, scheduler);

        var observed = new List<int>();
        using var effect = new ReactiveEffect(() => observed.Add(d.Value), scheduler);

        a.Value = 2;
        a.Value = 3;
        scheduler.FlushFrame();

        // Only consistent snapshots are observed: a=1 -> 2+2, a=3 -> 4+6. No intermediate mix of old/new inputs.
        int[] expected = [4, 10];
        Assert.Equal(expected, observed);
        Assert.Equal(2, bRuns);
        Assert.Equal(2, cRuns);
        Assert.Equal(2, dRuns);
    }

    [Fact]
    public void DisposedEffect_ReleasesSubscriptions_AndIsNeverNotified()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(0, scheduler);
        var runs = 0;
        var effect = new ReactiveEffect(() => { runs++; _ = s.Value; }, scheduler);
        Assert.Equal(1, s.SubscriberCount);

        effect.Dispose();
        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, effect.DependencyCount);

        s.Value = 1;
        scheduler.FlushFrame();
        Assert.Equal(1, runs);
    }

    [Fact]
    public void DisposedEffect_PendingInQueue_DoesNotRun()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(0, scheduler);
        var runs = 0;
        var effect = new ReactiveEffect(() => { runs++; _ = s.Value; }, scheduler);

        s.Value = 1;       // effect is queued
        effect.Dispose();  // disposed before the frame flush
        scheduler.FlushFrame();

        Assert.Equal(1, runs);
    }

    [Fact]
    public void DisposedComputed_ReleasesUpstreamAndDownstreamLinks()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);
        var computed = new Computed<int>(() => s.Value * 2, scheduler);
        using var effect = new ReactiveEffect(() => _ = computed.Value, scheduler);
        Assert.Equal(1, s.SubscriberCount);
        Assert.Equal(1, computed.SubscriberCount);

        computed.Dispose();

        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, computed.SubscriberCount);
        Assert.Throws<ObjectDisposedException>(() => computed.Value);
    }

    [Fact]
    public void HundredThousandUpdates_DoNotGrowSubscriptions()
    {
        var scheduler = new ReactiveScheduler();
        var toggle = new Signal<bool>(true, scheduler);
        var a = new Signal<int>(0, scheduler);
        var b = new Signal<int>(0, scheduler);
        using var picked = new Computed<int>(() => toggle.Value ? a.Value : b.Value, scheduler);
        var last = -1;
        using var effect = new ReactiveEffect(() => last = picked.Value, scheduler);

        for (var i = 1; i <= 100_000; i++)
        {
            toggle.Value = (i & 1) == 0;
            a.Value = i;
            b.Value = -i;
            scheduler.FlushFrame();
        }

        Assert.Equal(100_000, last);
        Assert.Equal(1, toggle.SubscriberCount);
        Assert.Equal(1, a.SubscriberCount + b.SubscriberCount);
        Assert.Equal(1, picked.SubscriberCount);
        Assert.Equal(1, effect.DependencyCount);
    }

    [Fact]
    public void HundredThousandEffectsCreatedAndDisposed_LeaveNoSubscribers()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(0, scheduler);

        for (var i = 0; i < 100_000; i++)
        {
            var effect = new ReactiveEffect(() => _ = s.Value, scheduler);
            effect.Dispose();
        }

        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public void RepeatedReadsInOneRun_RegisterASingleDependency()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);
        using var effect = new ReactiveEffect(() => _ = s.Value + s.Value + s.Value, scheduler);

        Assert.Equal(1, s.SubscriberCount);
        Assert.Equal(1, effect.DependencyCount);
    }

    [Fact]
    public void ThrowingEffect_KeepsDependenciesReadBeforeTheException()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(0, scheduler);
        var runs = 0;

        using var effect = new ReactiveEffect(() =>
        {
            runs++;
            if (s.Value > 0) throw new InvalidOperationException("boom");
        }, scheduler);

        s.Value = 1;
        Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());
        Assert.Equal(1, s.SubscriberCount);

        s.Value = 0;
        scheduler.FlushFrame();
        Assert.Equal(3, runs);
    }

    [Fact]
    public void Peek_DoesNotTrack()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);
        using var effect = new ReactiveEffect(() => _ = s.Peek(), scheduler);

        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, effect.DependencyCount);
    }
}
