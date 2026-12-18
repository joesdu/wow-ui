using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.OTP one-time passcode input (<c>AntInputOtp.wowui</c> + <c>AntInputOtp.wowui.cs</c>).</summary>
public partial class AntInputOtp
{
    internal readonly record struct OtpCell(int Index, string Display, bool HasChar);

    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private NodeId _activeCaretCellTextNode = NodeId.None;

    public string OtpValue => Value ?? _uncontrolled.Value;

    /// <summary>True while the OTP input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Index of the cell currently targeted for text entry and caret display.</summary>
    public int ActiveCellIndex => Math.Min(OtpValue.Length, Math.Clamp(Length, 1, 16) - 1);

    internal IReadOnlyList<OtpCell> Cells
    {
        get
        {
            var len = Math.Clamp(Length, 1, 16);
            var raw = OtpValue;
            var arr = new OtpCell[len];
            for (var i = 0; i < len; i++)
            {
                var has = i < raw.Length;
                var disp = has ? (Mask ? MaskChar.ToString() : raw[i].ToString()) : string.Empty;
                arr[i] = new OtpCell(i, disp, has);
            }
            return arr;
        }
    }

    public void SetCode(string code)
    {
        if (Disabled) return;
        var next = code ?? string.Empty;
        if (Formatter is not null) next = Formatter(next);
        var maxLen = Math.Clamp(Length, 1, 16);
        if (next.Length > maxLen) next = next[..maxLen];
        if (Value is null) _uncontrolled.Value = next;
        OnChange?.Invoke(next);
    }

    public void AppendChar(char ch) => SetCode(OtpValue + ch);

    public void Backspace()
    {
        var cur = OtpValue;
        if (cur.Length > 0) SetCode(cur[..^1]);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Backspace)
        {
            Backspace();
            evt.PreventDefault();
        }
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
            _ = OtpValue;
            SyncActiveCellCaret(arena, rootNode, focused, activeIdx);
        }, scheduler));

        void HandleTextInput(RoutedEvent evt)
        {
            if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
            foreach (var ch in evt.Text)
            {
                if (!char.IsControl(ch)) AppendChar(ch);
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
