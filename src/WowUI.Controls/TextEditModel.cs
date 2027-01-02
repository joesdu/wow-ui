using System.Globalization;
using System.Text;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Controls;

/// <summary>Outcome of an explicit clipboard paste operation on <see cref="TextEditModel"/>.</summary>
public enum ClipboardPasteOutcome : byte
{
    /// <summary>Nothing was pasted (read-only model, empty clipboard, or no usable content).</summary>
    None = 0,

    /// <summary>Plain Unicode text from the clipboard was inserted into the buffer.</summary>
    TextInserted = 1,

    /// <summary>An image payload from the clipboard was consumed by the image paste handler without inserting text.</summary>
    ImageHandled = 2,

    /// <summary>The paste operation was cancelled before completing.</summary>
    Cancelled = 3
}

/// <summary>
/// Pure C# text editing state machine supporting grapheme-cluster-safe navigation and deletion
/// (UTF-16 surrogate pairs, combining marks, ZWJ sequences via <see cref="StringInfo"/>),
/// selection anchor/caret management, Undo/Redo history, clipboard Copy/Cut/Paste,
/// and <see cref="ITextMeasurer"/> caret/selection geometry mapping.
/// </summary>
public sealed class TextEditModel
{
    private const int MaxCoalescedTypingChars = 64;
    private readonly List<EditDelta> _undoStack = [];
    private readonly List<EditDelta> _redoStack = [];
    private int _compositionReplaceEnd = -1;
    private bool _canCoalesceNextTyping;

    public TextEditModel(string? initialText = null, bool isMultiline = false)
    {
        IsMultiline = isMultiline;
        Text = NormalizeText(initialText ?? string.Empty, isMultiline);
        CaretIndex = Text.Length;
        SelectionAnchor = CaretIndex;
    }

    /// <summary>Current committed text buffer.</summary>
    public string Text { get; private set; }

    /// <summary>Current UTF-16 caret offset in <see cref="Text"/>, always aligned to a grapheme cluster boundary.</summary>
    public int CaretIndex { get; private set; }

    /// <summary>UTF-16 selection anchor offset in <see cref="Text"/>, always aligned to a grapheme cluster boundary.</summary>
    public int SelectionAnchor { get; private set; }

    /// <summary>Inclusive start UTF-16 offset of the active selection (equals <see cref="CaretIndex"/> when collapsed).</summary>
    public int SelectionStart => Math.Min(SelectionAnchor, CaretIndex);

    /// <summary>Exclusive end UTF-16 offset of the active selection (equals <see cref="CaretIndex"/> when collapsed).</summary>
    public int SelectionEnd => Math.Max(SelectionAnchor, CaretIndex);

    /// <summary>UTF-16 length of the active selection.</summary>
    public int SelectionLength => SelectionEnd - SelectionStart;

    /// <summary>True when a non-empty text range is selected.</summary>
    public bool HasSelection => SelectionAnchor != CaretIndex;

    /// <summary>Currently selected substring, or <see cref="string.Empty"/> when no selection exists.</summary>
    public string SelectedText => HasSelection ? Text.Substring(SelectionStart, SelectionLength) : string.Empty;

    /// <summary>When false, line breaks are stripped on insert/paste; when true, line breaks are normalized to <c>\n</c>.</summary>
    public bool IsMultiline { get; set; }

    /// <summary>When true, mutating operations are ignored while navigation, selection, and Copy remain enabled.</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>Optional maximum UTF-16 length enforced on grapheme-cluster boundaries during edits.</summary>
    public int? MaxLength { get; set; }

    /// <summary>Maximum number of undo history entries retained.</summary>
    public int MaxUndoDepth { get; set => field = Math.Max(1, value); } = 128;

    /// <summary>True if <see cref="Undo"/> can revert a previous edit.</summary>
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>True if <see cref="Redo"/> can reapply an undone edit.</summary>
    public bool CanRedo => _redoStack.Count > 0;

    /// <summary>Number of stored undo snapshots.</summary>
    public int UndoCount => _undoStack.Count;

    /// <summary>Number of stored redo snapshots.</summary>
    public int RedoCount => _redoStack.Count;

    /// <summary>True while an IME preedit composition session is active.</summary>
    public bool IsComposing { get; private set; }

    /// <summary>Live uncommitted IME preedit text, or <see cref="string.Empty"/> when not composing.</summary>
    public string CompositionText { get; private set; } = string.Empty;

    /// <summary>UTF-16 start offset in <see cref="Text"/> where <see cref="CompositionText"/> is previewed, or <c>-1</c> when inactive.</summary>
    public int CompositionStart { get; private set; } = -1;

    /// <summary>UTF-16 caret offset within <see cref="CompositionText"/> (always grapheme-cluster aligned).</summary>
    public int CompositionCaretIndex { get; private set; }

    /// <summary>
    /// Effective text to render: equals <see cref="Text"/> when idle, or <see cref="Text"/> with
    /// <see cref="CompositionText"/> spliced inline at the active composition span without mutating committed <see cref="Text"/>.
    /// </summary>
    public string DisplayText => IsComposing
        ? string.Concat(Text.AsSpan(0, CompositionStart), CompositionText.AsSpan(), Text.AsSpan(_compositionReplaceEnd))
        : Text;

    /// <summary>Effective UTF-16 caret offset in <see cref="DisplayText"/> (tracks live preedit cursor while composing).</summary>
    public int DisplayCaretIndex => IsComposing ? CompositionStart + CompositionCaretIndex : CaretIndex;

    /// <summary>Raised whenever <see cref="Text"/> changes.</summary>
    public event Action? TextChanged;

    /// <summary>Raised whenever <see cref="CaretIndex"/> or <see cref="SelectionAnchor"/> changes.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised whenever IME composition starts, updates, commits, cancels, or ends.</summary>
    public event Action? CompositionChanged;

    /// <summary>Replaces the entire text programmatically, snapping the caret to the end.</summary>
    public void SetText(string? text, bool recordUndo = false)
    {
        var compositionCleared = ClearCompositionSilently();
        var normalized = NormalizeText(text ?? string.Empty, IsMultiline);
        if (MaxLength is int maxLen && normalized.Length > maxLen)
        {
            normalized = TruncateAtGraphemeBoundary(normalized, maxLen);
        }

        if (string.Equals(Text, normalized, StringComparison.Ordinal))
        {
            if (compositionCleared)
            {
                CompositionChanged?.Invoke();
            }
            return;
        }

        if (recordUndo)
        {
            PushUndoDelta(0, Text, normalized, CaretIndex, SelectionAnchor, allowCoalesce: false);
        }
        else
        {
            _undoStack.Clear();
            _redoStack.Clear();
            _canCoalesceNextTyping = false;
        }

        Text = normalized;
        CaretIndex = Text.Length;
        SelectionAnchor = CaretIndex;
        TextChanged?.Invoke();
        SelectionChanged?.Invoke();
        if (compositionCleared)
        {
            CompositionChanged?.Invoke();
        }
    }

