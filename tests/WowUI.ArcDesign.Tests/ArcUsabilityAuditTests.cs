using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.ArcDesign.Tests;

/// <summary>
/// Regression tests covering Arc Design component usability, focus-blur races, pointer capture,
/// nested theme isolation, editing, virtualization, and Unicode audit fixes.
/// </summary>
public sealed class ArcUsabilityAuditTests
{
    [Fact]
    public void ArcTable_SelectRow_ResolvesOffscreenVirtualizedRowInstance()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var rows = new List<(int Id, string Name)>(100);
        for (var i = 1; i <= 100; i++)
        {
            rows.Add((i, $"Row-{i}"));
        }

        (int Id, string Name)? selectedRow = null;
        var table = new ArcTable<(int Id, string Name), int>
        {
            ViewportHeight = 120f,
            KeySelector = static r => r.Id,
            Columns =
            [
                new ArcTableColumn<(int Id, string Name)>
                {
                    Key = "name",
                    Title = "Name",
                    ValueSelector = static r => r.Name
                }
            ],
            Rows = rows,
            OnSelectionChange = (_, row) => selectedRow = row
        };

        table.Mount(arena, root);
        table.SelectRow(95);

        Assert.True(table.HasSelectedRow);
        Assert.Equal(95, table.SelectedRowKey);
        Assert.NotNull(selectedRow);
        Assert.Equal("Row-95", selectedRow.Value.Name);

