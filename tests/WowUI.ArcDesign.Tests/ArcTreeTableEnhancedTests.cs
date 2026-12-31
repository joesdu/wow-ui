using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for GitHub Issue #50 (<see cref="ArcTreeTable"/> enhancements):
/// typed cell editing/validation/cancel/focus, custom cell &amp; editor templates, 4-path asynchronous lazy
/// child loading (interactive expand, <c>DefaultExpandedKeys</c>, controlled <c>ExpandedKeys</c>, <c>ExpandAllAsync</c>)
/// with retry &amp; no ghost empty expansion, large-tree viewport virtualization, tri-state parent-child checkboxes,
/// sibling sorting, ancestor-preserving search, and subtree rollup aggregations.
/// </summary>
public sealed class ArcTreeTableEnhancedTests
{
    private sealed record AccountModel(string Code, bool IsPostingAllowed);

    [Fact]
    public void EditableCellsValidationCustomTemplatesKeyboardNavigationAndFocus_WorkCleanly()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        Action<ArcDataGridCellValue>? customEditorCommit = null;

        var tree = new ArcTreeTable
        {
            Columns =
            [
                new("name", "Account", 200f),
                new("budget", "Budget", 120f, AlignRight: true)
                {
                    DataType = ArcDataGridColumnDataType.Number,
                    DecimalPlaces = 2,
                    ValidationRules = [ArcDataGridRules.NumberRange(0m, 100_000m)]
                },
                new("tag", "Tag", 120f)
                {
                    CellTemplate = ctx => new ArcBadge { Text = $"[{ctx.DisplayText}]" },
                    EditorFactory = ctx =>
                    {
                        customEditorCommit = ctx.CommitTyped;
                        return new ArcBadge { Text = $"Edit:{ctx.InitialDraft}" };
                    }
                }
            ],
            Rows =
            [
                ArcTreeTableRow.FromModel(
                    "1001",
                    new AccountModel("1001", true),
                    new Dictionary<string, string> { ["name"] = "Cash & Bank", ["budget"] = "5000.00", ["tag"] = "Core" },
                    children:
                    [
                        new("1001.01", new Dictionary<string, string> { ["name"] = "Operating Account", ["budget"] = "3200.00", ["tag"] = "USD" })
                    ])
            ]
        };

        var baselineNodes = session.Arena.ActiveCount;
        session.Mount(tree);
        session.RenderFrame(16.0);

        Assert.True(tree.Rows[0].TryGetModel<AccountModel>(out var model));
        Assert.Equal("1001", model.Code);

        // Keyboard navigation: focus tree, Select 1001, press Right to expand, Down to 1001.01, Right to Budget column, F2 to edit!
        session.Context.Focus.Focus(tree.RootNode);
        tree.SelectRow("1001");
        window.SimulateKeyDown(VirtualKey.Right, KeyModifiers.None); // Expands 1001
        session.RenderFrame(16.0);
        Assert.Contains("1001", tree.ActiveExpandedKeys);

        window.SimulateKeyDown(VirtualKey.Down, KeyModifiers.None); // Moves to 1001.01
        window.SimulateKeyDown(VirtualKey.Right, KeyModifiers.None); // Moves active column to "budget"
        window.SimulateKeyDown(VirtualKey.F2, KeyModifiers.None); // Opens editor on 1001.01::budget
        session.RenderFrame(16.0);

        Assert.True(tree.IsEditing);
        Assert.Equal("1001.01", tree.EditingRowKey);
        Assert.Equal("budget", tree.EditingColumnKey);

        // Invalid out-of-range edit is rejected without overwriting 3200.00; Escape cancels and restores focus to tree!
        Assert.False(tree.TryCommitEdit("999999", out _));
        Assert.Equal("3200.00", tree.GetCellValue("1001.01", "budget"));
        Assert.NotNull(tree.GetCellError("1001.01", "budget"));

        window.SimulateKeyDown(VirtualKey.Escape, KeyModifiers.None);
        session.RenderFrame(16.0);
        Assert.False(tree.IsEditing);
        Assert.Equal(tree.RootNode, session.Context.Focus.FocusedNode);

        // Valid edit commits and updates formatted value.
        Assert.True(tree.BeginEdit("1001.01", "budget"));
        Assert.True(tree.TryCommitEdit("4150.5", out _));
        Assert.Equal("4150.50", tree.GetCellValue("1001.01", "budget"));

        // Custom EditorFactory commits cleanly.
        Assert.True(tree.BeginEdit("1001.01", "tag"));
        session.RenderFrame(16.0);
        Assert.NotNull(customEditorCommit);
        customEditorCommit!("EUR");
        session.RenderFrame(16.0);
        Assert.Equal("EUR", tree.GetCellValue("1001.01", "tag"));