    /// <summary>Moves the caret to <paramref name="index"/> (snapped to a grapheme boundary) and clears any selection.</summary>
    public void SetCaret(int index)
    {
        var snapped = SnapToGraphemeBoundary(Text, index, roundUp: false);
        UpdateSelection(snapped, snapped);
    }

    /// <summary>Sets both <see cref="SelectionAnchor"/> and <see cref="CaretIndex"/> snapped to grapheme cluster boundaries.</summary>
    public void SetSelection(int anchor, int caret)
    {
        var snappedAnchor = SnapToGraphemeBoundary(Text, anchor, roundUp: false);
        var snappedCaret = SnapToGraphemeBoundary(Text, caret, roundUp: false);
        UpdateSelection(snappedAnchor, snappedCaret);
    }

    /// <summary>Selects the entire text buffer (<c>SelectionAnchor = 0</c>, <c>CaretIndex = Text.Length</c>).</summary>
    public void SelectAll() => UpdateSelection(0, Text.Length);

    /// <summary>
    /// Computes the grapheme-cluster-aligned <c>(Start, End)</c> UTF-16 word or token boundaries surrounding
    /// <paramref name="utf16Index"/> without crossing line breaks. Returns <c>(snapped, snapped)</c> when
    /// <see cref="Text"/> is empty or <paramref name="utf16Index"/> is isolated inside whitespace.
    /// </summary>
    public (int Start, int End) GetWordRangeAt(int utf16Index)
    {
        if (Text.Length == 0)
        {
            return (0, 0);
        }

        var snapped = SnapToGraphemeBoundary(Text, Math.Clamp(utf16Index, 0, Text.Length), roundUp: false);
        var anchorStart = snapped;
        byte targetKind = 0;

        if (anchorStart < Text.Length)
        {
            var next = NextGraphemeIndex(Text, anchorStart);
            targetKind = ClassifyWordTokenCluster(Text.AsSpan(anchorStart, next - anchorStart));
        }

        // If the tapped index sits at end-of-text or immediately on trailing whitespace/newline after a word, anchor on the preceding cluster.
        if (targetKind == 0 && anchorStart > 0)
        {
            var prev = PreviousGraphemeIndex(Text, anchorStart);
            var prevKind = ClassifyWordTokenCluster(Text.AsSpan(prev, anchorStart - prev));
            if (prevKind != 0)
            {
                anchorStart = prev;
                targetKind = prevKind;
            }
        }

        if (targetKind == 0)
        {
            return (snapped, snapped);
        }

        var wordStart = anchorStart;
        while (wordStart > 0)
        {
            var prev = PreviousGraphemeIndex(Text, wordStart);
            if (ClassifyWordTokenCluster(Text.AsSpan(prev, wordStart - prev)) != targetKind)
            {
                break;
            }
            wordStart = prev;
        }

        var wordEnd = NextGraphemeIndex(Text, anchorStart);
        while (wordEnd < Text.Length)
        {
            var next = NextGraphemeIndex(Text, wordEnd);
            if (ClassifyWordTokenCluster(Text.AsSpan(wordEnd, next - wordEnd)) != targetKind)
            {
                break;
            }
            wordEnd = next;
        }

        return (wordStart, wordEnd);
    }

    /// <summary>
    /// Selects the word or token surrounding <paramref name="utf16Index"/> (snapped to grapheme boundaries),
    /// or places a collapsed caret at <paramref name="utf16Index"/> when inside empty space.
    /// </summary>
    /// <returns><see langword="true"/> when a non-empty word range was selected; <see langword="false"/> when collapsed.</returns>
    public bool SelectWordAt(int utf16Index)
    {
        var (start, end) = GetWordRangeAt(utf16Index);
        UpdateSelection(start, end);
        return end > start;
    }

    private static byte ClassifyWordTokenCluster(ReadOnlySpan<char> cluster)
    {
        if (cluster.IsEmpty) return 0;
        var c = cluster[0];
        if (c is '\r' or '\n' || char.IsWhiteSpace(c)) return 0;
        if (char.IsLetterOrDigit(c) || c == '_' || char.IsHighSurrogate(c)) return 1;
        return 2;
    }

    /// <summary>Moves the caret one grapheme cluster left (or collapses to <see cref="SelectionStart"/> when not extending).</summary>
    public void MoveLeft(bool extendSelection = false)
    {
        if (!extendSelection && HasSelection)
        {
            var start = SelectionStart;
            UpdateSelection(start, start);
            return;
        }

        var next = PreviousGraphemeIndex(Text, CaretIndex);
        UpdateSelection(extendSelection ? SelectionAnchor : next, next);
    }

    /// <summary>Moves the caret one grapheme cluster right (or collapses to <see cref="SelectionEnd"/> when not extending).</summary>
    public void MoveRight(bool extendSelection = false)
    {
        if (!extendSelection && HasSelection)
        {
            var end = SelectionEnd;
            UpdateSelection(end, end);
            return;
        }

        var next = NextGraphemeIndex(Text, CaretIndex);
        UpdateSelection(extendSelection ? SelectionAnchor : next, next);
    }

    /// <summary>Moves the caret left by one word boundary.</summary>
    public void MoveWordLeft(bool extendSelection = false)
    {
        var index = CaretIndex;
        while (index > 0)
        {
            var prev = PreviousGraphemeIndex(Text, index);
            if (!IsWhitespaceCluster(Text.AsSpan(prev, index - prev))) break;
            index = prev;
        }

        if (index > 0)
        {
            var firstPrev = PreviousGraphemeIndex(Text, index);
            var wordKind = ClassifyCluster(Text.AsSpan(firstPrev, index - firstPrev));
            index = firstPrev;
            while (index > 0)
            {
                var prev = PreviousGraphemeIndex(Text, index);
                if (ClassifyCluster(Text.AsSpan(prev, index - prev)) != wordKind) break;
                index = prev;
            }
        }

        UpdateSelection(extendSelection ? SelectionAnchor : index, index);
    }

