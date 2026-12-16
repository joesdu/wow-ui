using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M1-03 and M1-01 addendum:
/// push-pull versioned Computed evaluation, cycle detection, dormant unobserved Computeds,
/// and effect re-entrancy iteration cap.
/// </summary>
public sealed class ReactiveComputedTests
{
    [Fact]
    public void Computed_IsStrictlyLazy_DoesNotComputeUntilRead()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(0, scheduler);
        var computeCount = 0;

        using var computed = new Computed<int>(() =>
        {
            computeCount++;
            return s.Value * 10;
        }, scheduler);

        for (var i = 1; i <= 10; i++)
        {
            s.Value = i;
        }
        scheduler.FlushFrame();

        Assert.Equal(0, computeCount);
        Assert.Equal(0, s.SubscriberCount);

        Assert.Equal(100, computed.Value);
        Assert.Equal(1, computeCount);
        Assert.Equal(1, computed.Version);
    }

    [Fact]
    public void Computed_UnchangedOutput_DoesNotRecomputeDownstreamComputedOrEffect()
    {
        var scheduler = new ReactiveScheduler();
        var count = new Signal<int>(0, scheduler);
        var isEvenRuns = 0;
        var labelRuns = 0;
        var effectRuns = 0;
        var lastLabel = "";

        using var isEven = new Computed<bool>(() =>
        {
            isEvenRuns++;
            return count.Value % 2 == 0;
        }, scheduler);

        using var label = new Computed<string>(() =>
        {
            labelRuns++;
            return isEven.Value ? "EVEN" : "ODD";
        }, scheduler);

        using var effect = new ReactiveEffect(() =>
        {
            effectRuns++;
            lastLabel = label.Value;
        }, scheduler);

        Assert.Equal("EVEN", lastLabel);
        Assert.Equal(1, isEvenRuns);
        Assert.Equal(1, labelRuns);
        Assert.Equal(1, effectRuns);

        // 0 -> 2 keeps isEven == true; downstream label and effect must NOT recompute.
        count.Value = 2;
        scheduler.FlushFrame();

        Assert.Equal("EVEN", lastLabel);
        Assert.Equal(2, isEvenRuns);
        Assert.Equal(1, labelRuns);
        Assert.Equal(1, effectRuns);

        // 2 -> 3 flips isEven to false; downstream label and effect must recompute once.
        count.Value = 3;
        scheduler.FlushFrame();

        Assert.Equal("ODD", lastLabel);
        Assert.Equal(3, isEvenRuns);
        Assert.Equal(2, labelRuns);
        Assert.Equal(2, effectRuns);

        // 3 -> 5 keeps isEven == false; still no downstream recomputation.
        count.Value = 5;
        scheduler.FlushFrame();

        Assert.Equal("ODD", lastLabel);
        Assert.Equal(4, isEvenRuns);
        Assert.Equal(2, labelRuns);
        Assert.Equal(2, effectRuns);
    }

    [Fact]
    public void Computed_DeepChain_ShortCircuitsWhenIntermediateValueUnchanged()
    {
        var scheduler = new ReactiveScheduler();
        var raw = new Signal<int>(50, scheduler);
        int clampRuns = 0, c2Runs = 0, c3Runs = 0, effectRuns = 0;
        var seen = 0;

        using var clamped = new Computed<int>(() => { clampRuns++; return Math.Clamp(raw.Value, 0, 100); }, scheduler);
        using var c2 = new Computed<int>(() => { c2Runs++; return clamped.Value * 2; }, scheduler);
        using var c3 = new Computed<int>(() => { c3Runs++; return c2.Value + 1; }, scheduler);
        using var effect = new ReactiveEffect(() => { effectRuns++; seen = c3.Value; }, scheduler);

        Assert.Equal(101, seen);

        raw.Value = 120; // clamps to 100 (changes 50 -> 100)
        scheduler.FlushFrame();
        Assert.Equal(201, seen);
        Assert.Equal(2, clampRuns);
        Assert.Equal(2, c2Runs);
        Assert.Equal(2, c3Runs);
        Assert.Equal(2, effectRuns);

        raw.Value = 500; // still clamps to 100 -> short-circuits!
        scheduler.FlushFrame();
        Assert.Equal(201, seen);
        Assert.Equal(3, clampRuns);
        Assert.Equal(2, c2Runs);
        Assert.Equal(2, c3Runs);
        Assert.Equal(2, effectRuns);
    }

    [Fact]
    public void Computed_DiamondWithMemoizedBranches_SkipsSinkWhenBothBranchesUnchanged()
    {
        var scheduler = new ReactiveScheduler();
        var x = new Signal<int>(2, scheduler);
        int bRuns = 0, cRuns = 0, dRuns = 0, effectRuns = 0;

        using var b = new Computed<bool>(() => { bRuns++; return x.Value > 0; }, scheduler);
        using var c = new Computed<bool>(() => { cRuns++; return x.Value % 2 == 0; }, scheduler);
        using var d = new Computed<string>(() => { dRuns++; return $"{b.Value}:{c.Value}"; }, scheduler);

        var last = "";
        using var effect = new ReactiveEffect(() => { effectRuns++; last = d.Value; }, scheduler);
        Assert.Equal("True:True", last);

        // 2 -> 4: both b and c stay true; d and effect must not recompute.
        x.Value = 4;
        scheduler.FlushFrame();
        Assert.Equal("True:True", last);
        Assert.Equal(2, bRuns);
        Assert.Equal(2, cRuns);
        Assert.Equal(1, dRuns);
        Assert.Equal(1, effectRuns);

        // 4 -> 5: b stays true, c flips false; d and effect recompute once.
        x.Value = 5;
        scheduler.FlushFrame();
        Assert.Equal("True:False", last);
        Assert.Equal(3, bRuns);
        Assert.Equal(3, cRuns);
        Assert.Equal(2, dRuns);
        Assert.Equal(2, effectRuns);
    }

    [Fact]
    public void Computed_ValueRevertedBeforeFlush_DoesNotTriggerDownstreamEffect()
    {
        var scheduler = new ReactiveScheduler();
        var a = new Signal<int>(1, scheduler);
        var doubledRuns = 0;
        var effectRuns = 0;

        using var doubled = new Computed<int>(() => { doubledRuns++; return a.Value * 2; }, scheduler);
        using var effect = new ReactiveEffect(() => { effectRuns++; _ = doubled.Value; }, scheduler);

        scheduler.Batch(() =>
        {
            a.Value = 5;
            a.Value = 1;
        });
        scheduler.FlushFrame();

        Assert.Equal(2, doubledRuns);
        Assert.Equal(1, effectRuns);
    }

    [Fact]
    public void Computed_ConditionalBranch_DoesNotEvaluateStaleBranchWhenConditionFlips()
    {
        var scheduler = new ReactiveScheduler();
        var useBranch = new Signal<bool>(true, scheduler);
        var branchInput = new Signal<int>(1, scheduler);
        var branchRuns = 0;
        using var branch = new Computed<int>(() =>
        {
            branchRuns++;
            return branchInput.Value * 10;
        }, scheduler);
        using var result = new Computed<int>(() => useBranch.Value ? branch.Value : -1, scheduler);

        var seen = 0;
        using var effect = new ReactiveEffect(() => seen = result.Value, scheduler);
        Assert.Equal(10, seen);
        Assert.Equal(1, branchRuns);

        // Flip condition to false AND mutate branchInput in the same batch; branch must not recompute.
        scheduler.Batch(() =>
        {
            useBranch.Value = false;
            branchInput.Value = 2;
        });
        scheduler.FlushFrame();

        Assert.Equal(-1, seen);
        Assert.Equal(1, branchRuns);
        Assert.Equal(0, branch.SubscriberCount);
        Assert.Equal(0, branchInput.SubscriberCount);
    }

    [Fact]
    public void Computed_ExceptionRecovery_NotifiesEffectEvenWhenReturningPreviousValue()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(2, scheduler);
        using var c = new Computed<int>(() =>
        {
            if (s.Value < 0) throw new ArgumentException("negative");
            return s.Value * 10;
        }, scheduler);

        var seen = new List<int>();
        using var effect = new ReactiveEffect(() => seen.Add(c.Value), scheduler);
        Assert.Equal([20], seen);

        s.Value = -1;
        Assert.Throws<ArgumentException>(() => scheduler.FlushFrame());

        // Recovering back to the same value (2 -> 20) must still bump Computed version and re-run effect.
        s.Value = 2;
        scheduler.FlushFrame();
        Assert.Equal([20, 20], seen);
    }

    [Fact]
    public void Computed_ExceptionCaughtInsideEffect_IsHandledByEffectAndRecovers()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(3, scheduler);
        using var c = new Computed<int>(() =>
        {
            if (s.Value < 0) throw new ArgumentException("negative");
            return s.Value * 2;
        }, scheduler);

        var observed = new List<int>();
        using var effect = new ReactiveEffect(() =>
        {
            try
            {
                observed.Add(c.Value);
            }
            catch (ArgumentException)
            {
                observed.Add(-999);
            }
        }, scheduler);

        Assert.Equal([6], observed);

        s.Value = -5;
        scheduler.FlushFrame();
        Assert.Equal([6, -999], observed);

        s.Value = 3;
        scheduler.FlushFrame();
        Assert.Equal([6, -999, 6], observed);
    }

    [Fact]
    public void Computed_DirectSelfCycle_ThrowsClearInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        Computed<int> self = null!;
        self = new Computed<int>(() => self.Value + 1, scheduler);

        var ex = Assert.Throws<InvalidOperationException>(() => _ = self.Value);
        Assert.Contains("Circular dependency", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Computed_DirectSelfCycleViaPeek_ThrowsInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        Computed<int> self = null!;
        self = new Computed<int>(() => self.Peek() + 1, scheduler);

        var ex = Assert.Throws<InvalidOperationException>(() => _ = self.Value);
        Assert.Contains("Circular dependency", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Computed_MutualTwoNodeCycle_ThrowsInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        Computed<int> a = null!;
        Computed<int> b = null!;
        a = new Computed<int>(() => b.Value + 1, scheduler);
        b = new Computed<int>(() => a.Value + 1, scheduler);

        var ex = Assert.Throws<InvalidOperationException>(() => _ = a.Value);
        Assert.Contains("Circular dependency", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Computed_ThreeNodeCycleWithPrefix_ThrowsInvalidOperationException()
    {
        var scheduler = new ReactiveScheduler();
        Computed<int> a = null!;
        Computed<int> b = null!;
        Computed<int> c = null!;
        a = new Computed<int>(() => b.Value + 1, scheduler);
        b = new Computed<int>(() => c.Value + 1, scheduler);
        c = new Computed<int>(() => a.Value + 1, scheduler);
        using var entry = new Computed<int>(() => a.Value * 2, scheduler);

        var ex = Assert.Throws<InvalidOperationException>(() => _ = entry.Value);
        Assert.Contains("Circular dependency", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Computed_DynamicCycle_ThrowsWhenCycleForms_AndRecoversCleanlyWhenBroken()
    {
        var scheduler = new ReactiveScheduler();
        var makeCycle = new Signal<bool>(false, scheduler);
        Computed<int> a = null!;
        Computed<int> b = null!;
        a = new Computed<int>(() => makeCycle.Value ? b.Value + 1 : 10, scheduler);
        b = new Computed<int>(() => a.Value + 5, scheduler);

        Assert.Equal(15, b.Value);

        makeCycle.Value = true;
        Assert.Throws<InvalidOperationException>(() => _ = b.Value);

        // Once the cycle condition clears, both nodes must recover cleanly without stuck evaluation flags.
        makeCycle.Value = false;
        Assert.Equal(10, a.Value);
        Assert.Equal(15, b.Value);
    }

    [Fact]
    public void Computed_DynamicCycleObservedByEffect_ThrowsOnceAndRecoversWhenBroken()
    {
        var scheduler = new ReactiveScheduler();
        var makeCycle = new Signal<bool>(false, scheduler);
        var fallback = new Signal<int>(5, scheduler);
        var bRuns = 0;
        Computed<int> a = null!;
        Computed<int> b = null!;
        a = new Computed<int>(() => b.Value + 1, scheduler);
        b = new Computed<int>(() =>
        {
            bRuns++;
            return makeCycle.Value ? a.Value + 1 : fallback.Value;
        }, scheduler);

        var observed = new List<int>();
        using var effect = new ReactiveEffect(() => observed.Add(a.Value), scheduler);
        Assert.Equal([6], observed);
        Assert.Equal(1, bRuns);

        makeCycle.Value = true;
        Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());
        Assert.Equal(2, bRuns); // Cycle propagated immediately without redundant re-evaluation.

        // Breaking the cycle with a new fallback value must re-notify the effect and recover cleanly.
        scheduler.Batch(() =>
        {
            makeCycle.Value = false;
            fallback.Value = 10;
        });
        scheduler.FlushFrame();
        Assert.Equal([6, 11], observed);
        Assert.Equal(3, bRuns);
    }

    [Fact]
    public void UnobservedComputed_DoesNotHoldUpstreamSubscriptions_AndValidatesCacheByVersion()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);
        var computeCount = 0;
        var computed = new Computed<int>(() =>
        {
            computeCount++;
            return s.Value * 2;
        }, scheduler);

        Assert.Equal(2, computed.Value);
        Assert.Equal(1, computeCount);
        Assert.Equal(0, s.SubscriberCount);

        // Second read with no upstream change hits the version-validated cache.
        Assert.Equal(2, computed.Value);
        Assert.Equal(1, computeCount);

        // Unrelated signal mutation must still validate s.Version and skip recomputing.
        var unrelated = new Signal<int>(0, scheduler);
        unrelated.Value = 1;
        Assert.Equal(2, computed.Value);
        Assert.Equal(1, computeCount);

        // Upstream change must be detected via version check on next read.
        s.Value = 5;
        Assert.Equal(10, computed.Value);
        Assert.Equal(2, computeCount);
        Assert.Equal(0, s.SubscriberCount);
    }

    [Fact]
    public void UnobservedComputedChain_ValidatesVersionsLazilyWithoutHoldingSubscriptions()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(2, scheduler);
        var c1Runs = 0;
        var c2Runs = 0;
        var c1 = new Computed<bool>(() => { c1Runs++; return s.Value % 2 == 0; }, scheduler);
        var c2 = new Computed<string>(() => { c2Runs++; return c1.Value ? "E" : "O"; }, scheduler);

        Assert.Equal("E", c2.Value);
        Assert.Equal(1, c1Runs);
        Assert.Equal(1, c2Runs);
        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, c1.SubscriberCount);

        // s stays even -> c1 recomputes to verify, c2 stays cached without recomputing!
        s.Value = 4;
        Assert.Equal("E", c2.Value);
        Assert.Equal(2, c1Runs);
        Assert.Equal(1, c2Runs);
        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, c1.SubscriberCount);

        // s becomes odd -> both recompute once, still zero subscriptions held.
        s.Value = 5;
        Assert.Equal("O", c2.Value);
        Assert.Equal(3, c1Runs);
        Assert.Equal(2, c2Runs);
        Assert.Equal(0, s.SubscriberCount);
        Assert.Equal(0, c1.SubscriberCount);
    }

    [Fact]
    public void DiscardedUnobservedComputeds_DoNotGrowUpstreamSubscribers()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);

        for (var i = 0; i < 10_000; i++)
        {
            var temp = new Computed<int>(() => s.Value + i, scheduler);
            Assert.Equal(1 + i, temp.Value);
        }

        Assert.Equal(0, s.SubscriberCount);
    }

    [Fact]
    public void Computed_TransitionsActiveToDormantWhenLastEffectDisposes_AndReactivatesCleanly()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);
        var c1Runs = 0;
        var c2Runs = 0;
        var c1 = new Computed<int>(() => { c1Runs++; return s.Value + 1; }, scheduler);
        var c2 = new Computed<int>(() => { c2Runs++; return c1.Value * 10; }, scheduler);

        var seen = 0;
        var effect1 = new ReactiveEffect(() => seen = c2.Value, scheduler);
        Assert.Equal(20, seen);
        Assert.Equal(1, s.SubscriberCount);
        Assert.Equal(1, c1.SubscriberCount);
        Assert.Equal(1, c2.SubscriberCount);

        // Disposing the last subscriber puts c2 and c1 back to dormant, releasing all upstream links.
        effect1.Dispose();
        Assert.Equal(0, c2.SubscriberCount);
        Assert.Equal(0, c1.SubscriberCount);
        Assert.Equal(0, s.SubscriberCount);

        // Changes while dormant are still seen lazily on read without subscribing upstream.
        s.Value = 4;
        Assert.Equal(50, c2.Value);
        Assert.Equal(2, c1Runs);
        Assert.Equal(2, c2Runs);
        Assert.Equal(0, s.SubscriberCount);

        // A new effect reactivates the chain cleanly without redundant recomputation.
        var seen2 = 0;
        using var effect2 = new ReactiveEffect(() => seen2 = c2.Value, scheduler);
        Assert.Equal(50, seen2);
        Assert.Equal(2, c1Runs);
        Assert.Equal(2, c2Runs);
        Assert.Equal(1, s.SubscriberCount);
        Assert.Equal(1, c1.SubscriberCount);
        Assert.Equal(1, c2.SubscriberCount);

        s.Value = 9;
        scheduler.FlushFrame();
        Assert.Equal(100, seen2);
        Assert.Equal(3, c1Runs);
        Assert.Equal(3, c2Runs);
    }

    [Fact]
    public void Computed_UpstreamMutatedBetweenReadAndEffectEnd_StillNotifiesEffect()
    {
        var scheduler = new ReactiveScheduler();
        var s = new Signal<int>(1, scheduler);
        var c = new Computed<int>(() => s.Value * 10, scheduler);
        var observed = new List<int>();

        using var effect = new ReactiveEffect(() =>
        {
            var value = c.Value;
            observed.Add(value);
            if (value == 10)
            {
                s.Value = 2;
            }
        }, scheduler);

        Assert.Equal([10], observed);

        scheduler.FlushFrame();
        Assert.Equal([10, 20], observed);
    }

    [Fact]
    public void Effect_SelfDirtyingInfiniteLoopOnInitialRun_ThrowsAtIterationCap_AndSchedulerRecovers()
    {
        var scheduler = new ReactiveScheduler();
        var count = new Signal<int>(0, scheduler);

        var looping = new ReactiveEffect(() => count.Value = count.Value + 1, scheduler);
        try
        {
            var ex = Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());
            Assert.Contains("iteration limit", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.True(count.Peek() <= ReactiveScheduler.DefaultMaxFlushIterations + 1);
        }
        finally
        {
            looping.Dispose();
        }

        // After disposing the runaway effect, the scheduler must continue functioning normally.
        var healthy = new Signal<int>(1, scheduler);
        var seen = 0;
        using var healthyEffect = new ReactiveEffect(() => seen = healthy.Value, scheduler);
        healthy.Value = 42;
        scheduler.FlushFrame();
        Assert.Equal(42, seen);
    }

    [Fact]
    public void Effect_SelfDirtyingInfiniteLoopTriggeredLater_ThrowsAtCustomIterationCap()
    {
        var scheduler = new ReactiveScheduler { MaxFlushIterations = 12 };
        var count = new Signal<int>(0, scheduler);
        var runs = 0;

        using var effect = new ReactiveEffect(() =>
        {
            runs++;
            var v = count.Value;
            if (v > 0) count.Value = v + 1;
        }, scheduler);

        Assert.Equal(1, runs);
        count.Value = 1;

        var ex = Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());
        Assert.Contains("12", ex.Message, StringComparison.Ordinal);
        Assert.Equal(13, runs); // 1 initial run + 12 flush waves before cap triggers on wave 13
    }

    [Fact]
    public void Effect_MutualPingPongInfiniteLoop_ThrowsAtIterationCap()
    {
        var scheduler = new ReactiveScheduler { MaxFlushIterations = 10 };
        var a = new Signal<int>(0, scheduler);
        var b = new Signal<int>(0, scheduler);

        using var effectA = new ReactiveEffect(() =>
        {
            var v = a.Value;
            if (v > 0) b.Value = v + 1;
        }, scheduler);

        using var effectB = new ReactiveEffect(() =>
        {
            var v = b.Value;
            if (v > 0) a.Value = v + 1;
        }, scheduler);

        a.Value = 1;
        var ex = Assert.Throws<InvalidOperationException>(() => scheduler.FlushFrame());
        Assert.Contains("iteration limit", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Effect_FiniteConvergingSelfWrite_SucceedsWithinCap()
    {
        var scheduler = new ReactiveScheduler();
        var count = new Signal<int>(0, scheduler);
        var observed = new List<int>();

        using var effect = new ReactiveEffect(() =>
        {
            var v = count.Value;
            observed.Add(v);
            if (v > 0 && v < 4)
            {
                count.Value = v + 1;
            }
        }, scheduler);

        count.Value = 1;
        scheduler.FlushFrame();

        Assert.Equal([0, 1, 2, 3, 4], observed);
        Assert.Equal(4, count.Peek());
    }

    [Fact]
    public void ManyDistinctEffectsInSingleFlush_DoNotTripReentrancyCap()
    {
        var scheduler = new ReactiveScheduler { MaxFlushIterations = 5 };
        var theme = new Signal<int>(0, scheduler);
        const int effectCount = 500;
        var updated = 0;
        var effects = new ReactiveEffect[effectCount];

        try
        {
            for (var i = 0; i < effectCount; i++)
            {
                effects[i] = new ReactiveEffect(() =>
                {
                    if (theme.Value > 0) updated++;
                }, scheduler);
            }

            theme.Value = 1;
            scheduler.FlushFrame();

            Assert.Equal(effectCount, updated);
        }
        finally
        {
            foreach (var effect in effects)
            {
                effect?.Dispose();
            }
        }
    }

    [Fact]
    public void MaxFlushIterations_RejectsNonPositiveValues()
    {
        var scheduler = new ReactiveScheduler();
        Assert.Throws<ArgumentOutOfRangeException>(() => scheduler.MaxFlushIterations = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => scheduler.MaxFlushIterations = -5);
    }
}
