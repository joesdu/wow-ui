using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive mechanical keycap cluster (<c>ArcKeycapKeyboard.wowui</c> + <c>ArcKeycapKeyboard.wowui.cs</c>)
/// highlighting active pressed keys from <see cref="ActiveKeys"/>, optional modifier row, and tactile tap callbacks.
/// </summary>
public partial class ArcKeycapKeyboard
{
    internal readonly record struct KeycapView(string Code, string Label, bool Pressed, bool IsSpace);

    private static readonly string[] TopRowCodes = ["Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P"];
    private static readonly string[] HomeRowCodes = ["A", "S", "D", "F", "G", "H", "J", "K", "L"];
    private static readonly string[] BottomRowCodes = ["Z", "X", "C", "V", "B", "N", "M"];
    private static readonly string[] ModifierCodes = ["Ctrl", "Alt", "Cmd", "Space", "Shift", "Enter"];

    private readonly ArcScopedState<string?> _lastTapped = new(null);

    /// <summary>Most recently tapped key code, or <see langword="null"/> if none.</summary>
    public string? LastTappedKey => _lastTapped.Value;

    internal KeycapView[] Row1Views => BuildRow(TopRowCodes);
    internal KeycapView[] Row2Views => BuildRow(HomeRowCodes);
    internal KeycapView[] Row3Views => BuildRow(BottomRowCodes);
    internal KeycapView[] ModifierRowViews => BuildRow(ModifierCodes);

    /// <summary>Returns <see langword="true"/> when <paramref name="keyCode"/> is present in <see cref="ActiveKeys"/> (case-insensitive).</summary>
    public bool IsKeyActive(string keyCode)
    {
        if (string.IsNullOrEmpty(keyCode)) return false;
        var active = ActiveKeys;
        if (active is null || active.Count == 0) return false;
        for (var i = 0; i < active.Count; i++)
        {
            if (string.Equals(active[i], keyCode, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Records a tap on <paramref name="keyCode"/> and invokes <see cref="OnKeyTap"/>.</summary>
    public void TapKey(string keyCode)
    {
        if (string.IsNullOrEmpty(keyCode)) return;
        _lastTapped.Value = keyCode;
        OnKeyTap?.Invoke(keyCode);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastTapped.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = ActiveKeys;
            _ = ShowModifiers;
            _ = _lastTapped.Value;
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
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var activeSummary = ActiveKeys is { Count: > 0 }
            ? string.Join("+", ActiveKeys)
            : (_lastTapped.Peek() ?? string.Empty);
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Keycap Keyboard",
            value: activeSummary,
            isEnabled: true);
    }

    private KeycapView[] BuildRow(string[] codes)
    {
        var arr = new KeycapView[codes.Length];
        for (var i = 0; i < codes.Length; i++)
        {
            var c = codes[i];
            arr[i] = new KeycapView(c, c, IsKeyActive(c), string.Equals(c, "Space", StringComparison.Ordinal));
        }
        return arr;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var vk = (VirtualKey)evt.KeyCode;
        var mapped = MapVirtualKey(vk);
        if (!string.IsNullOrEmpty(mapped))
        {
            TapKey(mapped);
            evt.PreventDefault();
        }
    }

    private static string MapVirtualKey(VirtualKey vk)
    {
        if (vk >= VirtualKey.A && vk <= VirtualKey.Z)
        {
            return new string((char)('A' + (vk - VirtualKey.A)), 1);
        }
        return vk switch
        {
            VirtualKey.Space => "Space",
            VirtualKey.Enter => "Enter",
            _ => string.Empty
        };
    }
}
