using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for GitHub Issue #49 (<see cref="ArcDataGrid"/> enterprise features):
/// 10,000-row viewport virtualization, frozen left/right columns &amp; frozen top rows, column resize/visibility
/// &amp; AOT JSON layout persistence, header/condition filtering + multi-column grouping + live aggregations,
/// server-side remote pagination with stale cancellation, and lazy-loaded expandable row details.
/// </summary>
public sealed class ArcDataGridEnterpriseTests
{
    [Fact]
    public void TenThousandRows_VirtualizeWithinBoundedNodeBudget_AndPreserveIdentityAcrossScrollSortAndEdit()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();

        var rows = new ArcDataGridRow[10_000];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = new ArcDataGridRow(
                $"r-{i:D5}",
                new Dictionary<string, string>
                {
                    ["code"] = $"SKU-{i:D5}",
                    ["amount"] = ((i % 500) + 10).ToString(CultureInfo.InvariantCulture)
                });
        }

        var grid = new ArcDataGrid
        {
            VirtualizeRows = true,
            ViewportHeightPx = 320f,
            OverscanRows = 3,
            Columns =
            [
                new("code", "SKU", 140f),
                new("amount", "Amount", 120f) { DataType = ArcDataGridColumnDataType.WholeNumber }
            ],
            Rows = rows
        };

        var beforeNodes = session.Arena.ActiveCount;
        session.Mount(grid);
        session.RenderFrame(16.0);

        // Only viewport + overscan rows (~14 rows) are mounted out of 10,000 total rows!
        Assert.Equal(10_000, grid.TotalVisualRowCount);
        Assert.InRange(grid.MountedVisualRowCount, 1, 20);
        Assert.True(session.Arena.ActiveCount - beforeNodes < 400, $"Expected < 400 mounted nodes for 10,000 virtualized rows, got {session.Arena.ActiveCount - beforeNodes}.");

        // Scroll straight to row 5,000, edit its amount, sort descending, and verify row identity & edit stay exact!
        grid.ScrollToRow(5_000);
        session.RenderFrame(16.0);
        Assert.InRange(grid.MountedVisualRowCount, 1, 22);

        grid.BeginEdit(5_000, 1);
        Assert.True(grid.TryCommitEdit("999999", out _));
        grid.SortBy("amount"); // Ascending
        grid.SortBy("amount"); // Descending -> r-05000 should now sit at index 0!
        grid.SetVerticalScrollOffset(0f);
        session.RenderFrame(16.0);

        Assert.Equal("r-05000", grid.GetRowIdAt(0));
        Assert.Equal("999999", grid.GetCellValue(0, 1));
    }

    [Fact]
    public void FrozenColumnsAndTopRows_ResizeVisibilityAndAotLayoutJsonPersistence_RoundTripCleanly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "GridLayoutRoot");

        var rows = new ArcDataGridRow[200];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = new ArcDataGridRow($"row-{i}", new Dictionary<string, string>
            {
                ["id"] = $"ID-{i}",
                ["region"] = i % 2 == 0 ? "East" : "West",
                ["name"] = $"Item {i}",
                ["secret"] = "Hidden",
                ["total"] = "100"
            });
        }

        var grid = new ArcDataGrid
        {
            ViewportHeightPx = 240f,
            Columns =
            [
                new("id", "ID", 90f) { Pin = ArcDataGridColumnPin.Left },
                new("region", "Region", 110f),
                new("name", "Name", 150f),
                new("secret", "Internal", 120f),
                new("total", "Total", 110f) { Pin = ArcDataGridColumnPin.Right }
            ],
            Rows = rows
        };

        grid.Mount(arena, root);

        // Pin row-0 to top, scroll vertically deep into the table, and confirm row-0 remains in frozen top rows!
        Assert.True(grid.PinRowTop("row-0"));
        grid.SetVerticalScrollOffset(3_000f);
        grid.SetHorizontalScrollOffset(180f);
        Assert.Equal(["row-0"], grid.GetFrozenTopRowIds());
        Assert.Equal(ArcDataGridColumnPin.Left, grid.GetColumnPin("id"));
        Assert.Equal(ArcDataGridColumnPin.Right, grid.GetColumnPin("total"));

        // Resize "name", hide "secret", reorder columns, configure multi-sort & multi-group, then persist to JSON!
        Assert.True(grid.ResizeColumn("name", 260f));
        Assert.True(grid.SetColumnVisible("secret", false));
        Assert.True(grid.MoveColumn(2, 1));
        grid.SetSorts(
        [
            new ArcDataGridSortDescriptor("region", ArcDataGridSortDirection.Ascending),
            new ArcDataGridSortDescriptor("name", ArcDataGridSortDirection.Descending)
        ]);
        grid.GroupByColumnKeys = ["region"];

        var layoutJson = grid.SaveLayoutJson();

        // Restore into a fresh grid and verify all persisted layout & sort/group attributes!
        var restored = new ArcDataGrid
        {
            Columns =
            [
                new("id", "ID", 90f),
                new("region", "Region", 110f),
                new("name", "Name", 150f),
                new("secret", "Internal", 120f),
                new("total", "Total", 110f)
            ],
            Rows = rows
        };
        restored.Mount(arena, root);
        Assert.True(restored.LoadLayoutJson(layoutJson));
        Assert.Equal(260f, restored.GetColumnWidth("name"));
        Assert.False(restored.IsColumnVisible("secret"));
        var visCols = restored.GetVisibleColumns();
        Assert.Equal(4, visCols.Count);
        Assert.Equal(ArcDataGridColumnPin.Left, restored.GetColumnPin(visCols[0].Key));
        Assert.Equal(ArcDataGridColumnPin.Right, restored.GetColumnPin(visCols[^1].Key));
        Assert.Equal(2, restored.SortDescriptors.Count);
        Assert.Equal(["region"], restored.GroupByColumnKeys!);

        grid.Unmount(arena);
        restored.Unmount(arena);
    }

    [Fact]
    public void FilteringMultiColumnGroupingAndAggregations_RecomputeLiveOnFilterAndEdit()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "GridAggRoot");

        var grid = new ArcDataGrid
        {
            Culture = CultureInfo.InvariantCulture,
            GroupByColumnKeys = ["region", "dept"],
            Columns =
            [
                new("region", "Region"),
                new("dept", "Dept"),
                new("qty", "Qty") { DataType = ArcDataGridColumnDataType.WholeNumber },
                new("amount", "Amount") { DataType = ArcDataGridColumnDataType.Number, DecimalPlaces = 2 }
            ],
            Aggregations =
            [
                new("qty", ArcDataGridAggregationKind.Sum, Label: "Sum", DecimalPlaces: 0),
                new("amount", ArcDataGridAggregationKind.Sum, Label: "Total", DecimalPlaces: 2, Prefix: "$"),
                new("amount", ArcDataGridAggregationKind.Average, Label: "Avg", DecimalPlaces: 2, Prefix: "$")
            ],
            Rows =
            [
                new("r1", new Dictionary<string, string> { ["region"] = "East", ["dept"] = "Sales", ["qty"] = "10", ["amount"] = "100.00" }),
                new("r2", new Dictionary<string, string> { ["region"] = "East", ["dept"] = "Sales", ["qty"] = "20", ["amount"] = "300.00" }),
                new("r3", new Dictionary<string, string> { ["region"] = "West", ["dept"] = "R&D", ["qty"] = "5", ["amount"] = "50.00" })
            ]
        };

        grid.Mount(arena, root);

        Assert.Equal("Sum: 35", grid.GetColumnSummaryText("qty"));
        Assert.Equal("Total: $450.00 | Avg: $150.00", grid.GetColumnSummaryText("amount"));

        // Filter region in [East] AND qty >= 15 -> only r2 (qty=20, amount=300) matches!
        grid.SetColumnFilter(new ArcDataGridFilterClause("region", ArcDataGridFilterOperator.InValues, SelectedValues: ["East"]));
        grid.SetColumnFilter(new ArcDataGridFilterClause("qty", ArcDataGridFilterOperator.GreaterOrEqual, Value: "15"));

        Assert.Equal(1, grid.VisibleRowCount);
        Assert.Equal("Sum: 20", grid.GetColumnSummaryText("qty"));
        Assert.Equal("Total: $300.00 | Avg: $300.00", grid.GetColumnSummaryText("amount"));

        // Editing r2 amount to 500.00 updates aggregations immediately!
        Assert.True(grid.SetCellTypedValue("r2", "amount", 500m, out _));
        Assert.Equal("Total: $500.00 | Avg: $500.00", grid.GetColumnSummaryText("amount"));

        // ClearAllFilters restores all 3 rows with updated total (100 + 500 + 50 = 650).
        grid.ClearAllFilters();
        Assert.Equal(3, grid.VisibleRowCount);
        Assert.Equal("Total: $650.00 | Avg: $216.67", grid.GetColumnSummaryText("amount"));

        grid.Unmount(arena);
    }

    [Fact]
    public async Task RemoteServerModeAndLazyRowDetails_CancelStaleRequestsHandleErrorsAndUnmountZeroLeak()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        SynchronizationContext.SetSynchronizationContext(null);

        var remoteCalls = new List<(ArcDataGridRemoteQuery Query, CancellationToken Token, TaskCompletionSource<ArcDataGridRemoteResult> Tcs)>();
        var failNextRemote = false;
        var failFirstDetail = true;

        var grid = new ArcDataGrid
        {
            RemotePageSize = 2,
            Columns =
            [
                new("code", "Code"),
                new("amount", "Amount") { DataType = ArcDataGridColumnDataType.Number }
            ],
            RemoteLoadAsync = (q, ct) =>
            {
                if (failNextRemote)
                {
                    failNextRemote = false;
                    return Task.FromException<ArcDataGridRemoteResult>(new InvalidOperationException("502 Bad Gateway"));
                }
                var tcs = new TaskCompletionSource<ArcDataGridRemoteResult>();
                remoteCalls.Add((q, ct, tcs));
                return tcs.Task;
            },
            LoadRowDetailAsync = (ctx, _) =>
            {
                if (failFirstDetail)
                {
                    failFirstDetail = false;
                    return Task.FromException<WowComponent>(new InvalidOperationException("Detail service offline"));
                }
                return Task.FromResult<WowComponent>(new ArcBadge { Text = $"Detail for {ctx.RowId}" });
            }
        };

        var baseNodes = session.Arena.ActiveCount;
        session.Mount(grid);
        session.RenderFrame(16.0);

        // Initial remote page 1 request started on mount.
        Assert.Single(remoteCalls);
        Assert.True(grid.IsRemoteLoading);

        // Sorting while page 1 is in flight cancels remoteCalls[0] and fires remoteCalls[1] with sort descriptor!
        grid.SortBy("amount");
        Assert.True(remoteCalls[0].Token.IsCancellationRequested);
        Assert.Equal(2, remoteCalls.Count);
        Assert.Single(remoteCalls[1].Query.Sorts);

        // Out-of-order stale response from remoteCalls[0] is strictly ignored!
        remoteCalls[0].Tcs.SetResult(new ArcDataGridRemoteResult([new("stale", new Dictionary<string, string> { ["code"] = "STALE" })], 1));
        Assert.True(grid.IsRemoteLoading);

        // Fresh response lands cleanly.
        remoteCalls[1].Tcs.SetResult(new ArcDataGridRemoteResult(
            [
                new("p1-a", new Dictionary<string, string> { ["code"] = "A-01", ["amount"] = "100" }),
                new("p1-b", new Dictionary<string, string> { ["code"] = "A-02", ["amount"] = "200" })
            ],
            TotalCount: 5,
            ServerSummaryTotals: new Dictionary<string, string> { ["amount"] = "$1,500.00" }));
        session.RenderFrame(16.0);

        Assert.False(grid.IsRemoteLoading);
        Assert.Equal(5, grid.RemoteTotalCount);
        Assert.Equal(3, grid.RemoteTotalPages);
        Assert.Equal("$1,500.00", grid.GetColumnSummaryText("amount"));

        // Remote failure + Retry recovery on page 2.
        failNextRemote = true;
        Assert.False(await grid.GoToRemotePageAsync(2));
        Assert.Equal("502 Bad Gateway", grid.RemoteError);

        var retryTask = grid.RetryRemoteLoadAsync();
        remoteCalls[^1].Tcs.SetResult(new ArcDataGridRemoteResult(
            [new("p2-a", new Dictionary<string, string> { ["code"] = "B-01", ["amount"] = "300" })],
            TotalCount: 5));
        await retryTask;
        session.RenderFrame(16.0);
        Assert.Null(grid.RemoteError);
        Assert.Equal("p2-a", grid.GetRowIdAt(0));

        // Lazy row detail: first expand fails, RetryRowDetail succeeds and mounts child component!
        Assert.True(grid.ExpandRowDetail("p2-a"));
        session.RenderFrame(16.0);
        Assert.Equal("Detail service offline", grid.GetRowDetailError("p2-a"));

        grid.RetryRowDetail("p2-a");
        session.RenderFrame(16.0);
        Assert.Null(grid.GetRowDetailError("p2-a"));
        Assert.NotNull(grid.GetRowDetailComponent("p2-a"));

        grid.Unmount(session.Arena);
        Assert.Equal(baseNodes, session.Arena.ActiveCount);
    }
}
