using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive regression suite for GitHub Issue #45:
/// typed cell editing, sync/async/cross-field validation, row-level transactional change tracking,
/// multi-cell TSV/CSV clipboard &amp; range fill, and atomic Undo/Redo across sorting and grouping.
/// </summary>
public sealed class ArcDataGridTransactionTests
{
    private readonly record struct SkuCode(string Prefix, int Number) : IComparable<SkuCode>
    {
        public int CompareTo(SkuCode other)
        {
            var c = string.Compare(Prefix, other.Prefix, StringComparison.Ordinal);
            return c != 0 ? c : Number.CompareTo(other.Number);
        }
    }

    private static ArcDataGridValueCodec<SkuCode> CreateSkuCodec()
        => new(
            (string raw, CultureInfo _, out SkuCode value, out string? error) =>
            {
                var parts = raw.Split('-', StringSplitOptions.TrimEntries);
                if (parts.Length == 2 && parts[0].Length == 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
                {
                    value = new SkuCode(parts[0].ToUpperInvariant(), num);
                    error = null;
                    return true;
                }
                value = default;
                error = "SKU must have format XX-999.";
                return false;
            },
            (sku, _, _) => $"{sku.Prefix}-{sku.Number:D3}");

    [Fact]
    public void TypedColumns_ParseFormatSortAndBlockInvalidWrites()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "GridTypedRoot");

        var grid = new ArcDataGrid
        {
            Culture = CultureInfo.InvariantCulture,
            Columns =
            [
                new("qty", "Qty") { DataType = ArcDataGridColumnDataType.WholeNumber, Nullable = false },
                new("price", "Price") { DataType = ArcDataGridColumnDataType.Currency, CurrencySymbol = "$", DecimalPlaces = 2 },
                new("rate", "TaxRate") { DataType = ArcDataGridColumnDataType.Percent, DecimalPlaces = 1 },
                new("approved", "Approved") { DataType = ArcDataGridColumnDataType.Boolean, BooleanTrueText = "Yes", BooleanFalseText = "No" },
                new("date", "DocDate") { DataType = ArcDataGridColumnDataType.Date, FormatString = "yyyy-MM-dd" },
                new("ts", "PostedAt") { DataType = ArcDataGridColumnDataType.DateTime, FormatString = "yyyy-MM-dd HH:mm" },
                new("status", "Status")
                {
                    DataType = ArcDataGridColumnDataType.Enum,
                    EnumOptions =
                    [
                        new ArcDataGridEnumOption("D", "Draft"),
                        new ArcDataGridEnumOption("P", "Posted")
                    ]
                },
                new("voucher", "Voucher") { DataType = ArcDataGridColumnDataType.Mask, MaskPattern = "AAA-0000" },
                new("memo", "Memo") { DataType = ArcDataGridColumnDataType.Multiline },
                new("sku", "SKU") { DataType = ArcDataGridColumnDataType.Custom, ValueCodec = CreateSkuCodec() }
            ],
            Rows =
            [
                ArcDataGridRow.FromTyped(
                    "r1",
                    new Dictionary<string, ArcDataGridCellValue>
                    {
                        ["qty"] = 10,
                        ["price"] = 1250.5m,
                        ["rate"] = 13.0m,
                        ["approved"] = false,
                        ["date"] = new DateOnly(2026, 5, 1),
                        ["ts"] = new DateTime(2026, 5, 1, 9, 30, 0),
                        ["status"] = "D",
                        ["voucher"] = "INV-0042",
                        ["memo"] = "Line 1\nLine 2",
                        ["sku"] = ArcDataGridCellValue.FromCustom(new SkuCode("AB", 7))
                    })
            ]
        };

        grid.Mount(arena, root);

        Assert.Equal("10", grid.GetCellValue(0, 0));
        Assert.Equal("$1,250.50", grid.GetCellValue(0, 1));
        Assert.Equal("13.0%", grid.GetCellValue(0, 2));
        Assert.Equal("No", grid.GetCellValue(0, 3));
        Assert.Equal("2026-05-01", grid.GetCellValue(0, 4));
        Assert.Equal("2026-05-01 09:30", grid.GetCellValue(0, 5));
        Assert.Equal("Draft", grid.GetCellValue(0, 6));
        Assert.Equal("INV-0042", grid.GetCellValue(0, 7));
        Assert.Equal("Line 1\nLine 2", grid.GetCellValue(0, 8));
        Assert.Equal("AB-007", grid.GetCellValue(0, 9));

