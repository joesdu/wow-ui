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
    /// <summary>Default bordered button.</summary>
    Default = 0,
    /// <summary>Solid brand-primary button.</summary>
    Primary = 1,
    /// <summary>Dashed-border secondary button.</summary>
    Dashed = 2,
    /// <summary>Borderless text button with hover fill.</summary>
    Text = 3,
    /// <summary>Borderless hyperlink-colored button.</summary>
    Link = 4
}

/// <summary>Size preset of an <see cref="AntButton"/> aligned with Ant Design v5.</summary>
public enum AntButtonSize : byte
{
    /// <summary>Standard control height (<c>ControlHeight</c> = 32px default / 28px compact).</summary>
    Middle = 0,
    /// <summary>Small control height (<c>ControlHeightSM</c> = 24px default / 20px compact).</summary>
    Small = 1,
    /// <summary>Large control height (<c>ControlHeightLG</c> = 40px default / 36px compact).</summary>
    Large = 2
}

/// <summary>Corner geometry preset of an <see cref="AntButton"/> aligned with Ant Design v5.</summary>
public enum AntButtonShape : byte
{
    /// <summary>Standard rounded rectangle (<c>BorderRadius</c>).</summary>
    Default = 0,
    /// <summary>Circular icon/single-char button (<c>Width == Height</c>, 50% radius).</summary>
    Circle = 1,
    /// <summary>Pill-shaped button (50% height radius).</summary>
    Round = 2
}

/// <summary>
/// Ant Design v5 Button component supporting all types (<see cref="AntButtonType"/>), sizes (<see cref="AntButtonSize"/>),
/// shapes (<see cref="AntButtonShape"/>), <see cref="Danger"/>, <see cref="Ghost"/>, <see cref="Block"/>,
/// <see cref="Disabled"/>, <see cref="Loading"/>, <see cref="OnClick"/>, MVVM <see cref="Command"/>,
/// keyboard activation (Enter/Space), and <see cref="AntWaveEffect"/> click ripple animation.
/// </summary>
public sealed class AntButton : AntComponentBase
{
    private string _text = string.Empty;
    private AntButtonType _type = AntButtonType.Default;
    private AntButtonSize _size = AntButtonSize.Middle;
    private AntButtonShape _shape = AntButtonShape.Default;
    private bool _danger;
    private bool _ghost;
    private bool _block;
    private bool _disabled;
    private bool _loading;
    private bool _waveDisabled;
    private ICommand? _command;
    private object? _commandParameter;
    private NodeId _labelNode = NodeId.None;

    /// <summary>Click ripple wave effect attached to this button.</summary>
    public AntWaveEffect Wave { get; } = new();

    /// <summary>Optional explicit <see cref="AnimationController"/> driving <see cref="Wave"/> (defaults to arena-attached controller).</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Retained label text node created when no <see cref="WowComponent.DefaultSlot"/> is supplied.</summary>
    public NodeId LabelNode => _labelNode;

    /// <summary>Button text label (ignored when <see cref="WowComponent.DefaultSlot"/> is supplied).</summary>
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

    /// <summary>Visual variant (<c>Default</c>, <c>Primary</c>, <c>Dashed</c>, <c>Text</c>, <c>Link</c>).</summary>
    public AntButtonType Type
    {
        get => _type;
        set { if (_type == value) return; _type = value; SyncVisualClasses(); }
    }