    /// <summary>Moves the caret right by one word boundary.</summary>
    public void MoveWordRight(bool extendSelection = false)
    {
        var index = CaretIndex;
        if (index < Text.Length)
        {
            var firstNext = NextGraphemeIndex(Text, index);
            var wordKind = ClassifyCluster(Text.AsSpan(index, firstNext - index));
            index = firstNext;
            while (index < Text.Length)
            {
                var next = NextGraphemeIndex(Text, index);
                if (ClassifyCluster(Text.AsSpan(index, next - index)) != wordKind) break;
                index = next;
            }
        }

        while (index < Text.Length)
        {
            var next = NextGraphemeIndex(Text, index);
            if (!IsWhitespaceCluster(Text.AsSpan(index, next - index))) break;
            index = next;
        }

        UpdateSelection(extendSelection ? SelectionAnchor : index, index);
    }

    /// <summary>Moves the caret to the start of the current line (or index 0 in single-line mode).</summary>
    public void MoveHome(bool extendSelection = false)
    {
        var target = 0;
        if (IsMultiline && CaretIndex > 0)
        {
            var lastNewLine = Text.LastIndexOf('\n', CaretIndex - 1);
            target = lastNewLine >= 0 ? lastNewLine + 1 : 0;
        }

        UpdateSelection(extendSelection ? SelectionAnchor : target, target);
    }

    /// <summary>Moves the caret to the end of the current line (or <c>Text.Length</c> in single-line mode).</summary>
    public void MoveEnd(bool extendSelection = false)
    {
        var target = Text.Length;
        if (IsMultiline && CaretIndex < Text.Length)
        {
            var nextNewLine = Text.IndexOf('\n', CaretIndex);
            target = nextNewLine >= 0 ? nextNewLine : Text.Length;
        }

        UpdateSelection(extendSelection ? SelectionAnchor : target, target);
    }

    /// <summary>Inserts <paramref name="input"/> at the caret (replacing any active selection) and pushes an undo entry.</summary>
    public bool InsertText(string input) => InsertTextCore(input, coalesceTyping: false);

    private bool InsertTextCore(string input, bool coalesceTyping)
    {
        if (IsReadOnly || string.IsNullOrEmpty(input))
        {
            return false;
        }

        var normalized = NormalizeText(input, IsMultiline);
        if (normalized.Length == 0)
        {
            return false;
        }

        var start = SelectionStart;
        var end = SelectionEnd;
        var remainingLen = Text.Length - (end - start);

        if (MaxLength is int maxLen)
        {
            var available = Math.Max(0, maxLen - remainingLen);
            if (available == 0)
            {
                return false;
            }
            if (normalized.Length > available)
            {
                normalized = TruncateAtGraphemeBoundary(normalized, available);
                if (normalized.Length == 0)
                {
                    return false;
                }
            }
        }

        var compositionCleared = ClearCompositionSilently();
        var removedText = end > start ? Text.Substring(start, end - start) : string.Empty;
        var canCoalesceThis = coalesceTyping
            && !compositionCleared
            && start == end
            && normalized.Length <= 4
            && !IsTypingUndoBreak(normalized);

        PushUndoDelta(start, removedText, normalized, CaretIndex, SelectionAnchor, allowCoalesce: canCoalesceThis);
        Text = string.Concat(Text.AsSpan(0, start), normalized.AsSpan(), Text.AsSpan(end));
        var nextCaret = start + normalized.Length;
        CaretIndex = nextCaret;
        SelectionAnchor = nextCaret;
        _canCoalesceNextTyping = canCoalesceThis;
        TextChanged?.Invoke();
        SelectionChanged?.Invoke();
        if (compositionCleared)
        {
            CompositionChanged?.Invoke();
        }
        return true;
    }

    private static bool IsTypingUndoBreak(string normalized)
    {
        for (var i = 0; i < normalized.Length; i++)
        {
            var c = normalized[i];
            if (c is '\r' or '\n' || char.IsWhiteSpace(c))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Deletes the active selection, or the complete grapheme cluster immediately before the caret.</summary>
    public bool Backspace()
    {
        if (IsReadOnly)
        {
            return false;
        }

        if (HasSelection)
        {
            return DeleteRange(SelectionStart, SelectionEnd);
        }

        if (CaretIndex <= 0)
        {
            return false;
        }

        var prev = PreviousGraphemeIndex(Text, CaretIndex);
        return DeleteRange(prev, CaretIndex);
    }

    /// <summary>Deletes the active selection, or the complete grapheme cluster immediately after the caret.</summary>
    public bool Delete()
    {
        if (IsReadOnly)
        {
            return false;
        }

        if (HasSelection)
        {
            return DeleteRange(SelectionStart, SelectionEnd);
        }

        if (CaretIndex >= Text.Length)
        {
            return false;
        }

        var next = NextGraphemeIndex(Text, CaretIndex);
        return DeleteRange(CaretIndex, next);
    }

    /// <summary>Reverts the most recent edit, restoring text, caret, and selection anchor.</summary>
    public bool Undo()
    {
        if (IsReadOnly || _undoStack.Count == 0)
        {
            return false;
        }

        var compositionCleared = ClearCompositionSilently();
        _canCoalesceNextTyping = false;
        var delta = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);

        var insertedLen = delta.InsertedText.Length;
        var safeStart = Math.Clamp(delta.EditStart, 0, Text.Length);
        var safeEnd = Math.Clamp(safeStart + insertedLen, safeStart, Text.Length);
        var nextText = string.Concat(Text.AsSpan(0, safeStart), delta.RemovedText.AsSpan(), Text.AsSpan(safeEnd));

        _redoStack.Add(delta with { CaretAfter = CaretIndex, AnchorAfter = SelectionAnchor });
        ApplyRestoredState(nextText, delta.CaretBefore, delta.AnchorBefore);
        if (compositionCleared)
        {
            CompositionChanged?.Invoke();
        }
        return true;
    }

    /// <summary>Reapplies the most recently undone edit.</summary>
    public bool Redo()
    {
        if (IsReadOnly || _redoStack.Count == 0)
        {
            return false;
        }

        var compositionCleared = ClearCompositionSilently();
        _canCoalesceNextTyping = false;
        var delta = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);

        var removedLen = delta.RemovedText.Length;
        var safeStart = Math.Clamp(delta.EditStart, 0, Text.Length);
        var safeEnd = Math.Clamp(safeStart + removedLen, safeStart, Text.Length);
        var nextText = string.Concat(Text.AsSpan(0, safeStart), delta.InsertedText.AsSpan(), Text.AsSpan(safeEnd));

        _undoStack.Add(delta with { Coalesceable = false });
        ApplyRestoredState(nextText, delta.CaretAfter, delta.AnchorAfter);
        if (compositionCleared)
        {
            CompositionChanged?.Invoke();
        }
        return true;
    }

