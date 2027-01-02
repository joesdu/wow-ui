using System.Runtime.CompilerServices;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M5-04: TextEditModel caret/selection/navigation, UTF-16 surrogate pairs
/// and Unicode grapheme clusters via StringInfo, Undo/Redo stack, IClipboard Copy/Cut/Paste,
/// WM_CHAR bridge, and ITextMeasurer caret/hit-test geometry.
/// </summary>
public sealed class InputTextEditTests
{
    [Fact]
    public void NavigationAndSelection_LeftRightHomeEndShiftAndCtrlA_BehaveAsExpected()
    {
        var model = new TextEditModel("Hello World");
        Assert.Equal(11, model.CaretIndex);
        Assert.Equal(11, model.SelectionAnchor);
        Assert.False(model.HasSelection);

        // MoveHome -> 0; Shift+Right x5 -> selects "Hello".
        model.MoveHome();
        Assert.Equal(0, model.CaretIndex);
        for (var i = 0; i < 5; i++)
        {
            model.MoveRight(extendSelection: true);
        }
        Assert.True(model.HasSelection);
        Assert.Equal(0, model.SelectionStart);
        Assert.Equal(5, model.SelectionEnd);
        Assert.Equal("Hello", model.SelectedText);

        // Right without Shift collapses selection to SelectionEnd (5), not 6.
        model.MoveRight(extendSelection: false);
        Assert.False(model.HasSelection);
        Assert.Equal(5, model.CaretIndex);

        // Shift+End selects " World"; Left without Shift collapses to SelectionStart (5).
        model.MoveEnd(extendSelection: true);
        Assert.Equal(" World", model.SelectedText);
        model.MoveLeft(extendSelection: false);
        Assert.False(model.HasSelection);
        Assert.Equal(5, model.CaretIndex);

        // Ctrl+A selects entire buffer.
        Assert.True(model.HandleKeyDown(VirtualKey.A, KeyModifiers.Control));
        Assert.Equal("Hello World", model.SelectedText);
        Assert.Equal(0, model.SelectionAnchor);
        Assert.Equal(11, model.CaretIndex);

        // Backward selection (End then Shift+Home) preserves anchor > caret with normalized SelectionStart/End.
        model.MoveEnd();
        model.MoveHome(extendSelection: true);
        Assert.Equal(11, model.SelectionAnchor);
        Assert.Equal(0, model.CaretIndex);
        Assert.Equal(0, model.SelectionStart);
        Assert.Equal(11, model.SelectionEnd);
        Assert.Equal("Hello World", model.SelectedText);
    }

    [Fact]
    public void SurrogatePairsAndGraphemeClusters_NeverSplitOnNavigationDeletionOrSnapping()
    {
        // "A" (1) + "😀" (2) + "e\u0301" (2) + "👨‍👩‍👧‍👦" (11) + "🇨🇳" (4) + "汉" (1) = 21 UTF-16 code units, 6 grapheme clusters.
        const string text = "A😀e\u0301👨‍👩‍👧‍👦🇨🇳汉";
        var model = new TextEditModel(text);
        Assert.Equal(21, model.Text.Length);

        // Step left across every cluster and verify exact cluster boundary offsets.
        var leftOffsets = new List<int> { model.CaretIndex };
        while (model.CaretIndex > 0)
        {
            model.MoveLeft();
            leftOffsets.Add(model.CaretIndex);
        }
        Assert.Equal([21, 20, 16, 5, 3, 1, 0], leftOffsets);

        // Step right back across every cluster.
        var rightOffsets = new List<int> { model.CaretIndex };
        while (model.CaretIndex < model.Text.Length)
        {
            model.MoveRight();
            rightOffsets.Add(model.CaretIndex);
        }
        Assert.Equal([0, 1, 3, 5, 16, 20, 21], rightOffsets);

        // Snapping mid-surrogate / mid-ZWJ-cluster never lands inside a cluster.
        model.SetCaret(2);  // middle of "😀" [1..3) -> snaps to 1
        Assert.Equal(1, model.CaretIndex);
        model.SetCaret(10); // middle of "👨‍👩‍👧‍👦" [5..16) -> snaps to 5
        Assert.Equal(5, model.CaretIndex);

        // Delete at offset 5 removes entire 11-char ZWJ family emoji atomically.
        Assert.True(model.Delete());
        Assert.Equal("A😀e\u0301🇨🇳汉", model.Text);
        Assert.Equal(5, model.CaretIndex);

        // Backspace at offset 5 removes entire combining "e\u0301" atomically.
        Assert.True(model.Backspace());
        Assert.Equal("A😀🇨🇳汉", model.Text);
        Assert.Equal(3, model.CaretIndex);

        // Backspace at offset 3 removes entire surrogate pair "😀" (leaving zero orphan surrogates).
        Assert.True(model.Backspace());
        Assert.Equal("A🇨🇳汉", model.Text);
        Assert.Equal(1, model.CaretIndex);

        // Delete at offset 1 removes entire flag "🇨🇳" (4 chars).
        Assert.True(model.Delete());
        Assert.Equal("A汉", model.Text);
        Assert.Equal(1, model.CaretIndex);
    }

