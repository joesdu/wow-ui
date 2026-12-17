using System.Windows.Input;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Visual variant of an <see cref="AntButton"/> aligned with Ant Design v5.</summary>
public enum AntButtonType : byte
{
    Default = 0,
    Primary = 1,
    Dashed = 2,
    Text = 3,
    Link = 4
}

/// <summary>Size preset of an <see cref="AntButton"/> aligned with Ant Design v5.</summary>
public enum AntButtonSize : byte
{
    Middle = 0,
    Small = 1,
    Large = 2
}

/// <summary>Corner geometry preset of an <see cref="AntButton"/> aligned with Ant Design v5.</summary>
public enum AntButtonShape : byte
{
    Default = 0,
    Circle = 1,
    Round = 2
}

/// <summary>Placement of <see cref="AntButton.Icon"/> relative to the button label.</summary>
public enum AntButtonIconPosition : byte
{
    Start = 0,
    End = 1
}

/// <summary>Semantic HTML button type metadata for <see cref="AntButton"/>.</summary>
public enum AntButtonHtmlType : byte
{
    Button = 0,
    Submit = 1,
    Reset = 2
}

/// <summary>
/// Ant Design v5 Button component (<c>AntButton.wowui</c> + <c>AntButton.wowui.cs</c>) supporting all types,
/// sizes, shapes, <see cref="Icon"/> / <see cref="IconPosition"/>, <see cref="Danger"/>, <see cref="Ghost"/>,
/// <see cref="Block"/>, <see cref="Disabled"/>, <see cref="Loading"/>, <see cref="OnClick"/>, MVVM <see cref="Command"/>,
/// keyboard activation (Enter/Space), and <see cref="AntWaveEffect"/> click ripple animation.
/// </summary>
public sealed partial class AntButton
{
    private string _text = string.Empty;
    private AntButtonType _type = AntButtonType.Default;
    private AntButtonSize _size = AntButtonSize.Middle;
    private AntButtonShape _shape = AntButtonShape.Default;
    private AntIconName _icon = AntIconName.None;
    private AntButtonIconPosition _iconPosition = AntButtonIconPosition.Start;
    private AntButtonHtmlType _htmlType = AntButtonHtmlType.Button;
    private bool _danger;
    private bool _ghost;
    private bool _block;
    private bool _disabled;
    private bool _loading;
    private bool _waveDisabled;
    private ICommand? _command;
    private object? _commandParameter;
    private NodeId _labelNode = NodeId.None;

    public AntWaveEffect Wave { get; } = new();
    public AnimationController? Animations { get; set; }
    public NodeId LabelNode => _labelNode;

