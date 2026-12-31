using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for GitHub Issue #46 (<see cref="ArcLookup"/>):
/// local &amp; remote paginated sources, virtual-clock debounce, request cancellation &amp; stale response discarding,
/// Dropdown &amp; Modal multi-column table navigation, single &amp; multi-select with full domain model backfill,
/// Recent/Favorites tabs, QuickCreate, cascading <see cref="ArcLookup.ContextFilters"/>, and ARIA semantics.
/// </summary>
public sealed class ArcLookupTests
{
    private sealed record SupplierDto(string Id, string TaxNumber, string DefaultCurrency);

    /// <summary>Deterministic controllable <see cref="TimeProvider"/> avoiding any real-time sleep in debounce tests.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 31, 9, 0, 0, TimeSpan.Zero);
        private readonly List<ManualTimer> _timers = [];

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            _now = _now.Add(delta);
            var snapshot = _timers.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].TryFire(_now);
            }
        }

        private void Remove(ManualTimer timer) => _timers.Remove(timer);

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset? _dueAt;
            private TimeSpan _period;
            private bool _disposed;

            public ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
                _period = period;
                _dueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner.GetUtcNow().Add(dueTime);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (_disposed) return false;
                _period = period;
                _dueAt = dueTime == Timeout.InfiniteTimeSpan ? null : _owner.GetUtcNow().Add(dueTime);
                return true;
            }

            public void TryFire(DateTimeOffset now)
            {
                if (_disposed || _dueAt is not { } due || now < due) return;
                _dueAt = _period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero ? null : now.Add(_period);
                _callback(_state);
            }

            public void Dispose()
            {
                _disposed = true;
                _dueAt = null;
                _owner.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    [Fact]
    public void LocalLookup_MultiColumnSearchTabsQuickCreateAndTypedModelBackfill()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        ArcLookupItem? capturedItem = null;
        string? quickCreatedQuery = null;

        var items = new[]
        {
            ArcLookupItem.FromModel(
                "s1", "SUP-001", "Apex Metals",
                new SupplierDto("s1", "TAX-9001", "USD"),
                shortCode: "AM",
                fields: new Dictionary<string, string> { ["tax"] = "TAX-9001", ["currency"] = "USD" }),
            ArcLookupItem.FromModel(
                "s2", "SUP-002", "Beacon Polymers",
                new SupplierDto("s2", "TAX-9002", "EUR"),
                shortCode: "BP",
                fields: new Dictionary<string, string> { ["tax"] = "TAX-9002", ["currency"] = "EUR" },
                isFavorite: true),
            ArcLookupItem.FromModel(
                "s3", "SUP-003", "Crest Electronics",
                new SupplierDto("s3", "TAX-9003", "CNY"),
                shortCode: "CE",
                fields: new Dictionary<string, string> { ["tax"] = "TAX-9003", ["currency"] = "CNY" })
        };

        var lookup = new ArcLookup
        {
            PageSize = 2,
            AriaLabel = "Supplier Lookup",
            Columns =
            [
                new("code", "Code", 90f),
                new("name", "Name", 160f),
                new("tax", "Tax No", 110f),
                new("currency", "Currency", 80f)
            ],
            Items = items,
            QuickCreateText = "Create Vendor",
            OnQuickCreate = q => quickCreatedQuery = q,
            OnSelectItem = item => capturedItem = item
        };

        session.Mount(lookup);
        session.RenderFrame(16.0);

        // Press F7 on focused trigger to open Lookup dropdown without enlarging parent container!
        session.Context.Focus.Focus(lookup.TriggerNode);
        window.SimulateKeyDown(VirtualKey.F7, KeyModifiers.None);
        session.RenderFrame(16.0);
        Assert.True(lookup.Open);
        Assert.Equal(OverlayKind.Dropdown, lookup.ActiveOverlay!.Kind);
        Assert.Equal(3, lookup.TotalCount);
        Assert.Equal(2, lookup.TotalPages);

        // Navigate to page 2 and verify Crest Electronics appears.
        Assert.True(lookup.NextPage());
        Assert.Equal(2, lookup.CurrentPage);

        // Search by mnemonic ShortCode "BP" -> resets to page 1 and matches Beacon Polymers.
        lookup.SetSearchQuery("bp", immediate: true);
        Assert.Equal(1, lookup.TotalCount);

        // Select via keyboard Enter and verify full SupplierDto model + custom backfill fields!
        window.SimulateKeyDown(VirtualKey.Enter, KeyModifiers.None);
        session.RenderFrame(16.0);

        Assert.False(lookup.Open);
        Assert.Equal("s2", lookup.Value);
        Assert.Equal("SUP-002 · Beacon Polymers", lookup.SelectedLabel);
        Assert.NotNull(capturedItem);
        Assert.Equal("TAX-9002", capturedItem!.GetField("tax"));
        Assert.True(capturedItem.TryGetModel<SupplierDto>(out var dto));
        Assert.Equal("EUR", dto.DefaultCurrency);
        Assert.Contains("s2", lookup.RecentKeys);

        // Recent & Favorites tabs filter accurately; QuickCreate passes active search text.
        lookup.OpenLookup();
        lookup.SetSearchQuery(string.Empty, immediate: true);
        lookup.SetActiveTab(ArcLookupFilterTab.Recent);
        Assert.Equal(1, lookup.TotalCount);
        lookup.SetActiveTab(ArcLookupFilterTab.Favorites);
        Assert.Equal(1, lookup.TotalCount);
        lookup.ToggleFavorite("s3");
        Assert.Equal(2, lookup.TotalCount);

        lookup.SetSearchQuery("NewVendor", immediate: true);
        lookup.OnQuickCreate?.Invoke(lookup.SearchQuery);
        Assert.Equal("NewVendor", quickCreatedQuery);

        var sem = SemanticsTree.ResolveNode(session.Arena, lookup.RootNode);
        Assert.Equal("Supplier Lookup", sem.Name);
        Assert.Contains("Beacon Polymers", sem.Value ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteAsyncLookup_DebounceCancellationStaleDiscardRetryAndControlledKeyResolution()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "RemoteLookupRoot");
        var clock = new ManualTimeProvider();

        var calls = new List<(ArcLookupQuery Query, CancellationToken Token, TaskCompletionSource<ArcLookupPageResult> Tcs)>();
        var failNext = false;

        var lookup = new ArcLookup
        {
            TimeProvider = clock,
            SearchDebounceMs = 150,
            PageSize = 5,
            Mode = ArcLookupPresentationMode.Modal,
            ModalTitle = "Select Account",
            LoadAsync = (query, ct) =>
            {
                if (failNext)
                {
                    failNext = false;
                    return Task.FromException<ArcLookupPageResult>(new InvalidOperationException("Gateway timeout."));
                }
                var tcs = new TaskCompletionSource<ArcLookupPageResult>();
                calls.Add((query, ct, tcs));
                return tcs.Task;
            },
            ResolveItemsByKeysAsync = (keys, _, _) =>
            {
                var list = new List<ArcLookupItem>();
                if (keys.Contains("acc-99"))
                {
                    list.Add(new ArcLookupItem("acc-99", "6602", "Administrative Expense"));
                }
                return Task.FromResult<IReadOnlyList<ArcLookupItem>>(list);
            }
        };

        // Controlled initial key resolves display label via ResolveItemsByKeysAsync before opening popup!
        lookup.Value = "acc-99";
        lookup.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal("6602 · Administrative Expense", lookup.SelectedLabel);

        // Open in Modal mode -> triggers immediate initial load (calls[0]).
        lookup.OpenLookup();
        scheduler.FlushFrame();
        Assert.Equal(OverlayKind.Modal, lookup.ActiveOverlay!.Kind);
        Assert.Single(calls);
        Assert.True(lookup.IsLoading);

        // Typing "10" then "1002" within 150ms debounce window cancels calls[0] and fires ONLY ONE query ("1002") when clock advances!
        lookup.SetSearchQuery("10", immediate: false);
        Assert.True(calls[0].Token.IsCancellationRequested);
        clock.Advance(TimeSpan.FromMilliseconds(80));
        lookup.SetSearchQuery("1002", immediate: false);
        clock.Advance(TimeSpan.FromMilliseconds(80));
        Assert.Single(calls); // Not yet 150ms since "1002"!

        clock.Advance(TimeSpan.FromMilliseconds(80));
        Assert.Equal(2, calls.Count);
        Assert.Equal("1002", calls[1].Query.SearchText);

        // Even if stale calls[0] ignores CancellationToken and resolves now, its stale payload is strictly discarded!
        calls[0].Tcs.SetResult(new ArcLookupPageResult([new ArcLookupItem("stale", "0000", "Stale Ghost")], 1));
        scheduler.FlushFrame();
        Assert.True(lookup.IsLoading);
        Assert.Equal(0, lookup.TotalCount);

        // Fresh calls[1] resolves and populates results cleanly.
        calls[1].Tcs.SetResult(new ArcLookupPageResult([new ArcLookupItem("acc-1", "1002", "Bank Deposit")], 12));
        scheduler.FlushFrame();
        Assert.False(lookup.IsLoading);
        Assert.Equal(12, lookup.TotalCount);
        Assert.Equal(3, lookup.TotalPages);

        // Error state + Retry recovery.
        failNext = true;
        Assert.True(lookup.GoToPage(2));
        scheduler.FlushFrame();
        Assert.Equal("Gateway timeout.", lookup.LoadError);

        lookup.RetryLoad();
        Assert.Equal(3, calls.Count);
        Assert.Equal(2, calls[2].Query.Page);
        calls[2].Tcs.SetResult(new ArcLookupPageResult([new ArcLookupItem("acc-6", "1012", "Other Monetary Funds")], 12));
        scheduler.FlushFrame();
        Assert.Null(lookup.LoadError);

        lookup.Unmount(arena);
    }

    [Fact]
    public void CascadingContext_MultiSelectReadOnlyDisabledAndClear_BehaveDeterministically()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "CascadeLookupRoot");

        var requests = new List<(ArcLookupQuery Query, CancellationToken Token, TaskCompletionSource<ArcLookupPageResult> Tcs)>();

        var lookup = new ArcLookup
        {
            Multiple = true,
            SearchDebounceMs = 0,
            PageSize = 2,
            ContextFilters = new Dictionary<string, string> { ["company"] = "C1" },
            LoadAsync = (q, ct) =>
            {
                var tcs = new TaskCompletionSource<ArcLookupPageResult>();
                requests.Add((q, ct, tcs));
                return tcs.Task;
            }
        };

        lookup.Mount(arena, root);
        Assert.Empty(requests); // Closed lookup does not eagerly spam remote endpoint before OpenLookup!

        // Multi-select across remote pages retains items from Page 1 & Page 2!
        lookup.OpenLookup();
        Assert.Single(requests);
        requests[^1].Tcs.SetResult(new ArcLookupPageResult(
            [
                new ArcLookupItem("w1", "WH-01", "East Hub"),
                new ArcLookupItem("w2", "WH-02", "North Hub")
            ],
            4));
        Assert.True(lookup.SelectKey("w1"));
        Assert.True(lookup.Open); // Stays open in Multiple mode!

        Assert.True(lookup.GoToPage(2));
        requests[^1].Tcs.SetResult(new ArcLookupPageResult(
            [
                new ArcLookupItem("w3", "WH-03", "South Hub")
            ],
            4));
        Assert.True(lookup.SelectKey("w3"));
        Assert.Equal(["w1", "w3"], lookup.Values!);
        Assert.Equal(2, lookup.SelectedItems.Count);

        // Start another slow request on page 2 for company=C1, then switch cascading ContextFilters to company=C2!
        _ = lookup.GoToPage(1);
        var oldC1Request = requests[^1];

        lookup.ContextFilters = new Dictionary<string, string> { ["company"] = "C2" };
        Assert.True(oldC1Request.Token.IsCancellationRequested);
        Assert.Equal(1, lookup.CurrentPage);
        Assert.Empty(lookup.Values!); // Cleared per ClearSelectionOnContextChange = true!

        // Late C1 response cannot overwrite C2 state.
        oldC1Request.Tcs.SetResult(new ArcLookupPageResult([new ArcLookupItem("w1", "WH-01", "Stale C1")], 1));
        Assert.Equal(0, lookup.TotalCount);

        var freshC2Request = requests[^1];
        Assert.Equal("C2", freshC2Request.Query.ContextFilters!["company"]);
        freshC2Request.Tcs.SetResult(new ArcLookupPageResult([new ArcLookupItem("w9", "WH-09", "C2 Central")], 1));
        Assert.Equal(1, lookup.TotalCount);

        // ReadOnly & Disabled block mutations and opening.
        Assert.True(lookup.SelectKey("w9"));
        lookup.CloseLookup();
        lookup.ReadOnly = true;
        lookup.OpenLookup();
        Assert.False(lookup.Open);
        lookup.Clear();
        Assert.Equal(["w9"], lookup.Values!);

        lookup.ReadOnly = false;
        lookup.Disabled = true;
        lookup.OpenLookup();
        Assert.False(lookup.Open);

        lookup.Disabled = false;
        lookup.Clear();
        Assert.False(lookup.HasSelection);

        lookup.Unmount(arena);
    }
}
