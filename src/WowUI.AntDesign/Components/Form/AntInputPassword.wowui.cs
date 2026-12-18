using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.Password (<c>AntInputPassword.wowui</c> + <c>AntInputPassword.wowui.cs</c>).</summary>
public partial class AntInputPassword
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);
    private readonly ScopedState<bool> _visible = new(false);
    private readonly ScopedState<bool> _focused = new(false);
    private NodeId _inputNode = NodeId.None;

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the inner password input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(PasswordValue) && !string.IsNullOrEmpty(Placeholder);

    public string PasswordValue
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled) return;
            var next = value ?? string.Empty;
            if (Value is null) _uncontrolled.Value = next;
            OnChange?.Invoke(next);
        }
    }

    public bool IsVisible => _visible.Value;

    public string DisplayValue
    {
        get
        {
            var raw = PasswordValue;
            if (raw.Length == 0) return Placeholder ?? string.Empty;
            return _visible.Value ? raw : new string('•', raw.Length);
        }
    }

    public void ToggleVisibility()
    {
        if (!VisibilityToggle || Disabled) return;
        var next = !_visible.Peek();
        _visible.Value = next;
        OnVisibleChange?.Invoke(next);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
        _visible.Attach(ref disposables);
        _focused.Attach(ref disposables);
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            TextInputStateTable.For(arena).SetPlaceholderState(arena, _inputNode, IsShowingPlaceholder, bumpActivity: true);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Backspace)
        {
            var cur = PasswordValue;
            if (cur.Length > 0) PasswordValue = cur[..^1];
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
                var display = DisplayValue;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    TextInputStateTable.For(arena).SetPlaceholderState(arena, inputNode, showingPlaceholder, bumpActivity: true);
                }
            }, scheduler));

            void HandleTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                PasswordValue += evt.Text;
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
