using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design keyboard shortcut capture box (<c>ArcShortcutRecorder.wowui</c> + <c>ArcShortcutRecorder.wowui.cs</c>)
/// listening to <see cref="EventKind.KeyDown"/> modifiers + key combinations and rendering tactile keycap badges.
/// </summary>
public partial class ArcShortcutRecorder : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly record struct KeyCapItem(string Key, string Label);

    private NodeId _boxNode = NodeId.None;

    /// <summary>Focusable container node listening for keyboard shortcut capture events.</summary>
    public NodeId BoxNode => _boxNode;

    /// <summary>Parsed <see cref="KeyGesture"/> matching <see cref="Shortcut"/>, or <see langword="null"/> when empty/unparsed.</summary>
    public KeyGesture? CapturedGesture => KeyGesture.TryParse(Shortcut, out var g) ? g : null;

    /// <summary>True when the clear button is visible.</summary>
    public bool IsClearVisible => Clearable && !Disabled && !Recording && !string.IsNullOrEmpty(Shortcut);

    private float EffectiveIconSize => ArcTextEditHelper.IconSizeForControl(Size);

    private IReadOnlyList<KeyCapItem> KeyCaps
    {
        get
        {
            var raw = Shortcut;
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<KeyCapItem>();
            var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) return Array.Empty<KeyCapItem>();
            var items = new KeyCapItem[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                items[i] = new KeyCapItem(string.Create(CultureInfo.InvariantCulture, $"{i}:{parts[i]}"), parts[i]);
            }
            return items;
        }
    }

    /// <summary>Enters keyboard shortcut recording mode.</summary>
    public void StartRecording()
    {
        if (Disabled || Recording) return;
        Recording = true;
        OnRecordingChange?.Invoke(true);
    }

    /// <summary>Exits keyboard shortcut recording mode.</summary>
    public void StopRecording()
    {
        if (!Recording) return;
        Recording = false;
        OnRecordingChange?.Invoke(false);
    }

    /// <summary>Toggles keyboard shortcut recording mode.</summary>
    public void ToggleRecording()
    {
        if (Recording) StopRecording();
        else StartRecording();
    }

    /// <summary>Clears the recorded shortcut if <see cref="Clearable"/> is true.</summary>
    public void Clear()
    {
        if (Disabled || !Clearable) return;
        if (Recording)
        {
            Recording = false;
            OnRecordingChange?.Invoke(false);
        }
        if (string.IsNullOrEmpty(Shortcut)) return;
        Shortcut = string.Empty;
        OnChange?.Invoke(string.Empty);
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
            _ = Shortcut;
            _ = Recording;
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
            role: SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Keyboard shortcut"),
            value: Recording ? "Recording" : (Shortcut ?? string.Empty),
            isEnabled: !Disabled,
            isFocusable: !Disabled);
    }

    private void HandleClick()
    {
        if (Disabled) return;
        ToggleRecording();
    }

    private void HandleBlur()
    {
        StopRecording();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;

        if (!Recording)
        {
            if (key == VirtualKey.Enter || key == VirtualKey.Space)
            {
                evt.PreventDefault();
                StartRecording();
            }
            return;
        }

        evt.PreventDefault();
        if (key == VirtualKey.Escape && evt.Modifiers == KeyModifiers.None)
        {
            StopRecording();
            return;
        }

        if ((key == VirtualKey.Backspace || key == VirtualKey.Delete) && evt.Modifiers == KeyModifiers.None && Clearable)
        {
            Clear();
            return;
        }

        if (key == VirtualKey.None)
        {
            return;
        }

        var formatted = ArcTextEditHelper.FormatShortcut(key, evt.Modifiers);
        if (string.IsNullOrEmpty(formatted)) return;

        Shortcut = formatted;
        Recording = false;
        OnRecordingChange?.Invoke(false);
        OnChange?.Invoke(formatted);
    }

    private void HandleClearClick(RoutedEvent evt)
    {
        evt.StopPropagation();
        Clear();
    }
}
