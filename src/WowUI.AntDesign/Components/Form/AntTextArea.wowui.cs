using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.TextArea (<c>AntTextArea.wowui</c> + <c>AntTextArea.wowui.cs</c>).</summary>
public partial class AntTextArea
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private NodeId _inputNode = NodeId.None;

    public string TextValue
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled || ReadOnly) return;
            var next = value ?? string.Empty;
            if (MaxLength.HasValue && MaxLength.Value >= 0 && next.Length > MaxLength.Value)
            {
                next = next[..MaxLength.Value];
            }
            if (string.Equals(TextValue, next, StringComparison.Ordinal)) return;
            if (Value is null) _uncontrolled.Value = next;
            OnChange?.Invoke(next);
        }
    }

    private float EffectiveHeight => Math.Max(1, Rows) * 22f + 12f;

    public string CountLabel => MaxLength.HasValue
        ? $"{TextValue.Length} / {MaxLength.Value}"
        : TextValue.Length.ToString(CultureInfo.InvariantCulture);

    public void Clear() => TextValue = string.Empty;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled || ReadOnly) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Backspace)
        {
            var cur = TextValue;
            if (cur.Length > 0) TextValue = cur[..^1];
            evt.PreventDefault();
        }
        else if (key == VirtualKey.Enter)
        {
            TextValue += "\n";
            evt.PreventDefault();
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_inputNode.IsNone)
        {
            var inputNode = _inputNode;
            var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
            disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
            {
                var display = string.IsNullOrEmpty(TextValue) ? (Placeholder ?? string.Empty) : TextValue;
                if (arena.IsAlive(inputNode)) arena.SetText(inputNode, display);
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
                TextValue += evt.Text;
                evt.PreventDefault();
            }
            arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(inputNode)) arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
            }));
        }
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
