using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Key layout mode for <see cref="ArcOnScreenKeyboard"/>.</summary>
public enum ArcKeyboardLayout : byte
{
    Alphanumeric = 0,
    Numeric = 1
}

/// <summary>
/// Arc Design interactive touch and accessibility virtual keyboard (<c>ArcOnScreenKeyboard.wowui</c> +
/// <c>ArcOnScreenKeyboard.wowui.cs</c>) supporting Alphanumeric QWERTY and Numeric keypad layouts,
/// live Shift casing, Backspace, and Enter callbacks.
/// </summary>
public partial class ArcOnScreenKeyboard : IArcFormDisabledTarget
{
    private readonly record struct VirtualKeyCell(string Id, string Label, string Value);

    private static readonly VirtualKeyCell[] LowerRow1 = BuildRow("r1", "qwertyuiop");
    private static readonly VirtualKeyCell[] LowerRow2 = BuildRow("r2", "asdfghjkl");
    private static readonly VirtualKeyCell[] LowerRow3 = BuildRow("r3", "zxcvbnm");

    private static readonly VirtualKeyCell[] UpperRow1 = BuildRow("r1", "QWERTYUIOP");
    private static readonly VirtualKeyCell[] UpperRow2 = BuildRow("r2", "ASDFGHJKL");
    private static readonly VirtualKeyCell[] UpperRow3 = BuildRow("r3", "ZXCVBNM");

    private static readonly VirtualKeyCell[] NumericRow1 = BuildRow("n1", "789");
    private static readonly VirtualKeyCell[] NumericRow2 = BuildRow("n2", "456");
    private static readonly VirtualKeyCell[] NumericRow3 = BuildRow("n3", "123");

    private IReadOnlyList<VirtualKeyCell> AlphaRow1 => Shift ? UpperRow1 : LowerRow1;
    private IReadOnlyList<VirtualKeyCell> AlphaRow2 => Shift ? UpperRow2 : LowerRow2;
    private IReadOnlyList<VirtualKeyCell> AlphaRow3 => Shift ? UpperRow3 : LowerRow3;

    private static IReadOnlyList<VirtualKeyCell> NumRow1 => NumericRow1;
    private static IReadOnlyList<VirtualKeyCell> NumRow2 => NumericRow2;
    private static IReadOnlyList<VirtualKeyCell> NumRow3 => NumericRow3;

    /// <summary>Emits <paramref name="key"/> to <see cref="OnKeyPress"/> when enabled.</summary>
    public void PressKey(string key)
    {
        if (Disabled || string.IsNullOrEmpty(key)) return;
        OnKeyPress?.Invoke(key);
    }

    /// <summary>Triggers the virtual Backspace action via <see cref="OnBackspace"/>.</summary>
    public void TriggerBackspace()
    {
        if (Disabled) return;
        OnBackspace?.Invoke();
    }

    /// <summary>Triggers the virtual Enter action via <see cref="OnEnter"/>.</summary>
    public void TriggerEnter()
    {
        if (Disabled) return;
        OnEnter?.Invoke();
    }

    /// <summary>Toggles <see cref="Shift"/> casing and invokes <see cref="OnShiftChange"/>.</summary>
    public void ToggleShift()
    {
        if (Disabled) return;
        var next = !Shift;
        Shift = next;
        OnShiftChange?.Invoke(next);
    }

    /// <summary>Switches between <see cref="ArcKeyboardLayout.Alphanumeric"/> and <see cref="ArcKeyboardLayout.Numeric"/>.</summary>
    public void ToggleLayout()
    {
        if (Disabled) return;
        Layout = Layout == ArcKeyboardLayout.Alphanumeric
            ? ArcKeyboardLayout.Numeric
            : ArcKeyboardLayout.Alphanumeric;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Layout;
            _ = Shift;
            _ = Disabled;
            if (arena.IsAlive(rootNode))
            {
                SyncSemantics(arena, rootNode);
            }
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
        var token = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: AriaLabel ?? "On-screen keyboard",
            value: Layout == ArcKeyboardLayout.Numeric ? "Numeric" : (Shift ? "Uppercase" : "Lowercase"),
            isEnabled: !Disabled);
    }

    private void ActivateKey(VirtualKeyCell cell) => PressKey(cell.Value);

    private static VirtualKeyCell[] BuildRow(string prefix, string chars)
    {
        var arr = new VirtualKeyCell[chars.Length];
        for (var i = 0; i < chars.Length; i++)
        {
            var s = new string(chars[i], 1);
            arr[i] = new VirtualKeyCell(string.Create(CultureInfo.InvariantCulture, $"{prefix}-{i}"), s, s);
        }
        return arr;
    }
}
