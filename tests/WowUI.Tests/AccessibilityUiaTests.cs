using System.Runtime.CompilerServices;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Demo.Shared;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AccessibilityUiaTests
{
    [Fact]
    public void SemanticsTree_DefaultDerivation_MapsTagsTextAndElementStates()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "MainWindow");
        var btn = arena.CreateNode(ElementTag.Button, "SubmitBtn");
        arena.SetText(btn, "Save Changes");
        var disabledBtn = arena.CreateNode(ElementTag.Button, "DisabledBtn");
        arena.SetText(disabledBtn, "Delete");
        arena.SetStateFlag(disabledBtn, ElementStateFlags.Disabled, true);
        var focusedInput = arena.CreateNode(ElementTag.Input, "NameInput");
        arena.SetText(focusedInput, "Ada");
        arena.SetStateFlag(focusedInput, ElementStateFlags.Focus, true);
        var label = arena.CreateNode(ElementTag.Text, "StatusText");
        arena.SetText(label, "Ready");
        var wrapperDiv = arena.CreateNode(ElementTag.Div, "Wrapper");

        arena.AppendChild(root, wrapperDiv);
        arena.AppendChild(wrapperDiv, btn);
        arena.AppendChild(wrapperDiv, disabledBtn);
        arena.AppendChild(wrapperDiv, focusedInput);
        arena.AppendChild(wrapperDiv, label);

        // Zero explicit overrides recorded yet.
        Assert.False(SemanticsTree.HasExplicitSemantics(arena, btn));
        Assert.False(SemanticsTree.TryGetOverride(arena, btn, out _));

        var rootData = SemanticsTree.ResolveNode(arena, root, "App Title");
        Assert.Equal(SemanticsRole.Window, rootData.Role);
        Assert.Equal("App Title", rootData.Name);
        Assert.True(rootData.IsEnabled);

        var btnData = SemanticsTree.ResolveNode(arena, btn);
        Assert.Equal(SemanticsRole.Button, btnData.Role);
        Assert.Equal("Save Changes", btnData.Name);
        Assert.True(btnData.IsEnabled);
        Assert.True(btnData.IsFocusable);
        Assert.False(btnData.IsFocused);

        var disabledData = SemanticsTree.ResolveNode(arena, disabledBtn);
        Assert.Equal(SemanticsRole.Button, disabledData.Role);
        Assert.Equal("Delete", disabledData.Name);
        Assert.False(disabledData.IsEnabled);
        Assert.False(disabledData.IsFocusable);

        var inputData = SemanticsTree.ResolveNode(arena, focusedInput);
        Assert.Equal(SemanticsRole.TextBox, inputData.Role);
        Assert.Equal("Ada", inputData.Value);
        Assert.True(inputData.IsEnabled);
        Assert.True(inputData.IsFocusable);
        Assert.True(inputData.IsFocused);

        var textData = SemanticsTree.ResolveNode(arena, label);
        Assert.Equal(SemanticsRole.Text, textData.Role);
        Assert.Equal("Ready", textData.Name);
        Assert.False(textData.IsFocusable);

        var divData = SemanticsTree.ResolveNode(arena, wrapperDiv);
        Assert.Equal(SemanticsRole.None, divData.Role);
    }

    [Fact]
    public void SemanticsTree_ExplicitOverridesClearAndGenerationalSlotReuse_AreValidated()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var customDiv = arena.CreateNode(ElementTag.Div, "Check");
        arena.SetStateFlag(customDiv, ElementStateFlags.Checked, true);
        arena.AppendChild(root, customDiv);

        SemanticsTree.SetSemantics(
            arena,
            customDiv,
            role: SemanticsRole.CheckBox,
            name: "Enable Telemetry",
            helpText: "Shares anonymous frame metrics",
            isFocusable: true);

        Assert.True(SemanticsTree.HasExplicitSemantics(arena, customDiv));
        var resolved = SemanticsTree.ResolveNode(arena, customDiv);
        Assert.Equal(SemanticsRole.CheckBox, resolved.Role);
        Assert.Equal("Enable Telemetry", resolved.Name);
        Assert.Equal("Shares anonymous frame metrics", resolved.HelpText);
        Assert.True(resolved.IsFocusable);
        Assert.True(resolved.IsChecked);

        // Clear restores automatic derivation (Div -> SemanticsRole.None).
        SemanticsTree.ClearSemantics(arena, customDiv);
        Assert.False(SemanticsTree.HasExplicitSemantics(arena, customDiv));
        Assert.Equal(SemanticsRole.None, SemanticsTree.ResolveNode(arena, customDiv).Role);

        // Generational reuse: override on a destroyed node must NOT leak onto a newly allocated node in the same slot.
        SemanticsTree.SetSemantics(arena, customDiv, role: SemanticsRole.Dialog, name: "Stale Dialog", isHidden: true);
        var oldIndex = customDiv.Index;
        var oldGen = customDiv.Generation;
        arena.DestroySubtree(customDiv);

        var reused = arena.CreateNode(ElementTag.Button, "FreshBtn");
        arena.SetText(reused, "Fresh Button");
        Assert.Equal(oldIndex, reused.Index);
        Assert.NotEqual(oldGen, reused.Generation);

        Assert.False(SemanticsTree.HasExplicitSemantics(arena, reused));
        var freshData = SemanticsTree.ResolveNode(arena, reused);
        Assert.Equal(SemanticsRole.Button, freshData.Role);
        Assert.Equal("Fresh Button", freshData.Name);
        Assert.False(freshData.IsHidden);
    }

    [Fact]
    public void SemanticsTree_BuildSnapshot_PrunesWrapperDivsHiddenSubtreesAndAbsorbsButtonChildText()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var outerDiv = arena.CreateNode(ElementTag.Div, "Outer");
        var innerDiv = arena.CreateNode(ElementTag.Div, "Inner");
        var text1 = arena.CreateNode(ElementTag.Text, "Heading");
        arena.SetText(text1, "Dashboard");

        // Button whose label lives in a nested <text> child inside a wrapper <div>.
        var compositeBtn = arena.CreateNode(ElementTag.Button, "CompositeButton");
        var btnInnerDiv = arena.CreateNode(ElementTag.Div, "BtnInner");
        var btnChildText = arena.CreateNode(ElementTag.Text, "BtnLabel");
        arena.SetText(btnChildText, "Launch");

        // Named Group container must be preserved as a semantic parent.
        var groupDiv = arena.CreateNode(ElementTag.Div, "ActionGroup");
        SemanticsTree.SetSemantics(arena, groupDiv, name: "Actions");
        var btn2 = arena.CreateNode(ElementTag.Button, "Secondary");
        arena.SetText(btn2, "Cancel");

        // Hidden wrapper prunes its entire subtree including interactive children.
        var hiddenDiv = arena.CreateNode(ElementTag.Div, "HiddenPanel");
        SemanticsTree.SetSemantics(arena, hiddenDiv, isHidden: true);
        var hiddenBtn = arena.CreateNode(ElementTag.Button, "HiddenBtn");
        arena.SetText(hiddenBtn, "Secret");

        arena.AppendChild(root, outerDiv);
        arena.AppendChild(outerDiv, innerDiv);
        arena.AppendChild(innerDiv, text1);
        arena.AppendChild(innerDiv, compositeBtn);
        arena.AppendChild(compositeBtn, btnInnerDiv);
        arena.AppendChild(btnInnerDiv, btnChildText);
        arena.AppendChild(outerDiv, groupDiv);
        arena.AppendChild(groupDiv, btn2);
        arena.AppendChild(outerDiv, hiddenDiv);
        arena.AppendChild(hiddenDiv, hiddenBtn);

        var snapshot = SemanticsTree.BuildSnapshot(arena, root, "App Window");

        // Expected visible semantic tree:
        // Root (Window) -> [text1("Dashboard"), compositeBtn("Launch"), groupDiv("Actions") -> [btn2("Cancel")]]
        Assert.Equal(5, snapshot.Count);
        Assert.False(snapshot.TryFindIndex(outerDiv, out _));
        Assert.False(snapshot.TryFindIndex(innerDiv, out _));
        Assert.False(snapshot.TryFindIndex(btnInnerDiv, out _));
        Assert.False(snapshot.TryFindIndex(btnChildText, out _));
        Assert.False(snapshot.TryFindIndex(hiddenDiv, out _));
        Assert.False(snapshot.TryFindIndex(hiddenBtn, out _));

        Assert.Equal(text1, snapshot.GetFirstChild(root));
        Assert.Equal(compositeBtn, snapshot.GetNextSibling(text1));
        Assert.Equal(groupDiv, snapshot.GetNextSibling(compositeBtn));
        Assert.Equal(groupDiv, snapshot.GetLastChild(root));
        Assert.Equal(NodeId.None, snapshot.GetNextSibling(groupDiv));

        Assert.True(snapshot.TryGetNode(compositeBtn, out var compEntry));
        Assert.Equal(SemanticsRole.Button, compEntry.Data.Role);
        Assert.Equal("Launch", compEntry.Data.Name);
        Assert.Equal(0, compEntry.ChildCount);

        Assert.Equal(root, snapshot.GetParent(groupDiv));
        Assert.Equal(btn2, snapshot.GetFirstChild(groupDiv));
        Assert.Equal(groupDiv, snapshot.GetParent(btn2));
    }

    [Fact]
    public void SemanticsTree_ShowcaseApp_ProducesCleanButtonsAndTextsWithZeroWrapperDivs()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "AppRoot");
        using var app = new ShowcaseApp();
        app.Mount(arena, root);

        var configProvider = new ConfigProvider(new ThemeConfig
        {
            Algorithms = [ThemeAlgorithm.Default],
            Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
        });
        app.ApplyTheme(arena, configProvider.Theme.Value, configProvider.StyleCache);

        var layout = new FlexLayoutEngine();
        _ = layout.ComputeLayout(arena, root, 960f, 540f);

        var snapshot = SemanticsTree.BuildSnapshot(arena, root, "Showcase Window");

        // Root + 3 Buttons + 6 Texts = 10 semantic nodes; all 5 layout divs (.shell/.header-card/.toolbar/.content-card/.telemetry-bar) pruned.
        Assert.Equal(10, snapshot.Count);
        Assert.Equal(SemanticsRole.Window, snapshot[0].Data.Role);
        Assert.Equal(9, snapshot[0].ChildCount);

        var buttonNames = new List<string>();
        var textCount = 0;
        for (var i = 1; i < snapshot.Count; i++)
        {
            var entry = snapshot[i];
            Assert.Equal(0, entry.ParentIndex);
            Assert.True(entry.LocalBounds.Width > 0f && entry.LocalBounds.Height > 0f);
            if (entry.Data.Role == SemanticsRole.Button)
            {
                buttonNames.Add(entry.Data.Name);
            }
            else if (entry.Data.Role == SemanticsRole.Text)
            {
                textCount++;
            }
            else
            {
                Assert.Fail($"Unexpected semantic role {entry.Data.Role} in ShowcaseApp snapshot.");
            }
        }

        Assert.Equal(["+1 Reactive Click", "Switch Theme (T)", "F12 BoxModel Overlay"], buttonNames);
        Assert.Equal(6, textCount);
    }

    [Fact]
    public void InMemoryAccessibilityBridge_IsLazyWhenInactiveAndTracksNotificationsBoundsAndInvoke()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var enabledBtn = arena.CreateNode(ElementTag.Button, "Go");
        arena.SetText(enabledBtn, "Go");
        var disabledBtn = arena.CreateNode(ElementTag.Button, "Stop");
        arena.SetText(disabledBtn, "Stop");
        arena.SetStateFlag(disabledBtn, ElementStateFlags.Disabled, true);
        arena.AppendChild(root, enabledBtn);
        arena.AppendChild(root, disabledBtn);

        arena.GetBoxModel(enabledBtn).BorderBox = new LayoutRect(20f, 30f, 120f, 36f);

        var clicks = 0;
        var disabledClicks = 0;
        arena.BindEvent(enabledBtn, EventKind.Click, () => clicks++);
        arena.BindEvent(disabledBtn, EventKind.Click, () => disabledClicks++);

        using var bridge = new InMemoryAccessibilityBridge();
        bridge.Attach(arena, root, id =>
        {
            var local = arena.GetBoxModel(id).BorderBox;
            return new LayoutRect(100f + local.X * 1.5f, 50f + local.Y * 1.5f, local.Width * 1.5f, local.Height * 1.5f);
        });

        // Inactive client: zero notifications recorded and zero snapshot builds.
        Assert.False(bridge.IsClientActive);
        bridge.NotifyTreeChanged();
        bridge.NotifyFocusChanged(enabledBtn);
        bridge.NotifyPropertyChanged(enabledBtn, AccessibilityPropertyKind.Name, "Old", "Go");
        Assert.Equal(0, bridge.TreeChangedCount);
        Assert.Empty(bridge.FocusHistory);
        Assert.Empty(bridge.PropertyChanges);
        Assert.Equal(0, bridge.SnapshotBuildCount);

        // Activate client and verify notifications, screen mapping, and Invoke semantics.
        bridge.SetClientActive(true);
        Assert.True(bridge.IsClientActive);
        bridge.NotifyTreeChanged();
        bridge.NotifyFocusChanged(enabledBtn);
        bridge.NotifyPropertyChanged(enabledBtn, AccessibilityPropertyKind.Name, "Old", "Go");

        Assert.Equal(1, bridge.TreeChangedCount);
        Assert.Equal(enabledBtn, bridge.LastFocusedNode);
        Assert.Single(bridge.FocusHistory);
        Assert.Single(bridge.PropertyChanges);
        Assert.Equal(AccessibilityPropertyKind.Name, bridge.PropertyChanges[0].Property);

        var snap = bridge.GetSnapshot("Headless");
        Assert.Equal(3, snap.Count);
        Assert.Equal(1, bridge.SnapshotBuildCount);

        var mapped = bridge.GetScreenBounds(enabledBtn);
        Assert.Equal(new LayoutRect(130f, 95f, 180f, 54f), mapped);

        Assert.True(bridge.TryInvoke(enabledBtn));
        Assert.Equal(1, clicks);

        Assert.False(bridge.TryInvoke(disabledBtn));
        Assert.Equal(0, disabledClicks);
    }

    [Fact]
    public void Win32UiaAbiAndGeometry_MatchWindowsSdkLayoutsAndDpiScreenTransforms()
    {
        Assert.Equal(32, Unsafe.SizeOf<UiaRect>());
        Assert.Equal(8, Unsafe.SizeOf<Win32UiaPoint>());
        Assert.Equal(16, Unsafe.SizeOf<Win32UiaRect>());
        Assert.Equal(IntPtr.Size == 8 ? 24 : 16, Unsafe.SizeOf<UiaVariant>());

        // WM_GETOBJECT lParam decoding handles both sign-extended and zero-extended 64-bit UiaRootObjectId (-25).
        Assert.True(Win32UiaConstants.IsUiaRootObjectRequest(unchecked((nint)(-25))));
        Assert.True(Win32UiaConstants.IsUiaRootObjectRequest(unchecked((nint)0xFFFF_FFE7u)));
        Assert.False(Win32UiaConstants.IsUiaRootObjectRequest(-4)); // OBJID_CLIENT
        Assert.False(Win32UiaConstants.IsUiaRootObjectRequest(0));

        // Control type mappings cover every SemanticsRole.
        Assert.Equal(50032, Win32UiaConstants.MapControlType(SemanticsRole.Window));
        Assert.Equal(50026, Win32UiaConstants.MapControlType(SemanticsRole.Group));
        Assert.Equal(50000, Win32UiaConstants.MapControlType(SemanticsRole.Button));
        Assert.Equal(50020, Win32UiaConstants.MapControlType(SemanticsRole.Text));
        Assert.Equal(50004, Win32UiaConstants.MapControlType(SemanticsRole.TextBox));
        Assert.Equal(50002, Win32UiaConstants.MapControlType(SemanticsRole.CheckBox));
        Assert.Equal(50013, Win32UiaConstants.MapControlType(SemanticsRole.RadioButton));
        Assert.Equal(50018, Win32UiaConstants.MapControlType(SemanticsRole.Tab));
        Assert.Equal(50019, Win32UiaConstants.MapControlType(SemanticsRole.TabItem));
        Assert.Equal(50008, Win32UiaConstants.MapControlType(SemanticsRole.List));
        Assert.Equal(50007, Win32UiaConstants.MapControlType(SemanticsRole.ListItem));
        Assert.Equal(50032, Win32UiaConstants.MapControlType(SemanticsRole.Dialog));

        // Physical screen transform across DPI scales and negative multi-monitor origin.
        var local = new LayoutRect(24f, 40f, 190f, 36f);
        var rect150 = Win32UiaGeometry.LogicalClientToPhysicalScreen(local, clientOriginScreenX: 100, clientOriginScreenY: 200, scaleFactor: 1.5f);
        Assert.Equal(136.0, rect150.Left, precision: 4);
        Assert.Equal(260.0, rect150.Top, precision: 4);
        Assert.Equal(285.0, rect150.Width, precision: 4);
        Assert.Equal(54.0, rect150.Height, precision: 4);

        var rectNeg = Win32UiaGeometry.LogicalClientToPhysicalScreen(local, clientOriginScreenX: -1920, clientOriginScreenY: -100, scaleFactor: 2.0f);
        Assert.Equal(-1872.0, rectNeg.Left, precision: 4);
        Assert.Equal(-20.0, rectNeg.Top, precision: 4);
        Assert.Equal(380.0, rectNeg.Width, precision: 4);
        Assert.Equal(72.0, rectNeg.Height, precision: 4);

        // UiaVariant encoding/decoding for int, bool, and BSTR.
        var intVar = UiaVariant.FromInt32(50000);
        Assert.True(intVar.TryGetInt32(out var iVal));
        Assert.Equal(50000, iVal);

        var trueVar = UiaVariant.FromBool(true);
        Assert.True(trueVar.TryGetBool(out var bTrue) && bTrue);
        var falseVar = UiaVariant.FromBool(false);
        Assert.True(falseVar.TryGetBool(out var bFalse) && !bFalse);

        if (OperatingSystem.IsWindows())
        {
            var bstrVar = UiaVariant.FromBstr("WowUI 按钮");
            try
            {
                Assert.True(bstrVar.TryGetBstr(out var text));
                Assert.Equal("WowUI 按钮", text);
            }
            finally
            {
                UiaVariant.Clear(ref bstrVar);
            }
            Assert.Equal(UiaVariant.VtEmpty, bstrVar.Vt);
            Assert.Equal(0, bstrVar.Data1);
        }
    }

    [Fact]
    public void Win32UiaProvider_SourceGeneratedComVtables_NavigatePropertiesBoundsFocusAndInvoke()
    {
        if (!OperatingSystem.IsWindows()) return;

        var arena = new NodeArena();
        var focusManager = new FocusManager(arena);
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var wrapper = arena.CreateNode(ElementTag.Div, "Toolbar");
        var title = arena.CreateNode(ElementTag.Text, "Title");
        arena.SetText(title, "Counter Panel");
        var incrementBtn = arena.CreateNode(ElementTag.Button, "IncBtn");
        arena.SetText(incrementBtn, "+1 Reactive Click");
        var disabledBtn = arena.CreateNode(ElementTag.Button, "DisBtn");
        arena.SetText(disabledBtn, "Locked Action");
        arena.SetStateFlag(disabledBtn, ElementStateFlags.Disabled, true);

        SemanticsTree.SetSemantics(arena, incrementBtn, helpText: "Increments the signal counter");

        arena.AppendChild(root, wrapper);
        arena.AppendChild(wrapper, title);
        arena.AppendChild(wrapper, incrementBtn);
        arena.AppendChild(wrapper, disabledBtn);

        arena.GetBoxModel(root).BorderBox = new LayoutRect(0f, 0f, 800f, 600f);
        arena.GetBoxModel(title).BorderBox = new LayoutRect(16f, 16f, 200f, 24f);
        arena.GetBoxModel(incrementBtn).BorderBox = new LayoutRect(16f, 60f, 190f, 36f);
        arena.GetBoxModel(disabledBtn).BorderBox = new LayoutRect(220f, 60f, 160f, 36f);

        var clickCount = 0;
        var disabledClickCount = 0;
        arena.BindEvent(incrementBtn, EventKind.Click, () => clickCount++);
        arena.BindEvent(disabledBtn, EventKind.Click, () => disabledClickCount++);

        using var bridge = new Win32UiaAccessibilityBridge(hwnd: 0, scaleFactorProvider: () => 1.5f, focusManager: focusManager, windowName: "Test Window");
        bridge.Attach(arena, root, id =>
        {
            var b = arena.GetBoxModel(id).BorderBox;
            return new LayoutRect(50f + b.X * 1.5f, 40f + b.Y * 1.5f, b.Width * 1.5f, b.Height * 1.5f);
        });

        using var session = Win32UiaClientProbe.OpenLocalProviderSession(bridge);

        // Root properties & RuntimeId (NULL per UIA HWND-root spec).
        Assert.Equal("Test Window", ReadBstrProperty(session, 0, Win32UiaConstants.NamePropertyId));
        Assert.Equal(Win32UiaConstants.WindowControlTypeId, ReadIntProperty(session, 0, Win32UiaConstants.ControlTypePropertyId));
        Assert.Equal("WowUI", ReadBstrProperty(session, 0, Win32UiaConstants.FrameworkIdPropertyId));
        Assert.Null(session.GetRuntimeId(0));

        // Navigate FirstChild -> NextSibling -> NextSibling -> PreviousSibling -> LastChild -> Parent.
        var child1 = session.Navigate(0, UiaNavigateDirection.FirstChild);
        var child2 = session.Navigate(child1, UiaNavigateDirection.NextSibling);
        var child3 = session.Navigate(child2, UiaNavigateDirection.NextSibling);
        var afterChild3 = session.Navigate(child3, UiaNavigateDirection.NextSibling);
        var prevOfChild3 = session.Navigate(child3, UiaNavigateDirection.PreviousSibling);
        var lastChild = session.Navigate(0, UiaNavigateDirection.LastChild);
        var parentOfChild2 = session.Navigate(child2, UiaNavigateDirection.Parent);
        var fragRootOfChild2 = session.GetFragmentRoot(child2);

        try
        {
            Assert.NotEqual(0, child1);
            Assert.NotEqual(0, child2);
            Assert.NotEqual(0, child3);
            Assert.Equal(0, afterChild3);
            Assert.NotEqual(0, prevOfChild3);
            Assert.NotEqual(0, lastChild);
            Assert.NotEqual(0, parentOfChild2);
            Assert.NotEqual(0, fragRootOfChild2);

            // Verify pruned order: [title, incrementBtn, disabledBtn].
            Assert.Equal("Counter Panel", ReadBstrProperty(session, child1, Win32UiaConstants.NamePropertyId));
            Assert.Equal(Win32UiaConstants.TextControlTypeId, ReadIntProperty(session, child1, Win32UiaConstants.ControlTypePropertyId));
            Assert.False(ReadBoolProperty(session, child1, Win32UiaConstants.IsKeyboardFocusablePropertyId));

            Assert.Equal("+1 Reactive Click", ReadBstrProperty(session, child2, Win32UiaConstants.NamePropertyId));
            Assert.Equal(Win32UiaConstants.ButtonControlTypeId, ReadIntProperty(session, child2, Win32UiaConstants.ControlTypePropertyId));
            Assert.Equal("Increments the signal counter", ReadBstrProperty(session, child2, Win32UiaConstants.HelpTextPropertyId));
            Assert.Equal("WowUI", ReadBstrProperty(session, child2, Win32UiaConstants.FrameworkIdPropertyId));
            Assert.True(ReadBoolProperty(session, child2, Win32UiaConstants.IsEnabledPropertyId));
            Assert.True(ReadBoolProperty(session, child2, Win32UiaConstants.IsKeyboardFocusablePropertyId));
            Assert.True(ReadBoolProperty(session, child2, Win32UiaConstants.IsControlElementPropertyId));
            Assert.True(ReadBoolProperty(session, child2, Win32UiaConstants.IsContentElementPropertyId));

            Assert.Equal("Locked Action", ReadBstrProperty(session, child3, Win32UiaConstants.NamePropertyId));
            Assert.False(ReadBoolProperty(session, child3, Win32UiaConstants.IsEnabledPropertyId));

            // PreviousSibling(child3) == child2, LastChild(root) == child3, Parent(child2) == root.
            Assert.Equal("+1 Reactive Click", ReadBstrProperty(session, prevOfChild3, Win32UiaConstants.NamePropertyId));
            Assert.Equal("Locked Action", ReadBstrProperty(session, lastChild, Win32UiaConstants.NamePropertyId));
            Assert.Equal("Test Window", ReadBstrProperty(session, parentOfChild2, Win32UiaConstants.NamePropertyId));

            // RuntimeIds for child fragments use [UiaAppendRuntimeId (3), (int)nodeId.RawValue].
            if (OperatingSystem.IsWindows())
            {
                var rt2 = session.GetRuntimeId(child2);
                Assert.NotNull(rt2);
                Assert.Equal([Win32UiaConstants.UiaAppendRuntimeId, unchecked((int)incrementBtn.RawValue)], rt2);
            }

            // BoundingRectangle uses screenBoundsMapper (50 + 16*1.5 = 74, 40 + 60*1.5 = 130, 190*1.5 = 285, 36*1.5 = 54).
            Assert.Equal(Win32UiaConstants.SOk, session.GetBoundingRectangle(child2, out var btnRect));
            Assert.Equal(74.0, btnRect.Left, precision: 4);
            Assert.Equal(130.0, btnRect.Top, precision: 4);
            Assert.Equal(285.0, btnRect.Width, precision: 4);
            Assert.Equal(54.0, btnRect.Height, precision: 4);

            // ElementProviderFromPoint hits incrementBtn at its screen center (200, 150).
            var hitPtr = session.ElementProviderFromPoint(200.0, 150.0);
            try
            {
                Assert.NotEqual(0, hitPtr);
                Assert.Equal("+1 Reactive Click", ReadBstrProperty(session, hitPtr, Win32UiaConstants.NamePropertyId));
            }
            finally
            {
                Win32UiaLocalProviderSession.ReleaseComPointer(hitPtr);
            }

            // SetFocus + GetFocus synchronize through FocusManager and HasKeyboardFocusPropertyId.
            Assert.Equal(Win32UiaConstants.SOk, session.SetFocus(child2));
            Assert.Equal(incrementBtn, focusManager.FocusedNode);
            Assert.True(ReadBoolProperty(session, child2, Win32UiaConstants.HasKeyboardFocusPropertyId));
            var focusedPtr = session.GetFocus();
            try
            {
                Assert.NotEqual(0, focusedPtr);
                Assert.Equal("+1 Reactive Click", ReadBstrProperty(session, focusedPtr, Win32UiaConstants.NamePropertyId));
            }
            finally
            {
                Win32UiaLocalProviderSession.ReleaseComPointer(focusedPtr);
            }

            // InvokePattern: enabled button fires EventKind.Click, disabled button returns UIA_E_ELEMENTNOTENABLED, Text returns UIA_E_NOTSUPPORTED.
            Assert.Equal(Win32UiaConstants.SOk, session.InvokeFragment(child2));
            Assert.Equal(1, clickCount);

            Assert.Equal(Win32UiaConstants.UiaEElementNotEnabled, session.InvokeFragment(child3));
            Assert.Equal(0, disabledClickCount);

            Assert.Equal(Win32UiaConstants.UiaENotSupported, session.InvokeFragment(child1));

            // Destroyed button returns UIA_E_ELEMENTNOTAVAILABLE (both on pattern lookup and property query).
            arena.DestroySubtree(incrementBtn);
            bridge.NotifyTreeChanged();
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.InvokeFragment(child2));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.GetPropertyValue(child2, Win32UiaConstants.NamePropertyId, out _));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.GetBoundingRectangle(child2, out _));

            // Detach disconnects all cached providers cleanly and marks root & fragments unavailable.
            bridge.Detach();
            Assert.True(bridge.IsDisconnected);
            Assert.Equal(0, bridge.ActiveFragmentProviderCount);
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.InvokeFragment(child3));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.GetPropertyValue(0, Win32UiaConstants.NamePropertyId, out _));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.GetBoundingRectangle(0, out _));
        }
        finally
        {
            Win32UiaLocalProviderSession.ReleaseComPointer(fragRootOfChild2);
            Win32UiaLocalProviderSession.ReleaseComPointer(parentOfChild2);
            Win32UiaLocalProviderSession.ReleaseComPointer(lastChild);
            Win32UiaLocalProviderSession.ReleaseComPointer(prevOfChild3);
            Win32UiaLocalProviderSession.ReleaseComPointer(afterChild3);
            Win32UiaLocalProviderSession.ReleaseComPointer(child3);
            Win32UiaLocalProviderSession.ReleaseComPointer(child2);
            Win32UiaLocalProviderSession.ReleaseComPointer(child1);
        }
    }

    [Fact]
    public void Win32UiaProvider_OffThreadQueries_UsePrecomputedBoundsAndRejectStandaloneMutations()
    {
        if (!OperatingSystem.IsWindows()) return;

        var uiThreadId = Environment.CurrentManagedThreadId;
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "OffThreadBtn");
        arena.SetText(btn, "Run Action");
        arena.AppendChild(root, btn);
        arena.GetBoxModel(root).BorderBox = new LayoutRect(0f, 0f, 600f, 400f);
        arena.GetBoxModel(btn).BorderBox = new LayoutRect(20f, 30f, 140f, 40f);

        var clicks = 0;
        arena.BindEvent(btn, EventKind.Click, () => clicks++);

        var mapperCalls = 0;
        var mapperOffThreadCalls = 0;

        using var bridge = new Win32UiaAccessibilityBridge(hwnd: 0, windowName: "Off-Thread Test");
        bridge.Attach(arena, root, id =>
        {
            Interlocked.Increment(ref mapperCalls);
            if (Environment.CurrentManagedThreadId != uiThreadId)
            {
                Interlocked.Increment(ref mapperOffThreadCalls);
            }
            var b = arena.GetBoxModel(id).BorderBox;
            return new LayoutRect(200f + b.X * 2f, 100f + b.Y * 2f, b.Width * 2f, b.Height * 2f);
        });

        using var session = Win32UiaClientProbe.OpenLocalProviderSession(bridge);
        var btnPtr = session.Navigate(0, UiaNavigateDirection.FirstChild);
        Assert.NotEqual(0, btnPtr);
        Assert.True(mapperCalls >= 2);
        var callsAfterUiSnapshot = mapperCalls;

        try
        {
            string? offThreadName = null;
            UiaRect offThreadRect = default;
            var offThreadHitMatches = false;
            var offThreadInvokeHr = 0;
            var offThreadFocusHr = 0;
            Exception? workerError = null;

            var worker = new Thread(() =>
            {
                try
                {
                    offThreadName = ReadBstrProperty(session, btnPtr, Win32UiaConstants.NamePropertyId);
                    Assert.Equal(Win32UiaConstants.SOk, session.GetBoundingRectangle(btnPtr, out offThreadRect));

                    var hit = session.ElementProviderFromPoint(300.0, 200.0);
                    try
                    {
                        offThreadHitMatches = hit != 0 && ReadBstrProperty(session, hit, Win32UiaConstants.NamePropertyId) == "Run Action";
                    }
                    finally
                    {
                        Win32UiaLocalProviderSession.ReleaseComPointer(hit);
                    }

                    // Standalone bridge without dispatcher rejects off-UI mutations with RPC_E_WRONG_THREAD.
                    offThreadInvokeHr = session.InvokeFragment(btnPtr);
                    offThreadFocusHr = session.SetFocus(btnPtr);
                }
                catch (Exception ex)
                {
                    workerError = ex;
                }
            });
            worker.Start();
            worker.Join();

            Assert.Null(workerError);
            Assert.Equal("Run Action", offThreadName);
            Assert.Equal(240.0, offThreadRect.Left, precision: 4);
            Assert.Equal(160.0, offThreadRect.Top, precision: 4);
            Assert.Equal(280.0, offThreadRect.Width, precision: 4);
            Assert.Equal(80.0, offThreadRect.Height, precision: 4);
            Assert.True(offThreadHitMatches);
            Assert.Equal(0, mapperOffThreadCalls);
            Assert.Equal(callsAfterUiSnapshot, mapperCalls);
            Assert.Equal(Win32UiaConstants.RpcEWrongThread, offThreadInvokeHr);
            Assert.Equal(Win32UiaConstants.RpcEWrongThread, offThreadFocusHr);
            Assert.Equal(0, clicks);
        }
        finally
        {
            Win32UiaLocalProviderSession.ReleaseComPointer(btnPtr);
        }

        // Standalone bridge WITH custom uiThreadDispatcher marshals off-UI Invoke cleanly.
        var dispatchedCount = 0;
        using var dispatchedBridge = new Win32UiaAccessibilityBridge(
            hwnd: 0,
            windowName: "Dispatched Test",
            uiThreadDispatcher: fn =>
            {
                Interlocked.Increment(ref dispatchedCount);
                return fn();
            });
        dispatchedBridge.Attach(arena, root);
        using var dispatchedSession = Win32UiaClientProbe.OpenLocalProviderSession(dispatchedBridge);
        var dBtnPtr = dispatchedSession.Navigate(0, UiaNavigateDirection.FirstChild);
        try
        {
            var invokeHr = Win32UiaConstants.EFail;
            var worker = new Thread(() => invokeHr = dispatchedSession.InvokeFragment(dBtnPtr));
            worker.Start();
            worker.Join();

            Assert.Equal(Win32UiaConstants.SOk, invokeHr);
            Assert.Equal(1, dispatchedCount);
            Assert.Equal(1, clicks);
        }
        finally
        {
            Win32UiaLocalProviderSession.ReleaseComPointer(dBtnPtr);
        }
    }

    [Fact]
    public void Win32UiaProvider_ReAttach_RetiresPreviousGenerationFragmentsAndPreventsStaleAccess()
    {
        if (!OperatingSystem.IsWindows()) return;

        var arena1 = new NodeArena();
        var root1 = arena1.CreateNode(ElementTag.Root, "Root1");
        var btn1 = arena1.CreateNode(ElementTag.Button, "Btn1");
        arena1.SetText(btn1, "Scene One Button");
        arena1.AppendChild(root1, btn1);
        var clicks1 = 0;
        arena1.BindEvent(btn1, EventKind.Click, () => clicks1++);

        var arena2 = new NodeArena();
        var root2 = arena2.CreateNode(ElementTag.Root, "Root2");
        var btn2 = arena2.CreateNode(ElementTag.Button, "Btn2");
        arena2.SetText(btn2, "Scene Two Button");
        arena2.AppendChild(root2, btn2);
        var clicks2 = 0;
        arena2.BindEvent(btn2, EventKind.Click, () => clicks2++);

        // Notice btn1 and btn2 share the exact same NodeId raw value across the two arenas!
        Assert.Equal(btn1, btn2);

        using var bridge = new Win32UiaAccessibilityBridge(hwnd: 0, windowName: "ReAttach Window");
        bridge.Attach(arena1, root1);
        var gen1 = bridge.AttachmentGeneration;

        using var session = Win32UiaClientProbe.OpenLocalProviderSession(bridge);
        var oldFragPtr = session.Navigate(0, UiaNavigateDirection.FirstChild);
        Assert.NotEqual(0, oldFragPtr);
        Assert.Equal(Win32UiaConstants.SOk, session.AcquireInvokePatternPointer(oldFragPtr, out var oldInvokePtr));
        Assert.NotEqual(0, oldInvokePtr);
        Assert.Equal(1, bridge.ActiveFragmentProviderCount);

        // Re-attach to arena2: old fragment providers MUST be retired and invalidated by generation!
        bridge.Attach(arena2, root2);
        Assert.True(bridge.AttachmentGeneration > gen1);
        Assert.Equal(0, bridge.ActiveFragmentProviderCount);

        nint newFragPtr = 0;
        try
        {
            // Stale fragment and pre-acquired InvokePattern from generation 1 must fail with UIA_E_ELEMENTNOTAVAILABLE.
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.GetPropertyValue(oldFragPtr, Win32UiaConstants.NamePropertyId, out _));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.GetBoundingRectangle(oldFragPtr, out _));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.NavigateWithResult(oldFragPtr, UiaNavigateDirection.Parent, out var staleParent));
            Assert.Equal(0, staleParent);
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.SetFocus(oldFragPtr));
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.InvokePatternPointer(oldInvokePtr));
            Assert.Equal(0, clicks1);
            Assert.Equal(0, clicks2);

            // Navigating from the root now yields the new scene's fragment provider.
            newFragPtr = session.Navigate(0, UiaNavigateDirection.FirstChild);
            Assert.NotEqual(0, newFragPtr);
            Assert.Equal("Scene Two Button", ReadBstrProperty(session, newFragPtr, Win32UiaConstants.NamePropertyId));
            Assert.Equal(Win32UiaConstants.SOk, session.InvokeFragment(newFragPtr));
            Assert.Equal(0, clicks1);
            Assert.Equal(1, clicks2);
        }
        finally
        {
            Win32UiaLocalProviderSession.ReleaseComPointer(newFragPtr);
            Win32UiaLocalProviderSession.ReleaseComPointer(oldInvokePtr);
            Win32UiaLocalProviderSession.ReleaseComPointer(oldFragPtr);
        }
    }

    [Fact]
    public void Win32UiaProvider_ReentrantSelfDestructionAndReAttachDuringInvoke_PrunesStaleProvidersCleanly()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var selfDestructBtn = arena.CreateNode(ElementTag.Button, "SelfDestruct");
        arena.SetText(selfDestructBtn, "Remove Me");
        var survivorBtn = arena.CreateNode(ElementTag.Button, "Survivor");
        arena.SetText(survivorBtn, "Keep Me");
        arena.AppendChild(root, selfDestructBtn);
        arena.AppendChild(root, survivorBtn);

        using var bridge = new Win32UiaAccessibilityBridge(hwnd: 0, windowName: "Reentrant Window");
        bridge.Attach(arena, root);

        var destroyClicks = 0;
        arena.BindEvent(selfDestructBtn, EventKind.Click, () =>
        {
            destroyClicks++;
            arena.DestroySubtree(selfDestructBtn);
        });

        using var session = Win32UiaClientProbe.OpenLocalProviderSession(bridge);
        var selfPtr = session.Navigate(0, UiaNavigateDirection.FirstChild);
        var survivorPtr = session.Navigate(selfPtr, UiaNavigateDirection.NextSibling);
        Assert.Equal(Win32UiaConstants.SOk, session.AcquireInvokePatternPointer(selfPtr, out var preAcquiredInvokePtr));
        Assert.Equal(2, bridge.ActiveFragmentProviderCount);

        try
        {
            // First Invoke destroys selfDestructBtn reentrantly and must prune its cached provider immediately.
            Assert.Equal(Win32UiaConstants.SOk, session.InvokePatternPointer(preAcquiredInvokePtr));
            Assert.Equal(1, destroyClicks);
            Assert.Equal(1, bridge.ActiveFragmentProviderCount);

            // Second Invoke on the pre-acquired IInvokeProvider must return UIA_E_ELEMENTNOTAVAILABLE without recreating a provider.
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.InvokePatternPointer(preAcquiredInvokePtr));
            Assert.Equal(1, destroyClicks);
            Assert.Equal(1, bridge.ActiveFragmentProviderCount);

            // Reentrant Detach inside a click handler also completes cleanly and retires all providers.
            var detachClicks = 0;
            arena.BindEvent(survivorBtn, EventKind.Click, () =>
            {
                detachClicks++;
                bridge.Detach();
            });

            Assert.Equal(Win32UiaConstants.SOk, session.InvokeFragment(survivorPtr));
            Assert.Equal(1, detachClicks);
            Assert.True(bridge.IsDisconnected);
            Assert.Equal(0, bridge.ActiveFragmentProviderCount);
            Assert.Equal(Win32UiaConstants.UiaEElementNotAvailable, session.InvokeFragment(survivorPtr));
        }
        finally
        {
            Win32UiaLocalProviderSession.ReleaseComPointer(preAcquiredInvokePtr);
            Win32UiaLocalProviderSession.ReleaseComPointer(survivorPtr);
            Win32UiaLocalProviderSession.ReleaseComPointer(selfPtr);
        }
    }

    private static string ReadBstrProperty(Win32UiaLocalProviderSession session, nint providerPtr, int propertyId)
    {
        Assert.Equal(Win32UiaConstants.SOk, session.GetPropertyValue(providerPtr, propertyId, out var variant));
        try
        {
            Assert.True(variant.TryGetBstr(out var text));
            return text ?? string.Empty;
        }
        finally
        {
            UiaVariant.Clear(ref variant);
        }
    }

    private static int ReadIntProperty(Win32UiaLocalProviderSession session, nint providerPtr, int propertyId)
    {
        Assert.Equal(Win32UiaConstants.SOk, session.GetPropertyValue(providerPtr, propertyId, out var variant));
        Assert.True(variant.TryGetInt32(out var value));
        return value;
    }

    private static bool ReadBoolProperty(Win32UiaLocalProviderSession session, nint providerPtr, int propertyId)
    {
        Assert.Equal(Win32UiaConstants.SOk, session.GetPropertyValue(providerPtr, propertyId, out var variant));
        Assert.True(variant.TryGetBool(out var value));
        return value;
    }
}
