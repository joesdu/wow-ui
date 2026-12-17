using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.OTP one-time passcode input (<c>AntInputOtp.wowui</c> + <c>AntInputOtp.wowui.cs</c>).</summary>
public partial class AntInputOtp
{
    internal readonly record struct OtpCell(int Index, string Display, bool HasChar);

    private readonly ScopedState<string> _uncontrolled = new(string.Empty);

    public string OtpValue => Value ?? _uncontrolled.Value;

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
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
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
            if (arena.IsAlive(rootNode)) arena.RemoveEventListener(rootNode, EventKind.TextInput, HandleTextInput);
        }));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