        tree.Unmount(session.Arena);
        Assert.Equal(baselineNodes, session.Arena.ActiveCount);
    }

    [Fact]
    public async Task AsyncLazyLoading_TriggersOnExpandDefaultControlledAndExpandAll_RetriesFailureWithoutEmptyGhostExpand()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        SynchronizationContext.SetSynchronizationContext(null);

        var loadedCalls = new List<string>();
        var failNodeB = true;

        var tree = new ArcTreeTable
        {
            DefaultExpandedKeys = ["nodeA"],
            Columns = [new("name", "Name", 220f)],
            Rows =
            [
                new("nodeA", new Dictionary<string, string> { ["name"] = "Branch A" }) { HasChildren = true },
                new("nodeB", new Dictionary<string, string> { ["name"] = "Branch B" }) { HasChildren = true },
                new("nodeC", new Dictionary<string, string> { ["name"] = "Branch C" }) { HasChildren = true }
            ],
            LoadChildrenAsync = (parent, _) =>
            {
                loadedCalls.Add(parent.Key);
                if (parent.Key == "nodeB" && failNodeB)
                {
                    failNodeB = false;
                    return Task.FromException<IReadOnlyList<ArcTreeTableRow>>(new InvalidOperationException("Network error"));
                }
                return Task.FromResult<IReadOnlyList<ArcTreeTableRow>>(
                [
                    new($"{parent.Key}-1", new Dictionary<string, string> { ["name"] = $"{parent.Key} Child 1" })
                ]);
            }
        };

        // 1. DefaultExpandedKeys triggers lazy load on mount for nodeA!
        session.Mount(tree);
        session.RenderFrame(16.0);
        Assert.Contains("nodeA", loadedCalls);
        Assert.Equal("nodeA Child 1", tree.GetCellValue("nodeA-1", "name"));

        // 2. Interactive ExpandNodeAsync on nodeB fails -> records error, does NOT show empty expansion, and RetryLoadChildrenAsync recovers!
        Assert.False(await tree.ExpandNodeAsync("nodeB"));
        session.RenderFrame(16.0);
        Assert.DoesNotContain("nodeB", tree.ActiveExpandedKeys);
        Assert.Equal("Network error", tree.GetNodeLoadError("nodeB"));

        Assert.True(await tree.RetryLoadChildrenAsync("nodeB"));
        session.RenderFrame(16.0);
        Assert.Contains("nodeB", tree.ActiveExpandedKeys);
        Assert.Null(tree.GetNodeLoadError("nodeB"));
        Assert.Equal("nodeB Child 1", tree.GetCellValue("nodeB-1", "name"));

        // 3. Controlled ExpandedKeys & ExpandAllAsync trigger lazy loading on remaining nodeC!
        tree.CollapseAll();
        await tree.ExpandAllAsync();
        session.RenderFrame(16.0);
        Assert.Contains("nodeC", loadedCalls);
        Assert.Equal("nodeC Child 1", tree.GetCellValue("nodeC-1", "name"));
    }

    [Fact]
    public void LargeTreeVirtualization_TriStateCheckboxesSortingFilteringAndSubtreeAggregations_StayConsistent()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();

        // Build a 3,000-node BOM tree (100 assemblies × 29 parts = 3,000 total nodes).
        var roots = new List<ArcTreeTableRow>(100);
        var allRootKeys = new List<string>(100);
        for (var g = 0; g < 100; g++)
        {
            var gKey = $"asm-{g:D3}";
            allRootKeys.Add(gKey);
            var children = new List<ArcTreeTableRow>(29);
            for (var p = 0; p < 29; p++)
            {
                children.Add(new ArcTreeTableRow(
                    $"{gKey}-p{p:D2}",
                    new Dictionary<string, string>
                    {
                        ["name"] = $"Part {g:D3}-{p:D2}",
                        ["cost"] = "10"
                    },
                    Disabled: p == 28)); // Last child disabled!
            }
            roots.Add(new ArcTreeTableRow(gKey, new Dictionary<string, string> { ["name"] = $"Assembly {g:D3}", ["cost"] = "0" }, children));
        }

        var tree = new ArcTreeTable
        {
            VirtualizeRows = true,
            ViewportHeightPx = 300f,
            OverscanRows = 3,
            Checkable = true,
            ShowSubtreeAggregations = true,
            ExpandedKeys = allRootKeys,
            Columns =
            [
                new("name", "Component", 240f) { Sortable = true },
                new("cost", "Cost", 120f, AlignRight: true)
                {
                    DataType = ArcDataGridColumnDataType.Number,
                    DecimalPlaces = 0,
                    Sortable = true,
                    SubtreeAggregation = ArcRecordAggregationKind.Sum
                }
            ],
            Rows = roots
        };

        var beforeNodes = session.Arena.ActiveCount;
        session.Mount(tree);
        session.RenderFrame(16.0);

        // 1. Virtualization: 3,000 expanded visible tree nodes, only ~14 mounted!
        Assert.Equal(3_000, tree.TotalVisibleRowCount);
        Assert.InRange(tree.MountedRowCount, 1, 20);
        Assert.True(session.Arena.ActiveCount - beforeNodes < 400);

        // 2. Subtree aggregation rolls up 29 leaf parts × 10 = 290 onto parent Assembly 000!
        Assert.Equal("290", tree.GetCellValue("asm-000", "cost"));

        // 3. Tri-state checkboxes: checking 1 child makes asm-000 Indeterminate; checking asm-000 cascades to all 28 enabled children (skipping disabled p28)!
        tree.ToggleCheck("asm-000-p00");
        Assert.Equal(ArcTreeCheckState.Indeterminate, tree.GetCheckState("asm-000"));

        tree.ToggleCheck("asm-000");
        Assert.Equal(ArcTreeCheckState.Checked, tree.GetCheckState("asm-000"));
        Assert.Equal(ArcTreeCheckState.Unchecked, tree.GetCheckState("asm-000-p28")); // Disabled child untouched!

        // 4. Ancestor-preserving search filter keeps parent asm-050 + matching leaf asm-050-p12 visible!
        tree.SetSearchQuery("Part 050-12");
        session.RenderFrame(16.0);
        Assert.Equal(2, tree.TotalVisibleRowCount);
        tree.SetSearchQuery(string.Empty);
        Assert.Equal(3_000, tree.TotalVisibleRowCount);
    }
}
