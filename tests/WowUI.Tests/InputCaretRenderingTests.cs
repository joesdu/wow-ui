using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Gallery;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class InputCaretRenderingTests
{
    private sealed class CapturingBackend : IRenderBackend
    {
        private readonly List<DisplayListCommand> _lastFlatCommands = new();

        public int SubmitCount { get; private set; }
        public List<DisplayListCommand> LastCommands => _lastFlatCommands;
        public string BackendName => "CaretCapturingTestBackend";
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            SubmitCount++;
            _lastFlatCommands.Clear();
            Flatten(displayList, displayList, 0f, 0f);
        }

        private void Flatten(DisplayList root, DisplayList current, float offsetX, float offsetY)
        {
            var cmds = current.Commands;
            for (var i = 0; i < cmds.Count; i++)
            {
                var cmd = cmds[i];
                if (cmd.Kind == DisplayListCommandKind.DrawLayer
                    && root.TryGetLayer(cmd.LayerId, out var layer)
                    && layer is not null)
                {
                    Flatten(root, layer, offsetX + cmd.Rect.X, offsetY + cmd.Rect.Y);
                }
                else
                {
                    var shifted = cmd with
                    {
                        Rect = new LayoutRect(cmd.Rect.X + offsetX, cmd.Rect.Y + offsetY, cmd.Rect.Width, cmd.Rect.Height)
                    };
                    _lastFlatCommands.Add(shifted);
                }
            }
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, SubmitCount > 0 ? 1 : 0, 0, 0, 0);
        public void Dispose() { }
    }

    private static (NodeArena Arena, ReactiveScheduler Scheduler, FlexLayoutEngine Layout, CapturingBackend Backend, RenderFramePipeline Pipeline, FocusManager Focus, ConfigProvider Config, NodeId Root) CreateHost(ThemeConfig? themeConfig = null)
    {
        var arena = new NodeArena();
        var scheduler = ReactiveScheduler.Current;
        var layout = new FlexLayoutEngine();
        var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var focus = new FocusManager(arena);
        var config = new ConfigProvider(themeConfig ?? new ThemeConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
        return (arena, scheduler, layout, backend, pipeline, focus, config, root);
    }

    private static List<DisplayListCommand> FindCaretCommands(CapturingBackend backend)
    {
        var list = new List<DisplayListCommand>();
        for (var i = 0; i < backend.LastCommands.Count; i++)
        {
            var cmd = backend.LastCommands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawRect
                && cmd.Rect.Width > 0.5f
                && cmd.Rect.Width <= 2.5f
                && cmd.Rect.Height >= 8f)
            {
                list.Add(cmd);
            }
        }
        return list;
    }

    private static List<DisplayListCommand> FindSelectionCommands(CapturingBackend backend, uint colorRgba = 0x521677FFu)
    {
        var list = new List<DisplayListCommand>();
        for (var i = 0; i < backend.LastCommands.Count; i++)
        {
            var cmd = backend.LastCommands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawRect && cmd.ColorRgba == colorRgba)
            {
                list.Add(cmd);
            }
        }
        return list;
    }

    [Fact]
    public void EmptyInputNode_PreservesLineHeight_AndRendersCaretAtStart()
    {
        var (arena, _, _, backend, pipeline, focus, _, root) = CreateHost();
        using var backendScope = backend;

        var input = arena.CreateNode(ElementTag.Input, "plain-input");
        arena.GetLayoutSpec(input) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 220f,
            Padding = new EdgeInsets(4f, 8f, 4f, 8f)
        };
        arena.AppendChild(root, input);

        Assert.True(focus.Focus(input, FocusOrigin.PointerInput));
        var m = pipeline.TickFrame(root, 600f, 300f, 1f, 0.0);
        Assert.False(m.Skipped);

        var contentBox = arena.GetBoxModel(input).ContentBox;
        Assert.True(contentBox.Height >= 14f, $"Empty <input> collapsed to height {contentBox.Height}");

        var carets = FindCaretCommands(backend);
        Assert.Single(carets);
        Assert.InRange(carets[0].Rect.X, contentBox.X - 0.1f, contentBox.X + 0.1f);
        Assert.True(carets[0].Rect.Height >= 14f);
    }

    [Fact]
    public void AntInput_RendersCaretForPlaceholder_MidText_TrailingSpace_Click_AndSelection()
    {
        var (arena, _, _, backend, pipeline, focus, config, root) = CreateHost();
        using var backendScope = backend;

        using var input = new AntInput
        {
            Placeholder = "Enter username",
            TextMeasurer = pipeline.TextMeasurer
        };
        input.Mount(arena, root);
        input.ApplyTheme(arena, config);
        LayoutStyleTable.Edit(arena, input.RootNode).Width = LayoutLength.Px(260f);

        // Unfocused -> zero carets
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 0.0);
        Assert.Empty(FindCaretCommands(backend));

        // Focus while showing placeholder -> caret must be at X = ContentBox.X (start), NOT after placeholder text, with high-contrast opacity.
        Assert.True(focus.Focus(input.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 0.0);

        var contentBox = arena.GetBoxModel(input.InputNode).ContentBox;
        var placeholderCarets = FindCaretCommands(backend);
        Assert.Single(placeholderCarets);
        Assert.InRange(placeholderCarets[0].Rect.X, contentBox.X - 0.1f, contentBox.X + 0.1f);
        Assert.True((placeholderCarets[0].ColorRgba >> 24) >= 0xD9u);

        // Type "Hello" -> caret moves right past "Hello"
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = "Hello" });
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        var afterHelloX = Assert.Single(FindCaretCommands(backend)).Rect.X;
        Assert.True(afterHelloX > contentBox.X + 20f);

        // Type trailing space " " -> caret advances further right (trailing space is never trimmed)
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = " " });
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        var afterSpaceX = Assert.Single(FindCaretCommands(backend)).Rect.X;
        Assert.True(afterSpaceX > afterHelloX + 1f);

        // Press Left twice -> caret moves left inside text
        _ = focus.HandleKeyDown(root, VirtualKey.Left);
        _ = focus.HandleKeyDown(root, VirtualKey.Left);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        var midX = Assert.Single(FindCaretCommands(backend)).Rect.X;
        Assert.True(midX > contentBox.X && midX < afterHelloX);

        // PointerDown near start of input moves caret to index 0
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.PointerDown, input.InputNode) { PointerX = contentBox.X + 0.5f, PointerY = contentBox.Y + 4f });
        Assert.Equal(0, input.EditModel.CaretIndex);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.InRange(Assert.Single(FindCaretCommands(backend)).Rect.X, contentBox.X - 0.1f, contentBox.X + 0.1f);

        // Ctrl+A selection -> draws selection highlight BEFORE DrawText and hides blinking caret bar while selected
        _ = focus.HandleKeyDown(root, VirtualKey.A, KeyModifiers.Control);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        var selections = FindSelectionCommands(backend);
        Assert.Single(selections);
        Assert.True(selections[0].Rect.Width > 20f);
        Assert.Empty(FindCaretCommands(backend));

        var selIndex = -1;
        var textIndex = -1;
        for (var i = 0; i < backend.LastCommands.Count; i++)
        {
            if (backend.LastCommands[i].Kind == DisplayListCommandKind.DrawRect && backend.LastCommands[i].ColorRgba == 0x521677FFu) selIndex = i;
            if (backend.LastCommands[i].Kind == DisplayListCommandKind.DrawText && backend.LastCommands[i].Text == "Hello ") textIndex = i;
        }
        Assert.True(selIndex >= 0 && textIndex > selIndex, "Selection highlight must paint behind DrawText.");

        // Blur -> clears caret and selection completely
        Assert.True(focus.ClearFocus());
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.Empty(FindCaretCommands(backend));
        Assert.Empty(FindSelectionCommands(backend));
        Assert.True(pipeline.TickFrame(root, 600f, 300f, 1f, 600.0).Skipped);
    }

    [Fact]
    public void CaretBlink_TogglesDeterministically_ResetsOnActivity_AndInvalidatesRepaintBoundary()
    {
        var (arena, _, _, backend, pipeline, focus, config, root) = CreateHost();
        using var backendScope = backend;

        var boundary = arena.CreateNode(ElementTag.Div, "CardBoundary");
        arena.SetBoundaries(boundary, NodeBoundaryFlags.RepaintBoundary);
        arena.AppendChild(root, boundary);

        using var input = new AntInput("Blink");
        input.Mount(arena, boundary);
        input.ApplyTheme(arena, config);
        LayoutStyleTable.Edit(arena, input.RootNode).Width = LayoutLength.Px(220f);

        Assert.True(focus.Focus(input.InputNode, FocusOrigin.PointerInput));
        var f1 = pipeline.TickFrame(root, 600f, 300f, 1f, 0.0);
        Assert.False(f1.Skipped);
        Assert.True(pipeline.IsCaretVisible);
        Assert.Single(FindCaretCommands(backend));

        // Sub-interval ticks skip rendering cleanly (no busy-spin)
        Assert.True(pipeline.TickFrame(root, 600f, 300f, 1f, 200.0).Skipped);
        Assert.True(pipeline.TickFrame(root, 600f, 300f, 1f, 200.0).Skipped);
        Assert.True(pipeline.IsCaretVisible);

        // Crossing 530ms toggles caret hidden and invalidates enclosing RepaintBoundary
        var fBlinkOff = pipeline.TickFrame(root, 600f, 300f, 1f, 150.0);
        Assert.False(fBlinkOff.Skipped);
        Assert.False(pipeline.IsCaretVisible);
        Assert.Empty(FindCaretCommands(backend));

        // Typing while caret is hidden immediately resets caret solid-visible
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = "!" });
        var fTyped = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.False(fTyped.Skipped);
        Assert.True(pipeline.IsCaretVisible);
        Assert.Single(FindCaretCommands(backend));

        // Crossing 530ms again toggles hidden, then another 530ms toggles visible again
        Assert.False(pipeline.TickFrame(root, 600f, 300f, 1f, 540.0).Skipped);
        Assert.False(pipeline.IsCaretVisible);
        Assert.False(pipeline.TickFrame(root, 600f, 300f, 1f, 540.0).Skipped);
        Assert.True(pipeline.IsCaretVisible);
        Assert.Single(FindCaretCommands(backend));
    }

    [Fact]
    public void AllAntDesignInputControls_RenderCaretAccurately()
    {
        var (arena, scheduler, _, backend, pipeline, focus, config, root) = CreateHost();
        using var backendScope = backend;
        using var overlays = PortalOverlayManager.Create(arena, root, focus);

        // 1. AntTextArea (multiline Enter moves caret Y onto line 2)
        using var textArea = new AntTextArea { DefaultValue = "Line 1", Placeholder = "Notes", Rows = 3 };
        textArea.Mount(arena, root);
        textArea.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(textArea.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        var line1Caret = Assert.Single(FindCaretCommands(backend));

        _ = focus.HandleKeyDown(root, VirtualKey.Enter);
        scheduler.FlushFrame();
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 16.0);
        var line2Caret = Assert.Single(FindCaretCommands(backend));
        Assert.True(line2Caret.Rect.Y > line1Caret.Rect.Y + 10f, "Pressing Enter in AntTextArea must move caret to the next line.");
        Assert.True(line2Caret.Rect.X < line1Caret.Rect.X, "Trailing newline must place caret at start of line 2.");

        // 2. AntInputPassword (masked bullets -> caret past bullets; empty placeholder -> X = 0)
        using var password = new AntInputPassword { DefaultValue = "secret", Placeholder = "Password" };
        password.Mount(arena, root);
        password.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(password.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        var pwBox = arena.GetBoxModel(password.InputNode).ContentBox;
        var pwCaret = Assert.Single(FindCaretCommands(backend));
        Assert.True(pwCaret.Rect.X > pwBox.X + 10f);

        password.PasswordValue = string.Empty;
        scheduler.FlushFrame();
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 16.0);
        var pwEmptyCaret = Assert.Single(FindCaretCommands(backend));
        Assert.InRange(pwEmptyCaret.Rect.X, pwBox.X - 0.1f, pwBox.X + 0.1f);

        // 3. AntInputSearch
        using var search = new AntInputSearch { DefaultValue = "AntTable", Placeholder = "Search..." };
        search.Mount(arena, root);
        search.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(search.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        var searchBox = arena.GetBoxModel(search.InputNode).ContentBox;
        var searchCaret = Assert.Single(FindCaretCommands(backend));
        Assert.True(searchCaret.Rect.X > searchBox.X + 20f);

        // 4. AntInputNumber
        using var number = new AntInputNumber(42);
        number.Mount(arena, root);
        number.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(number.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        var numCaret = Assert.Single(FindCaretCommands(backend));
        Assert.True(numCaret.Rect.X > arena.GetBoxModel(number.InputNode).ContentBox.X + 5f);

        // 5. AntAutoComplete & AntMentions (placeholder -> X = 0)
        using var autoComplete = new AntAutoComplete { OverlayManager = overlays, Placeholder = "Type..." };
        autoComplete.Mount(arena, root);
        autoComplete.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(autoComplete.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        var acBox = arena.GetBoxModel(autoComplete.InputNode).ContentBox;
        Assert.InRange(Assert.Single(FindCaretCommands(backend)).Rect.X, acBox.X - 0.1f, acBox.X + 0.1f);

        using var mentions = new AntMentions { OverlayManager = overlays, Placeholder = "@mention" };
        mentions.Mount(arena, root);
        mentions.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(mentions.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        var mBox = arena.GetBoxModel(mentions.InputNode).ContentBox;
        Assert.InRange(Assert.Single(FindCaretCommands(backend)).Rect.X, mBox.X - 0.1f, mBox.X + 0.1f);

        // 6. AntInputOtp (custom caret host inside active empty cell, cleared on blur)
        using var otp = new AntInputOtp { Length = 6, DefaultValue = "2026" };
        otp.Mount(arena, root);
        otp.ApplyTheme(arena, config);
        scheduler.FlushFrame();

        Assert.True(focus.Focus(otp.RootNode, FocusOrigin.PointerInput));
        scheduler.FlushFrame();
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);
        Assert.Single(FindCaretCommands(backend));

        Assert.True(focus.ClearFocus());
        scheduler.FlushFrame();
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 16.0);
        Assert.Empty(FindCaretCommands(backend));

        // 7. AntSelect (ShowSearch = true) -> dropdown auto-focuses search input and renders caret
        using var select = new AntSelect<string>
        {
            OverlayManager = overlays,
            ShowSearch = true,
            Options = [new AntSelectOption<string>("vk", "Vulkan"), new AntSelectOption<string>("mt", "Metal")]
        };
        select.Mount(arena, root);
        select.ApplyTheme(arena, config);
        scheduler.FlushFrame();
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 0.0);

        Assert.True(select.OpenDropdown());
        _ = pipeline.TickFrame(root, 600f, 400f, 1f, 16.0);
        Assert.Equal(select.SearchInputNode, focus.FocusedNode);
        Assert.Single(FindCaretCommands(backend));
    }

    [Fact]
    public void GalleryInputRouter_ClickingInputWrapperPadding_FocusesInnerInput_AndSetsTextCursor()
    {
        var arena = new NodeArena();
        var scheduler = ReactiveScheduler.Current;
        var layout = new FlexLayoutEngine();
        using var backend = new CapturingBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        pipeline.Animations = animations;

        var root = arena.CreateNode(ElementTag.Root, "Root");
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);
        var focus = new FocusManager(arena);
        using var overlays = PortalOverlayManager.Create(arena, root, focus);
        using var gallery = new GalleryApp(arena, root, scheduler, focus, overlays, animations, pipeline, initialPage: GalleryPage.DataEntry);
        gallery.UpdateViewport(1360f, 840f);
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);
        gallery.SyncAfterLayout();
        _ = pipeline.TickFrame(root, 1360f, 840f, 1f, 16.0);

        var lastCursor = CursorKind.Default;
        var router = new GalleryInputRouter(arena, root, layout, pipeline, focus, overlays, gallery, setCursor: c => lastCursor = c);

        // Hover and click left padding of AntInput wrapper -> must show CursorKind.Text and focus inner InputNode
        var inputRect = OverlayPositioner.ComputeNodeViewportRect(arena, gallery.ProjectInput!.RootNode);
        router.OnPointerMoved(inputRect.X + 3f, inputRect.Y + inputRect.Height * 0.5f);
        Assert.Equal(CursorKind.Text, lastCursor);

        router.OnPointerDown(inputRect.X + 3f, inputRect.Y + inputRect.Height * 0.5f);
        router.OnPointerUp(inputRect.X + 3f, inputRect.Y + inputRect.Height * 0.5f);
        Assert.Equal(gallery.ProjectInput.InputNode, focus.FocusedNode);
        Assert.Equal(0, gallery.ProjectInput.EditModel.CaretIndex);

        // Click empty lower half of AntTextArea box -> must focus AntTextArea.InputNode
        var taBox = arena.GetTopology(gallery.TextArea!.RootNode).FirstChild;
        var taRect = OverlayPositioner.ComputeNodeViewportRect(arena, taBox);
        router.OnPointerMoved(taRect.X + 40f, taRect.Bottom - 6f);
        Assert.Equal(CursorKind.Text, lastCursor);

        router.OnPointerDown(taRect.X + 40f, taRect.Bottom - 6f);
        router.OnPointerUp(taRect.X + 40f, taRect.Bottom - 6f);
        Assert.Equal(gallery.TextArea.InputNode, focus.FocusedNode);
    }

    [Fact]
    public void SingleLineInput_OverlongText_StaysSingleLineClipsToContentBox_ScrollsHorizontallyWithCaret_AndPreservesMultilineTextArea()
    {
        var (arena, _, _, backend, pipeline, focus, config, root) = CreateHost();
        using var backendScope = backend;

        using var input = new AntInput
        {
            Placeholder = "Paste long string",
            AllowClear = true,
            TextMeasurer = pipeline.TextMeasurer
        };
        input.Mount(arena, root);
        input.ApplyTheme(arena, config);
        LayoutStyleTable.Edit(arena, input.RootNode).Width = LayoutLength.Px(240f);

        Assert.True(focus.Focus(input.InputNode, FocusOrigin.PointerInput));
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 0.0);

        var clearWidthBefore = arena.GetBoxModel(input.ClearButtonNode).BorderBox.Width;
        var initialHeight = arena.GetBoxModel(input.InputNode).ContentBox.Height;

        const string longText = "Mobile (Android) | NImpeller (Vulkan Live GPU, DualThread) | 480x1067 @3.0x | Clicks=0 | Route=/device";
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = longText });
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);

        var contentBox = arena.GetBoxModel(input.InputNode).ContentBox;
        var clearBox = arena.GetBoxModel(input.ClearButtonNode).BorderBox;
        Assert.Equal(initialHeight, contentBox.Height, precision: 1);
        Assert.True(contentBox.Width > 80f && contentBox.Width < 240f, $"Expected bounded single-line input width, got {contentBox.Width:F1}.");
        Assert.True(clearBox.Width >= clearWidthBefore - 0.5f, $"Clear button must not shrink when input overflows (before={clearWidthBefore:F1}, after={clearBox.Width:F1}).");

        // Horizontal scroll follows the caret at the end of the 102-char string
        var scrollAtEnd = pipeline.GetSingleLineInputScrollX(input.InputNode);
        Assert.True(scrollAtEnd > 100f, $"Expected positive horizontal scroll for overflowing single-line input, got {scrollAtEnd:F1}.");

        var drawTextCmd = Assert.Single(backend.LastCommands, c => c.Kind == DisplayListCommandKind.DrawText && c.Text == longText);
        Assert.True(drawTextCmd.Rect.X < contentBox.X - 50f, $"Expected DrawText shifted left by scrollX, got X={drawTextCmd.Rect.X:F1} vs contentBox.X={contentBox.X:F1}.");
        Assert.True(drawTextCmd.Rect.Width > contentBox.Width + 100f, $"Expected unwrapped single-line DrawText width > contentBox.Width, got {drawTextCmd.Rect.Width:F1}.");
        Assert.Contains(backend.LastCommands, c => c.Kind == DisplayListCommandKind.PushClipRect);

        var caretAtEnd = Assert.Single(FindCaretCommands(backend));
        Assert.InRange(caretAtEnd.Rect.X, contentBox.X, contentBox.Right - 1f);
        Assert.True(caretAtEnd.Rect.X > contentBox.X + contentBox.Width - 10f, $"Expected caret pinned near right edge, got X={caretAtEnd.Rect.X:F1}, right={contentBox.Right:F1}.");

        // HitTestTextCaret accounts for horizontal scrollX: clicking near right edge hits near end of text, NOT near index 20!
        var hitNearRight = pipeline.HitTestTextCaret(input.InputNode, contentBox.Right - 4f, contentBox.Y + contentBox.Height * 0.5f);
        Assert.True(hitNearRight >= longText.Length - 3, $"Expected HitTestTextCaret near right edge to resolve near end ({longText.Length}), got {hitNearRight}.");

        // Moving caret slightly left inside the visible window keeps scroll stable (no jitter)
        _ = focus.HandleKeyDown(root, VirtualKey.Left);
        _ = focus.HandleKeyDown(root, VirtualKey.Left);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.Equal(scrollAtEnd, pipeline.GetSingleLineInputScrollX(input.InputNode), precision: 1);
        var caretAfterLeft = Assert.Single(FindCaretCommands(backend));
        Assert.True(caretAfterLeft.Rect.X < caretAtEnd.Rect.X - 2f);

        // Home moves caret to index 0 and scrolls viewport back to 0
        _ = focus.HandleKeyDown(root, VirtualKey.Home);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.Equal(0f, pipeline.GetSingleLineInputScrollX(input.InputNode), precision: 2);
        var caretAtHome = Assert.Single(FindCaretCommands(backend));
        Assert.InRange(caretAtHome.Rect.X, contentBox.X - 0.1f, contentBox.X + 0.1f);

        // End scrolls back to the tail
        _ = focus.HandleKeyDown(root, VirtualKey.End);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.Equal(scrollAtEnd, pipeline.GetSingleLineInputScrollX(input.InputNode), precision: 1);

        // Ctrl+A selection highlight clips cleanly inside contentBox
        _ = focus.HandleKeyDown(root, VirtualKey.A, KeyModifiers.Control);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        var selection = Assert.Single(FindSelectionCommands(backend));
        Assert.True(selection.Rect.X >= contentBox.X - 0.1f && selection.Rect.Right <= contentBox.Right + 0.1f,
            $"Selection rect [{selection.Rect.X:F1}, {selection.Rect.Right:F1}] must clip inside contentBox [{contentBox.X:F1}, {contentBox.Right:F1}].");

        // Blur resets horizontal scroll back to 0 while keeping DrawText single-line unwrapped (clipped to contentBox)
        Assert.True(focus.ClearFocus());
        _ = pipeline.TickFrame(root, 600f, 300f, 1f, 16.0);
        Assert.Equal(0f, pipeline.GetSingleLineInputScrollX(input.InputNode), precision: 2);
        var blurredDrawText = Assert.Single(backend.LastCommands, c => c.Kind == DisplayListCommandKind.DrawText && c.Text == longText);
        Assert.InRange(blurredDrawText.Rect.X, contentBox.X - 0.1f, contentBox.X + 0.1f);
        Assert.True(blurredDrawText.Rect.Width > contentBox.Width + 100f);
    }

    private sealed class ManualTickTimeProvider : TimeProvider
    {
        private long _ticks = 1_000_000;
        public override long TimestampFrequency => 10_000_000L; // 100ns per tick
        public override long GetTimestamp() => _ticks;
        public void AdvanceMs(double ms) => _ticks += (long)(ms * 10_000.0);
    }

    [Fact]
    public void GetNextCaretBlinkDelayMs_TracksRemainingIntervalWithControllableClock_AndClearsOnSelectionDisableAndBlur()
    {
        var (arena, _, _, backend, pipeline, focus, config, root) = CreateHost();
        using var backendScope = backend;
        var clock = new ManualTickTimeProvider();
        pipeline.AnimationClock = clock;

        using var input = new AntInput("Blink");
        input.Mount(arena, root);
        input.ApplyTheme(arena, config);
        LayoutStyleTable.Edit(arena, input.RootNode).Width = LayoutLength.Px(220f);

        // Unfocused -> null (no wakeup timer needed)
        _ = pipeline.TickFrame(root, 600f, 300f, 1f);
        Assert.Null(pipeline.GetNextCaretBlinkDelayMs());

        // Focus -> returns 0 until first focused frame renders, then exact 530ms
        Assert.True(focus.Focus(input.InputNode, FocusOrigin.PointerInput));
        Assert.Equal(0.0, pipeline.GetNextCaretBlinkDelayMs());
        _ = pipeline.TickFrame(root, 600f, 300f, 1f);
        Assert.True(pipeline.IsCaretVisible);
        Assert.InRange(pipeline.GetNextCaretBlinkDelayMs() ?? -1.0, 529.0, 530.1);

        // Advance controllable clock by 200ms -> ~330ms remaining, no flip yet
        clock.AdvanceMs(200.0);
        Assert.InRange(pipeline.GetNextCaretBlinkDelayMs() ?? -1.0, 329.0, 331.0);
        Assert.True(pipeline.TickFrame(root, 600f, 300f, 1f).Skipped);
        Assert.True(pipeline.IsCaretVisible);

        // Advance another 340ms (total 540ms >= 530ms) -> due immediately (0ms), wall-clock TickFrame flips hidden
        clock.AdvanceMs(340.0);
        Assert.Equal(0.0, pipeline.GetNextCaretBlinkDelayMs());
        var hideFrame = pipeline.TickFrame(root, 600f, 300f, 1f);
        Assert.False(hideFrame.Skipped);
        Assert.False(pipeline.IsCaretVisible);
        Assert.Empty(FindCaretCommands(backend));
        Assert.InRange(pipeline.GetNextCaretBlinkDelayMs() ?? -1.0, 519.0, 521.0);

        // Selection active -> null (caret hidden while selected, no blink timer)
        _ = focus.HandleKeyDown(root, VirtualKey.A, KeyModifiers.Control);
        _ = pipeline.TickFrame(root, 600f, 300f, 1f);
        Assert.Null(pipeline.GetNextCaretBlinkDelayMs());

        // Typing clears selection -> caret solid-visible again with fresh 530ms interval
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = "X" });
        _ = pipeline.TickFrame(root, 600f, 300f, 1f);
        Assert.True(pipeline.IsCaretVisible);
        Assert.InRange(pipeline.GetNextCaretBlinkDelayMs() ?? -1.0, 529.0, 530.1);

        // Disabling blink -> null; blur -> null
        pipeline.CaretBlinkEnabled = false;
        Assert.Null(pipeline.GetNextCaretBlinkDelayMs());
        pipeline.CaretBlinkEnabled = true;
        Assert.NotNull(pipeline.GetNextCaretBlinkDelayMs());
        Assert.True(focus.ClearFocus());
        Assert.Null(pipeline.GetNextCaretBlinkDelayMs());
    }
}