    [Fact]
    public void InsertBackspaceDelete_WithSelectionAndWmCharPipeline_WorksCleanly()
    {
        var model = new TextEditModel("hello world");
        model.SetSelection(6, 11); // "world"
        Assert.True(model.InsertText("WowUI"));
        Assert.Equal("hello WowUI", model.Text);
        Assert.Equal(11, model.CaretIndex);
        Assert.False(model.HasSelection);

        // Feed UTF-16 surrogate pair via Win32InputDecoder.TryDecodeWmChar -> TextEditModel.HandleTextInput.
        var pending = '\0';
        Assert.False(Win32InputDecoder.TryDecodeWmChar(0xD83Du, ref pending, out _));
        Assert.True(Win32InputDecoder.TryDecodeWmChar(0xDE80u, ref pending, out var rocket)); // 🚀
        Assert.NotNull(rocket);
        Assert.True(model.HandleTextInput(rocket!));
        Assert.Equal("hello WowUI🚀", model.Text);

        // Backspace on selection deletes selection in one step.
        model.SetSelection(0, 6);
        Assert.True(model.Backspace());
        Assert.Equal("WowUI🚀", model.Text);
        Assert.Equal(0, model.CaretIndex);
    }

    [Fact]
    public void UndoRedoStack_RestoresTextAndSelection_ClearsRedoOnBranch_AndCapsDepth()
    {
        var model = new TextEditModel("abc") { MaxUndoDepth = 3 };
        Assert.False(model.CanUndo);
        Assert.False(model.CanRedo);

        model.InsertText("1"); // "abc1"
        model.InsertText("2"); // "abc12"
        model.InsertText("3"); // "abc123"
        model.InsertText("4"); // "abc1234" -> oldest ("abc") evicted because MaxUndoDepth == 3

        Assert.Equal(3, model.UndoCount);
        Assert.True(model.Undo());
        Assert.Equal("abc123", model.Text);
        Assert.Equal(6, model.CaretIndex);
        Assert.True(model.CanRedo);

        Assert.True(model.Undo());
        Assert.Equal("abc12", model.Text);

        Assert.True(model.Redo());
        Assert.Equal("abc123", model.Text);

        // New edit clears redo history.
        model.InsertText("X");
        Assert.Equal("abc123X", model.Text);
        Assert.False(model.CanRedo);
        Assert.Equal(0, model.RedoCount);

        // Undo through Ctrl+Z and Redo through Ctrl+Shift+Z / Ctrl+Y.
        Assert.True(model.HandleKeyDown(VirtualKey.Z, KeyModifiers.Control));
        Assert.Equal("abc123", model.Text);
        Assert.True(model.HandleKeyDown(VirtualKey.Z, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal("abc123X", model.Text);
        Assert.True(model.HandleKeyDown(VirtualKey.Z, KeyModifiers.Control));
        Assert.True(model.HandleKeyDown(VirtualKey.Y, KeyModifiers.Control));
        Assert.Equal("abc123X", model.Text);
    }

    [Fact]
    public void Clipboard_CopyCutPaste_IntegratesWithShortcutsAndLineNormalization()
    {
        var clipboard = new InMemoryClipboard();
        var model = new TextEditModel("Alpha Beta Gamma");

        // Copy with no selection returns false and leaves clipboard untouched.
        Assert.False(model.Copy(clipboard));
        Assert.False(clipboard.TryGetText(out _));

        // Select "Beta" and Copy via Ctrl+C.
        model.SetSelection(6, 10);
        Assert.True(model.HandleKeyDown(VirtualKey.C, KeyModifiers.Control, clipboard));
        Assert.True(clipboard.TryGetText(out var copied));
        Assert.Equal("Beta", copied);
        Assert.Equal("Alpha Beta Gamma", model.Text);

        // Cut "Gamma" via Ctrl+X -> removes text and places "Gamma" on clipboard; Undo restores it.
        model.SetSelection(11, 16);
        Assert.True(model.HandleKeyDown(VirtualKey.X, KeyModifiers.Control, clipboard));
        Assert.Equal("Alpha Beta ", model.Text);
        Assert.True(clipboard.TryGetText(out var cutText));
        Assert.Equal("Gamma", cutText);

        Assert.True(model.Undo());
        Assert.Equal("Alpha Beta Gamma", model.Text);
        Assert.Equal("Gamma", model.SelectedText);

        // Paste multiline text into single-line model strips CR/LF cleanly.
        clipboard.SetText("你好\r\n世界😀");
        model.SetSelection(0, 5); // replace "Alpha"
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, clipboard));
        Assert.Equal("你好世界😀 Beta Gamma", model.Text);

        // Multiline model preserves normalized \n and Home/End operate on the active line.
        var multi = new TextEditModel("line1\r\nline2", isMultiline: true);
        Assert.Equal("line1\nline2", multi.Text);
        multi.SetCaret(8); // inside "line2"
        multi.MoveHome();
        Assert.Equal(6, multi.CaretIndex);
        multi.MoveEnd(extendSelection: true);
        Assert.Equal("line2", multi.SelectedText);
    }