    public string Text
    {
        get => _text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_text, next, StringComparison.Ordinal)) return;
            _text = next;
            SyncLabelText();
        }
    }

    public AntButtonType Type
    {
        get => _type;
        set { if (_type == value) return; _type = value; SyncVisualClasses(); }
    }

    public AntButtonSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncVisualClasses(); }
    }

    public AntButtonShape Shape
    {
        get => _shape;
        set { if (_shape == value) return; _shape = value; SyncVisualClasses(); }
    }

    /// <summary>Optional built-in Ant Design vector icon rendered beside the label.</summary>
    public AntIconName Icon
    {
        get => _icon;
        set => _icon = value;
    }

    /// <summary>Position of <see cref="Icon"/> (<c>Start</c> or <c>End</c>).</summary>
    public AntButtonIconPosition IconPosition
    {
        get => _iconPosition;
        set => _iconPosition = value;
    }

    /// <summary>Semantic button role (<c>Button</c>, <c>Submit</c>, or <c>Reset</c>).</summary>
    public AntButtonHtmlType HtmlType
    {
        get => _htmlType;
        set => _htmlType = value;
    }

    /// <summary>Optional link URL when rendered as a link button.</summary>
    public string? Href { get; set; }

    public bool Danger
    {
        get => _danger;
        set { if (_danger == value) return; _danger = value; SyncVisualClasses(); }
    }

    public bool Ghost
    {
        get => _ghost;
        set { if (_ghost == value) return; _ghost = value; SyncVisualClasses(); }
    }

    public bool Block
    {
        get => _block;
        set { if (_block == value) return; _block = value; SyncVisualClasses(); SyncLayout(); }
    }

    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncInteractionStates(); }
    }

    public bool Loading
    {
        get => _loading;
        set { if (_loading == value) return; _loading = value; SyncInteractionStates(); SyncLabelText(); }
    }

    public bool WaveDisabled
    {
        get => _waveDisabled;
        set
        {
            _waveDisabled = value;
            Wave.Disabled = value;
        }
    }

    public Action? OnClick { get; set; }
    public Action<RoutedEvent>? OnClickRouted { get; set; }

    public ICommand? Command
    {
        get => _command;
        set => _command = value;
    }

    public object? CommandParameter
    {
        get => _commandParameter;
        set => _commandParameter = value;
    }

    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in ButtonToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        var handle = cache.GetOrCreate(in theme, ButtonStyles.StyleKey, in token, componentTokenHash, ButtonStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
    }

    public bool TriggerWave(AnimationController? controller = null)
    {
        if (!IsMountedAlive || MountedArena is null) return false;
        if (_waveDisabled || _type is AntButtonType.Text or AntButtonType.Link) return false;

        var theme = CurrentTheme;
        var waveColor = _danger ? theme.Alias.ColorError : theme.Alias.ColorPrimary;
        return Wave.Trigger(
            MountedArena,
            RootNode,
            in theme,
            waveColor: waveColor,
            controller: controller ?? Animations,
            isDisabled: _disabled,
            isLoading: _loading);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var buttonNode = rootNode;
        var arena = ctx.Arena;
        if (_icon != AntIconName.None && _iconPosition == AntButtonIconPosition.Start)
        {
            ctx.MountChild(new AntIcon { Name = _icon, Size = 14f }, buttonNode, ref disposables);
        }

        if (DefaultSlot is not null)
        {
            _labelNode = NodeId.None;
            var childCtx = ctx.ForChildContainer();
            MountSlot(ref childCtx, buttonNode, ref disposables);
        }
        else
        {
            _labelNode = ctx.CreateText(buttonNode, FormatLabelText(), "ant-btn-label");
            StyleResolver.SetNodeScope(arena, _labelNode, ButtonStyles.StyleKey.ScopeId);
        }

        if (_icon != AntIconName.None && _iconPosition == AntButtonIconPosition.End)
        {
            ctx.MountChild(new AntIcon { Name = _icon, Size = 14f }, buttonNode, ref disposables);
        }

        ApplyVisualClasses(arena, buttonNode);
        ApplyInteractionStates(arena, buttonNode);
        ApplyLayout(arena, buttonNode);

        void HandleClick(RoutedEvent evt)
        {
            if (!arena.IsAlive(buttonNode)) return;
            var state = arena.GetState(buttonNode);
            if (_disabled || _loading || (state & (ElementStateFlags.Disabled | ElementStateFlags.Loading)) != 0)
            {
                evt.StopImmediatePropagation();
                return;
            }

            if (!_waveDisabled && _type is not (AntButtonType.Text or AntButtonType.Link))
            {
                var theme = CurrentTheme;
                var waveColor = _danger ? theme.Alias.ColorError : theme.Alias.ColorPrimary;
                _ = Wave.Trigger(arena, buttonNode, in theme, waveColor, Animations, _disabled, _loading);
            }

            OnClick?.Invoke();
            OnClickRouted?.Invoke(evt);
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (!arena.IsAlive(buttonNode)) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key is VirtualKey.Enter or VirtualKey.Space)
            {
                var state = arena.GetState(buttonNode);
                if (_disabled || _loading || (state & (ElementStateFlags.Disabled | ElementStateFlags.Loading)) != 0)
                    return;

                evt.PreventDefault();
                var clickEvt = new RoutedEvent(EventKind.Click, buttonNode);
                _ = arena.DispatchEvent(clickEvt);
            }
        }

        arena.AddEventListener(buttonNode, EventKind.Click, HandleClick);
        arena.AddEventListener(buttonNode, EventKind.KeyDown, HandleKeyDown);
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(buttonNode))
            {
                arena.RemoveEventListener(buttonNode, EventKind.Click, HandleClick);
                arena.RemoveEventListener(buttonNode, EventKind.KeyDown, HandleKeyDown);
            }
        }));

        if (_command is not null)
        {
            ReactiveSlotBindings.BindCommand(arena, buttonNode, ref disposables, _command, _commandParameter);
            if (_disabled) arena.SetStateFlag(buttonNode, ElementStateFlags.Disabled, true);
            if (_loading) arena.SetStateFlag(buttonNode, ElementStateFlags.Loading, true);
        }

        BindConfigThemeIfPresent(arena, buttonNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ButtonOverride ?? default;
        var token = ButtonToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, ButtonStyles.StyleKey, in token, patch.GetHash(), ButtonStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    protected override void OnUnmounting()
    {
        if (MountedArena is not null)
        {
            Wave.Cancel(MountedArena, Animations);
        }
        Wave.Detach();
        _labelNode = NodeId.None;
        base.OnUnmounting();
    }

    private string FormatLabelText() => _loading
        ? (string.IsNullOrEmpty(_text) ? "..." : $"... {_text}")
        : _text;

    private void SyncLabelText()
    {
        if (MountedArena is { } arena && !_labelNode.IsNone && arena.IsAlive(_labelNode))
        {
            arena.SetText(_labelNode, FormatLabelText());
        }
    }

    private void SyncVisualClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyVisualClasses(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
    }

    private void SyncInteractionStates()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyInteractionStates(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
    }

    private void SyncLayout()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyLayout(MountedArena, RootNode);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId node)
    {
        arena.ToggleClass(node, ButtonStyles.ClassDefault, _type == AntButtonType.Default);
        arena.ToggleClass(node, ButtonStyles.ClassPrimary, _type == AntButtonType.Primary);
        arena.ToggleClass(node, ButtonStyles.ClassDashed, _type == AntButtonType.Dashed);
        arena.ToggleClass(node, ButtonStyles.ClassText, _type == AntButtonType.Text);
        arena.ToggleClass(node, ButtonStyles.ClassLink, _type == AntButtonType.Link);

        arena.ToggleClass(node, ButtonStyles.ClassSm, _size == AntButtonSize.Small);
        arena.ToggleClass(node, ButtonStyles.ClassLg, _size == AntButtonSize.Large);

        arena.ToggleClass(node, ButtonStyles.ClassCircle, _shape == AntButtonShape.Circle);
        arena.ToggleClass(node, ButtonStyles.ClassRound, _shape == AntButtonShape.Round);

        arena.ToggleClass(node, ButtonStyles.ClassDanger, _danger);
        arena.ToggleClass(node, ButtonStyles.ClassGhost, _ghost);
        arena.ToggleClass(node, ButtonStyles.ClassBlock, _block);

        StyleResolver.SetDataAttribute(arena, node, "data-border-style", _type == AntButtonType.Dashed ? "dashed" : "solid");
    }

    private void ApplyInteractionStates(NodeArena arena, NodeId node)
    {
        arena.SetStateFlag(node, ElementStateFlags.Disabled, _disabled);
        arena.SetStateFlag(node, ElementStateFlags.Loading, _loading);
        arena.ToggleClass(node, ButtonStyles.ClassLoading, _loading);
    }

    private void ApplyLayout(NodeArena arena, NodeId node)
    {
        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.Width = _block ? LayoutLength.Percent(100f) : LayoutLength.Auto;
    }
}
