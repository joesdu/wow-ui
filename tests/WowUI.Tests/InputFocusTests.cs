using WowUI.Core;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M5-03: FocusManager, HTML tabindex ordering, Tab / Shift+Tab navigation,
/// :focus vs :focus-visible state flags, Focus/Blur transitions, and KeyGesture shortcut routing.
/// </summary>
public sealed class InputFocusTests
{
    [Fact]
    public void TabOrder_FollowsHtmlRules_PositiveAscendingThenZeroDocumentOrder_ExcludingNegativeAndDisabled()
    {
        var arena = new NodeArena(32);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var naturalBtnA = arena.CreateNode(ElementTag.Button, "NaturalBtnA");
        var divTab2 = arena.CreateNode(ElementTag.Div, "DivTab2");
        var divTab1First = arena.CreateNode(ElementTag.Div, "DivTab1First");
        var divNegative = arena.CreateNode(ElementTag.Div, "DivNeg1");
        var container = arena.CreateNode(ElementTag.Div, "Container");
        var inputTab1Second = arena.CreateNode(ElementTag.Input, "InputTab1Second");
        var disabledBtn = arena.CreateNode(ElementTag.Button, "DisabledBtn");
        var divTab0 = arena.CreateNode(ElementTag.Div, "DivTab0");
        var plainText = arena.CreateNode(ElementTag.Text, "PlainText");

        arena.AppendChild(root, naturalBtnA);
        arena.AppendChild(root, divTab2);
        arena.AppendChild(root, divTab1First);
        arena.AppendChild(root, divNegative);
        arena.AppendChild(root, container);
        arena.AppendChild(container, inputTab1Second);
        arena.AppendChild(container, disabledBtn);
        arena.AppendChild(root, divTab0);
        arena.AppendChild(root, plainText);

        arena.SetTabIndex(divTab2, 2);
        arena.SetTabIndex(divTab1First, 1);
        arena.SetTabIndex(divNegative, -1);
        arena.SetTabIndex(inputTab1Second, 1);
        arena.SetTabIndex(divTab0, 0);
        arena.SetStateFlag(disabledBtn, ElementStateFlags.Disabled, true);

        var focus = new FocusManager(arena);

        // Positive tabindex ascending (ties broken by doc order), then tabindex=0 / naturally focusable in doc order.
        NodeId[] expected = [divTab1First, inputTab1Second, divTab2, naturalBtnA, divTab0];
        Assert.Equal(expected, focus.GetTabOrder(root));

        // Forward Tab traversal through entire sequence and wrap back to start.
        var forwardVisited = new List<NodeId>();
        for (var i = 0; i < expected.Length + 1; i++)
        {
            Assert.True(focus.HandleKeyDown(root, VirtualKey.Tab));
            forwardVisited.Add(focus.FocusedNode);
        }
        Assert.Equal([divTab1First, inputTab1Second, divTab2, naturalBtnA, divTab0, divTab1First], forwardVisited);

        // Reverse Shift+Tab traversal wraps backward to end and walks in exact reverse order.
        var reverseVisited = new List<NodeId>();
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.True(focus.HandleKeyDown(root, VirtualKey.Tab, KeyModifiers.Shift));
            reverseVisited.Add(focus.FocusedNode);
        }
        Assert.Equal([divTab0, naturalBtnA, divTab2, inputTab1Second, divTab1First], reverseVisited);

