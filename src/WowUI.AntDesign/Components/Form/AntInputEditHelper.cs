using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;

namespace WowUI.AntDesign;

/// <summary>
/// Shared grapheme-safe editing, caret synchronization, and scroll-aware IME helper used by
/// <see cref="AntTextArea"/>, <see cref="AntInputPassword"/>, <see cref="AntInputSearch"/>,
/// <see cref="AntAutoComplete"/>, <see cref="AntMentions"/>, and <see cref="AntInputOtp"/>.
/// </summary>
internal static class AntInputEditHelper
{
    /// <summary>
    /// Truncates <paramref name="text"/> to at most <paramref name="maxLength"/> UTF-16 code units
    /// without splitting a UTF-16 surrogate pair or grapheme cluster.
    /// </summary>
    public static string TruncateGraphemeSafe(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength < 0 || text.Length <= maxLength)
        {
            return text ?? string.Empty;
        }
        if (maxLength == 0)
        {
            return string.Empty;
        }

        var boundary = TextEditModel.SnapToGraphemeBoundary(text, maxLength, roundUp: false);
        return text.Substring(0, boundary);
    }

    /// <summary>Counts Unicode grapheme clusters (text elements) in <paramref name="text"/>.</summary>
    public static int CountGraphemes(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var count = 0;
        var index = 0;
        while (index < text.Length)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(index)));
            index += len;
            count++;
        }
        return count;
    }

    /// <summary>Maps a UTF-16 offset in <paramref name="text"/> to its 0-based grapheme cluster index.</summary>
    public static int Utf16OffsetToGraphemeIndex(string text, int utf16Offset)
    {
        if (string.IsNullOrEmpty(text) || utf16Offset <= 0) return 0;
        var limit = Math.Min(utf16Offset, text.Length);
        var count = 0;
        var index = 0;
        while (index < limit)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(index)));
            if (index + len > limit) break;
            index += len;
            count++;
        }
        return count;
    }

    /// <summary>Truncates <paramref name="text"/> to at most <paramref name="maxGraphemes"/> grapheme clusters.</summary>
    public static string TruncateByGraphemeCount(string text, int maxGraphemes)
    {
        if (string.IsNullOrEmpty(text) || maxGraphemes <= 0) return string.Empty;
        var count = 0;
        var index = 0;
        while (index < text.Length && count < maxGraphemes)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(index)));
            index = Math.Min(text.Length, index + len);
            count++;
        }
        return index >= text.Length ? text : text.Substring(0, index);
    }

    /// <summary>Extracts the 0-based <paramref name="graphemeIndex"/>-th grapheme cluster from <paramref name="text"/>.</summary>
    public static string GetGraphemeAt(string text, int graphemeIndex)
    {
        if (string.IsNullOrEmpty(text) || graphemeIndex < 0) return string.Empty;
        var count = 0;
        var index = 0;
        while (index < text.Length)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(index)));
            if (count == graphemeIndex)
            {
                return text.Substring(index, Math.Min(len, text.Length - index));
            }
            index += len;
            count++;
        }
        return string.Empty;
    }

    /// <summary>Computes a viewport-space IME caret rectangle accounting for ancestor scroll offsets and multiline line index.</summary>
    public static LayoutRect ComputeViewportCaretRect(NodeArena arena, NodeId inputNode, TextEditModel model, ITextMeasurer measurer)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode))
        {
            return new LayoutRect(0f, 0f, 1f, 16f);
        }

        var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
        ref var box = ref arena.GetBoxModel(inputNode);
        var fontSize = arena.GetVisualStyle(inputNode).FontSize;
        if (fontSize <= 0f) fontSize = 14f;

        var contentX = vp.X + box.Border.Left + box.Padding.Left;
        var contentY = vp.Y + box.Border.Top + box.Padding.Top;
        var lineHeight = MathF.Round(fontSize * 1.4f, MidpointRounding.AwayFromZero);
        var lineIndex = model.IsMultiline ? model.GetDisplayCaretLineIndex() : 0;
        var caretX = model.GetDisplayCaretX(measurer, fontSize);
        var height = !model.IsMultiline && box.ContentBox.Height > 0f ? box.ContentBox.Height : lineHeight;
        return new LayoutRect(contentX + caretX, contentY + lineIndex * lineHeight, 1f, height);
    }

    /// <summary>Synchronizes caret and selection state from <paramref name="model"/> to <see cref="TextInputStateTable"/>.</summary>
    public static void SyncCaretState(
        NodeArena arena,
        NodeId inputNode,
        TextEditModel model,
        bool isShowingPlaceholder,
        bool isReadOnly,
        bool maskAsBullets = false,
        bool forceActivityBump = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;

        int caret;
        int selStart;
        int selEnd;
        if (isShowingPlaceholder)
        {
            caret = 0;
            selStart = 0;
            selEnd = 0;
        }
        else if (maskAsBullets)
        {
            var disp = model.DisplayText;
            caret = Utf16OffsetToGraphemeIndex(disp, model.DisplayCaretIndex);
            selStart = model.IsComposing ? caret : Utf16OffsetToGraphemeIndex(model.Text, model.SelectionStart);
            selEnd = model.IsComposing ? caret : Utf16OffsetToGraphemeIndex(model.Text, model.SelectionEnd);
        }
        else
        {
            caret = model.DisplayCaretIndex;
            selStart = model.IsComposing ? caret : model.SelectionStart;
            selEnd = model.IsComposing ? caret : model.SelectionEnd;
        }

        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIndex: caret,
            selectionStart: selStart,
            selectionEnd: selEnd,
            isShowingPlaceholder: isShowingPlaceholder,
            isReadOnly: isReadOnly,
            forceActivityBump: forceActivityBump);
    }
}
