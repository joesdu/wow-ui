using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Zero-reflection contract implemented by Arc Design input controls that accept validation status
/// propagation from <see cref="ArcFormItem{TValue}"/>.
/// </summary>
public interface IArcFormStatusTarget
{
    /// <summary>Semantic validation status applied to the control border and focus ring.</summary>
    ArcStatus Status { get; set; }
}

/// <summary>
/// Zero-reflection contract implemented by Arc Design controls that accept inherited disabled state
/// from a parent <see cref="ArcForm"/>.
/// </summary>
public interface IArcFormDisabledTarget
{
    /// <summary>When true, disables user interaction on the control.</summary>
    bool Disabled { get; set; }
}

/// <summary>
/// Shared zero-reflection grapheme, caret, IME, clipboard, and keyboard-shortcut utilities
/// used across Arc Design TextFields and SpecialInputs components.
/// </summary>
internal static class ArcTextEditHelper
{
    /// <summary>Shared in-memory clipboard used by default across Arc Design inputs when no OS clipboard is injected.</summary>
    public static IClipboard DefaultSharedClipboard { get; set; } = new InMemoryClipboard();

    /// <summary>Truncates <paramref name="text"/> to at most <paramref name="maxLength"/> UTF-16 code units on a grapheme boundary.</summary>
    public static string TruncateGraphemeSafe(string? text, int maxLength)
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
        return text[..boundary];
    }

    /// <summary>Counts Unicode grapheme clusters (text elements) in <paramref name="text"/>.</summary>
    public static int CountGraphemes(string? text)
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
    public static int Utf16OffsetToGraphemeIndex(string? text, int utf16Offset)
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

    /// <summary>Computes a viewport-space IME caret rectangle for <paramref name="inputNode"/>.</summary>
    public static LayoutRect ComputeViewportCaretRect(
        NodeArena arena,
        NodeId inputNode,
        TextEditModel model,
        ITextMeasurer measurer)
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
        var lineHeight = MathF.Round(fontSize * 1.45f, MidpointRounding.AwayFromZero);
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

    /// <summary>Moves <paramref name="model"/>'s caret to match a pointer-down X coordinate on <paramref name="inputNode"/>.</summary>
    public static void MoveCaretFromPointer(
        NodeArena arena,
        NodeId inputNode,
        TextEditModel model,
        ITextMeasurer measurer,
        RoutedEvent evt,
        bool isShowingPlaceholder,
        bool isReadOnly,
        bool maskAsBullets = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;

        var fontSize = arena.GetVisualStyle(inputNode).FontSize;
        if (fontSize <= 0f) fontSize = 14f;

        var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
        ref var box = ref arena.GetBoxModel(inputNode);
        var localX = evt.PointerX - (vp.X + box.Border.Left + box.Padding.Left);
        var extend = (evt.Modifiers & KeyModifiers.Shift) != 0;
        _ = model.MoveCaretToX(measurer, localX, fontSize, extendSelection: extend);
        SyncCaretState(arena, inputNode, model, isShowingPlaceholder, isReadOnly, maskAsBullets, forceActivityBump: true);
    }

    /// <summary>Resolves the icon glyph pixel size corresponding to <paramref name="size"/>.</summary>
    public static float IconSizeForControl(ArcControlSize size) => size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 17f,
        _ => 15f
    };

    /// <summary>Formats a canonical shortcut string (e.g. <c>"Ctrl+Shift+K"</c>) from a <see cref="VirtualKey"/> and <see cref="KeyModifiers"/>.</summary>
    public static string FormatShortcut(VirtualKey key, KeyModifiers modifiers)
    {
        if (key == VirtualKey.None) return string.Empty;
        var gesture = new KeyGesture(key, modifiers);
        return gesture.ToString();
    }

    /// <summary>Filters <paramref name="input"/> keeping only characters accepted by <paramref name="predicate"/>.</summary>
    public static string FilterChars(string input, Func<char, bool> predicate)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        StringBuilder? sb = null;
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (predicate(ch))
            {
                sb?.Append(ch);
            }
            else if (sb is null)
            {
                sb = new StringBuilder(input.Length);
                if (i > 0) sb.Append(input, 0, i);
            }
        }
        return sb is null ? input : sb.ToString();
    }

    /// <summary>Returns true if <paramref name="ch"/> can appear inside a signed decimal string.</summary>
    public static bool IsNumericChar(char ch)
        => (ch >= '0' && ch <= '9') || ch == '.' || ch == '-' || ch == '+';

    /// <summary>Returns true if <paramref name="ch"/> can appear inside a phone number string.</summary>
    public static bool IsPhoneChar(char ch)
        => (ch >= '0' && ch <= '9') || ch == ' ' || ch == '-' || ch == '(' || ch == ')' || ch == '.';
}
