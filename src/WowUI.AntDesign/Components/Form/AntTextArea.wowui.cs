using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.TextArea (<c>AntTextArea.wowui</c> + <c>AntTextArea.wowui.cs</c>).</summary>
public partial class AntTextArea
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _focused = new(false);
    private NodeId _inputNode = NodeId.None;

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the inner textarea input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(TextValue) && !string.IsNullOrEmpty(Placeholder);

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
        _focused.Attach(ref disposables);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            TextInputStateTable.For(arena).SetPlaceholderState(arena, _inputNode, IsShowingPlaceholder, ReadOnly, bumpActivity: true);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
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
                var showingPlaceholder = IsShowingPlaceholder;
                var display = string.IsNullOrEmpty(TextValue) ? (Placeholder ?? string.Empty) : TextValue;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    TextInputStateTable.For(arena).SetPlaceholderState(arena, inputNode, showingPlaceholder, ReadOnly, bumpActivity: true);
                }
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
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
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