    /// <summary>Copies <see cref="SelectedText"/> to <paramref name="clipboard"/>. Returns false when no selection exists.</summary>
    public bool Copy(IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        if (!HasSelection)
        {
            return false;
        }

        return clipboard.SetText(SelectedText);
    }

    /// <summary>Copies <see cref="SelectedText"/> to <paramref name="clipboard"/> and deletes the selection as a single undoable edit.</summary>
    public bool Cut(IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        if (IsReadOnly || !HasSelection)
        {
            return false;
        }

        if (!clipboard.SetText(SelectedText))
        {
            return false;
        }

        return DeleteRange(SelectionStart, SelectionEnd);
    }

    private Func<IClipboard, Func<ClipboardImage, bool>, byte>? _pasteImageDispatcher;

    /// <summary>
    /// Optional callback invoked ONLY during an explicit user paste (<see cref="Paste"/>, <see cref="PasteAsync(IClipboard, Func{ClipboardImage, ValueTask{bool}}?, CancellationToken)"/>,
    /// or Ctrl+V / Cmd+V) when the clipboard reports <see cref="IClipboard.IsImageSupported"/>.
    /// Return <see langword="true"/> when the image was consumed (e.g. attached as a chat image) to prevent duplicate text pasting;
    /// return <see langword="false"/> to fall back to pasting plain text. Never polled in the background.
    /// </summary>
    public Func<ClipboardImage, bool>? OnPasteImage { get; set
        {
            field = value;
            // Pay-for-play dispatch: Native AOT trims clipboard image codecs in apps that never wire OnPasteImage.
            _pasteImageDispatcher = value is null ? null : TryDispatchPasteImage;
        } }

    /// <summary>
    /// Pastes from <paramref name="clipboard"/> on explicit user action.
    /// When <see cref="OnPasteImage"/> is set and the clipboard supports images, tries reading an image first;
    /// if the callback returns <see langword="true"/>, text paste is skipped to prevent duplicate pasting.
    /// If no image is present, reading fails, image support is unavailable, or the callback returns <see langword="false"/>,
    /// falls back cleanly to pasting plain Unicode text at the caret (replacing any selection).
    /// </summary>
    public bool Paste(IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        if (IsReadOnly)
        {
            return false;
        }

        if (OnPasteImage is { } imageHandler && _pasteImageDispatcher is { } dispatcher)
        {
            var outcome = dispatcher(clipboard, imageHandler);
            if (outcome == 1)
            {
                return true;
            }
            if (outcome == 2)
            {
                return false;
            }
        }

        if (!clipboard.TryGetText(out var clipText) || string.IsNullOrEmpty(clipText))
        {
            return false;
        }

        return InsertText(clipText);
    }

    // Returns 0 = fallback to text, 1 = image handled (skip text), 2 = cancelled (do not fallback).
    private static byte TryDispatchPasteImage(IClipboard clipboard, Func<ClipboardImage, bool> imageHandler)
    {
        if (!clipboard.IsImageSupported)
        {
            return 0;
        }

        ClipboardImageReadResult imgResult;
        try
        {
            var task = clipboard.GetImageAsync();
            imgResult = task.IsCompletedSuccessfully
                ? task.Result
                : task.AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return 2;
        }
        catch
        {
            imgResult = ClipboardImageReadResult.Failed();
        }

        if (imgResult.IsCancelled)
        {
            return 2;
        }

        if (imgResult.IsSuccess && imgResult.Image is not null && imageHandler(imgResult.Image))
        {
            return 1;
        }

        return 0;
    }