    /// <summary>Size preset (<c>Small</c>, <c>Middle</c>, <c>Large</c>).</summary>
    public AntButtonSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncVisualClasses(); }
    }

    /// <summary>Corner shape (<c>Default</c>, <c>Circle</c>, <c>Round</c>).</summary>
    public AntButtonShape Shape
    {
        get => _shape;
        set { if (_shape == value) return; _shape = value; SyncVisualClasses(); }
    }

    /// <summary>Applies destructive/error semantic styling when <see langword="true"/>.</summary>
    public bool Danger
    {
        get => _danger;
        set { if (_danger == value) return; _danger = value; SyncVisualClasses(); }
    }

    /// <summary>Makes the button background transparent and inverts text/border colors for dark or colored surfaces.</summary>
    public bool Ghost
    {
        get => _ghost;
        set { if (_ghost == value) return; _ghost = value; SyncVisualClasses(); }
    }

    /// <summary>Expands the button width to 100% of its containing block via <see cref="LayoutStyleTable"/>.</summary>
    public bool Block
    {
        get => _block;
        set { if (_block == value) return; _block = value; SyncVisualClasses(); SyncLayout(); }
    }

    /// <summary>Disables interaction, applies disabled tokens, and suppresses <see cref="Wave"/>.</summary>
    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncInteractionStates(); }
    }

    /// <summary>Marks the button as loading (dims opacity, blocks clicks, suppresses <see cref="Wave"/>).</summary>
    public bool Loading
    {
        get => _loading;
        set { if (_loading == value) return; _loading = value; SyncInteractionStates(); SyncLabelText(); }
    }

    /// <summary>Suppresses the click wave animation for this button when <see langword="true"/>.</summary>
    public bool WaveDisabled
    {
        get => _waveDisabled;
        set
        {
            _waveDisabled = value;
            Wave.Disabled = value;
        }
    }

    /// <summary>Parameterless click callback invoked when activated while enabled and not loading.</summary>
    public Action? OnClick { get; set; }

    /// <summary>Routed click callback receiving the underlying <see cref="RoutedEvent"/>.</summary>
    public Action<RoutedEvent>? OnClickRouted { get; set; }

    /// <summary>Optional MVVM <see cref="ICommand"/> (supports <c>CommunityToolkit.Mvvm</c> async commands and <c>CanExecute</c>).</summary>
    public ICommand? Command
    {
        get => _command;
        set => _command = value;
    }

    /// <summary>Optional parameter passed to <see cref="Command"/>.</summary>
    public object? CommandParameter
    {
        get => _commandParameter;
        set => _commandParameter = value;
    }

    /// <summary>Applies an explicit <see cref="ButtonToken"/> (e.g. from <see cref="ButtonTokenPatch"/>) to this button.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in ButtonToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode))
        {
            return;
        }

        RecordTheme(in theme);
        var handle = cache.GetOrCreate(in theme, ButtonStyles.StyleKey, in token, componentTokenHash, ButtonStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
    }

    /// <summary>Triggers the button's AntD wave ripple programmatically (respecting Motion, Disabled, Loading, and Text/Link rules).</summary>
    public bool TriggerWave(AnimationController? controller = null)
    {
        if (!IsMountedAlive || MountedArena is null)
        {
            return false;
        }

        if (_waveDisabled || _type is AntButtonType.Text or AntButtonType.Link)
        {
            return false;
        }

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

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var buttonNode = ctx.CreateElement(ElementTag.Button, "ant-btn");
        StyleResolver.SetNodeScope(arena, buttonNode, ButtonStyles.StyleKey.ScopeId);
        arena.ToggleClass(buttonNode, ButtonStyles.ClassBtn, true);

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

        ApplyVisualClasses(arena, buttonNode);
        ApplyInteractionStates(arena, buttonNode);
        ApplyLayout(arena, buttonNode);

        void HandleClick(RoutedEvent evt)
        {
            if (!arena.IsAlive(buttonNode))
            {
                return;
            }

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
            if (!arena.IsAlive(buttonNode))
            {
                return;
            }

            var key = (VirtualKey)evt.KeyCode;
            if (key is VirtualKey.Enter or VirtualKey.Space)
            {
                var state = arena.GetState(buttonNode);
                if (_disabled || _loading || (state & (ElementStateFlags.Disabled | ElementStateFlags.Loading)) != 0)
                {
                    return;
                }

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
        return buttonNode;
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