        table.Unmount(arena);
    }

    [Fact]
    public void ArcLazyValueField_And_ArcCombobox_PreserveButtonSemantics_AndAvoidFocusTransitionBlurRace()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var focus = new FocusManager(arena);
        using var overlays = PortalOverlayManager.Create(arena, root, focus);

        var externalButton = arena.CreateNode(ElementTag.Button, "ExternalButton");
        arena.SetTabIndex(externalButton, 0);
        arena.AppendChild(root, externalButton);

        // 1. ArcLazyValueField: focusing Revert <button> does not prematurely CommitOnBlur, and Enter activates Revert
        var committedValue = "Initial";
        var lazy = new ArcLazyValueField
        {
            Value = "Initial",
            CommitOnBlur = true,
            OnCommit = v => committedValue = v
        };
        var lazyNode = lazy.Mount(arena, root);
        focus.Focus(lazy.InputNode);
        lazy.DraftValue = "EditedDraft";
        scheduler.FlushFrame();
        Assert.True(lazy.Dirty);

        var lazyButtons = FindDescendantsByTag(arena, lazyNode, ElementTag.Button);
        Assert.Equal(2, lazyButtons.Count); // Revert button + Save button
        var revertBtn = lazyButtons[0];

        // Pointer/Tab focus moves from InputNode -> revertBtn (RelatedTarget = revertBtn inside component)
        Assert.True(focus.Focus(revertBtn, FocusOrigin.Keyboard));
        Assert.Equal("Initial", committedValue);
        Assert.True(lazy.Dirty);

        // Pressing Enter on Revert button reverts DraftValue without committing
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, revertBtn) { KeyCode = (ushort)VirtualKey.Enter });
        Assert.False(lazy.Dirty);
        Assert.Equal("Initial", lazy.DraftValue);
        Assert.Equal("Initial", committedValue);

        // Blurring out to an external control while dirty commits when CommitOnBlur = true
        focus.Focus(lazy.InputNode);
        lazy.DraftValue = "SavedOnExternalBlur";
        focus.Focus(externalButton, FocusOrigin.PointerInput);
        Assert.Equal("SavedOnExternalBlur", committedValue);
        lazy.Unmount(arena);

        // 2. ArcCombobox: focusing an option <button> keeps dropdown open so Click/Enter selects it
        string? picked = null;
        var combo = new ArcCombobox
        {
            Options =
            [
                new ArcComboboxOption("alpha", "Alpha"),
                new ArcComboboxOption("beta", "Beta")
            ],
            OnChange = v => picked = v
        };
        var comboNode = combo.Mount(arena, root);
        focus.Focus(combo.InputNode);
        scheduler.FlushFrame();
        Assert.True(combo.Open);

        var optionScope = combo.ActiveOverlay is { } comboOverlay ? comboOverlay.ContentNode : comboNode;
        var optionButtons = FindDescendantsByTag(arena, optionScope, ElementTag.Button);
        Assert.True(optionButtons.Count >= 2);
        var betaBtn = optionButtons[^1];

        Assert.True(focus.Focus(betaBtn, FocusOrigin.PointerInput));
        Assert.True(combo.Open);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, betaBtn));
        Assert.Equal("beta", picked);
        Assert.False(combo.Open);

        combo.Unmount(arena);
    }

    [Fact]
    public void ArcThemeProvider_NestedSubtreeScope_IsolatesInnerThemeFromOuterBroadcast_AndLostPointerCaptureResetsSwipe()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var outerBtn = new ArcButton { Text = "Outer" };
        var innerBtn = new ArcButton { Text = "Inner" };
        var innerProvider = new ArcThemeProvider
        {
            Appearance = ArcAppearance.Dark,
            Accent = ArcAccentPreset.Rose,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(innerBtn, p, ref d, b);
            }
        };
        var outerProvider = new ArcThemeProvider
        {
            Appearance = ArcAppearance.Light,
            Accent = ArcAccentPreset.Blue,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(outerBtn, p, ref d, b);
                c.MountChild(innerProvider, p, ref d, b);
            }
        };
        outerProvider.Mount(arena, root);

        var innerCtx = ArcThemeContext.TryGetForNode(arena, innerBtn.RootNode);
        var outerCtx = ArcThemeContext.TryGetForNode(arena, outerBtn.RootNode);
        Assert.NotNull(innerCtx);
        Assert.NotNull(outerCtx);
        Assert.NotSame(outerCtx!.Provider, innerCtx!.Provider);

        var innerSheetBefore = innerBtn.ActiveStyleSheet;
        outerCtx.Provider.SetAccent(ArcAccentPreset.Green);
        Assert.Same(innerSheetBefore, innerBtn.ActiveStyleSheet);
        outerProvider.Unmount(arena);

        // Verify onLostPointerCapture template binding cancels active swipe drag on ArcSwipeActions
        var swipe = new ArcSwipeActions
        {
            TrailingActions = [new ArcSwipeAction("del", "Delete", Status: ArcStatus.Danger)]
        };
        var swipeNode = swipe.Mount(arena, root);
        var contentNode = arena.GetTopology(swipeNode).FirstChild;
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, contentNode) { PointerButton = 0, PointerId = 1, PointerX = 200f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, contentNode) { PointerId = 1, PointerX = 120f });
        arena.DispatchEvent(new RoutedEvent(EventKind.LostPointerCapture, contentNode) { PointerId = 1 });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, contentNode) { PointerId = 1, PointerX = 120f });
        Assert.Equal(ArcSwipeSide.None, swipe.RevealedSide);
        swipe.Unmount(arena);
    }

    [Fact]
    public void ArcCodeEditor_SplitsAndMergesLinesAtCaret_AndUsesAmbientClipboard()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var clipboard = new InMemoryClipboard();
        clipboard.SetText("World");
        using var ambientReg = InputServicesAmbient.Register(arena, clipboard: clipboard);

        var editor = new ArcCodeEditor
        {
            Code = "Hello!",
            ActiveLine = 1
        };
        editor.Mount(arena, root);

        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, editor.InputNode) { KeyCode = (ushort)VirtualKey.Left });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, editor.InputNode) { KeyCode = (ushort)VirtualKey.Enter });
        Assert.Equal("Hello\n!", editor.Code);
        Assert.Equal(2, editor.CurrentActiveLine);

        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, editor.InputNode) { KeyCode = (ushort)VirtualKey.Backspace });
        Assert.Equal("Hello!", editor.Code);
        Assert.Equal(1, editor.CurrentActiveLine);

        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, editor.InputNode)
        {
            KeyCode = (ushort)VirtualKey.V,
            Modifiers = KeyModifiers.Control
        });
        Assert.Equal("HelloWorld!", editor.Code);

        editor.Unmount(arena);
    }

    [Fact]
    public void ArcSegmentedControl_TracksPostMountSelectedIndexMutation_AfterSelectedValueWasSet()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var seg = new ArcSegmentedControl
        {
            Options =
            [
                new ArcSegmentedOption("day", "Day"),
                new ArcSegmentedOption("week", "Week"),
                new ArcSegmentedOption("month", "Month")
            ],
            SelectedValue = "week"
        };
        seg.Mount(arena, root);
        Assert.Equal(1, seg.EffectiveSelectedIndex);

        seg.SelectedIndex = 2;
        Assert.Equal(2, seg.EffectiveSelectedIndex);
        Assert.Equal("month", seg.EffectiveSelectedValue);

        seg.SelectedIndex = 0;
        Assert.Equal(0, seg.EffectiveSelectedIndex);
        Assert.Equal("day", seg.EffectiveSelectedValue);

        seg.Unmount(arena);
    }

    [Fact]
    public void ArcTextEffects_AndMobilePinPaste_PreserveEmojiGraphemeClustersAndClipboardPaste()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var slotText = new ArcSlotText { PreviousText = "1🚀", Text = "2🚀" };
        slotText.Mount(arena, root);
        Assert.Equal(2, slotText.Columns.Count);
        Assert.Equal("2", slotText.Columns[0].CurrentChar);
        Assert.Equal("🚀", slotText.Columns[1].CurrentChar);
        Assert.False(slotText.Columns[1].Changed);
        slotText.Unmount(arena);

        var reveal = new ArcTextReveal { Text = "Hi🚀", Revealed = true, Progress = 1f };
        reveal.Mount(arena, root);
        Assert.Equal(3, reveal.Units.Count);
        Assert.Equal("🚀", reveal.Units[2].Text);
        reveal.Unmount(arena);

        var shimmer = new ArcTextShimmer { Text = "AI✨", Active = true };
        shimmer.Mount(arena, root);
        Assert.Equal(3, shimmer.ShimmerCells.Count);
        Assert.Equal("✨", shimmer.ShimmerCells[2].Text);
        shimmer.Unmount(arena);

        var wave = new ArcWaveText { Text = "Go🔥", Active = true, AmplitudePx = 4f };
        wave.Mount(arena, root);
        Assert.Equal(3, wave.WaveCharacters.Count);
        Assert.Equal("🔥", wave.WaveCharacters[2].Text);
        wave.Unmount(arena);

        var clipboard = new InMemoryClipboard();
        clipboard.SetText("PIN: 4826");
        using var ambientReg = InputServicesAmbient.Register(arena, clipboard: clipboard);
        var pin = new ArcMobilePinInput { Length = 4 };
        var pinNode = pin.Mount(arena, root);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, pinNode)
        {
            KeyCode = (ushort)VirtualKey.V,
            Modifiers = KeyModifiers.Control
        });
        Assert.Equal("4826", pin.Value);
        pin.Unmount(arena);
    }

    [Fact]
    public void ArcDataGrid_RespectsNonNumericColumnStringSort_AndSkipsCollapsedGroupsOnArrowNavigation()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var grid = new ArcDataGrid
        {
            GroupByColumnKey = "grp",
            Columns =
            [
                new ArcDataGridColumn("grp", "Group"),
                new ArcDataGridColumn("code", "Code", Numeric: false)
            ],
            Rows =
            [
                new ArcDataGridRow("r1", new Dictionary<string, string> { ["grp"] = "G1", ["code"] = "100" }),
                new ArcDataGridRow("r2", new Dictionary<string, string> { ["grp"] = "G2", ["code"] = "20" }),
                new ArcDataGridRow("r3", new Dictionary<string, string> { ["grp"] = "G3", ["code"] = "3" })
            ]
        };
        var gridNode = grid.Mount(arena, root);

        grid.ToggleGroup("G2");
        grid.SelectCell(0, 1);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, gridNode) { KeyCode = (ushort)VirtualKey.Down });
        Assert.Equal(2, grid.SelectedRow);

        var flatGrid = new ArcDataGrid
        {
            Columns = [new ArcDataGridColumn("code", "Code", Numeric: false)],
            Rows =
            [
                new ArcDataGridRow("a", new Dictionary<string, string> { ["code"] = "20" }),
                new ArcDataGridRow("b", new Dictionary<string, string> { ["code"] = "100" })
            ]
        };
        flatGrid.Mount(arena, root);
        flatGrid.SortBy("code");
        Assert.Equal("100", flatGrid.GetCellValue(0, 0));
        Assert.Equal("20", flatGrid.GetCellValue(1, 0));

        flatGrid.Unmount(arena);
        grid.Unmount(arena);
    }

    [Fact]
    public void MultiWindowCrossScheduler_ArcThemeProviderAndArcThemeSwitcher_ApplyFrame1ThemeAndSyncWithoutCrash()
    {
        var primaryScheduler = new ReactiveScheduler();
        ArcConfigProvider sharedArcProvider;
        using (primaryScheduler.EnterScope())
        {
            sharedArcProvider = new ArcConfigProvider(new ArcThemeConfig
            {
                Appearance = ArcAppearance.Light,
                Accent = ArcAccentPreset.Blue
            });
        }

        var secondaryScheduler = new ReactiveScheduler();
        using var secondaryScope = secondaryScheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "SecondaryArcRoot");

        var childButton = new ArcButton { Text = "Secondary Window Action" };
        var switcher = new ArcThemeSwitcher { TargetConfig = sharedArcProvider };
        var providerView = new ArcThemeProvider
        {
            Config = sharedArcProvider,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(childButton, p, ref d, b);
                c.MountChild(switcher, p, ref d, b);
            }
        };

        providerView.Mount(arena, root);

        // Frame 1 (before secondaryScheduler.FlushFrame): stylesheets must already be active without FOUC
        Assert.NotNull(providerView.ActiveStyleSheet);
        Assert.NotNull(childButton.ActiveStyleSheet);
        Assert.NotNull(switcher.ActiveStyleSheet);
        var lightSheet = childButton.ActiveStyleSheet;

        using (primaryScheduler.EnterScope())
        {
            sharedArcProvider.SetAppearance(ArcAppearance.Dark);
            primaryScheduler.FlushFrame();
        }
        secondaryScheduler.FlushFrame();
        Assert.NotSame(lightSheet, childButton.ActiveStyleSheet);

        providerView.Unmount(arena);
    }

    private static List<NodeId> FindDescendantsByTag(NodeArena arena, NodeId root, ElementTag tag)
    {
        var list = new List<NodeId>();
        Visit(arena, root, tag, list);
        return list;

        static void Visit(NodeArena a, NodeId cur, ElementTag t, List<NodeId> acc)
        {
            if (cur.IsNone || !a.IsAlive(cur)) return;
            if (a.GetTag(cur) == t)
            {
                acc.Add(cur);
            }
            var child = a.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                Visit(a, child, t, acc);
                child = a.GetTopology(child).NextSibling;
            }
        }
    }
}
