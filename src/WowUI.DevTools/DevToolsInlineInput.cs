using System.Globalization;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.DevTools;

/// <summary>
/// Lightweight, AOT-lean editable <see cref="ElementTag.Input"/> controller for <see cref="InAppDevToolsPanel"/>.
/// Supports surrogate-pair-safe caret/selection navigation via <see cref="TextInputStateTable"/>, Undo/Redo,
/// clipboard shortcuts, Enter-to-commit, Escape-to-cancel, and Chrome-F12-style Up/Down arrow numeric nudging
/// without pulling heavy text-layout/Unicode-grapheme tables into Native AOT binaries.
/// </summary>
internal sealed class DevToolsInlineInput
{
    private readonly List<string> _undo = new(8);
    private readonly List<string> _redo = new(8);
    private readonly string _placeholder;
    private readonly bool _enableNumericNudge;
    private readonly ushort _placeholderClassAtom;
    private readonly ushort _focusedClassAtom;
    private readonly IClipboard _clipboard;
    private readonly Action<string>? _onTextChanged;
    private readonly Action<string>? _onCommit;
    private readonly Action<string>? _onNudge;
    private readonly Action? _onCancel;
    private readonly RenderFramePipeline _pipeline;

    private NodeArena? _arena;
    private NodeId _node = NodeId.None;
    private string _text;
    private string _initialValue;
    private int _caret;
    private int _anchor;
    private bool _focused;

    public DevToolsInlineInput(
        RenderFramePipeline pipeline,
        string? initialValue,
        string placeholder,
        ushort placeholderClassAtom,
        ushort focusedClassAtom,
        IClipboard clipboard,
        bool enableNumericNudge = false,
        Action<string>? onTextChanged = null,
        Action<string>? onCommit = null,
        Action<string>? onNudge = null,
        Action? onCancel = null)
    {
        _pipeline = pipeline;
        _text = StripLineBreaks(initialValue ?? string.Empty);
        _initialValue = _text;
        _caret = _text.Length;
        _anchor = _caret;
        _placeholder = placeholder;
        _placeholderClassAtom = placeholderClassAtom;
        _focusedClassAtom = focusedClassAtom;
        _clipboard = clipboard;
        _enableNumericNudge = enableNumericNudge;
        _onTextChanged = onTextChanged;
        _onCommit = onCommit;
        _onNudge = onNudge;
        _onCancel = onCancel;
    }

    public NodeId Node => _node;
    public string Text => _text;
    public bool IsFocused => _focused;

    private int SelectionStart => Math.Min(_anchor, _caret);
    private int SelectionEnd => Math.Max(_anchor, _caret);
    private bool HasSelection => _anchor != _caret;

