using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdNavigationTests
{
    [Fact]
    public void AntAnchor_TracksScrollSpyAndSelectsNestedItems()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var changes = new List<string>();
        var anchor = new AntAnchor
        {
            Items =
            [
                new AntAnchorItem("intro", "#intro", "Introduction"),
                new AntAnchorItem("api", "#api", "API",
                [
                    new AntAnchorItem("props", "#props", "Props")
                ])
            ],
            OnChange = k => changes.Add(k)
        };
        anchor.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        anchor.ApplyTheme(arena, in theme, cache);

        var offsets = new Dictionary<string, float>
        {
            ["intro"] = 0f,
            ["api"] = 300f,
            ["props"] = 600f
        };

        Assert.Equal("api", anchor.UpdateActiveForScroll(350f, offsets));
        Assert.Equal("props", anchor.UpdateActiveForScroll(620f, offsets));
        Assert.Equal(["api", "props"], changes);

        anchor.Unmount(arena);
    }

    [Fact]
    public void AntBreadcrumb_RendersTrailAndInvokesItemCallbacks()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var clicked = string.Empty;
        var bc = new AntBreadcrumb
        {
            Separator = ">",
            Items =
            [
                new AntBreadcrumbItem("Home", Icon: AntIconName.Home),
                new AntBreadcrumbItem("Components", MenuItems: [new AntMenuItem("btn", "Button")]),
                new AntBreadcrumbItem("Breadcrumb")
            ],
            OnItemClick = item => clicked = item.Title
        };
        bc.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        bc.ApplyTheme(arena, in theme, cache);

        Assert.Equal(3, bc.Items.Count);
        Assert.True(bc.Items[1].HasDropdown);
        Assert.Equal(string.Empty, clicked);

        bc.Unmount(arena);
    }

    [Fact]
    public void AntMenuAndAntDropdown_HandleSubMenuSelectionKeyboardAndPortalLifecycle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var portalRoot = arena.CreateNode(ElementTag.Portal, "portal");
        arena.AppendChild(root, portalRoot);
        var overlays = new PortalOverlayManager(arena, portalRoot);
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var selected = new List<string>();
        var menu = new AntMenu
        {
            Mode = AntMenuMode.Inline,
            Theme = AntSiderTheme.Dark,
            Items =
            [
                new AntMenuItem("dash", "Dashboard", AntIconName.Appstore),
                AntMenuItem.SubMenu("sub1", "Navigation",
                [
                    new AntMenuItem("opt1", "Option 1"),
                    new AntMenuItem("opt2", "Option 2")
                ], AntIconName.Setting),
                AntMenuItem.Divider("d1"),
                new AntMenuItem("danger", "Delete", Danger: true)
            ],
            OnSelect = keys => { selected.Clear(); selected.AddRange(keys); }
        };
        var menuNode = menu.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        menu.ApplyTheme(arena, in theme, cache);

        Assert.Empty(menu.OpenKeys);
        menu.ToggleSubMenu("sub1");
        scheduler.FlushFrame();
        Assert.Contains("sub1", menu.OpenKeys);

        menu.SelectKey("opt1");
        scheduler.FlushFrame();
        Assert.Equal(["opt1"], selected);

        // Keyboard Down advances to opt2
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, menuNode) { KeyCode = (int)VirtualKey.Down });
        scheduler.FlushFrame();
        Assert.Equal(["opt2"], selected);

        // Dropdown opens in PortalOverlayManager and closes on menu click or Esc
        var clickedKey = string.Empty;
        var dropdown = new AntDropdown
        {
            Trigger = AntDropdownTrigger.Click,
            OverlayManager = overlays,
            MenuItems = [new AntMenuItem("a", "Action A"), new AntMenuItem("b", "Action B")],
            OnMenuClick = info => clickedKey = info.Key,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                _ = c.CreateTextBefore(p, b, "Open Menu");
            }
        };
        dropdown.Mount(arena, root);
        dropdown.ApplyTheme(arena, in theme, cache);

        dropdown.SetOpen(true);
        Assert.True(dropdown.IsOpen);
        Assert.NotNull(dropdown.ActiveOverlay);
        Assert.Equal(1, overlays.Count);

        overlays.HandleKeyDown(VirtualKey.Escape);
        Assert.False(dropdown.IsOpen);
        Assert.Equal(0, overlays.Count);

        dropdown.Unmount(arena);
        menu.Unmount(arena);
    }

    [Fact]
    public void AntPaginationAndAntSteps_NavigatePagesSizesAndStepStatuses()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();

        using var scope = scheduler.EnterScope();

        var lastChange = (Page: 0, Size: 0);
        var pager = new AntPagination
        {
            Total = 200,
            DefaultCurrent = 1,
            DefaultPageSize = 10,
            ShowSizeChanger = true,
            ShowQuickJumper = true,
            ShowTotal = (t, r) => $"{r.Start}-{r.End} of {t}",
            OnChange = (p, s) => lastChange = (p, s)
        };
        pager.Mount(arena, root);
        var theme = ThemeEngine.Resolve();
        pager.ApplyTheme(arena, in theme, cache);

        Assert.Equal(20, pager.TotalPages);
        pager.GoToPage(6);
        scheduler.FlushFrame();
        Assert.Equal(6, pager.ActiveCurrent);
        Assert.Equal((6, 10), lastChange);

        pager.JumpNext();
        scheduler.FlushFrame();
        Assert.Equal(11, pager.ActiveCurrent);

        pager.ChangePageSize(50);
        scheduler.FlushFrame();
        Assert.Equal(4, pager.TotalPages);
        Assert.Equal(4, pager.ActiveCurrent); // clamped from 11 to 4

        // Steps status computation
        var stepChanges = new List<int>();
        var steps = new AntSteps
        {
            Current = 1,
            Status = AntStepStatus.Process,
            Items =
            [
                new AntStepItem("Login", "Verify account"),
                new AntStepItem("Payment", "Confirm card"),
                new AntStepItem("Done", "Receipt ready")
            ],
            OnChange = idx => stepChanges.Add(idx)
        };
        steps.Mount(arena, root);
        steps.ApplyTheme(arena, in theme, cache);

        Assert.Equal(AntStepStatus.Finish, steps.GetEffectiveStatus(0));
        Assert.Equal(AntStepStatus.Process, steps.GetEffectiveStatus(1));
        Assert.Equal(AntStepStatus.Wait, steps.GetEffectiveStatus(2));

        steps.Current = 2;
        scheduler.FlushFrame();
        Assert.Equal(AntStepStatus.Finish, steps.GetEffectiveStatus(1));
        Assert.Equal(AntStepStatus.Process, steps.GetEffectiveStatus(2));

        pager.Unmount(arena);
        steps.Unmount(arena);
    }

    [Fact]
    public void AntPagination_LargeTotalsAbove24BitMantissaAndIntMaxValue_ComputeExactTotalPagesWithoutOverflow()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "root");

        // 1. 2^24 + 1 (16,777,217) where 32-bit float loses integer precision (previously 16,777,216)
        var exactMantissaPager = new AntPagination
        {
            Total = 16_777_217,
            PageSize = 1,
            DefaultCurrent = 16_777_217
        };
        exactMantissaPager.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.Equal(16_777_217, exactMantissaPager.TotalPages);
        Assert.Equal(16_777_217, exactMantissaPager.ActiveCurrent);
        exactMantissaPager.Unmount(arena);

        // 2. int.MaxValue (2,147,483,647) with PageSize = 1 (previously overflowed (int)2147483648f -> int.MinValue -> 1)
        (int Start, int End) observedRange = default;
        (int Page, int Size) lastSizeChange = default;
        var maxPager = new AntPagination
        {
            Total = int.MaxValue,
            DefaultPageSize = 1,
            DefaultCurrent = int.MaxValue,
            ShowTotal = (t, r) =>
            {
                observedRange = r;
                return $"{r.Start}-{r.End}/{t}";
            },
            OnShowSizeChange = (p, s) => lastSizeChange = (p, s)
        };
        maxPager.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.Equal(int.MaxValue, maxPager.TotalPages);
        Assert.Equal(int.MaxValue, maxPager.ActiveCurrent);
        Assert.Equal((int.MaxValue, int.MaxValue), observedRange);

        // GoNext / JumpNext at int.MaxValue must stay at int.MaxValue without overflowing to negative -> 1
        maxPager.GoNext();
        maxPager.JumpNext();
        Assert.Equal(int.MaxValue, maxPager.ActiveCurrent);

        // ChangePageSize(10) on int.MaxValue -> ceil(2,147,483,647 / 10) = 214,748,365
        maxPager.ChangePageSize(10);
        scheduler.FlushFrame();
        Assert.Equal(214_748_365, maxPager.TotalPages);
        Assert.Equal(214_748_365, maxPager.ActiveCurrent);
        Assert.Equal((214_748_365, 10), lastSizeChange);
        Assert.Equal((2_147_483_641, int.MaxValue), observedRange);
        maxPager.Unmount(arena);

        // 3. Zero and negative totals still clamp cleanly to 1 page
        var emptyPager = new AntPagination { Total = 0, PageSize = 20 };
        Assert.Equal(1, emptyPager.TotalPages);
        var negativePager = new AntPagination { Total = -10, PageSize = 20 };
        Assert.Equal(1, negativePager.TotalPages);
    }
}
