using System.Net.Http;
using System.Text.Json;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.DevTools;
using WowUI.DevTools.Protocol;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive tests for Chrome-F12-grade DevTools live editing:
/// <c>display: none</c>, extended CSS/layout properties, batch CSS paste, inline &amp; matched-rule checkbox toggling,
/// copy-on-write matched stylesheet live editing, <c>data-*</c> attributes, live DOM mutations, Undo/Redo,
/// CSS export, native <see cref="InAppDevToolsPanel"/> inputs/nudging/splitter/split-viewport, and remote HTML <c>esc()</c> regression.
/// </summary>
public sealed class DevToolsChromeF12Tests
{
    private sealed class CapturingBackend : IRenderBackend
    {
        public string BackendName => nameof(CapturingBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public int LastCommandCount { get; private set; }
        public List<string> DrawnTexts { get; } = [];

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            LastCommandCount = displayList.Commands.Count;
            DrawnTexts.Clear();
            foreach (var cmd in displayList.Commands)
            {
                if (cmd.Kind == DisplayListCommandKind.DrawText && !string.IsNullOrEmpty(cmd.Text))
                {
                    DrawnTexts.Add(cmd.Text);
                }
            }
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void DisplayNone_RemovesSubtreeFromFlexGridLayoutHitTestAndPaint()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var flexBox = arena.CreateNode(ElementTag.Div, "FlexRow");
        arena.GetLayoutSpec(flexBox) = new NodeLayoutSpec { IsFlexRow = true, HasExplicitWidth = true, HasExplicitHeight = true, Width = 400f, Height = 100f };
        var itemA = arena.CreateNode(ElementTag.Button, "ItemA");
        arena.SetText(itemA, "Alpha");
        arena.GetLayoutSpec(itemA) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 40f };
        var itemB = arena.CreateNode(ElementTag.Button, "ItemB");
        arena.SetText(itemB, "Beta");
        arena.GetLayoutSpec(itemB) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 40f };

        arena.AppendChild(root, flexBox);
        arena.AppendChild(flexBox, itemA);
        arena.AppendChild(flexBox, itemB);

        _ = pipeline.TickFrame(root, 600f, 400f);
        Assert.Equal(0f, arena.GetBoxModel(itemA).BorderBox.X, precision: 1);
        Assert.Equal(100f, arena.GetBoxModel(itemB).BorderBox.X, precision: 1);
        Assert.Equal(itemA, LayoutStacking.HitTest(arena, root, 20f, 20f));
        Assert.Contains("Alpha", backend.DrawnTexts);
        Assert.Contains("Beta", backend.DrawnTexts);

        // Hide itemA with display: none -> itemB shifts to X=0, hit-test hits itemB, Alpha is not painted
        LayoutStyleTable.Edit(arena, itemA).Display = LayoutDisplayMode.None;
        arena.MarkDirty(flexBox, DirtyFlags.Layout | DirtyFlags.Paint);
        _ = pipeline.TickFrame(root, 600f, 400f);

        Assert.Equal(0f, arena.GetBoxModel(itemA).BorderBox.Width, precision: 1);
        Assert.Equal(0f, arena.GetBoxModel(itemB).BorderBox.X, precision: 1);
        Assert.Equal(itemB, LayoutStacking.HitTest(arena, root, 20f, 20f));
        Assert.DoesNotContain("Alpha", backend.DrawnTexts);
        Assert.Contains("Beta", backend.DrawnTexts);

        // Restore display: flex -> itemB returns to X=100 and Alpha paints again
        LayoutStyleTable.Edit(arena, itemA).Display = LayoutDisplayMode.Flex;
        arena.MarkDirty(flexBox, DirtyFlags.Layout | DirtyFlags.Paint);
        _ = pipeline.TickFrame(root, 600f, 400f);