    public void Attach(NodeArena arena, NodeId inputNode)
    {
        _arena = arena;
        _node = inputNode;
        arena.SetTabIndex(inputNode, 0);

        arena.AddEventListener(inputNode, EventKind.Focus, _ =>
        {
            _focused = true;
            _initialValue = _text;
            if (_arena is not null && _arena.IsAlive(inputNode))
            {
                _arena.ToggleClass(inputNode, _focusedClassAtom, true);
                StyleResolver.ResolveNode(_arena, inputNode);
                SyncVisual(forceActivityBump: true);
                _pipeline.RequestFrame();
            }
        });

        arena.AddEventListener(inputNode, EventKind.Blur, _ =>
        {
            _focused = false;
            if (_arena is not null && _arena.IsAlive(inputNode))
            {
                _arena.ToggleClass(inputNode, _focusedClassAtom, false);
                StyleResolver.ResolveNode(_arena, inputNode);
                SyncVisual(forceActivityBump: false);
                _pipeline.RequestFrame();
            }
        });

        arena.AddEventListener(inputNode, EventKind.PointerDown, evt =>
        {
            if (_arena is null || !_arena.IsAlive(inputNode)) return;
            var hitIdx = _text.Length == 0 ? 0 : _pipeline.HitTestTextCaret(inputNode, evt.PointerX, evt.PointerY);
            _caret = SnapBoundary(_text, hitIdx);
            _anchor = _caret;
            SyncVisual(forceActivityBump: true);
            _pipeline.RequestFrame();
        });

        arena.AddEventListener(inputNode, EventKind.DoubleClick, _ =>
        {
            if (_arena is null || !_arena.IsAlive(inputNode)) return;
            _anchor = 0;
            _caret = _text.Length;
            SyncVisual(forceActivityBump: true);
            _pipeline.RequestFrame();
        });

        arena.AddEventListener(inputNode, EventKind.TextInput, evt =>
        {
            if (string.IsNullOrEmpty(evt.Text)) return;
            if (InsertText(evt.Text))
            {
                SyncVisual(forceActivityBump: true);
                _onTextChanged?.Invoke(_text);
                _pipeline.RequestFrame();
            }
            evt.StopPropagation();
        });

        arena.AddEventListener(inputNode, EventKind.KeyDown, evt =>
        {
            var vk = (VirtualKey)evt.KeyCode;
            var mods = evt.Modifiers;
            var ctrl = (mods & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
            var shift = (mods & KeyModifiers.Shift) != 0;

            if (vk == VirtualKey.Enter)
            {
                _initialValue = _text;
                _onCommit?.Invoke(_text);
                evt.StopPropagation();
                return;
            }

            if (vk == VirtualKey.Escape)
            {
                SetTextInternal(_initialValue, pushUndo: false);
                SyncVisual(forceActivityBump: true);
                _onCancel?.Invoke();
                _pipeline.RequestFrame();
                evt.StopPropagation();
                return;
            }

            if (_enableNumericNudge && !ctrl && (vk == VirtualKey.Up || vk == VirtualKey.Down))
            {
                var deltaDir = vk == VirtualKey.Up ? 1 : -1;
                if (TryNudgeNumericToken(_text, deltaDir, shift, out var nudged))
                {
                    SetTextInternal(nudged, pushUndo: true);
                    SyncVisual(forceActivityBump: true);
                    _onTextChanged?.Invoke(_text);
                    _onNudge?.Invoke(_text);
                    _pipeline.RequestFrame();
                    evt.StopPropagation();
                    return;
                }
            }

            var handled = false;
            var textModified = false;

            if (ctrl)
            {
                switch (vk)
                {
                    case VirtualKey.A:
                        _anchor = 0;
                        _caret = _text.Length;
                        handled = true;
                        break;
                    case VirtualKey.C:
                        if (HasSelection) _clipboard.SetText(_text.Substring(SelectionStart, SelectionEnd - SelectionStart));
                        else if (_text.Length > 0) _clipboard.SetText(_text);
                        handled = true;
                        break;
                    case VirtualKey.X:
                        if (HasSelection)
                        {
                            _clipboard.SetText(_text.Substring(SelectionStart, SelectionEnd - SelectionStart));
                            textModified = Backspace();
                        }
                        handled = true;
                        break;
                    case VirtualKey.V:
                        if (_clipboard.TryGetText(out var pasted) && !string.IsNullOrEmpty(pasted))
                        {
                            textModified = InsertText(pasted);
                        }
                        handled = true;
                        break;
                    case VirtualKey.Z:
                        textModified = shift ? Redo() : Undo();
                        handled = true;
                        break;
                    case VirtualKey.Y:
                        textModified = Redo();
                        handled = true;
                        break;
                }
            }
            else
            {
                switch (vk)
                {
                    case VirtualKey.Backspace:
                        textModified = Backspace();
                        handled = true;
                        break;
                    case VirtualKey.Delete:
                        textModified = DeleteForward();
                        handled = true;
                        break;
                    case VirtualKey.Left:
                        MoveCaret(PrevChar(_text, _caret), shift, collapseToStart: !shift && HasSelection);
                        handled = true;
                        break;
                    case VirtualKey.Right:
                        MoveCaret(NextChar(_text, _caret), shift, collapseToEnd: !shift && HasSelection);
                        handled = true;
                        break;
                    case VirtualKey.Home:
                        MoveCaret(0, shift);
                        handled = true;
                        break;
                    case VirtualKey.End:
                        MoveCaret(_text.Length, shift);
                        handled = true;
                        break;
                }
            }

            if (handled)
            {
                SyncVisual(forceActivityBump: true);
                if (textModified) _onTextChanged?.Invoke(_text);
                _pipeline.RequestFrame();
                evt.StopPropagation();
            }
        });

        SyncVisual(forceActivityBump: false);
    }

    public void SetTextSilently(string? value)
    {
        var next = StripLineBreaks(value ?? string.Empty);
        _initialValue = next;
        _undo.Clear();
        _redo.Clear();
        _text = next;
        _caret = _text.Length;
        _anchor = _caret;
        SyncVisual(forceActivityBump: false);
    }

    private void SetTextInternal(string next, bool pushUndo)
    {
        if (string.Equals(_text, next, StringComparison.Ordinal)) return;
        if (pushUndo) PushUndo();
        _text = next;
        _caret = _text.Length;
        _anchor = _caret;
    }

    private void MoveCaret(int nextCaret, bool extend, bool collapseToStart = false, bool collapseToEnd = false)
    {
        if (collapseToStart) nextCaret = SelectionStart;
        else if (collapseToEnd) nextCaret = SelectionEnd;
        _caret = nextCaret;
        if (!extend) _anchor = _caret;
    }

    private bool InsertText(string raw)
    {
        var clean = StripLineBreaks(raw);
        if (clean.Length == 0) return false;
        PushUndo();
        var s = SelectionStart;
        var e = SelectionEnd;
        _text = string.Concat(_text.AsSpan(0, s), clean.AsSpan(), _text.AsSpan(e));
        _caret = s + clean.Length;
        _anchor = _caret;
        return true;
    }

    private bool Backspace()
    {
        if (HasSelection) return DeleteRange(SelectionStart, SelectionEnd);
        if (_caret <= 0) return false;
        return DeleteRange(PrevChar(_text, _caret), _caret);
    }

    private bool DeleteForward()
    {
        if (HasSelection) return DeleteRange(SelectionStart, SelectionEnd);
        if (_caret >= _text.Length) return false;
        return DeleteRange(_caret, NextChar(_text, _caret));
    }

    private bool DeleteRange(int start, int end)
    {
        if (start >= end) return false;
        PushUndo();
        _text = string.Concat(_text.AsSpan(0, start), _text.AsSpan(end));
        _caret = start;
        _anchor = start;
        return true;
    }

    private void PushUndo()
    {
        if (_undo.Count >= 32) _undo.RemoveAt(0);
        _undo.Add(_text);
        _redo.Clear();
    }

    private bool Undo()
    {
        if (_undo.Count == 0) return false;
        _redo.Add(_text);
        _text = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _caret = _text.Length;
        _anchor = _caret;
        return true;
    }

    private bool Redo()
    {
        if (_redo.Count == 0) return false;
        _undo.Add(_text);
        _text = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _caret = _text.Length;
        _anchor = _caret;
        return true;
    }

    private static string StripLineBreaks(string s)
    {
        if (!s.Contains('\r', StringComparison.Ordinal) && !s.Contains('\n', StringComparison.Ordinal)) return s;
        return s.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
    }

    private static int SnapBoundary(string s, int index)
    {
        var i = Math.Clamp(index, 0, s.Length);
        if (i > 0 && i < s.Length && char.IsLowSurrogate(s[i]) && char.IsHighSurrogate(s[i - 1])) i--;
        return i;
    }

    private static int PrevChar(string s, int index)
    {
        if (index <= 0) return 0;
        var prev = index - 1;
        if (prev > 0 && char.IsLowSurrogate(s[prev]) && char.IsHighSurrogate(s[prev - 1])) prev--;
        return prev;
    }

    private static int NextChar(string s, int index)
    {
        if (index >= s.Length) return s.Length;
        var next = index + 1;
        if (next < s.Length && char.IsHighSurrogate(s[index]) && char.IsLowSurrogate(s[next])) next++;
        return next;
    }

    private void SyncVisual(bool forceActivityBump)
    {
        if (_arena is null || _node.IsNone || !_arena.IsAlive(_node)) return;
        var hasText = _text.Length > 0;
        var display = hasText ? _text : _placeholder;
        _arena.SetText(_node, display);
        _arena.ToggleClass(_node, _placeholderClassAtom, !hasText);
        StyleResolver.ResolveNode(_arena, _node);

        TextInputStateTable.For(_arena).UpdateCaretAndSelection(
            _arena,
            _node,
            caretIndex: hasText ? _caret : 0,
            selectionStart: hasText ? SelectionStart : 0,
            selectionEnd: hasText ? SelectionEnd : 0,
            isShowingPlaceholder: !hasText,
            isReadOnly: false,
            hideCaret: !_focused,
            forceActivityBump: forceActivityBump);
    }

    /// <summary>
    /// Increments or decrements the first numeric token inside a CSS value string (e.g. <c>"16px"</c> -> <c>"17px"</c>,
    /// <c>"0.85"</c> -> <c>"0.90"</c>, <c>"12px 24px"</c> -> <c>"13px 24px"</c>).
    /// </summary>
    public static bool TryNudgeNumericToken(string raw, int direction, bool largeStep, out string result)
    {
        result = raw;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var start = -1;
        var end = -1;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            var isSign = (c == '-' || c == '+') && i + 1 < raw.Length && (char.IsDigit(raw[i + 1]) || raw[i + 1] == '.');
            if (char.IsDigit(c) || isSign)
            {
                if (i > 0 && raw[i - 1] == '#') return false;
                start = i;
                end = i + 1;
                var seenDot = false;
                while (end < raw.Length)
                {
                    var nc = raw[end];
                    if (char.IsDigit(nc)) { end++; }
                    else if (nc == '.' && !seenDot) { seenDot = true; end++; }
                    else break;
                }
                break;
            }
        }

        if (start < 0 || end <= start) return false;
        var numSlice = raw.AsSpan(start, end - start);
        if (!double.TryParse(numSlice, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed))
        {
            return false;
        }

        var hasDecimal = numSlice.Contains('.');
        var step = hasDecimal ? (largeStep ? 0.5 : 0.05) : (largeStep ? 10.0 : 1.0);
        var next = parsed + direction * step;
        var formatted = hasDecimal
            ? Math.Round(next, 2).ToString("0.##", CultureInfo.InvariantCulture)
            : Math.Round(next).ToString("0", CultureInfo.InvariantCulture);

        result = string.Concat(raw.AsSpan(0, start), formatted.AsSpan(), raw.AsSpan(end));
        return true;
    }
}
