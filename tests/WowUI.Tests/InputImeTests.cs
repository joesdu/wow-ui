using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Acceptance tests for M5-05: CJK IME composition preview, replacement, multi-clause commit,
/// cancel/restore, grapheme caret alignment, and live caret-rect candidate-window tracking.
/// </summary>
public sealed class InputImeTests
{
    [Fact]
    public void CjkCompositionFlow_UpdateReplaceCommitAndUndo_WorksEndToEndWithBridge()
    {
        var model = new TextEditModel("你好 ");
        var bridge = new InMemoryImeBridge();
        var measurer = EstimatedTextMeasurer.Instance;

        var compositionEvents = 0;
        model.CompositionChanged += () => compositionEvents++;

        using var sub = model.AttachImeBridge(bridge, () =>
            new LayoutRect(20f + model.GetDisplayCaretX(measurer, 16f), 40f, 1f, 22f));

        bridge.BeginTextInput(new LayoutRect(20f + model.GetDisplayCaretX(measurer, 16f), 40f, 1f, 22f));
        var startCaretX = bridge.CaretRect.X;

        // 1. Start composition and stream pinyin preedit updates without mutating Text or Undo stack.
        bridge.SimulateCompositionStart();
        Assert.True(model.IsComposing);
        Assert.Equal(3, model.CompositionStart);
        Assert.Equal("你好 ", model.Text);
        Assert.Equal("你好 ", model.DisplayText);

        bridge.SimulateCompositionUpdate("s", 1);
        Assert.Equal("s", model.CompositionText);
        Assert.Equal("你好 s", model.DisplayText);
        Assert.Equal(4, model.DisplayCaretIndex);
        Assert.Equal("你好 ", model.Text);
        Assert.Equal(0, model.UndoCount);
        var sCaretX = bridge.CaretRect.X;
        Assert.True(sCaretX > startCaretX);

        // 2. Replace preedit with longer pinyin and move preedit cursor inside composition string.
        bridge.SimulateCompositionUpdate("shi'jie", 7);
        Assert.Equal("你好 shi'jie", model.DisplayText);
        Assert.Equal(10, model.DisplayCaretIndex);
        var fullPinyinX = bridge.CaretRect.X;
        Assert.True(fullPinyinX > sCaretX);

        bridge.SimulateCompositionUpdate("shi'jie", 3);
        Assert.Equal(3, model.CompositionCaretIndex);
        Assert.Equal(6, model.DisplayCaretIndex);
        Assert.True(bridge.CaretRect.X < fullPinyinX);
        Assert.True(bridge.CaretRect.X > sCaretX);

        // 3. Commit CJK result -> single undoable edit, clears composition state cleanly.
        bridge.SimulateCompositionCommit("世界");
        bridge.SimulateCompositionEnd();

        Assert.False(model.IsComposing);
        Assert.Equal(string.Empty, model.CompositionText);
        Assert.Equal(-1, model.CompositionStart);
        Assert.Equal("你好 世界", model.Text);
        Assert.Equal("你好 世界", model.DisplayText);
        Assert.Equal(5, model.CaretIndex);
        Assert.Equal(1, model.UndoCount);
        Assert.True(compositionEvents >= 4);

        // 4. Single Undo reverts the entire committed CJK phrase.
        Assert.True(model.Undo());
        Assert.Equal("你好 ", model.Text);
        Assert.Equal(3, model.CaretIndex);
    }

