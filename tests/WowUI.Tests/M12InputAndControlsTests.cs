using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class M12InputAndControlsTests
{
    [Fact]
    public void TextEditModel_ReadOnlyBlocksUndoRedo_AndMultilineUpDownShiftEnterMeasureCurrentLine()
    {
        var model = new TextEditModel("abc\ndefgh\nij", isMultiline: true);
        model.InsertText("!");
        Assert.Equal("abc\ndefgh\nij!", model.Text);

        // ReadOnly must block Undo & Redo
        model.IsReadOnly = true;
        Assert.False(model.Undo());
        Assert.Equal("abc\ndefgh\nij!", model.Text);
        model.IsReadOnly = false;
        Assert.True(model.Undo());
        Assert.Equal("abc\ndefgh\nij", model.Text);
        model.IsReadOnly = true;
        Assert.False(model.Redo());
        Assert.Equal("abc\ndefgh\nij", model.Text);

        // Multiline Up/Down navigation & Shift+Enter newline insertion
        model.IsReadOnly = false;
        model.SetCaret(model.Text.Length); // line 2, col 2 ("ij|")
        Assert.Equal(2, model.GetDisplayCaretLineIndex());

        Assert.True(model.HandleKeyDown(VirtualKey.Up));
        Assert.Equal(1, model.GetDisplayCaretLineIndex());
        Assert.Equal(6, model.CaretIndex); // "abc\nde|fgh\nij"

        Assert.True(model.HandleKeyDown(VirtualKey.Up));
        Assert.Equal(0, model.GetDisplayCaretLineIndex());
        Assert.Equal(2, model.CaretIndex); // "ab|c\n..."

        Assert.True(model.HandleKeyDown(VirtualKey.Down));
        Assert.Equal(1, model.GetDisplayCaretLineIndex());
        Assert.Equal(6, model.CaretIndex);

        // GetDisplayCaretX on line 2 measures ONLY current line prefix ("de"), not "abc\nde"
        var singleLineDe = EstimatedTextMeasurer.Instance.Measure(new TextMeasureRequest("de", 14f)).Width;
        var caretX = model.GetDisplayCaretX(EstimatedTextMeasurer.Instance, 14f);
        Assert.Equal(singleLineDe, caretX, 2);

        // Shift+Enter inserts newline in multiline mode
        Assert.True(model.HandleKeyDown(VirtualKey.Enter, KeyModifiers.Shift));
        Assert.Contains("de\nfgh", model.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void PortalOverlayManager_ExplicitZIndexBringToFront_AutoHeightReposition_AndAutoWidthCenterOutsideClick()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlayRoot = arena.CreateNode(ElementTag.Overlay, "OverlayRoot");
        var anchor = arena.CreateNode(ElementTag.Button, "Anchor");
        arena.AppendChild(root, anchor);
        arena.AppendChild(root, overlayRoot);

        var overlays = new PortalOverlayManager(arena, overlayRoot);

        // 1. ExplicitZIndex=2000 must advance _nextZIndex so BringToFront never inverts Z-Index vs _stack
        var low = overlays.Open(new OverlayOptions { Kind = OverlayKind.Modal, ExplicitZIndex = 1000 });
        var high = overlays.Open(new OverlayOptions { Kind = OverlayKind.Modal, ExplicitZIndex = 2000 });
        Assert.True(overlays.BringToFront(low));
        Assert.True(low.ZIndex > high.ZIndex, $"Expected promoted ZIndex ({low.ZIndex}) > existing ExplicitZIndex ({high.ZIndex}).");
        Assert.Same(low, overlays.Topmost);
        overlays.CloseAll();

        // 2. Auto-height anchored overlay (PopupHeight == 0) uses measured contentBox.Height on RepositionToAnchor
        arena.GetBoxModel(anchor).BorderBox = new LayoutRect(20f, 350f, 100f, 32f);
        var anchored = overlays.OpenAnchored(
            OverlayKind.Dropdown,
            anchor,
            viewportRect: new LayoutRect(0f, 0f, 600f, 400f),
            popupWidth: 160f,
            popupHeight: 0f,
            placement: OverlayPlacement.BottomLeft,
            offset: 4f);
        arena.GetBoxModel(anchored.ContentNode).BorderBox = new LayoutRect(20f, 386f, 160f, 120f);
        var repositioned = overlays.RepositionToAnchor(anchored, new LayoutRect(0f, 0f, 600f, 400f));
        Assert.NotNull(repositioned);
        Assert.Equal(120f, repositioned!.Value.PopupRect.Height);
        Assert.True(repositioned.Value.WasFlipped, "Auto-height 120px popup near bottom of 400px viewport must flip above anchor.");
        overlays.CloseAll();

        // 3. CenterInViewport with auto-width (Width == 0) + fixed Height == 120 must still allow clicking outside child bounds
        var centered = overlays.Open(
            new OverlayOptions
            {
                Kind = OverlayKind.Modal,
                CenterInViewport = true,
                Width = 0f,
                Height = 120f,
                ShowBackdrop = true,
                DismissOnClickOutside = true
            },
            renderContent: (ref ComponentMountContext ctx, NodeId host, NodeId before, ref DisposableBag _) =>
            {
                var card = ctx.CreateElement(ElementTag.Div, "AutoWidthCard");
                ctx.AttachChild(host, card, before);
                arena.GetBoxModel(card).BorderBox = new LayoutRect(200f, 140f, 200f, 120f);
            });
        // ContentNode stretches full width (0..600), while child card occupies 200..400
        arena.GetBoxModel(centered.ContentNode).BorderBox = new LayoutRect(0f, 140f, 600f, 120f);
        Assert.Equal(OverlayPointerOutcome.ContentHit, overlays.ProcessPointerDown(250f, 180f));
        Assert.True(centered.IsOpen);
        Assert.Equal(OverlayPointerOutcome.Dismissed, overlays.ProcessPointerDown(20f, 180f));
        Assert.False(centered.IsOpen);
    }

    [Fact]
    public void VirtualListEngine_ComputeRange_GuardsOutOfBoundsScrollNaNAndNegativeOverscan()
    {
        var pastEnd = VirtualListEngine.ComputeRange(totalItems: 10, itemHeight: 32f, scrollOffsetY: 10000f, viewportHeight: 200f, overscan: -5);
        Assert.True(pastEnd.StartIndex <= pastEnd.EndIndexExclusive);
        Assert.Equal(10, pastEnd.StartIndex);
        Assert.Equal(10, pastEnd.EndIndexExclusive);

        var nanScroll = VirtualListEngine.ComputeRange(totalItems: 10, itemHeight: 32f, scrollOffsetY: float.NaN, viewportHeight: 100f, overscan: 2);
        Assert.Equal(0, nanScroll.StartIndex);
        Assert.True(nanScroll.EndIndexExclusive > 0);

        var nanHeight = VirtualListEngine.ComputeRange(totalItems: 10, itemHeight: float.NaN, scrollOffsetY: 0f, viewportHeight: 100f);
        Assert.Equal(new VirtualRange(0, 0, 0f, 0f), nanHeight);
    }

    [Fact]
    public void AntInput_SharesDefaultClipboard_SupportsPostMountImeBridge_AndAccountsForAncestorScroll()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var scroll = arena.CreateNode(ElementTag.ScrollView, "Scroll");
        LayoutStyleTable.Edit(arena, scroll).SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);
        arena.AppendChild(root, scroll);

        using var inputA = new AntInput("hello");
        using var inputB = new AntInput();
        inputA.Mount(arena, scroll);
        inputB.Mount(arena, scroll);

        // Shared default clipboard copies from inputA and pastes into inputB without manual Clipboard wiring
        var evA = new RoutedEvent(EventKind.KeyDown, inputA.InputNode) { KeyCode = (int)VirtualKey.A, Modifiers = KeyModifiers.Control };
        arena.DispatchEvent(evA);
        Assert.True(evA.IsDefaultPrevented);
        var evC = new RoutedEvent(EventKind.KeyDown, inputA.InputNode) { KeyCode = (int)VirtualKey.C, Modifiers = KeyModifiers.Control };
        arena.DispatchEvent(evC);
        Assert.True(evC.IsDefaultPrevented);
        var evV = new RoutedEvent(EventKind.KeyDown, inputB.InputNode) { KeyCode = (int)VirtualKey.V, Modifiers = KeyModifiers.Control };
        arena.DispatchEvent(evV);
        Assert.True(evV.IsDefaultPrevented);
        Assert.Equal("hello", inputB.Value);

        // Post-mount ImeBridge attachment + scroll-offset-adjusted IME caret rect
        var layout = new FlexLayoutEngine();
        ref var scrollSpec = ref arena.GetLayoutSpec(scroll);
        scrollSpec.HasExplicitHeight = true;
        scrollSpec.Height = 200f;
        ref var specA = ref arena.GetLayoutSpec(inputA.RootNode);
        specA.HasExplicitHeight = true;
        specA.Height = 40f;
        ref var specB = ref arena.GetLayoutSpec(inputB.RootNode);
        specB.HasExplicitHeight = true;
        specB.Height = 400f;
        ref var extA = ref LayoutStyleTable.Edit(arena, inputA.RootNode);
        extA.HasFlexShrink = true;
        extA.FlexShrink = 0f;
        ref var extB = ref LayoutStyleTable.Edit(arena, inputB.RootNode);
        extB.HasFlexShrink = true;
        extB.FlexShrink = 0f;
        layout.ComputeLayout(arena, root, 400f, 300f);
        Assert.True(LayoutStyleTable.SetScrollOffset(arena, scroll, 0f, 30f));

        var ime = new InMemoryImeBridge();
        inputA.ImeBridge = ime;
        arena.DispatchEvent(new RoutedEvent(EventKind.Focus, inputA.InputNode));
        Assert.True(ime.IsTextInputActive);

        var unScrolledContentY = arena.GetBoxModel(inputA.InputNode).ContentBox.Y;
        Assert.Equal(unScrolledContentY - 30f, ime.CaretRect.Y, 1);

        ime.SimulateCompositionStart();
        ime.SimulateCompositionUpdate("中文", 2);
        ime.SimulateCompositionCommit("中文");
        Assert.Equal("中文", inputA.Value);
    }

    [Fact]
    public void SixM11Inputs_SupportTextEditModel_GraphemeSafeBackspace_Clipboard_KeyboardAndBatchOtpPaste()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var overlayRoot = arena.CreateNode(ElementTag.Overlay, "Overlay");
        arena.AppendChild(root, overlayRoot);
        var overlays = new PortalOverlayManager(arena, overlayRoot);
        var sharedClip = new InMemoryClipboard();

        // 1. AntTextArea: surrogate-pair grapheme-safe Backspace, Left/Right, Undo, Shift+Enter, Clipboard, IME
        using var ta = new AntTextArea { DefaultValue = "Hi😀", MaxLength = 10, Clipboard = sharedClip };
        ta.Mount(arena, root);
        scheduler.FlushFrame();
        // Backspace deletes whole surrogate pair 😀 (2 UTF-16 chars) instead of tearing it!
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, ta.InputNode) { KeyCode = (int)VirtualKey.Backspace });
        Assert.Equal("Hi", ta.TextValue);
        // Ctrl+Z undoes back to Hi😀
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, ta.InputNode) { KeyCode = (int)VirtualKey.Z, Modifiers = KeyModifiers.Control });
        Assert.Equal("Hi😀", ta.TextValue);
        // Left arrow moves before 😀, inserting X produces HiX😀
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, ta.InputNode) { KeyCode = (int)VirtualKey.Left });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, ta.InputNode) { Text = "X" });
        Assert.Equal("HiX😀", ta.TextValue);

        // 2. AntInputPassword: SelectAll + Paste + grapheme-safe bullets
        sharedClip.SetText("p@😀!");
        using var pwd = new AntInputPassword { DefaultValue = "old", Clipboard = sharedClip };
        pwd.Mount(arena, root);
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, pwd.InputNode) { KeyCode = (int)VirtualKey.A, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, pwd.InputNode) { KeyCode = (int)VirtualKey.V, Modifiers = KeyModifiers.Control });
        Assert.Equal("p@😀!", pwd.PasswordValue);
        Assert.Equal("••••", pwd.DisplayValue); // 4 graphemes, not 5 UTF-16 chars

        // 3. AntInputSearch: Clear respects Disabled / Loading + Home/Delete work
        var searchCalls = 0;
        using var search = new AntInputSearch { DefaultValue = "abc", Loading = true, OnSearch = _ => searchCalls++, Clipboard = sharedClip };
        search.Mount(arena, root);
        scheduler.FlushFrame();
        search.Clear();
        Assert.Equal("abc", search.Query);
        Assert.Equal(0, searchCalls);
        search.Loading = false;
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, search.InputNode) { KeyCode = (int)VirtualKey.Home });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, search.InputNode) { KeyCode = (int)VirtualKey.Delete });
        Assert.Equal("bc", search.Query);

        // 4. AntAutoComplete: Left + Delete edits mid-string via TextEditModel
        using var ac = new AntAutoComplete
        {
            DefaultValue = "ab",
            OverlayManager = overlays,
            Options = [new AntAutoCompleteOption("abc@wowui.dev")],
            Clipboard = sharedClip
        };
        ac.Mount(arena, root);
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, ac.InputNode) { KeyCode = (int)VirtualKey.Left });
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, ac.InputNode) { Text = "Z" });
        Assert.Equal("aZb", ac.TextValue);

        // 5. AntMentions: newline '@' trigger + Up/Down/Enter keyboard selection + skips Disabled option
        AntMentionOption? pickedMention = null;
        using var mentions = new AntMentions
        {
            OverlayManager = overlays,
            Options =
            [
                new AntMentionOption("admin", Disabled: true),
                new AntMentionOption("alice"),
                new AntMentionOption("bob")
            ],
            OnSelect = (opt, _) => pickedMention = opt,
            Clipboard = sharedClip
        };
        mentions.Mount(arena, root);
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, mentions.InputNode) { Text = "line1\n@a" });
        Assert.True(mentions.IsPopupOpen, "Mention trigger after newline must open popup.");
        // Down moves to enabled 'alice', Enter selects it
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, mentions.InputNode) { KeyCode = (int)VirtualKey.Down });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, mentions.InputNode) { KeyCode = (int)VirtualKey.Enter });
        Assert.NotNull(pickedMention);
        Assert.Equal("alice", pickedMention!.Value);
        Assert.Equal("line1\n@alice ", mentions.TextValue);

        // 6. AntInputOtp: batch paste fires OnChange ONCE, Ctrl+V works, grapheme-safe Backspace
        var otpChanges = 0;
        using var otp = new AntInputOtp { Length = 6, OnChange = _ => otpChanges++, Clipboard = sharedClip };
        otp.Mount(arena, root);
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, otp.RootNode) { Text = "123456" });
        Assert.Equal("123456", otp.OtpValue);
        Assert.Equal(1, otpChanges);

        sharedClip.SetText("98😀7");
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, otp.RootNode) { KeyCode = (int)VirtualKey.V, Modifiers = KeyModifiers.Control });
        Assert.Equal("98😀7", otp.OtpValue);
        Assert.Equal(2, otpChanges);
        otp.Backspace(); // removes '7'
        otp.Backspace(); // removes whole '😀' surrogate pair cleanly
        Assert.Equal("98", otp.OtpValue);
    }
}
