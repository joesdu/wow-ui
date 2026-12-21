using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.OTP one-time passcode input (<c>AntInputOtp.wowui</c> + <c>AntInputOtp.wowui.cs</c>) with grapheme-safe editing and batch clipboard paste.</summary>
public partial class AntInputOtp : IAntFormStatusTarget
{
    internal readonly record struct OtpCell(int Index, string Display, bool HasChar);

    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private IClipboard? _clipboard;
    private NodeId _activeCaretCellTextNode = NodeId.None;

    /// <summary>Clipboard integration used by Ctrl+V batch paste and Ctrl+C copy (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? AntInput.DefaultSharedClipboard;
        set => _clipboard = value;
    }

    public string OtpValue => Value ?? _uncontrolled.Value;

    /// <summary>True while the OTP input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Index of the cell currently targeted for text entry and caret display.</summary>
    public int ActiveCellIndex => Math.Min(AntInputEditHelper.CountGraphemes(OtpValue), Math.Clamp(Length, 1, 16) - 1);

    internal IReadOnlyList<OtpCell> Cells
    {
        get
        {
            var len = Math.Clamp(Length, 1, 16);
            var raw = OtpValue;
            var graphemeCount = AntInputEditHelper.CountGraphemes(raw);
            var arr = new OtpCell[len];
            for (var i = 0; i < len; i++)
            {
                var has = i < graphemeCount;
                var disp = has ? (Mask ? MaskChar.ToString() : AntInputEditHelper.GetGraphemeAt(raw, i)) : string.Empty;
                arr[i] = new OtpCell(i, disp, has);
            }
            return arr;
        }
    }

    public void SetCode(string code)
    {
        if (Disabled) return;
        var next = FilterControlChars(code ?? string.Empty);
        if (Formatter is not null) next = Formatter(next);
        var maxLen = Math.Clamp(Length, 1, 16);
        next = AntInputEditHelper.TruncateByGraphemeCount(next, maxLen);
        if (string.Equals(OtpValue, next, StringComparison.Ordinal)) return;
        if (Value is null) _uncontrolled.Value = next;
        OnChange?.Invoke(next);
    }

    public void AppendChar(char ch) => SetCode(OtpValue + ch);

    public void Backspace()
    {
        var cur = OtpValue;
        if (cur.Length == 0) return;
        var prev = TextEditModel.PreviousGraphemeIndex(cur, cur.Length);
        SetCode(cur[..prev]);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        var ctrl = (evt.Modifiers & KeyModifiers.Control) != 0;
        var shift = (evt.Modifiers & KeyModifiers.Shift) != 0;

        if (ctrl && !shift)
        {
            if (key == VirtualKey.V)
            {
                if (Clipboard.TryGetText(out var pasted) && !string.IsNullOrEmpty(pasted))
                {
                    SetCode(pasted);
                }
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.C)
            {
                if (!string.IsNullOrEmpty(OtpValue))
                {
                    _ = Clipboard.SetText(OtpValue);
                }
                evt.PreventDefault();
                return;
            }
            if (key == VirtualKey.X)
            {
                if (!string.IsNullOrEmpty(OtpValue))
                {
                    _ = Clipboard.SetText(OtpValue);
                    SetCode(string.Empty);
                }
                evt.PreventDefault();
                return;
            }
        }

        if (key == VirtualKey.Backspace || key == VirtualKey.Delete)
        {
            Backspace();
            evt.PreventDefault();
        }
    }

    private static string FilterControlChars(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var hasControl = false;
        for (var i = 0; i < input.Length; i++)
        {
            if (char.IsControl(input[i])) { hasControl = true; break; }
        }
        if (!hasControl) return input;
        var sb = new StringBuilder(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            if (!char.IsControl(input[i])) sb.Append(input[i]);
        }
        return sb.ToString();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
        _focused.Attach(ref disposables);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var focused = _focused.Value && !Disabled;
            var activeIdx = ActiveCellIndex;
            var code = OtpValue;
            SyncActiveCellCaret(arena, rootNode, focused, activeIdx);
            var accessibleVal = Mask && code.Length > 0 ? new string('•', code.Length) : code;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: "One-time passcode",
                value: accessibleVal,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }, scheduler));

        void HandleTextInput(RoutedEvent evt)
        {
            if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
            var filtered = FilterControlChars(evt.Text);
            if (filtered.Length > 0)
            {
                // Single batched SetCode call so multi-char input/paste fires OnChange exactly once.
                SetCode(OtpValue + filtered);
            }
            evt.PreventDefault();
        }
        arena.AddEventListener(rootNode, EventKind.TextInput, HandleTextInput);
        disposables.Add(new ActionDisposable(() =>
        {
            if (!_activeCaretCellTextNode.IsNone)
            {
                TextInputStateTable.TryGetFor(arena)?.ClearCustomCaretHost(arena, _activeCaretCellTextNode);
                _activeCaretCellTextNode = NodeId.None;
            }
            if (arena.IsAlive(rootNode)) arena.RemoveEventListener(rootNode, EventKind.TextInput, HandleTextInput);
        }));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private void SyncActiveCellCaret(NodeArena arena, NodeId rootNode, bool focused, int activeCellIndex)
    {
        if (!focused || !arena.IsAlive(rootNode))
        {
            if (!_activeCaretCellTextNode.IsNone)
            {
                TextInputStateTable.TryGetFor(arena)?.ClearCustomCaretHost(arena, _activeCaretCellTextNode);
                _activeCaretCellTextNode = NodeId.None;
            }
            return;
        }

        var cellNode = arena.GetTopology(rootNode).FirstChild;
        var idx = 0;
        while (!cellNode.IsNone && idx < activeCellIndex)
        {
            cellNode = arena.GetTopology(cellNode).NextSibling;
            idx++;
        }

        if (cellNode.IsNone || !arena.IsAlive(cellNode)) return;
        var textNode = arena.GetTopology(cellNode).FirstChild;
        if (textNode.IsNone || !arena.IsAlive(textNode)) return;

        _activeCaretCellTextNode = textNode;
        TextInputStateTable.For(arena).SetCustomCaretHost(
            arena,
            textNode,
            new NodeTextInputState(CaretIndex: -1, CenterWhenEmpty: true));
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
