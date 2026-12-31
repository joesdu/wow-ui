using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.ArcDesign.Tests;

/// <summary>
/// Regression tests for defects found while reviewing the usability audit changes: gestures that end while holding pointer capture,
/// grid focus after blur, one-step PIN paste, nested form items, revealing the active code line, and table scroll position.
/// </summary>
public sealed class ArcReviewRegressionTests
{
    [Fact]
    public void ArcMobileSheetAndSideDrawer_DragPastThreshold_CloseOnRelease()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var overlays = PortalOverlayManager.Create(arena, root, new FocusManager(arena));

        var sheetClosed = 0;
        var sheet = new ArcMobileSheet { Open = true, Title = "Filters", OnClose = () => sheetClosed++ };
        sheet.Mount(arena, root);
        scheduler.FlushFrame();

        // Below the threshold the sheet snaps back.
        DragVertically(arena, sheet.HandleNode, 100f, 120f);
        scheduler.FlushFrame();
        Assert.True(sheet.Open);
        Assert.Equal(0, sheetClosed);

        DragVertically(arena, sheet.HandleNode, 100f, 200f);
        scheduler.FlushFrame();
        Assert.False(sheet.Open);
        Assert.Equal(1, sheetClosed);
        sheet.Unmount(arena);

        var drawerClosed = 0;
        var drawer = new ArcMobileSideDrawer { Open = true, Title = "Menu", OnClose = () => drawerClosed++ };
        drawer.Mount(arena, root);
        scheduler.FlushFrame();
        DragHorizontally(arena, drawer.DrawerNode, 200f, 100f);
        scheduler.FlushFrame();
        Assert.False(drawer.Open);
        Assert.Equal(1, drawerClosed);
        drawer.Unmount(arena);
    }

    [Fact]
    public void ArcMobilePullRowAndDictation_CompleteTheirGesture_WhenCaptureIsReleased()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var refreshes = 0;
        var pull = new ArcMobilePullToRefresh { OnRefresh = () => refreshes++ };
        var pullNode = pull.Mount(arena, root);
        DragVertically(arena, FindByClass(arena, pullNode, "arc-mobile-ptr-body"), 10f, 210f);
        scheduler.FlushFrame();
        Assert.Equal(1, refreshes);
        Assert.Equal(ArcMobilePullState.Refreshing, pull.State);
        pull.Unmount(arena);

        var row = new ArcMobileSwipeableRow { TrailingActionLabel = "Delete" };
        var rowNode = row.Mount(arena, root);
        DragHorizontally(arena, FindByClass(arena, rowNode, "arc-mobile-swipe-content"), 200f, 120f);
        scheduler.FlushFrame();
        Assert.True(row.Revealed);
        row.Unmount(arena);

        var committed = new List<string>();
        var dictation = new ArcDictationButton { PushToTalk = true, OnTranscriptCommit = committed.Add };
        var dictationNode = dictation.Mount(arena, root);
        var trigger = FindByClass(arena, dictationNode, "arc-dictation-trigger");
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, trigger) { PointerButton = 0, PointerId = 1 });
        Assert.True(dictation.Listening);
        Assert.True(arena.HasPointerCapture(trigger, 1));
        dictation.Transcript = "Hello there";
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, trigger) { PointerId = 1 });
        Assert.False(dictation.Listening);
        Assert.False(arena.HasPointerCapture(trigger, 1));
        Assert.Equal("Hello there", Assert.Single(committed));
        dictation.Unmount(arena);
    }

    [Fact]
    public void ArcMobilePinInput_Paste_ReplacesWholePin_AndNotifiesOnce()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var clipboard = new InMemoryClipboard();
        using var ambientReg = InputServicesAmbient.Register(arena, clipboard: clipboard);

        var changes = new List<string>();
        var completions = new List<string>();
        var pin = new ArcMobilePinInput
        {
            Length = 6,
            Value = "123456",
            OnChange = changes.Add,
            OnComplete = completions.Add
        };
        var pinNode = pin.Mount(arena, root);

        clipboard.SetText("654321");
        PressPaste(arena, pinNode);
        Assert.Equal("654321", pin.Value);
        Assert.Equal("654321", Assert.Single(changes));
        Assert.Equal("654321", Assert.Single(completions));

        pin.Clear();
        changes.Clear();
        completions.Clear();
        clipboard.SetText("12-34-56");
        PressPaste(arena, pinNode);
        Assert.Equal("123456", pin.Value);
        Assert.Equal("123456", Assert.Single(changes));
        Assert.Equal("123456", Assert.Single(completions));
        pin.Unmount(arena);
    }

    [Fact]
    public void ArcFormItem_NestedItemKeepsItsError_AndOwnDisabledSurvivesFormToggle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var innerInput = new ArcInput();
        var lockedInput = new ArcInput { Disabled = true };
        var freeInput = new ArcInput();
        var innerItem = new ArcFormItem<string>
        {
            Name = "inner",
            Rules = [ArcFormRules.Required<string>("Required")],
            ValueGetter = static () => string.Empty,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) => c.MountChild(innerInput, p, ref d, b)
        };
        var outerItem = new ArcFormItem<string>
        {
            Name = "outer",
            Rules = [ArcFormRules.Required<string>("Required")],
            ValueGetter = static () => "filled",
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(lockedInput, p, ref d, b);
                c.MountChild(freeInput, p, ref d, b);
                c.MountChild(innerItem, p, ref d, b);
            }
        };
        var form = new ArcForm { Children = [outerItem] };
        form.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.False(form.Validate());
        scheduler.FlushFrame();
        Assert.Equal(ArcStatus.Danger, innerInput.Status);
        Assert.NotEqual(ArcStatus.Danger, freeInput.Status);

        form.Disabled = true;
        scheduler.FlushFrame();
        Assert.True(lockedInput.Disabled);
        Assert.True(freeInput.Disabled);

        form.Disabled = false;
        scheduler.FlushFrame();
        Assert.True(lockedInput.Disabled);
        Assert.False(freeInput.Disabled);
        Assert.Equal(ArcStatus.Danger, innerInput.Status);
        form.Unmount(arena);
    }

    [Fact]
    public void ArcForm_ReplacingControllerAfterMount_MigratesFieldsValidatesResetsAndUnmountsCleanly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var currentValue = string.Empty;
        var input = new ArcInput();
        var item = new ArcFormItem<string>
        {
            Name = "username",
            Label = "Username",
            InitialValue = "initial_user",
            Rules = [ArcFormRules.Required<string>("Required!")],
            ValueGetter = () => currentValue,
            ValueSetter = v =>
            {
                currentValue = v;
                input.Value = v;
            },
            Control = input
        };

        var form = new ArcForm { Children = [item] };
        var oldController = form.Controller;
        form.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.Equal(1, oldController.FieldCount);
        Assert.Same(oldController, item.Controller);

        // Replace controller at runtime after mount
        var newController = new ArcFormController();
        form.Controller = newController;
        scheduler.FlushFrame();

        Assert.Equal(0, oldController.FieldCount);
        Assert.Equal(1, newController.FieldCount);
        Assert.Same(newController, item.Controller);

        // New controller must validate mounted required field and fail when empty
        Assert.False(form.Validate());
        scheduler.FlushFrame();
        Assert.True(newController.HasErrors);
        Assert.False(oldController.HasErrors);
        Assert.Equal("Required!", form.GetErrors()["username"]);
        Assert.Equal("Required!", item.ErrorText);
        Assert.Equal(ArcStatus.Danger, input.Status);

        // Old controller must not still own the field
        Assert.True(oldController.Validate());
        Assert.Empty(oldController.GetErrors());

        // ResetFields on form/newController restores InitialValue and clears validation errors
        form.ResetFields();
        scheduler.FlushFrame();
        Assert.Equal("initial_user", currentValue);
        Assert.False(newController.HasErrors);
        Assert.Empty(form.GetErrors());
        Assert.NotEqual(ArcStatus.Danger, input.Status);
        Assert.True(form.Validate());

        // Unmounting must unregister from newController cleanly
        form.Unmount(arena);
        Assert.Equal(0, newController.FieldCount);
    }

    [Fact]
    public void ArcNumberField_And_ArcMoneyInput_RoundingNeverOvershootsMaxOrUndershootsMin()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. ArcNumberField: Max = 9.6m, Min = 0.4m, Precision = 0
        var numChanges = new List<decimal>();
        var num = new ArcNumberField
        {
            Min = 0.4m,
            Max = 9.6m,
            Precision = 0,
            Value = 5m,
            OnChange = numChanges.Add
        };
        num.Mount(arena, root);
        scheduler.FlushFrame();

        num.SetClampedValue(9.5m);
        scheduler.FlushFrame();
        Assert.Equal(9m, num.Value);
        Assert.True(num.Value <= num.Max);
        Assert.Equal("9", num.FormattedValue);
        Assert.Equal("9", num.EditModel.Text);
        Assert.False(num.CanIncrement);
        num.StepUp();
        Assert.Equal(9m, num.Value);
        Assert.Single(numChanges);
        Assert.Equal(9m, numChanges[0]);

        num.SetClampedValue(0.45m);
        scheduler.FlushFrame();
        Assert.Equal(1m, num.Value);
        Assert.True(num.Value >= num.Min);
        Assert.Equal("1", num.FormattedValue);
        Assert.False(num.CanDecrement);
        num.StepDown();
        Assert.Equal(1m, num.Value);
        num.Unmount(arena);

        // 2. ArcMoneyInput: Max = 9.6m, Min = 0.4m, Precision = 0
        var moneyChanges = new List<decimal>();
        var money = new ArcMoneyInput
        {
            Min = 0.4m,
            Max = 9.6m,
            Precision = 0,
            Amount = 5m,
            OnChange = moneyChanges.Add
        };
        money.Mount(arena, root);
        scheduler.FlushFrame();

        money.SetAmount(9.5m);
        scheduler.FlushFrame();
        Assert.Equal(9m, money.Amount);
        Assert.True(money.Amount <= money.Max);
        Assert.Equal("$9", money.FormattedAmount);
        Assert.False(money.CanIncrement);
        money.StepUp();
        Assert.Equal(9m, money.Amount);
        Assert.Single(moneyChanges);
        Assert.Equal(9m, moneyChanges[0]);

        money.SetAmount(0.45m);
        scheduler.FlushFrame();
        Assert.Equal(1m, money.Amount);
        Assert.True(money.Amount >= money.Min);
        Assert.Equal("$1", money.FormattedAmount);
        Assert.False(money.CanDecrement);
        money.Unmount(arena);
    }

    [Fact]
    public void ArcTable_ReplacingColumnsWithSameKey_RefreshesHeaderTitleWidthAlignAndSortability()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        var cache = new StyleSheetCache();
        var light = ThemeEngine.Resolve();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 600f, Height = 320f });

        var table = new ArcTable<(string Id, string Name), string>
        {
            KeySelector = static r => r.Id,
            Columns =
            [
                new ArcTableColumn<(string Id, string Name)>
                {
                    Key = "name",
                    Title = "Old",
                    Width = 120f,
                    AlignRight = false,
                    ValueSelector = static r => r.Name
                }
            ],
            Rows = [("2", "Beta"), ("1", "Alpha")]
        };
        table.Mount(arena, root);
        table.ApplyTheme(arena, in light, cache);
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 600f, 320f);

        var th = table.GetHeaderCellNode("name");
        Assert.False(th.IsNone);
        Assert.Equal("Old", arena.GetText(th));
        Assert.Equal(120f, arena.GetBoxModel(th).BorderBox.Width, precision: 1);
        Assert.False(arena.HasClassAtom(th, CssAtomRegistry.Intern("arc-table-th-right")));
        Assert.False(arena.HasClassAtom(th, CssAtomRegistry.Intern("arc-table-th-sortable")));

        // Clicking non-sortable header does nothing
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, th));
        scheduler.FlushFrame();
        Assert.Equal("Beta", table.ProcessedRows[0].Name);

        // Replace Columns with the SAME Key ("name") but updated Title, Width, AlignRight, and Comparer (sortable)
        table.Columns =
        [
            new ArcTableColumn<(string Id, string Name)>
            {
                Key = "name",
                Title = "New",
                Width = 240f,
                AlignRight = true,
                Comparer = Comparer<(string Id, string Name)>.Create(static (a, b) => string.CompareOrdinal(a.Name, b.Name)),
                ValueSelector = static r => r.Name.ToUpperInvariant()
            }
        ];
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(arena, root);
        layout.ComputeLayout(arena, root, 600f, 320f);

        Assert.Equal(th, table.GetHeaderCellNode("name"));
        Assert.Equal("New ⇅", arena.GetText(th));
        Assert.Equal(240f, arena.GetBoxModel(th).BorderBox.Width, precision: 1);
        Assert.True(arena.HasClassAtom(th, CssAtomRegistry.Intern("arc-table-th-right")));
        Assert.True(arena.HasClassAtom(th, CssAtomRegistry.Intern("arc-table-th-sortable")));

        // Clicking the header now triggers sorting
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, th));
        scheduler.FlushFrame();
        Assert.Equal("New ▲", arena.GetText(th));
        Assert.Equal("Alpha", table.ProcessedRows[0].Name);

        // Switching Width back to 0f (flex-grow) releases fixed width cleanly
        table.Columns =
        [
            new ArcTableColumn<(string Id, string Name)>
            {
                Key = "name",
                Title = "Flex",
                Width = 0f,
                ValueSelector = static r => r.Name
            }
        ];
        scheduler.FlushFrame();
        StyleResolver.ResolveDirtyTree(arena, root);
        layout.ComputeLayout(arena, root, 600f, 320f);
        Assert.Equal("Flex", arena.GetText(th));
        Assert.True(arena.GetBoxModel(th).BorderBox.Width > 500f);

        table.Unmount(arena);
    }

    [Fact]
    public void ArcDataGrid_ImportDelimitedText_DeduplicatesDuplicateAndEmptyHeaders_PreservesAllCellsAndRendersCleanly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. Mounted grid with no Columns/Rows importing duplicate headers ("Name,Name\nA,B")
        var grid = new ArcDataGrid();
        grid.Mount(arena, root);
        scheduler.FlushFrame();

        var importedCount = grid.ImportDelimitedText("Name,Name\nA,B");
        scheduler.FlushFrame();

        Assert.Equal(1, importedCount);
        Assert.NotNull(grid.Columns);
        Assert.Equal(2, grid.Columns!.Count);
        Assert.Equal("Name", grid.Columns[0].Key);
        Assert.Equal("Name", grid.Columns[0].Title);
        Assert.Equal("Name_2", grid.Columns[1].Key);
        Assert.Equal("Name", grid.Columns[1].Title);

        Assert.NotNull(grid.Rows);
        var row = Assert.Single(grid.Rows!);
        Assert.Equal("A", row.Cells["Name"]);
        Assert.Equal("B", row.Cells["Name_2"]);
        grid.Unmount(arena);

        // 2. Empty headers + pre-existing suffix collision ("Col2,,Name_2,Name,Name\n1,2,3,4,5")
        var collisionGrid = new ArcDataGrid();
        collisionGrid.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.Equal(1, collisionGrid.ImportDelimitedText("Col2,,Name_2,Name,Name\n1,2,3,4,5"));
        scheduler.FlushFrame();

        var cols = collisionGrid.Columns!;
        Assert.Equal(["Col2", "Col2_2", "Name_2", "Name", "Name_3"], cols.Select(static c => c.Key).ToArray());
        Assert.Equal(["Col2", "Col2", "Name_2", "Name", "Name"], cols.Select(static c => c.Title).ToArray());
        var row2 = Assert.Single(collisionGrid.Rows!);
        Assert.Equal("1", row2.Cells["Col2"]);
        Assert.Equal("2", row2.Cells["Col2_2"]);
        Assert.Equal("3", row2.Cells["Name_2"]);
        Assert.Equal("4", row2.Cells["Name"]);
        Assert.Equal("5", row2.Cells["Name_3"]);

        // 3. Re-importing into existing columns matches header and preserves cell mapping
        Assert.Equal(1, collisionGrid.ImportDelimitedText("Col2,Col2,Name_2,Name,Name\n10,20,30,40,50"));
        scheduler.FlushFrame();
        var row3 = Assert.Single(collisionGrid.Rows!);
        Assert.Equal("10", row3.Cells["Col2"]);
        Assert.Equal("20", row3.Cells["Col2_2"]);
        Assert.Equal("30", row3.Cells["Name_2"]);
        Assert.Equal("40", row3.Cells["Name"]);
        Assert.Equal("50", row3.Cells["Name_3"]);

        collisionGrid.Unmount(arena);
    }

    [Fact]
    public void ArcDataGrid_BlurCommit_LeavesFocusOnTheNewControl()
        => RunHeadless(session =>
        {
            var arena = session.Arena;
            var focus = session.Context.Focus;
            var other = arena.CreateNode(ElementTag.Input, "OtherInput");
            arena.SetTabIndex(other, 0);
            arena.AppendChild(session.Context.Root, other);

            var grid = new ArcDataGrid
            {
                Columns = [new("name", "Name")],
                Rows = [new("1", new Dictionary<string, string> { ["name"] = "Alpha" })]
            };
            grid.Mount(arena, session.Context.Root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            grid.BeginEdit(0, 0);
            _ = session.RenderFrame(16.0);
            Assert.True(grid.IsEditing);

            Assert.True(focus.Focus(other));
            _ = session.RenderFrame(16.0);
            Assert.False(grid.IsEditing);
            Assert.Equal(other, focus.FocusedNode);
            grid.Unmount(arena);
        });

    [Fact]
    public void ArcCodeEditor_GoToLineAndFindNext_ScrollTheActiveLineIntoView()
        => RunHeadless(session =>
        {
            var arena = session.Arena;
            var lines = new string[100];
            for (var i = 0; i < lines.Length; i++)
            {
                lines[i] = i == 59 ? "var needle = 1;" : $"var value{i} = {i};";
            }

            var editor = new ArcCodeEditor { Code = string.Join('\n', lines), SearchQuery = "needle" };
            var editorNode = editor.Mount(arena, session.Context.Root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            editor.GoToLine(95);
            AssertActiveLineVisible(session, editorNode);

            Assert.Equal(60, editor.FindNext());
            AssertActiveLineVisible(session, editorNode);
            editor.Unmount(arena);
        });

    [Fact]
    public void ArcTable_ReplacingColumns_KeepsScrollPosition()
        => RunHeadless(session =>
        {
            var rows = new List<int>(1000);
            for (var i = 0; i < 1000; i++) rows.Add(i);
            static ArcTableColumn<int> CreateColumn() => new() { Key = "id", Title = "Id", ValueSelector = static r => $"Row {r}" };

            var table = new ArcTable<int, int>
            {
                ViewportHeight = 400f,
                KeySelector = static r => r,
                Columns = [CreateColumn()],
                Rows = rows
            };
            table.Mount(session.Arena, session.Context.Root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            var scroller = table.VirtualList!.ScrollController;
            _ = scroller.ScrollTo(0f, 8000f);
            _ = session.RenderFrame(16.0);
            Assert.Equal(8000f, scroller.ScrollOffsetY);

            table.Columns = [CreateColumn()];
            _ = session.RenderFrame(16.0);
            _ = session.RenderFrame(16.0);
            Assert.Equal(8000f, scroller.ScrollOffsetY);
            Assert.True(table.VirtualList.TryGetMountedItemNode(table.VirtualList.CurrentRange.StartIndex, out _));
            table.Unmount(session.Arena);
        });

    private static void RunHeadless(Action<WowUIDesktopSession> body)
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1000;
        builder.Window.Height = 800;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);
        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            body(session);
            return 0;
        });
        Assert.Equal(0, exitCode);
    }

    private static void AssertActiveLineVisible(WowUIDesktopSession session, NodeId editorNode)
    {
        // The first frame lays the new active line out, the second applies the scroll requested from that layout.
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);
        var arena = session.Arena;
        var viewport = OverlayPositioner.ComputeNodeViewportRect(arena, FindByClass(arena, editorNode, "arc-ce-viewport"));
        var line = OverlayPositioner.ComputeNodeViewportRect(arena, FindByClass(arena, editorNode, "arc-ce-line-active"));
        Assert.True(line.Height > 0f);
        Assert.True(
            line.Y >= viewport.Y - 1f && line.Y + line.Height <= viewport.Y + viewport.Height + 1f,
            $"Active line {line} is outside the viewport {viewport}.");
    }

    private static void DragVertically(NodeArena arena, NodeId node, float fromY, float toY)
        => Drag(arena, node, 50f, fromY, 50f, toY);

    private static void DragHorizontally(NodeArena arena, NodeId node, float fromX, float toX)
        => Drag(arena, node, fromX, 50f, toX, 50f);

    private static void Drag(NodeArena arena, NodeId node, float fromX, float fromY, float toX, float toY)
    {
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, node) { PointerButton = 0, PointerId = 1, PointerX = fromX, PointerY = fromY });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, node) { PointerId = 1, PointerX = toX, PointerY = toY });
        // The defects only show while capture is really held, so make sure this drag exercises that path.
        Assert.True(arena.HasPointerCapture(node, 1));
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, node) { PointerId = 1, PointerX = toX, PointerY = toY });
        Assert.True(arena.GetPointerCapture(1).IsNone);
    }

    private static void PressPaste(NodeArena arena, NodeId node)
        => arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, node) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Control });

    private static NodeId FindByClass(NodeArena arena, NodeId root, string className)
    {
        var atom = CssAtomRegistry.Intern(className);
        var pending = new Stack<NodeId>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (arena.HasClassAtom(node, atom)) return node;
            for (var child = arena.GetTopology(node).FirstChild; !child.IsNone; child = arena.GetTopology(child).NextSibling)
            {
                pending.Push(child);
            }
        }
        Assert.Fail($"No node with class '{className}' was found.");
        return NodeId.None;
    }
}