    [Fact]
    public void CjkComposition_OverActiveSelection_CancelRestoresAndCommitReplacesAtomically()
    {
        var model = new TextEditModel("Hello World");
        model.SetSelection(6, 11); // "World"
        Assert.Equal("World", model.SelectedText);

        // 1. Cancel flow: preedit previews over selection, then Cancel leaves Text & Selection completely untouched.
        Assert.True(model.BeginComposition());
        Assert.True(model.UpdateComposition("zhong'wen", 9));
        Assert.Equal("Hello zhong'wen", model.DisplayText);
        Assert.Equal("Hello World", model.Text);
        Assert.Equal(15, model.DisplayCaretIndex);

        Assert.True(model.CancelComposition());
        Assert.False(model.IsComposing);
        Assert.Equal("Hello World", model.Text);
        Assert.Equal("Hello World", model.DisplayText);
        Assert.Equal("World", model.SelectedText);
        Assert.Equal(0, model.UndoCount);

        // 2. Commit flow: replaces "World" with "中文", and Undo restores "World" selection.
        Assert.True(model.BeginComposition());
        Assert.True(model.UpdateComposition("zhongwen", 8));
        Assert.True(model.CommitComposition("中文"));
        model.EndComposition(); // idempotent after commit

        Assert.False(model.IsComposing);
        Assert.Equal("Hello 中文", model.Text);
        Assert.Equal(8, model.CaretIndex);
        Assert.False(model.HasSelection);

        Assert.True(model.Undo());
        Assert.Equal("Hello World", model.Text);
        Assert.Equal("World", model.SelectedText);
    }

    [Fact]
    public void MultiClauseCjkComposition_CommitAndImmediateNextClause_PreservesOrderAndCaret()
    {
        var model = new TextEditModel("前缀:");
        var bridge = new InMemoryImeBridge();
        using var sub = model.AttachImeBridge(bridge);

        // Simulate Windows MS Pinyin delivering GCS_RESULTSTR + GCS_COMPSTR in one WM_IME_COMPOSITION.
        bridge.SimulateCompositionStart();
        bridge.SimulateCompositionUpdate("zhong'guo'ren'min", 17);
        Assert.Equal("前缀:zhong'guo'ren'min", model.DisplayText);

        // First clause commits while second clause stays composing without a new StartComposition.
        bridge.SimulateCompositionCommit("中国");
        Assert.Equal("前缀:中国", model.Text);
        Assert.False(model.IsComposing);

        bridge.SimulateCompositionUpdate("ren'min", 7);
        Assert.True(model.IsComposing);
        Assert.Equal(5, model.CompositionStart);
        Assert.Equal("前缀:中国ren'min", model.DisplayText);
        Assert.Equal(12, model.DisplayCaretIndex);

        // Second clause commits and composition ends.
        bridge.SimulateCompositionCommit("人民");
        bridge.SimulateCompositionEnd();

        Assert.False(model.IsComposing);
        Assert.Equal("前缀:中国人民", model.Text);
        Assert.Equal(7, model.CaretIndex);
        Assert.Equal(2, model.UndoCount);
    }

    [Fact]
    public void ImeComposition_HandlesDirectCommitEmptyUpdateSurrogateSnappingReadOnlyAndExternalCancel()
    {
        var model = new TextEditModel("A");

        // Direct commit (e.g. punctuation / voice dictation) without prior Update works cleanly.
        Assert.True(model.CommitComposition("。"));
        Assert.Equal("A。", model.Text);

        // Preedit containing UTF-16 surrogate pair snaps CompositionCaretIndex to grapheme boundary.
        Assert.True(model.UpdateComposition("汉😀字", caretIndex: 2)); // inside "😀" [1..3) -> snaps to 1
        Assert.Equal(1, model.CompositionCaretIndex);
        Assert.Equal("A。汉😀字", model.DisplayText);

        // Empty preedit update (user backspaced all pinyin) keeps composing active with clean DisplayText.
        Assert.True(model.UpdateComposition(string.Empty, 0));
        Assert.True(model.IsComposing);
        Assert.Equal("A。", model.DisplayText);

        // External caret movement cleanly cancels active composition.
        Assert.True(model.UpdateComposition("abc", 3));
        model.SetCaret(0);
        Assert.False(model.IsComposing);
        Assert.Equal(0, model.CaretIndex);
        Assert.Equal("A。", model.DisplayText);

        // ReadOnly blocks all composition operations.
        model.IsReadOnly = true;
        Assert.False(model.BeginComposition());
        Assert.False(model.UpdateComposition("ni", 2));
        Assert.False(model.CommitComposition("你"));
        Assert.False(model.IsComposing);
        Assert.Equal("A。", model.Text);
    }