        // 1. Invalid integer input is rejected without mutating underlying value or Undo stack.
        grid.BeginEdit(0, 0);
        Assert.False(grid.TryCommitEdit("not-an-int", out var intRes));
        Assert.False(intRes.IsValid);
        Assert.Equal("10", grid.GetCellValue(0, 0));
        Assert.False(grid.CanUndo);
        Assert.False(grid.HasChanges);
        Assert.NotNull(grid.GetCellError(0, 0));
        grid.CancelEdit();

        // 2. Valid currency edit with accounting parentheses parses & formats cleanly.
        grid.BeginEdit(0, 1);
        Assert.True(grid.TryCommitEdit("($99.456)", out _));
        Assert.Equal("-$99.46", grid.GetCellValue(0, 1));
        Assert.True(grid.GetCellTypedValue(0, 1).TryGetDecimal(out var decVal));
        Assert.Equal(-99.46m, decVal);

        // 3. Mask auto-formats raw payload "glp2026" -> "GLP-2026" and rejects malformed input.
        grid.BeginEdit(0, 7);
        Assert.False(grid.TryCommitEdit("12-ABCD", out _));
        Assert.Equal("INV-0042", grid.GetCellValue(0, 7));
        Assert.True(grid.TryCommitEdit("glp2026", out _));
        Assert.Equal("GLP-2026", grid.GetCellValue(0, 7));

        // 4. Enum parses by label or code and rejects unknown option.
        grid.BeginEdit(0, 6);
        Assert.False(grid.TryCommitEdit("Archived", out _));
        Assert.True(grid.TryCommitEdit("Posted", out _));
        Assert.Equal("Posted", grid.GetCellValue(0, 6));
        Assert.Equal("P", grid.GetCellTypedValue(0, 6).ToInvariantString());

        // 5. Boolean BeginEdit toggles value directly; Custom codec parses typed struct without reflection.
        grid.BeginEdit(0, 3);
        Assert.Equal("Yes", grid.GetCellValue(0, 3));
        Assert.True(grid.GetCellTypedValue(0, 3).TryGetBoolean(out var bVal) && bVal);

        grid.BeginEdit(0, 9);
        Assert.False(grid.TryCommitEdit("BADSKU", out _));
        Assert.True(grid.TryCommitEdit("xy-42", out _));
        Assert.Equal("XY-042", grid.GetCellValue(0, 9));
        Assert.True(grid.GetCellTypedValue(0, 9).TryGetCustom<SkuCode>(out var sku));
        Assert.Equal(new SkuCode("XY", 42), sku);