        // Non-wrapping boundary stops at edges.
        Assert.Equal(NodeId.None, focus.MoveFocusPrevious(root, wrap: false));
        Assert.Equal(divTab1First, focus.FocusedNode);
        Assert.True(focus.Focus(divTab0, FocusOrigin.Keyboard));
        Assert.Equal(NodeId.None, focus.MoveFocusNext(root, wrap: false));
        Assert.Equal(divTab0, focus.FocusedNode);
    }

    [Fact]
    public void FocusVisible_KeyboardSetsFocusAndFocusVisible_PointerSetsFocusOnly()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn1 = arena.CreateNode(ElementTag.Button, "Btn1");
        var btn1Label = arena.CreateNode(ElementTag.Text, "Btn1Label");
        var btn2 = arena.CreateNode(ElementTag.Button, "Btn2");
        var emptyBg = arena.CreateNode(ElementTag.Div, "EmptyBg");

        arena.AppendChild(root, btn1);
        arena.AppendChild(btn1, btn1Label);
        arena.AppendChild(root, btn2);
        arena.AppendChild(root, emptyBg);

        var focus = new FocusManager(arena);
        var focusEvents = new List<string>();
        arena.AddEventListener(btn1, EventKind.Focus, _ => focusEvents.Add("focus:btn1"));
        arena.AddEventListener(btn1, EventKind.Blur, _ => focusEvents.Add("blur:btn1"));

        // 1. Pointer press on child label resolves nearest focusable ancestor (btn1), setting Focus ONLY (not FocusVisible).
        Assert.True(focus.HandlePointerDown(btn1Label));
        Assert.Equal(btn1, focus.FocusedNode);
        Assert.Equal(FocusOrigin.PointerInput, focus.LastFocusOrigin);
        Assert.True((arena.GetState(btn1) & ElementStateFlags.Focus) != 0);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btn1) & ElementStateFlags.FocusVisible);
        Assert.Equal(["focus:btn1"], focusEvents);

        // 2. Pressing Tab moves to btn2 with Focus + FocusVisible, clearing btn1's Focus.
        Assert.True(focus.HandleKeyDown(root, VirtualKey.Tab));
        Assert.Equal(btn2, focus.FocusedNode);
        Assert.Equal(FocusOrigin.Keyboard, focus.LastFocusOrigin);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btn1) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible));
        Assert.Equal(ElementStateFlags.Focus | ElementStateFlags.FocusVisible,
            arena.GetState(btn2) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible));

        // 3. Pointer clicking already-focused btn2 clears FocusVisible while keeping Focus (no spurious Blur/Focus).
        var btn2EventCount = 0;
        arena.AddEventListener(btn2, EventKind.Focus, _ => btn2EventCount++);
        arena.AddEventListener(btn2, EventKind.Blur, _ => btn2EventCount++);
        Assert.True(focus.HandlePointerDown(btn2));
        Assert.Equal(btn2, focus.FocusedNode);
        Assert.Equal(ElementStateFlags.Focus, arena.GetState(btn2) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible));
        Assert.Equal(0, btn2EventCount);

        // 4. Pointer clicking non-focusable background clears focus and fires Blur.
        Assert.False(focus.HandlePointerDown(emptyBg));
        Assert.Equal(NodeId.None, focus.FocusedNode);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btn2) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible));
        Assert.Equal(1, btn2EventCount);
    }

    [Fact]
    public void NegativeTabIndex_FocusableManually_SkippedInTabOrder_AdvancesByDocumentOrder()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn1 = arena.CreateNode(ElementTag.Button, "Btn1");
        var modalPanel = arena.CreateNode(ElementTag.Div, "ModalPanel");
        var btn2 = arena.CreateNode(ElementTag.Button, "Btn2");

        arena.AppendChild(root, btn1);
        arena.AppendChild(root, modalPanel);
        arena.AppendChild(root, btn2);
        arena.SetTabIndex(modalPanel, -1);

        Assert.True(arena.IsFocusable(modalPanel));
        Assert.False(arena.IsTabbable(modalPanel));

        var focus = new FocusManager(arena);
        Assert.Equal([btn1, btn2], focus.GetTabOrder(root));

        // Programmatic focus on tabindex=-1 succeeds.
        Assert.True(focus.Focus(modalPanel, FocusOrigin.Programmatic));
        Assert.Equal(modalPanel, focus.FocusedNode);
        Assert.Equal(ElementStateFlags.Focus, arena.GetState(modalPanel) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible));

        // Tab from modalPanel jumps to next document-order tabbable node (btn2).
        Assert.Equal(btn2, focus.MoveFocusNext(root));

        // Shift+Tab from modalPanel jumps to previous document-order tabbable node (btn1).
        Assert.True(focus.Focus(modalPanel, FocusOrigin.Programmatic));
        Assert.Equal(btn1, focus.MoveFocusPrevious(root));
    }

    [Fact]
    public void FocusAndBlurEvents_AreNonBubblingWithRelatedTarget_AndHandleDestroyOrDisable()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btnA = arena.CreateNode(ElementTag.Button, "BtnA");
        var btnB = arena.CreateNode(ElementTag.Button, "BtnB");
        arena.AppendChild(root, btnA);
        arena.AppendChild(root, btnB);

        var trace = new List<string>();
        arena.AddEventListener(root, EventKind.Focus, _ => trace.Add("root-focus-bub"));
        arena.AddEventListener(root, EventKind.Blur, _ => trace.Add("root-blur-bub"));
        arena.AddEventListener(btnA, EventKind.Focus, e => trace.Add($"focus:A(from={e.RelatedTarget.IsNone})"));
        arena.AddEventListener(btnA, EventKind.Blur, e => trace.Add($"blur:A(to={arena.GetDebugName(e.RelatedTarget)})"));
        arena.AddEventListener(btnB, EventKind.Focus, e => trace.Add($"focus:B(from={arena.GetDebugName(e.RelatedTarget)})"));

        var focus = new FocusManager(arena);
        var changes = new List<(NodeId Prev, NodeId Next, FocusOrigin Origin)>();
        focus.FocusChanged += (prev, next, origin) => changes.Add((prev, next, origin));

        Assert.True(focus.Focus(btnA, FocusOrigin.PointerInput));
        Assert.True(focus.Focus(btnB, FocusOrigin.Keyboard));

        Assert.Equal(["focus:A(from=True)", "blur:A(to=BtnB)", "focus:B(from=BtnA)"], trace);
        Assert.Equal([(NodeId.None, btnA, FocusOrigin.PointerInput), (btnA, btnB, FocusOrigin.Keyboard)], changes);

        // Disabling focused node invalidates FocusedNode and clears focus flags lazily.
        arena.SetStateFlag(btnB, ElementStateFlags.Disabled, true);
        Assert.Equal(NodeId.None, focus.FocusedNode);
        Assert.Equal(ElementStateFlags.None, arena.GetState(btnB) & (ElementStateFlags.Focus | ElementStateFlags.FocusVisible));
        Assert.False(focus.Focus(btnB, FocusOrigin.Keyboard));

        // Destroying focused node invalidates FocusedNode safely, and reused slot resets TabIndex.
        arena.SetTabIndex(btnA, 5);
        Assert.True(focus.Focus(btnA, FocusOrigin.Keyboard));
        arena.DestroySubtree(btnA);
        Assert.Equal(NodeId.None, focus.FocusedNode);

        var recycled = arena.CreateNode(ElementTag.Div, "Recycled");
        Assert.Null(arena.GetTabIndex(recycled));
        Assert.False(arena.IsFocusable(recycled));
    }

    [Fact]
    public void ShortcutRouting_RespectsPrecedence_PreventDefault_Scoped_Global_AndTabOverride()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var workspace = arena.CreateNode(ElementTag.Div, "Workspace");
        var editor = arena.CreateNode(ElementTag.Input, "Editor");
        var sidebarBtn = arena.CreateNode(ElementTag.Button, "SidebarBtn");

        arena.AppendChild(root, workspace);
        arena.AppendChild(workspace, editor);
        arena.AppendChild(root, sidebarBtn);

        var focus = new FocusManager(arena);
        var log = new List<string>();

        var ctrlS = new KeyGesture(VirtualKey.S, KeyModifiers.Control);
        var ctrlShiftZ = new KeyGesture(VirtualKey.Z, KeyModifiers.Control | KeyModifiers.Shift);
        var altF4 = new KeyGesture(VirtualKey.F4, KeyModifiers.Alt);
        var tabGesture = new KeyGesture(VirtualKey.Tab);

        focus.RegisterGlobalShortcut(ctrlS, () => log.Add("global:Ctrl+S"));
        focus.RegisterGlobalShortcut(ctrlShiftZ, () => log.Add("global:Ctrl+Shift+Z"));
        focus.RegisterGlobalShortcut(altF4, () => log.Add("global:Alt+F4"));
        focus.RegisterShortcut(workspace, ctrlS, () => log.Add("workspace:Ctrl+S"));
        focus.RegisterShortcut(editor, ctrlS, () => log.Add("editor:Ctrl+S"));
        focus.RegisterShortcut(editor, tabGesture, () => log.Add("editor:IndentTab"));

        // 1. Focus inside editor: innermost scoped Ctrl+S shadows workspace and global.
        Assert.True(focus.Focus(editor, FocusOrigin.Keyboard));
        Assert.True(focus.HandleKeyDown(root, VirtualKey.S, KeyModifiers.Control));
        // Scoped Tab intercepts built-in focus traversal (stays on editor).
        Assert.True(focus.HandleKeyDown(root, VirtualKey.Tab));
        Assert.Equal(editor, focus.FocusedNode);
        // Unmatched scoped shortcut falls through to global Ctrl+Shift+Z and Alt+F4.
        Assert.True(focus.HandleKeyDown(root, VirtualKey.Z, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.True(focus.HandleKeyDown(root, VirtualKey.F4, KeyModifiers.Alt));

        // 2. Unregister editor's Ctrl+S -> bubbles up to workspace's Ctrl+S.
        Assert.True(focus.UnregisterShortcut(editor, ctrlS));
        Assert.True(focus.HandleKeyDown(root, VirtualKey.S, KeyModifiers.Control));

        // 3. Focus outside workspace (sidebarBtn) -> hits global Ctrl+S.
        Assert.True(focus.Focus(sidebarBtn, FocusOrigin.Keyboard));
        Assert.True(focus.HandleKeyDown(root, VirtualKey.S, KeyModifiers.Control));

        // 4. KeyDown listener calling PreventDefault suppresses both shortcuts and built-in Tab navigation.
        arena.AddEventListener(sidebarBtn, EventKind.KeyDown, e =>
        {
            log.Add($"keydown:{(VirtualKey)e.KeyCode}");
            e.PreventDefault();
        });
        Assert.True(focus.HandleKeyDown(root, VirtualKey.S, KeyModifiers.Control));
        Assert.True(focus.HandleKeyDown(root, VirtualKey.Tab));
        Assert.Equal(sidebarBtn, focus.FocusedNode);

        Assert.Equal(
        [
            "editor:Ctrl+S",
            "editor:IndentTab",
            "global:Ctrl+Shift+Z",
            "global:Alt+F4",
            "workspace:Ctrl+S",
            "global:Ctrl+S",
            "keydown:S",
            "keydown:Tab"
        ], log);
    }

    [Fact]
    public void KeyGesture_ParseFormatAndMatch_WorksAcrossModifiersAndRejectsInvalidInput()
    {
        Assert.True(KeyGesture.TryParse("Ctrl+Shift+Z", out var redo));
        Assert.Equal(new KeyGesture(VirtualKey.Z, KeyModifiers.Control | KeyModifiers.Shift), redo);
        Assert.Equal("Ctrl+Shift+Z", redo.ToString());
        Assert.True(redo.Matches(VirtualKey.Z, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.False(redo.Matches(VirtualKey.Z, KeyModifiers.Control));

        Assert.True(KeyGesture.TryParse("alt + f12", out var devTools));
        Assert.Equal(new KeyGesture(VirtualKey.F12, KeyModifiers.Alt), devTools);
        Assert.Equal("Alt+F12", devTools.ToString());

        Assert.True(KeyGesture.TryParse("Cmd+0", out var resetZoom));
        Assert.Equal(new KeyGesture(VirtualKey.D0, KeyModifiers.Meta), resetZoom);
        Assert.Equal("Meta+0", resetZoom.ToString());

        Assert.True(KeyGesture.TryParse("Shift+Tab", out var shiftTab));
        Assert.Equal(new KeyGesture(VirtualKey.Tab, KeyModifiers.Shift), shiftTab);

        Assert.False(KeyGesture.TryParse("", out _));
        Assert.False(KeyGesture.TryParse("Ctrl+", out _));
        Assert.False(KeyGesture.TryParse("Ctrl+Alt", out _));
        Assert.False(KeyGesture.TryParse("Ctrl+A+B", out _));
        Assert.False(KeyGesture.TryParse("Ctrl+NotAKey", out _));
    }

    [Fact]
    public void FocusManager_IntegratesWithStyleResolver_FocusVsFocusVisibleSelectors()
    {
        var arena = new NodeArena(16);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "Btn");
        arena.AppendChild(root, btn);

        var btnClass = CssAtomRegistry.Intern("action-btn");
        arena.ToggleClass(btn, btnClass, true);

        var focusBlue = ColorRgba.FromHex("#1677FF");
        var focusVisibleGold = ColorRgba.FromHex("#FAAD14");

        var sheetBuilder = new StyleSheetBuilder(scopeId: 0, themeHash: 1u);
        sheetBuilder.Rule(btnClass).Background(ColorRgba.FromHex("#222222")).Border(1f, ColorRgba.FromHex("#444444"));
        sheetBuilder.Rule(btnClass, state: ElementStateFlags.Focus).Border(2f, focusBlue);
        sheetBuilder.Rule(btnClass, state: ElementStateFlags.FocusVisible).Border(3f, focusVisibleGold);
        var sheet = sheetBuilder.Build();

        var focus = new FocusManager(arena);

        // Pointer focus -> matches :focus only (blue border 2px), NOT :focus-visible.
        Assert.True(focus.HandlePointerDown(btn));
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(focusBlue.Packed, arena.GetVisualStyle(btn).BorderColorRgba);
        Assert.Equal(2f, arena.GetLayoutSpec(btn).Border.Left);

        // Keyboard Tab focus -> matches :focus-visible (gold outline 3px).
        focus.ClearFocus();
        Assert.Equal(btn, focus.MoveFocusNext(root));
        StyleResolver.ApplyStyleSheet(arena, btn, sheet);
        Assert.Equal(focusVisibleGold.Packed, arena.GetVisualStyle(btn).BorderColorRgba);
        Assert.Equal(3f, arena.GetLayoutSpec(btn).Border.Left);
    }
}