    [Fact]
    public void ReadOnlyAndMaxLength_PreserveGraphemeBoundaries()
    {
        var model = new TextEditModel("A") { MaxLength = 2 };
        // Trying to insert a 2-char surrogate pair "😀" when only 1 char remains must NOT insert half a surrogate!
        Assert.False(model.InsertText("😀"));
        Assert.Equal("A", model.Text);

        // Inserting "B😀" truncates cleanly at grapheme boundary -> inserts "B" only.
        Assert.True(model.InsertText("B😀"));
        Assert.Equal("AB", model.Text);

        // ReadOnly allows selection & copy, blocks mutations.
        var clipboard = new InMemoryClipboard();
        model.IsReadOnly = true;
        model.SelectAll();
        Assert.True(model.Copy(clipboard));
        Assert.False(model.Cut(clipboard));
        Assert.False(model.Paste(clipboard));
        Assert.False(model.InsertText("C"));
        Assert.False(model.Backspace());
        Assert.False(model.Delete());
        Assert.Equal("AB", model.Text);
    }

    [Fact]
    public void CaretAndSelectionGeometry_MapsAccuratelyViaTextMeasurer()
    {
        var measurer = EstimatedTextMeasurer.Instance;
        var model = new TextEditModel("Hi你好😀");

        // Monotonically increasing caret X across grapheme clusters.
        var positions = new List<(int Index, float X)>();
        model.MoveHome();
        while (true)
        {
            positions.Add((model.CaretIndex, model.GetCaretX(measurer, fontSize: 16f)));
            if (model.CaretIndex == model.Text.Length) break;
            model.MoveRight();
        }

        Assert.Equal(0f, positions[0].X);
        for (var i = 1; i < positions.Count; i++)
        {
            Assert.True(positions[i].X > positions[i - 1].X, $"Expected X[{i}] > X[{i - 1}]");
        }

        // Hit-testing exact boundary X snaps back to the exact grapheme boundary index.
        foreach (var (index, x) in positions)
        {
            Assert.Equal(index, model.HitTestCaretIndex(measurer, x, fontSize: 16f));
        }

        // Selection bounds match prefix widths of Start and End.
        model.SetSelection(2, 4); // "你好"
        var (startX, endX) = model.GetSelectionBoundsX(measurer, fontSize: 16f);
        Assert.Equal(positions[2].X, startX, precision: 3);
        Assert.Equal(positions[4].X, endX, precision: 3);

        // Drag-select via MoveCaretToX extends selection without splitting emoji surrogate pair.
        model.SetCaret(0);
        var landed = model.MoveCaretToX(measurer, positions[^1].X + 50f, fontSize: 16f, extendSelection: true);
        Assert.Equal(model.Text.Length, landed);
        Assert.Equal("Hi你好😀", model.SelectedText);
    }