        grid.Unmount(arena);
    }

    [Fact]
    public void Validation_CellCrossFieldAndAsyncRules_BlockInvalidCommitsAndLocateFirstError()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "GridValidationRoot");

        var tcs = new TaskCompletionSource<ArcValidationResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var grid = new ArcDataGrid
        {
            GroupByColumnKey = "dept",
            Columns =
            [
                new("dept", "Department"),
                new("code", "AccountCode")
                {
                    ValidationRules =
                    [
                        ArcDataGridRules.Required(),
                        ArcDataGridRules.RegexPattern(@"^[0-9]{4}$", "Account code must be 4 digits.")
                    ],
                    AsyncValidator = async (ctx, ct) =>
                    {
                        var text = ctx.CandidateValue.ToInvariantString();
                        if (text == "9999")
                        {
                            return await tcs.Task.WaitAsync(ct);
                        }
                        return ArcValidationResult.Ok;
                    }
                },
                new("debit", "Debit")
                {
                    DataType = ArcDataGridColumnDataType.Number,
                    DecimalPlaces = 2,
                    DefaultValue = 0m,
                    ValidationRules = [ArcDataGridRules.NumberRange(0m, 1_000_000m)]
                },
                new("credit", "Credit")
                {
                    DataType = ArcDataGridColumnDataType.Number,
                    DecimalPlaces = 2,
                    DefaultValue = 0m,
                    ValidationRules = [ArcDataGridRules.NumberRange(0m, 1_000_000m)]
                }
            ],
            RowValidators =
            [
                ArcDataGridRowRule.Predicate(
                    "MutualExclusiveDebitCredit",
                    "credit",
                    ctx =>
                    {
                        var d = ctx.GetTyped("debit").TryGetDecimal(out var dv) ? dv : 0m;
                        var c = ctx.GetTyped("credit").TryGetDecimal(out var cv) ? cv : 0m;
                        return !(d > 0m && c > 0m);
                    },
                    "Debit and Credit cannot both be greater than zero.")
            ],
            Rows =
            [
                new("r1", new Dictionary<string, string> { ["dept"] = "Finance", ["code"] = "1001", ["debit"] = "500.00", ["credit"] = "0.00" }),
                new("r2", new Dictionary<string, string> { ["dept"] = "Ops", ["code"] = "", ["debit"] = "0.00", ["credit"] = "500.00" })
            ]
        };

        grid.Mount(arena, root);

        // Cross-field row rule blocks setting Credit > 0 while Debit == 500.00.
        grid.BeginEdit(0, 3);
        Assert.False(grid.TryCommitEdit("120.00", out var rowRuleRes));
        Assert.False(rowRuleRes.IsValid);
        Assert.Equal("0.00", grid.GetCellValue(0, 3));
        Assert.False(grid.CanUndo);
        grid.CancelEdit();

        // Collapse "Ops" group, run ValidateAll(), and verify FocusFirstError expands group and focuses r2.code!
        grid.ToggleGroup("Ops");
        var summary = grid.ValidateAll();
        Assert.False(summary.IsValid);
        Assert.Single(summary.Errors);
        Assert.Equal("r2", summary.Errors[0].RowId);
        Assert.Equal("code", summary.Errors[0].ColumnKey);

        Assert.True(grid.FocusFirstError());
        Assert.Equal(1, grid.SelectedRow);
        Assert.Equal(1, grid.SelectedCol);

        // Non-blocking AsyncValidator: commit "9999" enters validating state without writing prematurely; rejecting on background thread marshals cleanly via PostToFrame.
        using var failedSignal = new ManualResetEventSlim(false);
        grid.OnValidationFailed = _ => failedSignal.Set();

        grid.BeginEdit(0, 1);
        Assert.True(grid.TryCommitEdit("9999", out _));
        Assert.True(grid.IsCellValidating("r1", "code"));
        Assert.Equal("1001", grid.GetCellValue("r1", "code"));

        var worker = new Thread(() => tcs.SetResult(ArcValidationResult.Error("Account 9999 is frozen on server.")))
        {
            IsBackground = true
        };
        worker.Start();
        worker.Join();
        for (var spin = 0; spin < 200 && !failedSignal.IsSet; spin++)
        {
            Thread.Yield();
            scheduler.FlushFrame();
        }

        Assert.True(failedSignal.IsSet);
        Assert.False(grid.IsCellValidating("r1", "code"));
        Assert.Equal("1001", grid.GetCellValue("r1", "code"));
        Assert.Equal("Account 9999 is frozen on server.", grid.GetCellError("r1", "code"));
        Assert.False(grid.CanUndo);

        grid.Unmount(arena);
    }

    [Fact]
    public void TransactionalCrud_ChangeTrackingSnapshots_AcceptAndRejectChanges()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "GridTxRoot");

        var grid = new ArcDataGrid
        {
            Columns =
            [
                new("item", "Item") { DefaultValue = "New Item" },
                new("amount", "Amount") { DataType = ArcDataGridColumnDataType.Number, DecimalPlaces = 2, DefaultValue = 10m }
            ],
            Rows =
            [
                new("r1", new Dictionary<string, string> { ["item"] = "Paper", ["amount"] = "25.00" }),
                new("r2", new Dictionary<string, string> { ["item"] = "Toner", ["amount"] = "80.00" })
            ]
        };

        grid.Mount(arena, root);
        Assert.False(grid.HasChanges);
        Assert.Equal(ArcDataGridRowState.Unchanged, grid.GetRowState("r1"));

        // 1. Modify r1 -> Modified; editing back to 25.00 restores Unchanged automatically.
        Assert.True(grid.SetCellTypedValue("r1", "amount", 30m, out _));
        Assert.Equal(ArcDataGridRowState.Modified, grid.GetRowState("r1"));
        Assert.True(grid.SetCellTypedValue("r1", "amount", 25m, out _));
        Assert.Equal(ArcDataGridRowState.Unchanged, grid.GetRowState("r1"));
        Assert.False(grid.HasChanges);

        // 2. Apply Modified (r1), Deleted (r2), and Added (r3).
        Assert.True(grid.SetCellTypedValue("r1", "amount", 45.5m, out _));
        Assert.True(grid.RemoveRowById("r2"));
        var added = grid.AddRow("r3");
        Assert.Equal("New Item", added.GetCellValue("item"));
        Assert.Equal("10.00", added.GetCellValue("amount"));

        var changes = grid.GetChanges();
        Assert.True(changes.HasChanges);
        Assert.Equal(3, changes.TotalCount);
        Assert.Single(changes.AddedRows);
        Assert.Single(changes.ModifiedRows);
        Assert.Single(changes.DeletedRows);

        var mod = changes.ModifiedRows[0];
        Assert.Equal("r1", mod.RowId);
        Assert.Equal("25.00", mod.OriginalCells["amount"]);
        Assert.Equal("45.50", mod.CurrentCells["amount"]);
        Assert.Equal(["amount"], mod.ModifiedColumns);

        // 3. RejectChanges restores exact baseline (r1=25.00, r2 restored, r3 removed).
        grid.RejectChanges();
        Assert.False(grid.HasChanges);
        Assert.Equal(2, grid.VisibleRowCount);
        Assert.Equal("25.00", grid.GetCellValue("r1", "amount"));
        Assert.Equal("80.00", grid.GetCellValue("r2", "amount"));
        Assert.False(grid.CanUndo);

        // 4. Re-apply changes and AcceptChanges commits new baseline.
        Assert.True(grid.SetCellTypedValue("r1", "amount", 60m, out _));
        Assert.True(grid.RemoveRowById("r2"));
        _ = grid.AddRow("r4", new Dictionary<string, ArcDataGridCellValue> { ["item"] = "Stapler", ["amount"] = 15m });

        grid.AcceptChanges();
        Assert.False(grid.HasChanges);
        Assert.Equal(2, grid.VisibleRowCount);
        Assert.Equal(ArcDataGridRowState.Unchanged, grid.GetRowState("r1"));
        Assert.Equal(ArcDataGridRowState.Unchanged, grid.GetRowState("r4"));
        Assert.Equal("60.00", grid.GetCellValue("r1", "amount"));
        Assert.Equal("Stapler", grid.GetCellValue("r4", "item"));

        grid.Unmount(arena);
    }

    [Fact]
    public void AtomicUndoRedo_MultiCellClipboardAndFill_PreserveRowIdentityAcrossSortAndGrouping()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        var grid = new ArcDataGrid
        {
            Columns =
            [
                new("idCode", "Code") { ReadOnly = true },
                new("cat", "Category"),
                new("qty", "Qty")
                {
                    DataType = ArcDataGridColumnDataType.WholeNumber,
                    CanEditPredicate = ctx => ctx.RowId != "locked"
                }
            ],
            Rows =
            [
                new("r1", new Dictionary<string, string> { ["idCode"] = "C-01", ["cat"] = "A", ["qty"] = "10" }),
                new("r2", new Dictionary<string, string> { ["idCode"] = "C-02", ["cat"] = "B", ["qty"] = "20" }),
                new("locked", new Dictionary<string, string> { ["idCode"] = "C-03", ["cat"] = "A", ["qty"] = "99" })
            ]
        };

        session.Mount(grid);
        session.RenderFrame(16.0);

        // Paste a 3x3 TSV matrix at (0, 0): column 0 is ReadOnly (3 skipped), row "locked" col "qty" is conditionally non-editable (1 skipped).
        var pasteResult = grid.PasteText("X1\tAlpha\t100\nX2\tBeta\t200\nX3\tAlpha\t300", startRow: 0, startCol: 0);
        Assert.Equal(5, pasteResult.AppliedCount);
        Assert.Equal(4, pasteResult.SkippedReadOnlyCount);
        Assert.Equal(0, pasteResult.RejectedInvalidCount);
        Assert.Equal("C-01", grid.GetCellValue("r1", "idCode"));
        Assert.Equal("100", grid.GetCellValue("r1", "qty"));
        Assert.Equal("200", grid.GetCellValue("r2", "qty"));
        Assert.Equal("99", grid.GetCellValue("locked", "qty"));
        Assert.Equal(1, grid.UndoCount); // Entire multi-cell paste is ONE atomic Undo entry!

        // Sort descending by qty and group by Category — then Undo via Ctrl+Z and verify row identity never scrambles!
        grid.SortBy("qty"); // Ascending
        grid.SortBy("qty"); // Descending
        grid.GroupByColumnKey = "cat";
        session.RenderFrame(16.0);

        session.Context.Focus.Focus(grid.RootNode);
        window.SimulateKeyDown(VirtualKey.Z, KeyModifiers.Control);
        session.RenderFrame(16.0);

        Assert.Equal("10", grid.GetCellValue("r1", "qty"));
        Assert.Equal("20", grid.GetCellValue("r2", "qty"));
        Assert.Equal("A", grid.GetCellValue("r1", "cat"));
        Assert.Equal("B", grid.GetCellValue("r2", "cat"));
        Assert.False(grid.HasChanges);

        // Redo via Ctrl+Y restores all 5 cells atomically even while sorted & grouped!
        window.SimulateKeyDown(VirtualKey.Y, KeyModifiers.Control);
        session.RenderFrame(16.0);

        Assert.Equal("100", grid.GetCellValue("r1", "qty"));
        Assert.Equal("200", grid.GetCellValue("r2", "qty"));
        Assert.Equal("Alpha", grid.GetCellValue("r1", "cat"));
        Assert.Equal("Beta", grid.GetCellValue("r2", "cat"));

        // Copy range & FillDown also participate in atomic Undo/Redo.
        grid.GroupByColumnKey = null;
        grid.SortBy(null);
        grid.SelectRange(0, 1, 1, 1);
        Assert.Equal("Alpha\nBeta", grid.CopySelectionTsv());
        grid.FillDown();
        Assert.Equal("Alpha", grid.GetCellValue("r2", "cat"));
        Assert.True(grid.Undo());
        Assert.Equal("Beta", grid.GetCellValue("r2", "cat"));
    }

    [Fact]
    public void CustomCellAndEditorTemplates_MountCommitAndUnmountWithZeroLeaks()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var baselineNodes = session.Arena.ActiveCount;

        Action<ArcDataGridCellValue>? capturedCommit = null;

        var grid = new ArcDataGrid
        {
            Columns =
            [
                new("score", "Score")
                {
                    DataType = ArcDataGridColumnDataType.WholeNumber,
                    CellTemplate = ctx => new ArcBadge { Text = $"Score:{ctx.DisplayText}" },
                    EditorFactory = ctx =>
                    {
                        capturedCommit = ctx.CommitTyped;
                        return new ArcBadge { Text = $"Editing:{ctx.InitialDraft}" };
                    }
                }
            ],
            Rows = [new("r1", new Dictionary<string, string> { ["score"] = "42" })]
        };

        session.Mount(grid);
        session.RenderFrame(16.0);

        grid.BeginEdit(0, 0);
        session.RenderFrame(16.0);
        Assert.True(grid.IsEditing);
        Assert.NotNull(capturedCommit);

        capturedCommit!(88);
        session.RenderFrame(16.0);
        Assert.False(grid.IsEditing);
        Assert.Equal("88", grid.GetCellValue("r1", "score"));

        grid.Unmount(session.Arena);
        Assert.Equal(baselineNodes, session.Arena.ActiveCount);
    }
}