        Assert.Equal(100f, arena.GetBoxModel(itemA).BorderBox.Width, precision: 1);
        Assert.Equal(100f, arena.GetBoxModel(itemB).BorderBox.X, precision: 1);
        Assert.Equal(itemA, LayoutStacking.HitTest(arena, root, 20f, 20f));
        Assert.Contains("Alpha", backend.DrawnTexts);
    }

    [Fact]
    public void DevToolsAgent_ExtendedCssPropertiesBatchPasteAndCheckboxToggle_WorkAndRestoreCleanly()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var card = arena.CreateNode(ElementTag.Div, "Card");
        arena.ToggleClass(card, CssAtomRegistry.Intern("card"), true);
        arena.AppendChild(root, card);

        var css = new StyleSheetBuilder(0);
        css.Rule(".card").Width(200f).Height(100f).Background(ColorRgba.FromHex("#FFFFFF")).Padding(8f);
        StyleResolver.AddGlobalStyleSheet(arena, css.Build());
        StyleResolver.ResolveTree(arena, root);
        _ = pipeline.TickFrame(root, 800f, 600f);

        var agent = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        agent.AttachOverlay(root);

        // 1. Batch paste CSS declarations including extended layout + visual properties
        var batchRes = agent.ExecuteCommand(new DevToolsCommandDto(
            "applyCssText",
            NodeId: card.RawValue,
            CssText: "background: #722ED1; flex-grow: 2; flex-wrap: wrap; position: relative; top: 12px; z-index: 5; overflow: hidden; box-shadow: 0 4px 12px rgba(0, 0, 0, 0.25); border: 2px solid #1677FF; line-height: 1.8;"));
        Assert.True(batchRes.Success, batchRes.Message);
        _ = pipeline.TickFrame(root, 800f, 600f);

        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, arena.GetVisualStyle(card).BackgroundRgba);
        Assert.Equal(2f, arena.GetLayoutSpec(card).FlexGrow, precision: 2);
        Assert.Equal(2f, arena.GetLayoutSpec(card).Border.Top, precision: 2);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena.GetVisualStyle(card).BorderColorRgba);
        var ext = LayoutStyleTable.GetStyle(arena, card);
        Assert.Equal(FlexWrap.Wrap, ext.FlexWrap);
        Assert.Equal(PositionType.Relative, ext.Position);
        Assert.Equal(LayoutLength.Px(12f), ext.InsetTop);
        Assert.True(ext.HasZIndex);
        Assert.Equal(5, ext.ZIndex);
        Assert.Equal(OverflowMode.Hidden, ext.OverflowX);
        Assert.True(StyleResolver.TryGetComputedBoxShadow(arena, card, out var shadow));
        Assert.Equal(1, shadow.LayerCount);

        // 2. Checkbox uncheck (toggleInlineProperty enabled=false) disables background while preserving it as Enabled=false
        var offRes = agent.ExecuteCommand(new DevToolsCommandDto("toggleInlineProperty", NodeId: card.RawValue, Property: "background", Enabled: false));
        Assert.True(offRes.Success);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(card).BackgroundRgba);

        var snapDisabled = agent.CaptureFullSnapshot(root);
        var cardSnap = snapDisabled.RootElement!.Children[0];
        Assert.Contains(cardSnap.InlineOverrides!, o => o.Property == "background" && o.Value == "#722ED1" && !o.Enabled);
        Assert.Equal("relative", cardSnap.ComputedStyle.Position);
        Assert.Equal("wrap", cardSnap.ComputedStyle.FlexWrap);
        Assert.Equal(5, cardSnap.ComputedStyle.ZIndex);
        Assert.NotNull(cardSnap.ComputedStyle.BoxShadow);

        // 3. Re-check background -> restores #722ED1
        var onRes = agent.ExecuteCommand(new DevToolsCommandDto("toggleInlineProperty", NodeId: card.RawValue, Property: "background", Enabled: true));
        Assert.True(onRes.Success);
        Assert.Equal(ColorRgba.FromHex("#722ED1").Packed, arena.GetVisualStyle(card).BackgroundRgba);

        // 4. Export CSS produces clean copy-ready block
        var expRes = agent.ExecuteCommand(new DevToolsCommandDto("exportCss", NodeId: card.RawValue));
        Assert.True(expRes.Success);
        Assert.Contains(".card {", expRes.ExportedCss!, StringComparison.Ordinal);
        Assert.Contains("background: #722ED1;", expRes.ExportedCss!, StringComparison.Ordinal);
        Assert.Contains("z-index: 5;", expRes.ExportedCss!, StringComparison.Ordinal);

        // 5. Clear inline style restores both StyleDeclaration and ExtendedLayoutStyle baselines
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("clearInlineStyle", NodeId: card.RawValue)).Success);
        Assert.Equal(ColorRgba.FromHex("#FFFFFF").Packed, arena.GetVisualStyle(card).BackgroundRgba);
        var extAfterClear = LayoutStyleTable.GetStyle(arena, card);
        Assert.Equal(PositionType.Static, extAfterClear.Position);
        Assert.Equal(FlexWrap.NoWrap, extAfterClear.FlexWrap);
        Assert.False(extAfterClear.HasZIndex);
    }

    [Fact]
    public void DevToolsAgent_MatchedStylesheetRuleLiveEditing_UpdatesAllMatchingNodesAndIsolatesOtherArenas()
    {
        var sharedCss = new StyleSheetBuilder(0);
        sharedCss.Rule(".pill-btn")
            .Width(120f)
            .Height(36f)
            .Background(ColorRgba.FromHex("#1677FF"))
            .Color(ColorRgba.FromHex("#FFFFFF"))
            .Padding(8f);
        var sharedSheet = sharedCss.Build();

        // Arena 1 (inspected window) with TWO .pill-btn nodes
        var arena1 = new NodeArena();
        var scheduler1 = new ReactiveScheduler();
        using var scope1 = scheduler1.EnterScope();
        var layout1 = new FlexLayoutEngine();
        using var backend1 = new ImpellerRenderBackend();
        var pipeline1 = new RenderFramePipeline(arena1, scheduler1, layout1, backend1);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        var root1 = arena1.CreateNode(ElementTag.Root, "Root1");
        var btnA = arena1.CreateNode(ElementTag.Button, "BtnA");
        var btnB = arena1.CreateNode(ElementTag.Button, "BtnB");
        var pillAtom = CssAtomRegistry.Intern("pill-btn");
        arena1.ToggleClass(btnA, pillAtom, true);
        arena1.ToggleClass(btnB, pillAtom, true);
        arena1.AppendChild(root1, btnA);
        arena1.AppendChild(root1, btnB);
        StyleResolver.AddGlobalStyleSheet(arena1, sharedSheet);
        StyleResolver.ResolveTree(arena1, root1);

        // Arena 2 (independent window sharing the exact same ResolvedStyleSheet instance)
        var arena2 = new NodeArena();
        var root2 = arena2.CreateNode(ElementTag.Root, "Root2");
        var btnOtherWindow = arena2.CreateNode(ElementTag.Button, "BtnOther");
        arena2.ToggleClass(btnOtherWindow, pillAtom, true);
        arena2.AppendChild(root2, btnOtherWindow);
        StyleResolver.AddGlobalStyleSheet(arena2, sharedSheet);
        StyleResolver.ResolveTree(arena2, root2);

        var agent = new DevToolsAgent(arena1, pipeline1, backend1, scheduler1, config.StyleCache, () => config.Theme.Value);
        agent.AttachOverlay(root1);

        var snap1 = agent.CaptureFullSnapshot(root1);
        var btnARule = Assert.Single(snap1.RootElement!.Children[0].MatchedRules!);
        Assert.Equal(".pill-btn", btnARule.Selector);
        Assert.False(btnARule.IsModified);

        // Live-edit matched rule .pill-btn background -> BOTH btnA & btnB in Arena 1 turn green, Arena 2 stays blue!
        var editRes = agent.ExecuteCommand(new DevToolsCommandDto(
            "setRuleStyle",
            ScopeId: btnARule.ScopeId,
            SheetIndex: btnARule.SheetIndex,
            RuleIndex: btnARule.RuleIndex,
            Property: "background",
            Value: "#52C41A"));
        Assert.True(editRes.Success, editRes.Message);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena1.GetVisualStyle(btnA).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#52C41A").Packed, arena1.GetVisualStyle(btnB).BackgroundRgba);
        StyleResolver.ResolveTree(arena2, root2);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena2.GetVisualStyle(btnOtherWindow).BackgroundRgba);

        // Toggle rule property OFF via checkbox -> background removed on both nodes and appears in DisabledDeclarations
        var disRes = agent.ExecuteCommand(new DevToolsCommandDto(
            "toggleRuleProperty",
            ScopeId: btnARule.ScopeId,
            SheetIndex: btnARule.SheetIndex,
            RuleIndex: btnARule.RuleIndex,
            Property: "background",
            Enabled: false));
        Assert.True(disRes.Success);
        Assert.Equal(0u, arena1.GetVisualStyle(btnA).BackgroundRgba);
        var snapDis = agent.CaptureFullSnapshot(root1);
        var ruleAfterDis = Assert.Single(snapDis.RootElement!.Children[0].MatchedRules!);
        Assert.True(ruleAfterDis.IsModified);
        Assert.Contains(ruleAfterDis.DisabledDeclarations!, d => d.Property == "background" && d.Value == "#52C41A" && !d.Enabled);

        // Reset rule restores exact original #1677FF declaration
        var resetRes = agent.ExecuteCommand(new DevToolsCommandDto(
            "resetRuleStyle",
            ScopeId: btnARule.ScopeId,
            SheetIndex: btnARule.SheetIndex,
            RuleIndex: btnARule.RuleIndex));
        Assert.True(resetRes.Success);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena1.GetVisualStyle(btnA).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#1677FF").Packed, arena1.GetVisualStyle(btnB).BackgroundRgba);
    }

    [Fact]
    public void DevToolsAgent_LiveDomMutationsAttributesHideAndUndoRedo_WorkEndToEnd()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var list = arena.CreateNode(ElementTag.Div, "List");
        var item1 = arena.CreateNode(ElementTag.Button, "Item1");
        arena.SetText(item1, "First");
        var item2 = arena.CreateNode(ElementTag.Button, "Item2");
        arena.SetText(item2, "Second");
        arena.AppendChild(root, list);
        arena.AppendChild(list, item1);
        arena.AppendChild(list, item2);

        var css = new StyleSheetBuilder(0);
        css.Rule(StyleSelector.Parse("[data-status=\"hot\"]")).Background(ColorRgba.FromHex("#FF4D4F"));
        StyleResolver.AddGlobalStyleSheet(arena, css.Build());
        StyleResolver.ResolveTree(arena, root);
        _ = pipeline.TickFrame(root, 800f, 600f);

        var agent = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        agent.AttachOverlay(root);

        // 1. setAttribute triggers [data-status="hot"] selector live & appears in snapshot Attributes
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("setAttribute", NodeId: item1.RawValue, AttributeName: "status", AttributeValue: "hot")).Success);
        Assert.Equal(ColorRgba.FromHex("#FF4D4F").Packed, arena.GetVisualStyle(item1).BackgroundRgba);
        var snapAttr = agent.CaptureFullSnapshot(root);
        var item1Dto = snapAttr.RootElement!.Children[0].Children[0];
        Assert.Contains(item1Dto.Attributes!, a => a.Name == "data-status" && a.Value == "hot");

        // 2. setName & setText + Undo/Redo
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("setName", NodeId: item1.RawValue, Name: "HeroItem")).Success);
        Assert.Equal("HeroItem", arena.GetDebugName(item1));
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("setText", NodeId: item1.RawValue, Text: "Edited Title")).Success);
        Assert.Equal("Edited Title", arena.GetText(item1));

        Assert.True(agent.CanUndo);
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("undo")).Success);
        Assert.Equal("First", arena.GetText(item1));
        Assert.True(agent.CanRedo);
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("redo")).Success);
        Assert.Equal("Edited Title", arena.GetText(item1));

        // 3. toggleHidden sets display: none and restores display: flex
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("toggleHidden", NodeId: item1.RawValue)).Success);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(arena, item1).Display);
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("toggleHidden", NodeId: item1.RawValue)).Success);
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(arena, item1).Display);

        // 4. moveNode reorders siblings & Undo restores order
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("moveNode", NodeId: item2.RawValue, PositionMode: "up")).Success);
        Assert.Equal(item2, arena.GetTopology(list).FirstChild);
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("undo")).Success);
        Assert.Equal(item1, arena.GetTopology(list).FirstChild);

        // 5. insertElement & duplicateNode & deleteNode
        var insRes = agent.ExecuteCommand(new DevToolsCommandDto(
            "insertElement",
            NodeId: list.RawValue,
            Tag: "button",
            Text: "Added CTA",
            ClassName: "cta-btn",
            CssText: "padding: 10px; background: #13C2C2;"));
        Assert.True(insRes.Success);
        Assert.True(insRes.CreatedNodeId.HasValue);
        var created = new NodeId(insRes.CreatedNodeId!.Value);
        Assert.True(arena.IsAlive(created));
        Assert.Equal("Added CTA", arena.GetText(created));
        Assert.Equal(ColorRgba.FromHex("#13C2C2").Packed, arena.GetVisualStyle(created).BackgroundRgba);

        var dupRes = agent.ExecuteCommand(new DevToolsCommandDto("duplicateNode", NodeId: created.RawValue));
        Assert.True(dupRes.Success);
        var dup = new NodeId(dupRes.CreatedNodeId!.Value);
        Assert.True(arena.IsAlive(dup));
        Assert.Equal("Added CTA", arena.GetText(dup));
        Assert.Equal(4, arena.GetTopology(list).ChildCount);

        // Refuses deleting root
        Assert.False(agent.ExecuteCommand(new DevToolsCommandDto("deleteNode", NodeId: root.RawValue)).Success);

        // Deletes duplicate cleanly
        Assert.True(agent.ExecuteCommand(new DevToolsCommandDto("deleteNode", NodeId: dup.RawValue)).Success);
        Assert.False(arena.IsAlive(dup));
        Assert.Equal(3, arena.GetTopology(list).ChildCount);
    }

    [Fact]
    public void InAppDevToolsPanel_NativeChromeF12Editing_InputsNudgeSplitResizeCopyCssAndZeroLeak()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var btn = arena.CreateNode(ElementTag.Button, "PrimaryBtn");
        arena.SetText(btn, "Original Label");
        arena.ToggleClass(btn, CssAtomRegistry.Intern("primary-btn"), true);
        arena.GetLayoutSpec(btn) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 160f, Height = 40f };
        arena.AppendChild(root, btn);
        _ = pipeline.TickFrame(root, 1100f, 700f);

        var agent = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
        agent.AttachOverlay(root);
        agent.Overlay.SelectedNode = btn;

        var clipboard = new InMemoryClipboard();
        var baselineNodes = arena.ActiveCount;
        var baselineEffects = scheduler.ActiveEffectsCount;

        using var panel = new InAppDevToolsPanel(agent, () => root) { Clipboard = clipboard };
        panel.Mount(arena, root);
        _ = pipeline.TickFrame(root, 1100f, 700f);

        // 1. Splitter cursor & drag-to-resize updates PanelSize smoothly
        Assert.Equal(CursorKind.ResizeEW, panel.ResolveCursorForNode(panel.ResizeSplitterNode));
        var startWidth = panel.PanelSize;
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, panel.ResizeSplitterNode) { PointerX = 660f, PointerY = 200f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerMove, panel.ResizeSplitterNode) { PointerX = 560f, PointerY = 200f });
        arena.DispatchEvent(new RoutedEvent(EventKind.PointerUp, panel.ResizeSplitterNode) { PointerX = 560f, PointerY = 200f });
        Assert.Equal(startWidth + 100f, panel.PanelSize, precision: 1);

        // 2. Native freeform CSS inputs + Enter commit + Up/Down arrow numeric nudging
        var propIn = panel.CssPropertyInputNode;
        var valIn = panel.CssValueInputNode;
        Assert.False(propIn.IsNone);
        Assert.False(valIn.IsNone);

        // Select all & type "padding" in property input
        arena.DispatchEvent(new RoutedEvent(EventKind.Focus, propIn));
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, propIn) { KeyCode = (ushort)VirtualKey.A, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, propIn) { Text = "padding", IsIncrementalTextInput = true });

        // Select all & type "12px" in value input, then nudge Up (+1 -> 13px) and Shift+Up (+10 -> 23px), then Enter
        arena.DispatchEvent(new RoutedEvent(EventKind.Focus, valIn));
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, valIn) { KeyCode = (ushort)VirtualKey.A, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, valIn) { Text = "12px", IsIncrementalTextInput = true });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, valIn) { KeyCode = (ushort)VirtualKey.Up });
        Assert.Equal(13f, arena.GetLayoutSpec(btn).Padding.Top, precision: 1);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, valIn) { KeyCode = (ushort)VirtualKey.Up, Modifiers = KeyModifiers.Shift });
        Assert.Equal(23f, arena.GetLayoutSpec(btn).Padding.Top, precision: 1);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, valIn) { KeyCode = (ushort)VirtualKey.Enter });

        // 3. Copy CSS button copies modified CSS to clipboard
        arena.DispatchEvent(panel.CopyCssButtonNode, EventKind.Click);
        Assert.True(clipboard.TryGetText(out var copiedCss));
        Assert.Contains("padding: 23px", copiedCss!, StringComparison.Ordinal);

        // 4. Switch to Content sub-tab and live-edit element text & classes via native inputs
        panel.SelectElementsSubTab(DevToolsElementsSubTab.Content);
        _ = pipeline.TickFrame(root, 1100f, 700f);
        var textIn = panel.TextContentInputNode;
        Assert.False(textIn.IsNone);
        arena.DispatchEvent(new RoutedEvent(EventKind.Focus, textIn));
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, textIn) { KeyCode = (ushort)VirtualKey.A, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, textIn) { Text = "Updated Live!", IsIncrementalTextInput = true });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, textIn) { KeyCode = (ushort)VirtualKey.Enter });
        Assert.Equal("Updated Live!", arena.GetText(btn));

        // 5. Switch to Computed sub-tab and verify clean layout
        panel.SelectElementsSubTab(DevToolsElementsSubTab.Computed);
        _ = pipeline.TickFrame(root, 1100f, 700f);

        // 6. Toggle SplitViewport ON -> reserves padding on root, then Unmount restores root padding & 0 leaked nodes!
        panel.SplitViewport = true;
        _ = pipeline.TickFrame(root, 1100f, 700f);
        Assert.True(arena.GetBoxModel(root).Padding.Right >= panel.PanelSize - 1f);

        // Tree row hover target resolution works
        var btnRowIdx = panel.ElementRowTargetIds.ToList().IndexOf(btn.RawValue);
        Assert.True(btnRowIdx >= 0);
        Assert.True(panel.TryGetTreeRowTarget(panel.ElementRowNodes[btnRowIdx], out var hoveredTarget));
        Assert.Equal(btn, hoveredTarget);

        // Undo shortcut & H hide shortcut work when no input focused
        Assert.True(panel.HandlePanelKeyDown(VirtualKey.H, KeyModifiers.None));
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(arena, btn).Display);
        Assert.True(panel.HandlePanelKeyDown(VirtualKey.Z, KeyModifiers.Control));
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(arena, btn).Display);

        panel.Unmount(arena);
        _ = pipeline.TickFrame(root, 1100f, 700f);
        Assert.Equal(0f, arena.GetBoxModel(root).Padding.Right, precision: 1);
        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);
    }

    [Fact]
    public async Task DevToolsRemoteServer_HtmlDefinesEscHelperAndChromeF12Controls()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var config = new ConfigProvider(new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] });
        NodeId root;
        DevToolsAgent agent;
        DevToolsFullSnapshotDto snapBefore;
        using (scheduler.EnterScope())
        {
            root = arena.CreateNode(ElementTag.Root, "Root");
            agent = new DevToolsAgent(arena, pipeline, backend, scheduler, config.StyleCache, () => config.Theme.Value);
            agent.AttachOverlay(root);
            snapBefore = agent.CaptureFullSnapshot(root);
        }

        using var server = new DevToolsRemoteServer(agent, () => root, port: 0);
        server.Start();

        using var http = new HttpClient { BaseAddress = new Uri(server.EndpointUrl) };
        var html = await http.GetStringAsync("/");

        // Regression guard for previously undefined esc() helper causing runtime ReferenceError
        Assert.Contains("const esc =", html, StringComparison.Ordinal);
        Assert.Contains("matchedRulesBox", html, StringComparison.Ordinal);
        Assert.Contains("toggleInlineProperty", html, StringComparison.Ordinal);
        Assert.Contains("toggleRuleProperty", html, StringComparison.Ordinal);
        Assert.Contains("setRuleStyle", html, StringComparison.Ordinal);
        Assert.Contains("insertElement", html, StringComparison.Ordinal);
        Assert.Contains("duplicateNode", html, StringComparison.Ordinal);
        Assert.Contains("exportCss", html, StringComparison.Ordinal);
        Assert.Contains("cssPropList", html, StringComparison.Ordinal);

        // Verify AOT source-generated JSON round-trip of extended DTOs
        var snapJson = JsonSerializer.Serialize(snapBefore, DevToolsJsonContext.Default.DevToolsFullSnapshotDto);
        var snap = JsonSerializer.Deserialize(snapJson, DevToolsJsonContext.Default.DevToolsFullSnapshotDto);
        Assert.NotNull(snap);
        Assert.False(snap.CanUndo);
        Assert.False(snap.CanRedo);
    }
}