    /// <summary>
    /// Asynchronously pastes from <paramref name="clipboard"/> using a synchronous image handler, falling back to plain text
    /// when no image is present, image reading fails or is unsupported, or <paramref name="onImagePasted"/> returns <see langword="false"/>.
    /// </summary>
    public ValueTask<ClipboardPasteOutcome> PasteAsync(
        IClipboard clipboard,
        Func<ClipboardImage, bool> onImagePasted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onImagePasted);
        return PasteAsync(clipboard, img => ValueTask.FromResult(onImagePasted(img)), cancellationToken);
    }

    /// <summary>
    /// Asynchronously pastes from <paramref name="clipboard"/> on explicit user action.
    /// Tries <paramref name="onImagePastedAsync"/> (or <see cref="OnPasteImage"/> when omitted) first when the clipboard
    /// supports images; skips text insertion when the image is consumed to avoid duplicate pasting, and falls back cleanly
    /// to text paste on <see cref="ClipboardImageStatus.NoImage"/>, <see cref="ClipboardImageStatus.Unsupported"/>,
    /// <see cref="ClipboardImageStatus.Failed"/>, or a <see langword="false"/> return from the image handler.
    /// </summary>
    public async ValueTask<ClipboardPasteOutcome> PasteAsync(
        IClipboard clipboard,
        Func<ClipboardImage, ValueTask<bool>>? onImagePastedAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        if (cancellationToken.IsCancellationRequested)
        {
            return ClipboardPasteOutcome.Cancelled;
        }

        if (IsReadOnly)
        {
            return ClipboardPasteOutcome.None;
        }

        var syncHandler = onImagePastedAsync is null ? OnPasteImage : null;
        if ((onImagePastedAsync is not null || syncHandler is not null) && clipboard.IsImageSupported)
        {
            ClipboardImageReadResult imgResult;
            try
            {
                imgResult = await clipboard.GetImageAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ClipboardPasteOutcome.Cancelled;
            }
            catch
            {
                imgResult = ClipboardImageReadResult.Failed();
            }

            if (imgResult.IsCancelled)
            {
                return ClipboardPasteOutcome.Cancelled;
            }

            if (imgResult.IsSuccess && imgResult.Image is not null)
            {
                var handled = onImagePastedAsync is not null
                    ? await onImagePastedAsync(imgResult.Image).ConfigureAwait(false)
                    : syncHandler!(imgResult.Image);
                if (handled)
                {
                    return ClipboardPasteOutcome.ImageHandled;
                }
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ClipboardPasteOutcome.Cancelled;
        }

        string? clipText;
        try
        {
            clipText = await clipboard.GetTextAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ClipboardPasteOutcome.Cancelled;
        }
        catch
        {
            return ClipboardPasteOutcome.None;
        }

        return !string.IsNullOrEmpty(clipText) && InsertText(clipText)
            ? ClipboardPasteOutcome.TextInserted
            : ClipboardPasteOutcome.None;
    }

    /// <summary>Handles a text input string delivered from <c>WM_CHAR</c> or platform text events.</summary>
    public bool HandleTextInput(string text) => InsertTextCore(text, coalesceTyping: true);

    /// <summary>Begins an IME composition session anchored at the current selection/caret without mutating <see cref="Text"/>.</summary>
    public bool BeginComposition()
    {
        if (IsReadOnly)
        {
            return false;
        }

        if (IsComposing)
        {
            return true;
        }

        IsComposing = true;
        CompositionStart = SelectionStart;
        _compositionReplaceEnd = SelectionEnd;
        CompositionText = string.Empty;
        CompositionCaretIndex = 0;
        CompositionChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Updates the live IME preedit string and preedit cursor offset (auto-starting composition when needed
    /// for non-empty preedit updates, e.g. multi-clause CJK commit+continue messages).
    /// </summary>
    public bool UpdateComposition(string preeditText, int caretIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(preeditText);
        if (IsReadOnly)
        {
            return false;
        }

        var normalized = NormalizeText(preeditText, IsMultiline);
        if (!IsComposing)
        {
            if (normalized.Length == 0)
            {
                return false;
            }
            IsComposing = true;
            CompositionStart = SelectionStart;
            _compositionReplaceEnd = SelectionEnd;
        }

        var snappedCaret = caretIndex < 0
            ? normalized.Length
            : SnapToGraphemeBoundary(normalized, caretIndex, roundUp: false);

        CompositionText = normalized;
        CompositionCaretIndex = snappedCaret;
        CompositionChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Commits finalized IME text (replacing the composition anchor range as a single undoable edit)
    /// and exits composition mode.
    /// </summary>
    public bool CommitComposition(string committedText)
    {
        ArgumentNullException.ThrowIfNull(committedText);
        if (IsReadOnly)
        {
            return false;
        }

        var wasComposing = ClearCompositionSilently();
        var inserted = !string.IsNullOrEmpty(committedText) && InsertText(committedText);
        if (wasComposing)
        {
            CompositionChanged?.Invoke();
        }
        return inserted;
    }

    /// <summary>Cancels an active IME composition, restoring the original uncommitted text and selection untouched.</summary>
    public bool CancelComposition()
    {
        if (!ClearCompositionSilently())
        {
            return false;
        }

        CompositionChanged?.Invoke();
        return true;
    }

    /// <summary>Ends any active uncommitted IME composition (idempotent after <see cref="CommitComposition"/>).</summary>
    public void EndComposition() => _ = CancelComposition();

    /// <summary>
    /// Wires this edit model to an <see cref="IImeBridge"/> for live preedit/commit/cancel delivery and
    /// automatic caret-rectangle synchronization so the OS candidate window follows the caret.
    /// Pass <paramref name="isActive"/> when multiple inputs share a window-level <see cref="IImeBridge"/>
    /// so only the currently focused input consumes IME composition events.
    /// Dispose the returned handle to detach cleanly.
    /// </summary>
    public IDisposable AttachImeBridge(
        IImeBridge bridge,
        Func<LayoutRect>? caretRectProvider = null,
        Func<bool>? isActive = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);

        var hasLastRect = false;
        var lastRect = default(LayoutRect);

        void PushCaretRect(bool force)
        {
            if (isActive is not null && !isActive())
            {
                return;
            }
            if (caretRectProvider is null || (!bridge.IsTextInputActive && !bridge.IsComposing))
            {
                return;
            }

            var next = caretRectProvider();
            if (force || !hasLastRect || next != lastRect)
            {
                hasLastRect = true;
                lastRect = next;
                bridge.UpdateCaretRect(next);
            }
        }

        void OnStart()
        {
            if (isActive is not null && !isActive()) return;
            _ = BeginComposition();
            PushCaretRect(force: true);
        }

        void OnUpdate(ImeCompositionUpdate update)
        {
            if (isActive is not null && !isActive()) return;
            _ = UpdateComposition(update.Text, update.CaretIndex);
            PushCaretRect(force: false);
        }

        void OnCommit(string committed)
        {
            if (isActive is not null && !isActive()) return;
            _ = CommitComposition(committed);
            PushCaretRect(force: false);
        }

        void OnEnd()
        {
            if (isActive is not null && !isActive()) return;
            EndComposition();
            PushCaretRect(force: false);
        }

        void OnModelChanged() => PushCaretRect(force: false);

        bridge.CompositionStarted += OnStart;
        bridge.CompositionUpdated += OnUpdate;
        bridge.CompositionCommitted += OnCommit;
        bridge.CompositionEnded += OnEnd;
        SelectionChanged += OnModelChanged;
        TextChanged += OnModelChanged;
        CompositionChanged += OnModelChanged;

        return new ActionDisposable(() =>
        {
            bridge.CompositionStarted -= OnStart;
            bridge.CompositionUpdated -= OnUpdate;
            bridge.CompositionCommitted -= OnCommit;
            bridge.CompositionEnded -= OnEnd;
            SelectionChanged -= OnModelChanged;
            TextChanged -= OnModelChanged;
            CompositionChanged -= OnModelChanged;
        });
    }

    /// <summary>Processes standard keyboard editing and clipboard shortcuts (Ctrl on Windows/Linux and Cmd/Meta on macOS).</summary>
    public bool HandleKeyDown(VirtualKey key, KeyModifiers modifiers = KeyModifiers.None, IClipboard? clipboard = null)
    {
        var ctrl = (modifiers & KeyModifiers.Control) != 0;
        var meta = (modifiers & KeyModifiers.Meta) != 0;
        var primaryAccel = ctrl || meta;
        var shift = (modifiers & KeyModifiers.Shift) != 0;
        var alt = (modifiers & KeyModifiers.Alt) != 0;

        if (alt)
        {
            return false;
        }

        if (primaryAccel)
        {
            switch (key)
            {
                case VirtualKey.A when !shift:
                    SelectAll();
                    return true;
                case VirtualKey.C when !shift && clipboard is not null:
                    _ = Copy(clipboard);
                    return true;
                case VirtualKey.X when !shift && clipboard is not null:
                    _ = Cut(clipboard);
                    return true;
                case VirtualKey.V when !shift && clipboard is not null:
                    _ = Paste(clipboard);
                    return true;
                case VirtualKey.Z when !shift:
                    _ = Undo();
                    return true;
                case VirtualKey.Z when shift:
                case VirtualKey.Y when !shift:
                    _ = Redo();
                    return true;
                case VirtualKey.Left when ctrl:
                    MoveWordLeft(extendSelection: shift);
                    return true;
                case VirtualKey.Right when ctrl:
                    MoveWordRight(extendSelection: shift);
                    return true;
                case VirtualKey.Left when meta:
                    MoveHome(extendSelection: shift);
                    return true;
                case VirtualKey.Right when meta:
                    MoveEnd(extendSelection: shift);
                    return true;
                case VirtualKey.Home:
                    UpdateSelection(shift ? SelectionAnchor : 0, 0);
                    return true;
                case VirtualKey.End:
                    UpdateSelection(shift ? SelectionAnchor : Text.Length, Text.Length);
                    return true;
                default:
                    return false;
            }
        }

        switch (key)
        {
            case VirtualKey.Left:
                MoveLeft(extendSelection: shift);
                return true;
            case VirtualKey.Right:
                MoveRight(extendSelection: shift);
                return true;
            case VirtualKey.Up when IsMultiline:
                MoveUp(extendSelection: shift);
                return true;
            case VirtualKey.Down when IsMultiline:
                MoveDown(extendSelection: shift);
                return true;
            case VirtualKey.Home:
                MoveHome(extendSelection: shift);
                return true;
            case VirtualKey.End:
                MoveEnd(extendSelection: shift);
                return true;
            case VirtualKey.Backspace:
                _ = Backspace();
                return true;
            case VirtualKey.Delete:
                _ = Delete();
                return true;
            case VirtualKey.Enter when IsMultiline:
                _ = InsertText("\n");
                return true;
            default:
                return false;
        }
    }

    /// <summary>Moves the caret up one logical line in multiline mode while preserving column offset.</summary>
    public void MoveUp(bool extendSelection = false)
    {
        if (!IsMultiline)
        {
            MoveHome(extendSelection);
            return;
        }

        var lineStart = FindLineStart(Text, CaretIndex);
        if (lineStart == 0)
        {
            UpdateSelection(extendSelection ? SelectionAnchor : 0, 0);
            return;
        }

        var col = CaretIndex - lineStart;
        var prevLineEnd = lineStart - 1; // index of '\n'
        var prevLineStart = FindLineStart(Text, prevLineEnd);
        var prevLineLen = prevLineEnd - prevLineStart;
        var target = SnapToGraphemeBoundary(Text, prevLineStart + Math.Min(col, prevLineLen));
        UpdateSelection(extendSelection ? SelectionAnchor : target, target);
    }

    /// <summary>Moves the caret down one logical line in multiline mode while preserving column offset.</summary>
    public void MoveDown(bool extendSelection = false)
    {
        if (!IsMultiline)
        {
            MoveEnd(extendSelection);
            return;
        }

        var lineStart = FindLineStart(Text, CaretIndex);
        var lineEnd = FindLineEnd(Text, CaretIndex);
        if (lineEnd >= Text.Length)
        {
            UpdateSelection(extendSelection ? SelectionAnchor : Text.Length, Text.Length);
            return;
        }

        var col = CaretIndex - lineStart;
        var nextLineStart = lineEnd + 1;
        var nextLineEnd = FindLineEnd(Text, nextLineStart);
        var nextLineLen = nextLineEnd - nextLineStart;
        var target = SnapToGraphemeBoundary(Text, nextLineStart + Math.Min(col, nextLineLen));
        UpdateSelection(extendSelection ? SelectionAnchor : target, target);
    }

    /// <summary>Returns the 0-based line index of <see cref="DisplayCaretIndex"/> within <see cref="DisplayText"/>.</summary>
    public int GetDisplayCaretLineIndex()
    {
        var display = DisplayText;
        var limit = Math.Min(DisplayCaretIndex, display.Length);
        var line = 0;
        for (var i = 0; i < limit; i++)
        {
            if (display[i] == '\n') line++;
        }
        return line;
    }

    private static int FindLineStart(string text, int index)
    {
        var clamped = Math.Clamp(index, 0, text.Length);
        if (clamped == 0) return 0;
        var nl = text.LastIndexOf('\n', clamped - 1);
        return nl < 0 ? 0 : nl + 1;
    }

    private static int FindLineEnd(string text, int index)
    {
        var clamped = Math.Clamp(index, 0, text.Length);
        var nl = text.IndexOf('\n', clamped);
        return nl < 0 ? text.Length : nl;
    }

    /// <summary>Computes the logical X coordinate of the current caret using <paramref name="measurer"/>.</summary>
    public float GetCaretX(ITextMeasurer measurer, float fontSize = 14f)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        return MeasurePrefixWidth(measurer, Text, CaretIndex, fontSize);
    }

    /// <summary>
    /// Computes the logical X coordinate of <see cref="DisplayCaretIndex"/> within <see cref="DisplayText"/>
    /// (tracks live IME preedit caret during composition so candidate windows follow the active cursor).
    /// </summary>
    public float GetDisplayCaretX(ITextMeasurer measurer, float fontSize = 14f)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        var display = DisplayText;
        return MeasurePrefixWidth(measurer, display, DisplayCaretIndex, fontSize);
    }

    /// <summary>Computes the logical horizontal <c>(StartX, EndX)</c> range of the active selection using <paramref name="measurer"/>.</summary>
    public (float StartX, float EndX) GetSelectionBoundsX(ITextMeasurer measurer, float fontSize = 14f)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        var startX = MeasurePrefixWidth(measurer, Text, SelectionStart, fontSize);
        if (!HasSelection)
        {
            return (startX, startX);
        }
        var endX = MeasurePrefixWidth(measurer, Text, SelectionEnd, fontSize);
        return (startX, endX);
    }

    /// <summary>Maps a logical X offset to the closest grapheme-cluster boundary UTF-16 index using <paramref name="measurer"/>.</summary>
    public int HitTestCaretIndex(ITextMeasurer measurer, float x, float fontSize = 14f)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        if (x <= 0f || Text.Length == 0)
        {
            return 0;
        }

        var lineEnd = Text.Length;
        var fullW = MeasureRangeWidth(measurer, Text, 0, lineEnd, fontSize);
        if (x >= fullW)
        {
            var prevBeforeEnd = PreviousGraphemeIndex(Text, lineEnd);
            var prevEndW = prevBeforeEnd <= 0 ? 0f : MeasureRangeWidth(measurer, Text, 0, prevBeforeEnd, fontSize);
            return x < (prevEndW + fullW) * 0.5f ? prevBeforeEnd : lineEnd;
        }

        var lo = 0;
        var hi = lineEnd;
        var loX = 0f;
        var hiX = fullW;
        while (lo < hi)
        {
            var probe = lo + ((hi - lo) >> 1);
            var mid = SnapToGraphemeBoundary(Text, probe, roundUp: false);
            if (mid <= lo)
            {
                mid = NextGraphemeIndex(Text, lo);
            }
            if (mid >= hi)
            {
                return x < (loX + hiX) * 0.5f ? lo : hi;
            }

            var midX = MeasureRangeWidth(measurer, Text, 0, mid, fontSize);
            if (x < midX)
            {
                hi = mid;
                hiX = midX;
            }
            else
            {
                lo = mid;
                loX = midX;
            }
        }

        return lo;
    }

    /// <summary>Positions the caret (or extends the selection) at logical coordinate <paramref name="x"/> using <paramref name="measurer"/>.</summary>
    public int MoveCaretToX(ITextMeasurer measurer, float x, float fontSize = 14f, bool extendSelection = false)
    {
        var index = HitTestCaretIndex(measurer, x, fontSize);
        UpdateSelection(extendSelection ? SelectionAnchor : index, index);
        return index;
    }

    /// <summary>
    /// Maps a logical <c>(x, y)</c> coordinate to the closest grapheme-cluster boundary UTF-16 index across
    /// single-line or multiline text using <paramref name="measurer"/>. A positive <paramref name="maxWidth"/> also splits
    /// lines where the text soft-wraps at that width, matching how a multiline field paints it.
    /// </summary>
    public int HitTestCaretIndexAtPoint(ITextMeasurer measurer, float x, float y, float fontSize = 14f, float lineHeightPx = 0f, float maxWidth = 0f)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        if (Text.Length == 0)
        {
            return 0;
        }
        if (!IsMultiline)
        {
            return HitTestCaretIndex(measurer, x, fontSize);
        }

        var effFontSize = fontSize > 0f ? fontSize : 14f;
        var effLineHeight = lineHeightPx > 1f ? lineHeightPx : MathF.Max(14f, MathF.Round(effFontSize * 1.45f));
        var style = new TextParagraphStyle { LineHeight = effLineHeight / effFontSize };
        return EstimatedTextCaretMeasurer.HitTestCaretIndex(Text, x, y, effFontSize, maxWidth, style, measurer);
    }

    /// <summary>Positions the caret (or extends selection) at logical <c>(x, y)</c> across single-line or multiline text.</summary>
    public int MoveCaretToPoint(ITextMeasurer measurer, float x, float y, float fontSize = 14f, float lineHeightPx = 0f, bool extendSelection = false, float maxWidth = 0f)
    {
        var index = HitTestCaretIndexAtPoint(measurer, x, y, fontSize, lineHeightPx, maxWidth);
        UpdateSelection(extendSelection ? SelectionAnchor : index, index);
        return index;
    }

    /// <summary>Returns the UTF-16 offset immediately following the grapheme cluster starting at <paramref name="index"/>.</summary>
    public static int NextGraphemeIndex(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (index <= 0)
        {
            if (text.Length == 0) return 0;
            if (text.Length == 1 || (IsFastBoundaryChar(text[0]) && IsFastBoundaryChar(text[1])))
            {
                return 1;
            }
            return Math.Min(text.Length, Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan())));
        }
        if (index >= text.Length)
        {
            return text.Length;
        }

        if (IsFastBoundaryChar(text[index - 1])
            && IsFastBoundaryChar(text[index])
            && (index + 1 >= text.Length || IsFastBoundaryChar(text[index + 1]) || text[index + 1] is '\r' or '\n'))
        {
            return index + 1;
        }

        // Align to cluster boundary first using a local UAX #29 safe anchor rather than scanning from 0.
        var start = SnapToGraphemeBoundary(text, index, roundUp: false);
        var len = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(start)));
        return Math.Min(text.Length, start + len);
    }

    /// <summary>Returns the UTF-16 offset of the grapheme cluster immediately preceding <paramref name="index"/>.</summary>
    public static int PreviousGraphemeIndex(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (index <= 0 || text.Length == 0)
        {
            return 0;
        }

        var target = Math.Min(index, text.Length);
        var span = text.AsSpan();
        if (target >= 1
            && IsFastBoundaryChar(span[target - 1])
            && (target == span.Length || IsFastBoundaryChar(span[target]) || span[target] is '\r' or '\n')
            && (target == 1 || IsFastBoundaryChar(span[target - 2]) || span[target - 2] == '\n'))
        {
            return target - 1;
        }

        var cursor = FindLocalSafeAnchor(span, target - 1);
        while (cursor < target)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(span[cursor..]));
            if (cursor + len >= target)
            {
                return cursor;
            }
            cursor += len;
        }
        return 0;
    }

    /// <summary>Snaps an arbitrary UTF-16 offset to a valid grapheme cluster boundary so surrogate pairs and clusters are never split.</summary>
    public static int SnapToGraphemeBoundary(string text, int index, bool roundUp = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (index <= 0 || text.Length == 0)
        {
            return 0;
        }
        if (index >= text.Length)
        {
            return text.Length;
        }

        var span = text.AsSpan();
        if (span[index - 1] == '\n'
            || (IsFastBoundaryChar(span[index - 1]) && (IsFastBoundaryChar(span[index]) || span[index] is '\r' or '\n')))
        {
            return index;
        }

        var cursor = FindLocalSafeAnchor(span, index);
        while (cursor < text.Length)
        {
            if (cursor == index)
            {
                return cursor;
            }
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(span[cursor..]));
            var next = Math.Min(text.Length, cursor + len);
            if (index < next)
            {
                return roundUp ? next : cursor;
            }
            cursor = next;
        }
        return text.Length;
    }

    private static bool IsFastBoundaryChar(char c)
        => (c is >= ' ' and <= '~') || (c is >= '\u4E00' and <= '\u9FFF');

    private static int FindLocalSafeAnchor(ReadOnlySpan<char> span, int index)
    {
        var idx = Math.Clamp(index, 0, span.Length);
        while (idx > 0)
        {
            var prev = span[idx - 1];
            if (prev == '\n')
            {
                return idx;
            }
            if (idx < span.Length)
            {
                var cur = span[idx];
                if (IsFastBoundaryChar(prev) && (IsFastBoundaryChar(cur) || cur is '\r' or '\n'))
                {
                    return idx;
                }
            }
            idx--;
        }
        return 0;
    }

    private bool DeleteRange(int start, int end)
    {
        if (start >= end || start < 0 || end > Text.Length)
        {
            return false;
        }

        var compositionCleared = ClearCompositionSilently();
        var removed = Text.Substring(start, end - start);
        PushUndoDelta(start, removed, string.Empty, CaretIndex, SelectionAnchor, allowCoalesce: false);
        Text = string.Concat(Text.AsSpan(0, start), Text.AsSpan(end));
        CaretIndex = start;
        SelectionAnchor = start;
        _canCoalesceNextTyping = false;
        TextChanged?.Invoke();
        SelectionChanged?.Invoke();
        if (compositionCleared)
        {
            CompositionChanged?.Invoke();
        }
        return true;
    }

    private void PushUndoDelta(
        int editStart,
        string removedText,
        string insertedText,
        int caretBefore,
        int anchorBefore,
        bool allowCoalesce)
    {
        var caretAfter = editStart + insertedText.Length;
        if (allowCoalesce && _canCoalesceNextTyping && _undoStack.Count > 0)
        {
            var top = _undoStack[^1];
            if (top.Coalesceable
                && top.RemovedText.Length == 0
                && top.EditStart + top.InsertedText.Length == editStart
                && top.InsertedText.Length + insertedText.Length <= MaxCoalescedTypingChars)
            {
                _undoStack[^1] = top with
                {
                    InsertedText = top.InsertedText + insertedText,
                    CaretAfter = caretAfter,
                    AnchorAfter = caretAfter
                };
                _redoStack.Clear();
                return;
            }
        }

        _undoStack.Add(new EditDelta(
            editStart,
            removedText,
            insertedText,
            caretBefore,
            anchorBefore,
            caretAfter,
            caretAfter,
            allowCoalesce));
        if (_undoStack.Count > MaxUndoDepth)
        {
            _undoStack.RemoveAt(0);
        }
        _redoStack.Clear();
    }

    private void ApplyRestoredState(string restoredText, int caret, int anchor)
    {
        var textChanged = !string.Equals(Text, restoredText, StringComparison.Ordinal);
        var nextCaret = SnapToGraphemeBoundary(restoredText, caret);
        var nextAnchor = SnapToGraphemeBoundary(restoredText, anchor);
        var selChanged = CaretIndex != nextCaret || SelectionAnchor != nextAnchor;
        Text = restoredText;
        CaretIndex = nextCaret;
        SelectionAnchor = nextAnchor;

        if (textChanged) TextChanged?.Invoke();
        if (selChanged || textChanged) SelectionChanged?.Invoke();
    }

    private void UpdateSelection(int anchor, int caret)
    {
        var compositionCleared = ClearCompositionSilently();
        var selectionChanged = SelectionAnchor != anchor || CaretIndex != caret;
        if (selectionChanged)
        {
            _canCoalesceNextTyping = false;
        }
        SelectionAnchor = anchor;
        CaretIndex = caret;

        if (selectionChanged)
        {
            SelectionChanged?.Invoke();
        }
        if (compositionCleared)
        {
            CompositionChanged?.Invoke();
        }
    }

    private bool ClearCompositionSilently()
    {
        if (!IsComposing)
        {
            return false;
        }

        ClearCompositionFields();
        return true;
    }

    private void ClearCompositionFields()
    {
        IsComposing = false;
        CompositionText = string.Empty;
        CompositionStart = -1;
        _compositionReplaceEnd = -1;
        CompositionCaretIndex = 0;
    }

    private static float MeasurePrefixWidth(ITextMeasurer measurer, string text, int length, float fontSize)
    {
        if (length <= 0 || text.Length == 0)
        {
            return 0f;
        }

        var clamped = Math.Min(length, text.Length);
        var lineStart = FindLineStart(text, clamped);
        if (clamped <= lineStart)
        {
            return 0f;
        }

        return MeasureRangeWidth(measurer, text, lineStart, clamped - lineStart, fontSize);
    }

    private static float MeasureRangeWidth(ITextMeasurer measurer, string text, int start, int length, float fontSize)
    {
        if (length <= 0 || start >= text.Length)
        {
            return 0f;
        }

        var clampedLen = Math.Min(length, text.Length - start);
        if (measurer is EstimatedTextMeasurer)
        {
            return EstimatedTextMeasurer.MeasureUnwrappedSpan(text.AsSpan(start, clampedLen), fontSize);
        }

        var slice = start == 0 && clampedLen == text.Length ? text : text.Substring(start, clampedLen);
        var metrics = measurer.Measure(new TextMeasureRequest(slice, fontSize));
        return metrics.Width;
    }

    private static string NormalizeText(string input, bool isMultiline)
    {
        if (input.Length == 0)
        {
            return string.Empty;
        }

        if (!input.AsSpan().ContainsAny('\r', '\n'))
        {
            return input;
        }

        var sb = new StringBuilder(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            if (c == '\r')
            {
                if (i + 1 < input.Length && input[i + 1] == '\n')
                {
                    i++;
                }
                if (isMultiline)
                {
                    sb.Append('\n');
                }
            }
            else if (c == '\n')
            {
                if (isMultiline)
                {
                    sb.Append('\n');
                }
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    private static string TruncateAtGraphemeBoundary(string text, int maxUtf16Length)
    {
        if (maxUtf16Length <= 0 || text.Length == 0)
        {
            return string.Empty;
        }
        if (text.Length <= maxUtf16Length)
        {
            return text;
        }

        var span = text.AsSpan();
        var cursor = 0;
        while (cursor < text.Length)
        {
            var len = Math.Max(1, StringInfo.GetNextTextElementLength(span[cursor..]));
            if (cursor + len > maxUtf16Length)
            {
                break;
            }
            cursor += len;
        }
        return cursor == 0 ? string.Empty : text[..cursor];
    }

    private static bool IsWhitespaceCluster(ReadOnlySpan<char> cluster)
        => !cluster.IsEmpty && char.IsWhiteSpace(cluster[0]);

    private static byte ClassifyCluster(ReadOnlySpan<char> cluster)
    {
        if (cluster.IsEmpty) return 0;
        var c = cluster[0];
        if (char.IsWhiteSpace(c)) return 0;
        if (char.IsLetterOrDigit(c) || c == '_' || char.IsHighSurrogate(c)) return 1;
        return 2;
    }

    private readonly record struct EditDelta(
        int EditStart,
        string RemovedText,
        string InsertedText,
        int CaretBefore,
        int AnchorBefore,
        int CaretAfter,
        int AnchorAfter,
        bool Coalesceable);
}
