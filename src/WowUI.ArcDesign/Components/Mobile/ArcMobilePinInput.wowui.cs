using System.Text;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// 4–8 digit PIN/OTP touch input boxes (<c>ArcMobilePinInput.wowui</c> + <c>ArcMobilePinInput.wowui.cs</c>)
/// with optional bullet masking, active slot focus indicator, validation status tones, keyboard/paste input,
/// and programmatic <see cref="SetDigit"/>, <see cref="AppendDigit"/>, and <see cref="Backspace"/> methods.
/// </summary>
public partial class ArcMobilePinInput : IArcFormStatusTarget, IArcFormDisabledTarget
{
    internal sealed record PinCell(int Index, string DisplayChar, bool IsFilled, bool IsActive, bool IsMaskedDot);

    private readonly ArcScopedState<int> _activeIndex = new(0);
    private readonly ArcScopedState<bool> _focused = new(false);

    /// <summary>Clamped slot count in the supported 4–8 digit range.</summary>
    public int EffectiveLength => Math.Clamp(Length, 4, 8);

    /// <summary>Active zero-based slot index currently focused for entry.</summary>
    public int ActiveIndex => Math.Clamp(_activeIndex.Value, 0, EffectiveLength - 1);

    /// <summary>True while the PIN input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    internal PinCell[] Cells
    {
        get
        {
            var count = EffectiveLength;
            var digits = NormalizeDigits(Value, count);
            var activeIdx = ActiveIndex;
            var focused = _focused.Value && !Disabled;
            var masked = Masked;
            var result = new PinCell[count];

            for (var i = 0; i < count; i++)
            {
                var filled = i < digits.Length;
                var display = filled ? digits[i].ToString() : string.Empty;
                var isActive = focused && i == activeIdx;
                result[i] = new PinCell(i, display, filled, isActive, filled && masked);
            }
            return result;
        }
    }

    /// <summary>Sets a single numeric digit at <paramref name="index"/> and fires <see cref="OnChange"/> / <see cref="OnComplete"/>.</summary>
    public void SetDigit(int index, char digit)
    {
        if (Disabled || !IsAsciiDigit(digit)) return;

        var count = EffectiveLength;
        if (index < 0 || index >= count) return;

        var current = NormalizeDigits(Value, count);
        string next;
        int nextFocus;

        if (index < current.Length)
        {
            var chars = current.ToCharArray();
            chars[index] = digit;
            next = new string(chars);
            nextFocus = Math.Min(index + 1, count - 1);
        }
        else if (current.Length < count)
        {
            next = current + digit;
            nextFocus = Math.Min(next.Length, count - 1);
        }
        else
        {
            return;
        }

        CommitDigits(next, nextFocus, count);
    }

    /// <summary>Appends a single numeric digit if capacity remains and fires <see cref="OnChange"/> / <see cref="OnComplete"/>.</summary>
    public void AppendDigit(char digit)
    {
        if (Disabled || !IsAsciiDigit(digit)) return;

        var count = EffectiveLength;
        var current = NormalizeDigits(Value, count);
        if (current.Length >= count) return;

        var next = current + digit;
        CommitDigits(next, Math.Min(next.Length, count - 1), count);
    }

    /// <summary>Removes the trailing digit when non-empty and fires <see cref="OnChange"/>.</summary>
    public void Backspace()
    {
        if (Disabled) return;

        var count = EffectiveLength;
        var current = NormalizeDigits(Value, count);
        if (current.Length == 0)
        {
            _activeIndex.Value = 0;
            return;
        }

        var next = current[..^1];
        CommitDigits(next, Math.Min(next.Length, count - 1), count);
    }

    /// <summary>Clears all entered digits and resets focus to the first box.</summary>
    public void Clear()
    {
        if (Disabled) return;
        var current = NormalizeDigits(Value, EffectiveLength);
        if (current.Length == 0)
        {
            _activeIndex.Value = 0;
            return;
        }

        CommitDigits(string.Empty, 0, EffectiveLength);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _activeIndex.Attach(ref disposables);
        _focused.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Value;
            _ = Length;
            _ = Masked;
            _ = Disabled;
            _ = Status;
            _ = _focused.Value;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcMobileToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var digits = NormalizeDigits(Value, EffectiveLength);
        var exposedValue = Masked ? new string('*', digits.Length) : digits;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.TextBox,
            name: "PIN input",
            value: exposedValue,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek());
    }

    private void CommitDigits(string next, int nextFocus, int maxLength)
    {
        var prev = Value ?? string.Empty;
        _activeIndex.Value = Math.Clamp(nextFocus, 0, maxLength - 1);
        Value = next;

        if (!string.Equals(prev, next, StringComparison.Ordinal))
        {
            OnChange?.Invoke(next);
            if (next.Length == maxLength)
            {
                OnComplete?.Invoke(next);
            }
        }
    }

    private void FocusCell(int index)
    {
        if (Disabled) return;
        _focused.Value = true;
        _activeIndex.Value = Math.Clamp(index, 0, EffectiveLength - 1);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
        var len = NormalizeDigits(Value, EffectiveLength).Length;
        _activeIndex.Value = Math.Min(len, EffectiveLength - 1);
    }

    private void HandleBlur()
    {
        _focused.Value = false;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;

        var key = (VirtualKey)evt.KeyCode;
        if (key >= VirtualKey.D0 && key <= VirtualKey.D9)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            var ch = (char)('0' + (key - VirtualKey.D0));
            EnterDigitAtActive(ch);
            return;
        }

        switch (key)
        {
            case VirtualKey.Backspace:
            case VirtualKey.Delete:
                evt.PreventDefault();
                evt.StopPropagation();
                Backspace();
                break;
            case VirtualKey.Left:
                evt.PreventDefault();
                evt.StopPropagation();
                _activeIndex.Value = Math.Max(0, ActiveIndex - 1);
                break;
            case VirtualKey.Right:
                evt.PreventDefault();
                evt.StopPropagation();
                _activeIndex.Value = Math.Min(EffectiveLength - 1, ActiveIndex + 1);
                break;
        }
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || string.IsNullOrEmpty(evt.Text)) return;

        var handled = false;
        for (var i = 0; i < evt.Text.Length; i++)
        {
            var ch = evt.Text[i];
            if (IsAsciiDigit(ch))
            {
                EnterDigitAtActive(ch);
                handled = true;
            }
        }

        if (handled)
        {
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }

    private void EnterDigitAtActive(char ch)
    {
        var count = EffectiveLength;
        var current = NormalizeDigits(Value, count);
        var targetIdx = ActiveIndex;
        if (targetIdx < current.Length)
        {
            SetDigit(targetIdx, ch);
        }
        else
        {
            AppendDigit(ch);
        }
    }

    private static bool IsAsciiDigit(char ch) => ch >= '0' && ch <= '9';

    private static string NormalizeDigits(string? raw, int maxLength)
    {
        if (string.IsNullOrEmpty(raw) || maxLength <= 0) return string.Empty;

        var sb = new StringBuilder(Math.Min(raw.Length, maxLength));
        for (var i = 0; i < raw.Length && sb.Length < maxLength; i++)
        {
            var ch = raw[i];
            if (IsAsciiDigit(ch))
            {
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }
}