    [Fact]
    public void AttachImeBridge_TracksCaretRectOnNavigationAndStopsAfterDispose()
    {
        var model = new TextEditModel("测试ABC");
        var bridge = new InMemoryImeBridge();
        var measurer = EstimatedTextMeasurer.Instance;

        var subscription = model.AttachImeBridge(bridge, () =>
            new LayoutRect(10f + model.GetDisplayCaretX(measurer, 14f), 30f, 1f, 20f));

        bridge.BeginTextInput(new LayoutRect(10f + model.GetDisplayCaretX(measurer, 14f), 30f, 1f, 20f));
        var endX = bridge.CaretRect.X;
        var countBefore = bridge.CaretRectUpdateCount;

        model.MoveHome();
        Assert.Equal(10f, bridge.CaretRect.X, precision: 3);
        Assert.True(bridge.CaretRectUpdateCount > countBefore);

        model.MoveRight(); // after '测'
        Assert.True(bridge.CaretRect.X > 10f && bridge.CaretRect.X < endX);

        // Disposing subscription detaches all handlers cleanly (zero leak).
        subscription.Dispose();
        var countAfterDispose = bridge.CaretRectUpdateCount;
        model.MoveEnd();
        bridge.SimulateCompositionUpdate("xyz", 3);
        Assert.Equal(countAfterDispose, bridge.CaretRectUpdateCount);
        Assert.False(model.IsComposing);
    }

    [Fact]
    public void TextEditModel_ReEntrantCompositionChangedAndDirectCancel_MaintainConsistentStateAndCaretRect()
    {
        var model = new TextEditModel("Hello");
        var bridge = new InMemoryImeBridge();
        var measurer = EstimatedTextMeasurer.Instance;

        using var sub = model.AttachImeBridge(bridge, () =>
            new LayoutRect(10f + model.GetDisplayCaretX(measurer, 14f), 20f, 1f, 18f));
        bridge.BeginTextInput(new LayoutRect(10f + model.GetDisplayCaretX(measurer, 14f), 20f, 1f, 18f));
        var baseX = bridge.CaretRect.X;

        // Empty UpdateComposition when idle must NOT start a composition.
        Assert.False(model.UpdateComposition(string.Empty, 0));
        Assert.False(model.IsComposing);

        // Start preedit -> caret rect moves right; direct CancelComposition() must push caret rect back via CompositionChanged.
        Assert.True(model.UpdateComposition("pinyin", 6));
        Assert.True(bridge.CaretRect.X > baseX);
        Assert.True(model.CancelComposition());
        Assert.Equal(baseX, bridge.CaretRect.X, precision: 3);

        // Re-entrant CompositionChanged during InsertText / Undo / SetText must observe already-consistent final state.
        Assert.True(model.UpdateComposition("nihao", 5));
        string? observedTextOnCancel = null;
        int? observedCaretOnCancel = null;
        var reentrantRan = false;
        model.CompositionChanged += () =>
        {
            if (!reentrantRan && !model.IsComposing)
            {
                reentrantRan = true;
                observedTextOnCancel = model.Text;
                observedCaretOnCancel = model.CaretIndex;
                // Re-entrant edit after state is already consistent appends cleanly without corrupting InsertText.
                model.InsertText("!");
            }
        };

        Assert.True(model.InsertText(" World"));
        Assert.True(reentrantRan);
        Assert.Equal("Hello World", observedTextOnCancel);
        Assert.Equal(11, observedCaretOnCancel);
        Assert.Equal("Hello World!", model.Text);
        Assert.Equal(12, model.CaretIndex);
        Assert.Equal(2, model.UndoCount);
        Assert.False(model.IsComposing);
    }
}