    [Fact]
    public void Issue81_LongLineGraphemeNavigationBinaryHitTestDeltaUndoAndCaretMeasurerLetterSpacingLongUrlEmojiWrap_StayFastAndConsistent()
    {
        var measurer = EstimatedTextMeasurer.Instance;

        // 1. Long single-line mixed ASCII + CJK + combining mark + ZWJ emoji: O(1) local grapheme ops & O(log L) zero-alloc hit-testing
        var prefixChunk = string.Concat(Enumerable.Repeat("AlphaBeta你好世界123 ", 160)); // 2,720 chars
        var tail = "e\u0301👨‍👩‍👧‍👦🇨🇳 EndWord";
        var longLine = prefixChunk + tail;
        var model = new TextEditModel(longLine);

        Assert.Equal(longLine.Length, model.CaretIndex);
        model.MoveWordLeft();
        Assert.Equal(longLine.Length - "EndWord".Length, model.CaretIndex);
        var (ws, we) = model.GetWordRangeAt(model.CaretIndex + 2);
        Assert.Equal("EndWord", longLine[ws..we]);

        // Step across the space (1), flag (4), ZWJ family (11), and combining "e\u0301" (2) near offset ~2,720 without scanning from 0
        var beforeEndWord = longLine.Length - "EndWord".Length;
        var afterEmojis = beforeEndWord - 1;
        Assert.Equal(afterEmojis, TextEditModel.PreviousGraphemeIndex(longLine, beforeEndWord));
        Assert.Equal(afterEmojis - 4, TextEditModel.PreviousGraphemeIndex(longLine, afterEmojis));
        Assert.Equal(afterEmojis - 15, TextEditModel.PreviousGraphemeIndex(longLine, afterEmojis - 4));
        Assert.Equal(afterEmojis - 17, TextEditModel.PreviousGraphemeIndex(longLine, afterEmojis - 15));
        Assert.Equal(afterEmojis - 15, TextEditModel.SnapToGraphemeBoundary(longLine, afterEmojis - 10));

        var targetX = model.GetCaretX(measurer, fontSize: 16f);
        // Warmup JIT and verify steady-state 0 B allocation (with 1 retry against CoreCLR Tier-1 promotion timer jitter)
        for (var warm = 0; warm < 4; warm++)
        {
            _ = model.HitTestCaretIndex(measurer, targetX, fontSize: 16f);
        }
        var lastHit = -1;
        var hitAllocBytes = long.MaxValue;
        for (var attempt = 0; attempt < 3 && hitAllocBytes != 0L; attempt++)
        {
            var allocBeforeHit = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 50; i++)
            {
                lastHit = model.HitTestCaretIndex(measurer, targetX, fontSize: 16f);
            }
            hitAllocBytes = GC.GetAllocatedBytesForCurrentThread() - allocBeforeHit;
        }
        Assert.Equal(beforeEndWord, lastHit);
        Assert.Equal(0L, hitAllocBytes);

