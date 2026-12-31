using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Desktop;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for GitHub Issue #48 (<see cref="ArcRecordEditor"/>):
/// Add/Edit/View modes, snapshot-based dirty tracking &amp; revert, guarded record switching / close confirmation,
/// detail CRUD / search / totals, unified header + detail validation summary &amp; focus, zero-reflection POCO
/// &amp; dictionary adapters, and re-entrancy-safe asynchronous save state machine.
/// </summary>
public sealed class ArcRecordEditorTests
{
    private sealed class OrderHeaderDto
    {
        public string OrderId { get; set; } = string.Empty;
        public string Customer { get; set; } = string.Empty;
        public string Memo { get; set; } = string.Empty;
    }

    private sealed record OrderLineDto(string Id, string Sku, int Qty, decimal Amount);

    private static ArcRecordModelAdapter<OrderHeaderDto, OrderLineDto> CreateOrderAdapter()
        => new(
            recordIdGetter: h => h.OrderId,
            headerExtractor: h => new Dictionary<string, string>
            {
                ["customer"] = h.Customer,
                ["memo"] = h.Memo
            },
            headerApplier: (h, fields) =>
            {
                h.Customer = fields.TryGetValue("customer", out var c) ? c : string.Empty;
                h.Memo = fields.TryGetValue("memo", out var m) ? m : string.Empty;
            },
            lineExtractor: (line, _) => ArcDataGridRow.FromTyped(
                line.Id,
                new Dictionary<string, ArcDataGridCellValue>
                {
                    ["sku"] = line.Sku,
                    ["qty"] = line.Qty,
                    ["amount"] = line.Amount
                }),
            lineFactory: row => new OrderLineDto(
                row.Id,
                row.GetCellValue("sku"),
                int.TryParse(row.GetCellValue("qty"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) ? q : 0,
                decimal.TryParse(row.GetCellValue("amount").TrimStart('$'), NumberStyles.Number, CultureInfo.InvariantCulture, out var a) ? a : 0m));

    [Fact]
    public async Task ModesDirtyTrackingRevertAndGuardedRecordSwitching_WorkAcrossMasterAndDetail()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        SynchronizationContext.SetSynchronizationContext(null);

        var dirtyEvents = new List<bool>();
        var nextDecision = ArcRecordLeaveDecision.Stay;

        var editor = new ArcRecordEditor
        {
            Title = "Sales Order",
            HeaderSchema = new ArcFormSchema
            {
                Fields =
                [
                    new() { Key = "customer", Label = "Customer", FieldType = ArcFormSchemaFieldType.Text, Required = true },
                    new() { Key = "memo", Label = "Memo", FieldType = ArcFormSchemaFieldType.Text }
                ]
            },
            DetailColumns =
            [
                new("sku", "SKU") { ValidationRules = [ArcDataGridRules.Required()] },
                new("qty", "Qty") { DataType = ArcDataGridColumnDataType.WholeNumber, DefaultValue = 1 },
                new("amount", "Amount") { DataType = ArcDataGridColumnDataType.Number, DecimalPlaces = 2, DefaultValue = 0m }
            ],
            DetailAggregations =
            [
                new("sku", "Count", ArcRecordAggregationKind.Count),
                new("amount", "Total", ArcRecordAggregationKind.Sum, DecimalPlaces: 2)
            ],
            OnDirtyChanged = d => dirtyEvents.Add(d),
            OnConfirmLeaveAsync = _ => Task.FromResult(nextDecision)
        };

        var adapter = CreateOrderAdapter();
        editor.LoadModel(
            new OrderHeaderDto { OrderId = "SO-100", Customer = "Acme", Memo = "Initial" },
            [
                new OrderLineDto("l1", "ITEM-A", 2, 100m),
                new OrderLineDto("l2", "ITEM-B", 3, 250m)
            ],
            adapter,
            ArcRecordEditMode.Edit);

        session.Mount(editor);
        session.RenderFrame(16.0);

        Assert.False(editor.IsDirty);
        Assert.Equal("SO-100", editor.RecordId);

        // 1. View mode blocks both header and detail mutations!
        editor.SetMode(ArcRecordEditMode.View);
        Assert.True(editor.IsReadOnlyMode);
        Assert.False(editor.SetHeaderValue("customer", "Blocked"));
        Assert.Null(editor.AddDetailRow());
        Assert.Equal("Acme", editor.GetHeaderValue("customer"));

        // 2. Edit mode allows mutations, updates IsDirty, and RevertChanges restores exact baseline draft!
        editor.SetMode(ArcRecordEditMode.Edit);
        Assert.True(editor.SetHeaderValue("memo", "Updated memo"));
        Assert.True(editor.IsDirty);
        Assert.Contains(true, dirtyEvents);

        var nextDoc = new ArcRecordDocument
        {
            RecordId = "SO-200",
            HeaderFields = new Dictionary<string, string> { ["customer"] = "Beta Corp", ["memo"] = "" },
            DetailRows = []
        };

        // Leave decision = Stay prevents losing dirty draft!
        nextDecision = ArcRecordLeaveDecision.Stay;
        Assert.False(await editor.TrySwitchRecordAsync(nextDoc));
        Assert.Equal("SO-100", editor.RecordId);
        Assert.Equal("Updated memo", editor.GetHeaderValue("memo"));

        // RevertChanges restores baseline and clears IsDirty.
        editor.RevertChanges();
        Assert.False(editor.IsDirty);
        Assert.Equal("Initial", editor.GetHeaderValue("memo"));

        // Modify again, then DiscardAndProceed allows switching to SO-200!
        Assert.NotNull(editor.AddDetailRow("l3", new Dictionary<string, ArcDataGridCellValue> { ["sku"] = "ITEM-C", ["qty"] = 1, ["amount"] = 50m }));
        Assert.True(editor.IsDirty);
        nextDecision = ArcRecordLeaveDecision.DiscardAndProceed;
        Assert.True(await editor.TrySwitchRecordAsync(nextDoc));
        Assert.Equal("SO-200", editor.RecordId);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public async Task DetailCrudSearchTotalsValidationFocusAndAsyncSaveStateMachine_PreventDoubleSubmitAndPreserveDraftOnFailure()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        SynchronizationContext.SetSynchronizationContext(null);

        var saveGate = new TaskCompletionSource<ArcRecordSaveResult>();
        var saveCallCount = 0;

        var editor = new ArcRecordEditor
        {
            Mode = ArcRecordEditMode.Add,
            HeaderSchema = new ArcFormSchema
            {
                Fields =
                [
                    new() { Key = "vendor", Label = "Vendor", FieldType = ArcFormSchemaFieldType.Text, Required = true }
                ]
            },
            DetailColumns =
            [
                new("sku", "SKU") { ValidationRules = [ArcDataGridRules.Required()] },
                new("amount", "Amount")
                {
                    DataType = ArcDataGridColumnDataType.Number,
                    DecimalPlaces = 2,
                    DefaultValue = 10m,
                    ValidationRules = [ArcDataGridRules.NumberRange(1m, 100000m)]
                }
            ],
            DetailAggregations =
            [
                new("amount", "Total", ArcRecordAggregationKind.Sum, DecimalPlaces: 2, Prefix: "$")
            ],
            OnSaveAsync = async (_, ct) =>
            {
                Interlocked.Increment(ref saveCallCount);
                return await saveGate.Task.WaitAsync(ct);
            }
        };

        editor.BeginNewRecord("DRAFT-1");
        session.Mount(editor);
        session.RenderFrame(16.0);

        // Detail CRUD: Add, Insert, Duplicate, FindNextDetail.
        _ = editor.AddDetailRow("r1", new Dictionary<string, ArcDataGridCellValue> { ["sku"] = "SKU-ALPHA", ["amount"] = 100m });
        _ = editor.InsertDetailRow(0, "r0", new Dictionary<string, ArcDataGridCellValue> { ["sku"] = "", ["amount"] = 50m }); // Invalid empty SKU!
        _ = editor.DuplicateDetailRow(1);
        Assert.Equal(3, editor.DetailGrid.VisibleRowCount);

        Assert.True(editor.FindNextDetail("ALPHA"));
        Assert.Equal(1, editor.DetailGrid.SelectedRow);

        // Validation catches BOTH missing Header "vendor" AND empty Detail row 0 "sku", and FocusValidationIssue locates the cell!
        Assert.False(editor.ValidateAll());
        Assert.Equal(2, editor.ValidationIssues.Length);
        Assert.False(editor.ValidationIssues[0].IsDetailError);
        Assert.True(editor.ValidationIssues[1].IsDetailError);

        Assert.True(editor.FocusValidationIssue(1));
        Assert.Equal(0, editor.DetailGrid.SelectedRow);
        Assert.Equal(0, editor.DetailGrid.SelectedCol);

        // Fix validation errors so save can proceed.
        Assert.True(editor.SetHeaderValue("vendor", "Northstar Silicon"));
        Assert.True(editor.DetailGrid.SetCellTypedValue("r0", "sku", "SKU-ZERO", out _));

        // Start async save: concurrent duplicate SaveAsync is rejected and mutations are locked while saving!
        var firstSaveTask = editor.SaveAsync();
        Assert.True(editor.IsSaving);
        Assert.Equal(ArcRecordSaveState.Saving, editor.SaveState);
        Assert.False(await editor.SaveAsync()); // Anti-double-submit!
        Assert.Equal(1, saveCallCount);
        Assert.False(editor.SetHeaderValue("vendor", "MutatedWhileSaving"));

        // 1st attempt fails -> draft stays 100% intact, IsDirty stays true, SaveState == Failed!
        saveGate.SetResult(ArcRecordSaveResult.Fail("503 Service Unavailable"));
        Assert.False(await firstSaveTask);
        session.RenderFrame(16.0);
        Assert.Equal(ArcRecordSaveState.Failed, editor.SaveState);
        Assert.Equal("503 Service Unavailable", editor.SaveErrorMessage);
        Assert.True(editor.IsDirty);
        Assert.Equal("Northstar Silicon", editor.GetHeaderValue("vendor"));
        Assert.Equal(3, editor.DetailGrid.VisibleRowCount);

        // Retry succeeds -> clears IsDirty, transitions Add -> Edit, and updates SaveState == Succeeded!
        saveGate = new TaskCompletionSource<ArcRecordSaveResult>();
        var retryTask = editor.SaveAsync();
        saveGate.SetResult(ArcRecordSaveResult.Ok());
        Assert.True(await retryTask);
        session.RenderFrame(16.0);
        Assert.Equal(2, saveCallCount);
        Assert.Equal(ArcRecordSaveState.Succeeded, editor.SaveState);
        Assert.Null(editor.SaveErrorMessage);
        Assert.False(editor.IsDirty);
        Assert.Equal(ArcRecordEditMode.Edit, editor.Mode);
    }
}