        // 2. Delta-based Undo/Redo + consecutive single-char typing coalescing in a 100 KB document (parallel-test-safe WeakReference proof)
        var baseDoc = new string('x', 102_400);
        var bigModel = new TextEditModel(baseDoc, isMultiline: true);
        var weakIntermediateSnapshot = CreateAndSupersedeIntermediateBuffer(bigModel);

        for (var i = 0; i < 64; i++)
        {
            Assert.True(bigModel.HandleTextInput("a"));
        }
        Assert.True(bigModel.HandleTextInput(" ")); // whitespace breaks coalescing
        for (var i = 0; i < 64; i++)
        {
            Assert.True(bigModel.HandleTextInput("b"));
        }

        // 1 initial '!' + 64 'a's coalesced into 1 chunk (MaxCoalescedTypingChars=64) or <= 2 chunks + ' ' + 64 'b's => <= 6 deltas
        Assert.InRange(bigModel.UndoCount, 3, 7);

        for (var gcRound = 0; gcRound < 3 && weakIntermediateSnapshot.IsAlive; gcRound++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
            GC.WaitForPendingFinalizers();
        }
        // Delta-based Undo stack retains only tiny inserted/removed slices, NEVER the superseded 100 KB full-document string!
        Assert.False(weakIntermediateSnapshot.IsAlive);

        while (bigModel.CanUndo)
        {
            Assert.True(bigModel.Undo());
        }
        Assert.Equal(baseDoc, bigModel.Text);
        while (bigModel.CanRedo)
        {
            Assert.True(bigModel.Redo());
        }
        Assert.Equal(baseDoc + "!" + new string('a', 64) + " " + new string('b', 64), bigModel.Text);

        // 3. EstimatedTextCaretMeasurer: LetterSpacing + FontStyle + WordBreak + OverflowWrap forwarding & zero drift
        var spy = new SpyCaretTextMeasurer();
        var spacedText = new string('A', 40);
        var spacedStyle = new TextParagraphStyle
        {
            FontStyle = TextFontStyle.Italic,
            LetterSpacing = 4f,
            WordBreak = CssWordBreak.BreakAll,
            OverflowWrap = CssOverflowWrap.Anywhere
        };

        var caretEnd = EstimatedTextCaretMeasurer.MeasureCaret(spacedText, spacedText.Length, 16f, float.PositiveInfinity, spacedStyle, spy);
        var expectedUnwrapped = spy.Measure(new TextMeasureRequest(
            spacedText,
            16f,
            float.PositiveInfinity,
            400,
            0f,
            null,
            LetterSpacing: 4f,
            WordBreak: CssWordBreak.BreakAll,
            OverflowWrap: CssOverflowWrap.Anywhere,
            FontStyle: CssFontStyle.Italic)).Width;
        Assert.Equal(expectedUnwrapped, caretEnd.X, precision: 2);
        Assert.Equal(CssFontStyle.Italic, spy.LastRequest.FontStyle);
        Assert.Equal(4f, spy.LastRequest.LetterSpacing);
        Assert.Equal(CssWordBreak.BreakAll, spy.LastRequest.WordBreak);
        Assert.Equal(CssOverflowWrap.Anywhere, spy.LastRequest.OverflowWrap);

        // Hit-testing near character 30 with letter-spacing = 4px lands on exact index 30 (no 120px drift!)
        var caret30 = EstimatedTextCaretMeasurer.MeasureCaret(spacedText, 30, 16f, float.PositiveInfinity, spacedStyle, measurer);
        var hit30 = EstimatedTextCaretMeasurer.HitTestCaretIndex(spacedText, caret30.X + 1f, 4f, 16f, float.PositiveInfinity, spacedStyle, measurer);
        Assert.Equal(30, hit30);

        // 4. Line-start long spaceless URL + surrogate-pair Emoji + Supplementary CJK ideographs wrap identically to EstimatedTextMeasurer
        const string longUrl = "https://wowui.example.com/very/long/spaceless/path/segment/alpha/beta/gamma/delta/epsilon";
        const float wrapWidth = 120f;
        var wrapStyle = new TextParagraphStyle { OverflowWrap = CssOverflowWrap.Anywhere };
        var urlMetrics = measurer.Measure(new TextMeasureRequest(longUrl, 16f, wrapWidth, OverflowWrap: CssOverflowWrap.Anywhere));
        Assert.True(urlMetrics.LineCount >= 6);

        var urlEndCaret = EstimatedTextCaretMeasurer.MeasureCaret(longUrl, longUrl.Length, 16f, wrapWidth, wrapStyle, measurer);
        Assert.Equal(urlMetrics.Height, urlEndCaret.ParagraphHeight, precision: 2);
        Assert.True(urlEndCaret.Y > 0f);

        Span<LayoutRect> urlSel = stackalloc LayoutRect[16];
        var urlSelCount = EstimatedTextCaretMeasurer.MeasureSelectionRects(longUrl, 0, longUrl.Length, 16f, wrapWidth, wrapStyle, urlSel, measurer);
        Assert.Equal(urlMetrics.LineCount, urlSelCount);

        var hitUrlLastLine = EstimatedTextCaretMeasurer.HitTestCaretIndex(longUrl, urlEndCaret.X, urlEndCaret.Y + 2f, 16f, wrapWidth, wrapStyle, measurer);
        Assert.Equal(longUrl.Length, hitUrlLastLine);

        // Surrogate-pair Emoji string & Supplementary CJK Ext-B string break cleanly across multiple lines
        const string emojiRun = "😀😁😂😃😄😅😆😇😈😉";
        var emojiMetrics = measurer.Measure(new TextMeasureRequest(emojiRun, 20f, 70f));
        var emojiEndCaret = EstimatedTextCaretMeasurer.MeasureCaret(emojiRun, emojiRun.Length, 20f, 70f, style: null, measurer);
        Assert.True(emojiMetrics.LineCount >= 3);
        Assert.Equal(emojiMetrics.Height, emojiEndCaret.ParagraphHeight, precision: 2);

        const string extBCjkRun = "\U00020000\U00020001\U00020002\U00020003\U00020004\U00020005\U00020006";
        var extBMetrics = measurer.Measure(new TextMeasureRequest(extBCjkRun, 20f, 70f));
        var extBEndCaret = EstimatedTextCaretMeasurer.MeasureCaret(extBCjkRun, extBCjkRun.Length, 20f, 70f, style: null, measurer);
        Assert.True(extBMetrics.LineCount >= 3);
        Assert.Equal(extBMetrics.Height, extBEndCaret.ParagraphHeight, precision: 2);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndSupersedeIntermediateBuffer(TextEditModel model)
    {
        Assert.True(model.InsertText("!"));
        return new WeakReference(model.Text);
    }

    private sealed class SpyCaretTextMeasurer : ITextMeasurer
    {
        public bool IsNativeBacked => true;
        public TextMeasureRequest LastRequest { get; private set; }

        public TextMetrics Measure(in TextMeasureRequest request)
        {
            LastRequest = request;
            var m = EstimatedTextMeasurer.Instance.Measure(in request);
            var italicScale = request.FontStyle == CssFontStyle.Italic ? 1.05f : 1.0f;
            return m with
            {
                Width = m.Width * italicScale,
                MaxIntrinsicWidth = m.MaxIntrinsicWidth * italicScale
            };
        }
    }
}
