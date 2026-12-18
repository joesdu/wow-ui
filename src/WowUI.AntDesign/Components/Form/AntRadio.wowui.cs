using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Presentation style of <see cref="AntRadio"/> / <see cref="AntRadioGroup{TValue}"/>.</summary>
public enum AntRadioOptionType : byte
{
    /// <summary>Standard circular radio indicator with text label.</summary>
    Default = 0,
    /// <summary>Segmented button style radio.</summary>
    Button = 1
}

/// <summary>Checked fill style when <see cref="AntRadioOptionType.Button"/> is active.</summary>
public enum AntRadioButtonStyle : byte
{
    /// <summary>Highlighted border and primary text color.</summary>
    Outline = 0,
    /// <summary>Solid primary background with light text.</summary>
    Solid = 1
}

/// <summary>Typed option item for <see cref="AntRadioGroup{TValue}"/>.</summary>
public readonly record struct AntRadioOption<TValue>(TValue Value, string Label, bool Disabled = false);

/// <summary>Non-generic CSS-in-C# stylesheet factory for <see cref="AntRadio"/> and <see cref="AntRadioGroup{TValue}"/>.</summary>
public static class AntRadioStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntRadio");
    public static readonly ushort ClassWrapper = CssAtomRegistry.Intern("ant-radio-wrapper");
    public static readonly ushort ClassCircle = CssAtomRegistry.Intern("ant-radio-inner");
    public static readonly ushort ClassDot = CssAtomRegistry.Intern("ant-radio-dot");
    public static readonly ushort ClassLabel = CssAtomRegistry.Intern("ant-radio-label");
    public static readonly ushort ClassButton = CssAtomRegistry.Intern("ant-radio-button-wrapper");
    public static readonly ushort ClassButtonSolid = CssAtomRegistry.Intern("ant-radio-button-solid");
    public static readonly ushort ClassChecked = CssAtomRegistry.Intern("ant-radio-checked");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-radio-disabled");
    public static readonly ushort ClassGroup = CssAtomRegistry.Intern("ant-radio-group");

    private static readonly StyleSelector SelCircleCheckedDisabled = AntSelectorHelpers.Classes(ClassCircle, ClassChecked, ClassDisabled);
    private static readonly StyleSelector SelDotChecked = AntSelectorHelpers.Classes(ClassDot, ClassChecked);
    private static readonly StyleSelector SelDotCheckedDisabled = AntSelectorHelpers.Classes(ClassDot, ClassChecked, ClassDisabled);
    private static readonly StyleSelector SelButtonSolidChecked = AntSelectorHelpers.Classes(ClassButton, ClassButtonSolid, ClassChecked);
    private static readonly StyleSelector SelButtonCheckedDisabled = AntSelectorHelpers.Classes(ClassButton, ClassChecked, ClassDisabled);
    private static readonly StyleSelector SelButtonSolidCheckedDisabled = AntSelectorHelpers.Classes(ClassButton, ClassButtonSolid, ClassChecked, ClassDisabled);

    public static ResolvedStyleSheet Generate(in RadioToken token)
    {
        var t = token;
        var a = t.Alias;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassWrapper)
            .FlexRow()
            .AlignCenter()
            .Gap(t.WrapperMarginInlineEnd)
            .Color(a.ColorText)
            .FontSize(a.FontSize)
            .LineHeight(a.LineHeight);

        css.Rule(ClassWrapper, ClassDisabled)
            .Color(a.ColorTextDisabled);

        css.Rule(ClassCircle)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(t.RadioSize)
            .Height(t.RadioSize)
            .BorderRadius(t.RadioSize * 0.5f)
            .Background(t.RadioBg)
            .Border(a.LineWidth, t.BorderColor)
            .When(ElementStateFlags.Hover, r => r.BorderColor(t.CheckedBorderColor));

        css.Rule(ClassCircle, ClassChecked)
            .Background(t.CheckedBg)
            .BorderColor(t.CheckedBorderColor);

        css.Rule(ClassCircle, ClassDisabled)
            .Background(a.ColorBgContainerDisabled)
            .BorderColor(a.ColorBorder);

        css.Rule(SelCircleCheckedDisabled)
            .Background(a.ColorBgContainerDisabled)
            .BorderColor(a.ColorBorder);

        css.Rule(ClassDot)
            .Width(t.DotSize)
            .Height(t.DotSize)
            .BorderRadius(t.DotSize * 0.5f)
            .Background(t.RadioColor)
            .Opacity(0f);

        css.Rule(SelDotChecked)
            .Background(t.RadioColor)
            .Opacity(1f);

        css.Rule(SelDotCheckedDisabled)
            .Background(t.DotColorDisabled)
            .Opacity(1f);

        css.Rule(ClassLabel)
            .FontSize(a.FontSize)
            .LineHeight(a.LineHeight);

        // Button option type
        css.Rule(ClassButton)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(a.ControlHeight)
            .Padding(0f, t.ButtonPaddingInline)
            .Background(t.ButtonBg)
            .Border(a.LineWidth, t.BorderColor)
            .BorderRadius(a.BorderRadius)
            .Color(t.ButtonColor)
            .FontSize(a.FontSize)
            .When(ElementStateFlags.Hover, r => r.Color(a.ColorPrimaryHover));

        css.Rule(ClassButton, ClassChecked)
            .Background(t.ButtonCheckedBg)
            .BorderColor(t.CheckedBorderColor)
            .Color(a.ColorPrimary);

        css.Rule(SelButtonSolidChecked)
            .Background(t.ButtonSolidCheckedBg)
            .BorderColor(t.ButtonSolidCheckedBg)
            .Color(t.ButtonSolidCheckedColor)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.ButtonSolidCheckedHoverBg)
                .BorderColor(t.ButtonSolidCheckedHoverBg)
                .Color(t.ButtonSolidCheckedColor))
            .When(ElementStateFlags.Active, r => r
                .Background(t.ButtonSolidCheckedActiveBg)
                .BorderColor(t.ButtonSolidCheckedActiveBg)
                .Color(t.ButtonSolidCheckedColor));

        css.Rule(ClassButton, ClassDisabled)
            .Background(a.ColorBgContainerDisabled)
            .BorderColor(a.ColorBorder)
            .Color(a.ColorTextDisabled);

        css.Rule(SelButtonCheckedDisabled)
            .Background(a.ColorBgContainerDisabled)
            .BorderColor(a.ColorBorder)
            .Color(a.ColorTextDisabled);

        css.Rule(SelButtonSolidCheckedDisabled)
            .Background(a.ColorBgContainerDisabled)
            .BorderColor(a.ColorBorder)
            .Color(a.ColorTextDisabled);

        css.Rule(ClassGroup)
            .FlexRow()
            .AlignCenter()
            .Gap(t.WrapperMarginInlineEnd);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Radio button supporting both standard circular (<see cref="AntRadioOptionType.Default"/>)
/// and segmented button (<see cref="AntRadioOptionType.Button"/>) presentations.
/// </summary>
public sealed partial class AntRadio
{
    private bool _checked;
    private bool _disabled;
    private string _label = string.Empty;
    private AntRadioOptionType _optionType = AntRadioOptionType.Default;
    private AntRadioButtonStyle _buttonStyle = AntRadioButtonStyle.Outline;

    private NodeId _circleNode = NodeId.None;
    private NodeId _dotNode = NodeId.None;
    private NodeId _labelNode = NodeId.None;

    /// <summary>Wave ripple effect triggered when selected.</summary>
    public AntWaveEffect Wave { get; } = new();

    /// <summary>Optional explicit <see cref="AnimationController"/> driving <see cref="Wave"/>.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Selected state.</summary>
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; SyncVisuals(); }
    }

    /// <summary>Disables interaction when <see langword="true"/>.</summary>
    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncVisuals(); }
    }

    /// <summary>Text label.</summary>
    public string Label
    {
        get => _label;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_label, next, StringComparison.Ordinal)) return;
            _label = next;
            if (MountedArena is { } arena && !_labelNode.IsNone && arena.IsAlive(_labelNode))
            {
                arena.SetText(_labelNode, _label);
            }
        }
    }

    /// <summary>Standard radio circle or segmented button presentation.</summary>
    public AntRadioOptionType OptionType
    {
        get => _optionType;
        set { if (_optionType == value) return; _optionType = value; SyncVisuals(); }
    }

    /// <summary>Outline or solid fill when <see cref="OptionType"/> is <see cref="AntRadioOptionType.Button"/>.</summary>
    public AntRadioButtonStyle ButtonStyle
    {
        get => _buttonStyle;
        set { if (_buttonStyle == value) return; _buttonStyle = value; SyncVisuals(); }
    }

    /// <summary>Outer radio circle node (hidden in <see cref="AntRadioOptionType.Button"/> mode).</summary>
    public NodeId CircleNode => _circleNode;

    /// <summary>Inner radio dot node.</summary>
    public NodeId DotNode => _dotNode;

    /// <summary>Label text node.</summary>
    public NodeId LabelNode => _labelNode;

    /// <summary>Callback invoked when selected.</summary>
    public Action<bool>? CheckedChanged { get; set; }

    /// <summary>Internal/group selection notification fired on user activation.</summary>
    public Action? OnSelect { get; set; }

    /// <summary>Selects this radio when enabled and not already checked.</summary>
    public bool Select()
    {
        if (_disabled) return false;
        if (!_checked)
        {
            _checked = true;
            SyncVisuals();

            if (IsMountedAlive && MountedArena is not null)
            {
                var waveTarget = _optionType == AntRadioOptionType.Button ? RootNode : _circleNode;
                if (!waveTarget.IsNone && MountedArena.IsAlive(waveTarget))
                {
                    var theme = CurrentTheme;
                    _ = Wave.Trigger(MountedArena, waveTarget, in theme, theme.Alias.ColorPrimary, Animations, _disabled);
                }
            }

            CheckedChanged?.Invoke(true);
        }

        OnSelect?.Invoke();
        return true;
    }

    /// <summary>Applies an explicit <see cref="RadioToken"/> (e.g. from <see cref="RadioTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in RadioToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        var handle = cache.GetOrCreate(in theme, AntRadioStyles.StyleKey, in token, componentTokenHash, AntRadioStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var wrapper = rootNode;
        var arena = ctx.Arena;
        _circleNode = ctx.CreateElement(ElementTag.Div, "ant-radio-inner");
        StyleResolver.SetNodeScope(arena, _circleNode, AntRadioStyles.StyleKey.ScopeId);
        arena.ToggleClass(_circleNode, AntRadioStyles.ClassCircle, true);
        arena.AppendChild(wrapper, _circleNode);

        _dotNode = ctx.CreateElement(ElementTag.Div, "ant-radio-dot");
        StyleResolver.SetNodeScope(arena, _dotNode, AntRadioStyles.StyleKey.ScopeId);
        arena.ToggleClass(_dotNode, AntRadioStyles.ClassDot, true);
        arena.AppendChild(_circleNode, _dotNode);

        _labelNode = ctx.CreateText(wrapper, _label, "ant-radio-label");
        StyleResolver.SetNodeScope(arena, _labelNode, AntRadioStyles.StyleKey.ScopeId);
        arena.ToggleClass(_labelNode, AntRadioStyles.ClassLabel, true);

        ApplyVisuals(arena, wrapper);

        void HandleClick(RoutedEvent evt)
        {
            if (_disabled) return;
            evt.StopPropagation();
            _ = Select();
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (_disabled) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key is VirtualKey.Space or VirtualKey.Enter)
            {
                evt.PreventDefault();
                _ = Select();
            }
        }

        arena.AddEventListener(wrapper, EventKind.Click, HandleClick);
        arena.AddEventListener(wrapper, EventKind.KeyDown, HandleKeyDown);
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(wrapper))
            {
                arena.RemoveEventListener(wrapper, EventKind.Click, HandleClick);
                arena.RemoveEventListener(wrapper, EventKind.KeyDown, HandleKeyDown);
            }
        }));

        BindConfigThemeIfPresent(arena, wrapper, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Radio ?? default;
        var token = RadioToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntRadioStyles.StyleKey, in token, patch.GetHash(), AntRadioStyles.Generate);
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
        _circleNode = NodeId.None;
        _dotNode = NodeId.None;
        _labelNode = NodeId.None;
        base.OnUnmounting();
    }

    private void SyncVisuals()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyVisuals(MountedArena, RootNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void ApplyVisuals(NodeArena arena, NodeId wrapper)
    {
        var isButton = _optionType == AntRadioOptionType.Button;
        arena.SetTabIndex(wrapper, _disabled ? null : 0);
        arena.SetStateFlag(wrapper, ElementStateFlags.Checked, _checked);
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, _disabled);

        arena.ToggleClass(wrapper, AntRadioStyles.ClassWrapper, !isButton);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassButton, isButton);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassButtonSolid, isButton && _buttonStyle == AntRadioButtonStyle.Solid);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassChecked, _checked);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassDisabled, _disabled);

        ApplyRootSemantics(
            arena,
            wrapper,
            role: SemanticsRole.RadioButton,
            name: _label,
            isEnabled: !_disabled,
            isFocusable: !_disabled,
            isChecked: _checked);

        if (!_circleNode.IsNone && arena.IsAlive(_circleNode))
        {
            arena.ToggleClass(_circleNode, AntRadioStyles.ClassChecked, _checked);
            arena.ToggleClass(_circleNode, AntRadioStyles.ClassDisabled, _disabled);
            if (isButton)
            {
                StyleResolver.SetInlineStyle(arena, _circleNode, new StyleDeclaration
                {
                    Width = 0f,
                    Height = 0f,
                    Border = EdgeInsets.Zero,
                    Opacity = 0f
                });
            }
            else
            {
                StyleResolver.ClearInlineStyle(arena, _circleNode);
            }
        }

        if (!_dotNode.IsNone && arena.IsAlive(_dotNode))
        {
            arena.ToggleClass(_dotNode, AntRadioStyles.ClassChecked, _checked);
            arena.ToggleClass(_dotNode, AntRadioStyles.ClassDisabled, _disabled);
        }
    }
}

/// <summary>
/// Ant Design v5 typed Radio Group enforcing mutually exclusive selection across <see cref="Options"/>,
/// supporting <see cref="AntRadioOptionType.Default"/> and <see cref="AntRadioOptionType.Button"/>,
/// <see cref="Disabled"/>, and Left/Right/Up/Down arrow-key navigation.
/// </summary>
public sealed partial class AntRadioGroup<TValue>
{
    private readonly List<AntRadio> _radios = new();
    private IReadOnlyList<AntRadioOption<TValue>> _options = Array.Empty<AntRadioOption<TValue>>();
    private TValue? _value;
    private bool _hasValue;
    private bool _disabled;
    private AntRadioOptionType _optionType = AntRadioOptionType.Default;
    private AntRadioButtonStyle _buttonStyle = AntRadioButtonStyle.Outline;
    private IEqualityComparer<TValue> _comparer = EqualityComparer<TValue>.Default;

    /// <summary>Selectable options in this radio group.</summary>
    public IReadOnlyList<AntRadioOption<TValue>> Options
    {
        get => _options;
        set => _options = value ?? Array.Empty<AntRadioOption<TValue>>();
    }

    /// <summary>Currently selected value (mutually exclusive across all options).</summary>
    public TValue? Value
    {
        get => _value;
        set
        {
            _value = value;
            _hasValue = value is not null || default(TValue) is not null;
            SyncSelectionToRadios();
        }
    }

    /// <summary>True when a selection has been explicitly assigned.</summary>
    public bool HasValue => _hasValue;

    /// <summary>Disables every radio in this group.</summary>
    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncSelectionToRadios(); }
    }

    /// <summary>Standard circular radios or segmented button style.</summary>
    public AntRadioOptionType OptionType
    {
        get => _optionType;
        set { if (_optionType == value) return; _optionType = value; SyncSelectionToRadios(); SyncLayout(); }
    }

    /// <summary>Outline or solid fill when <see cref="OptionType"/> is <see cref="AntRadioOptionType.Button"/>.</summary>
    public AntRadioButtonStyle ButtonStyle
    {
        get => _buttonStyle;
        set { if (_buttonStyle == value) return; _buttonStyle = value; SyncSelectionToRadios(); }
    }

    /// <summary>Value equality comparer used to match <see cref="Value"/> against <see cref="Options"/>.</summary>
    public IEqualityComparer<TValue> Comparer
    {
        get => _comparer;
        set => _comparer = value ?? EqualityComparer<TValue>.Default;
    }

    /// <summary>Optional <see cref="FocusManager"/> updated during arrow-key navigation.</summary>
    public FocusManager? FocusManager { get; set; }

    /// <summary>Mounted child <see cref="AntRadio"/> instances.</summary>
    public IReadOnlyList<AntRadio> Radios => _radios;

    /// <summary>Callback invoked when the selected value changes through user click or keyboard navigation.</summary>
    public Action<TValue>? ValueChanged { get; set; }

    /// <summary>Moves selection forward (<paramref name="delta"/> &gt; 0) or backward (<paramref name="delta"/> &lt; 0), skipping disabled options.</summary>
    public bool MoveSelection(int delta)
    {
        if (_disabled || _options.Count == 0) return false;

        var currentIndex = FindSelectedIndex();
        var count = _options.Count;
        var start = currentIndex < 0 ? (delta > 0 ? -1 : count) : currentIndex;

        for (var step = 1; step <= count; step++)
        {
            var idx = ((start + delta * step) % count + count) % count;
            if (!_options[idx].Disabled)
            {
                SelectIndex(idx, moveFocus: true);
                return true;
            }
        }

        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var groupNode = rootNode;
        var arena = ctx.Arena;
        ApplyLayout(arena, groupNode);
        ApplyRootSemantics(arena, groupNode, role: SemanticsRole.Group, name: "Radio Group", isEnabled: !_disabled);

        _radios.Clear();
        var childCtx = ctx.ForChildContainer();
        for (var i = 0; i < _options.Count; i++)
        {
            var opt = _options[i];
            var isChecked = _hasValue && _comparer.Equals(_value!, opt.Value);
            var radio = new AntRadio
            {
                Label = opt.Label,
                Checked = isChecked,
                Disabled = _disabled || opt.Disabled,
                OptionType = _optionType,
                ButtonStyle = _buttonStyle
            };
            var capturedIndex = i;
            radio.OnSelect = () => SelectIndex(capturedIndex, moveFocus: false);
            childCtx.MountChild(radio, groupNode, ref disposables);
            _radios.Add(radio);
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (_disabled) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key is VirtualKey.Right or VirtualKey.Down)
            {
                evt.PreventDefault();
                _ = MoveSelection(+1);
            }
            else if (key is VirtualKey.Left or VirtualKey.Up)
            {
                evt.PreventDefault();
                _ = MoveSelection(-1);
            }
        }

        arena.AddEventListener(groupNode, EventKind.KeyDown, HandleKeyDown);
        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(groupNode))
            {
                arena.RemoveEventListener(groupNode, EventKind.KeyDown, HandleKeyDown);
            }
        }));

        BindConfigThemeIfPresent(arena, groupNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Radio ?? default;
        var token = RadioToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntRadioStyles.StyleKey, in token, patch.GetHash(), AntRadioStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        for (var i = 0; i < _radios.Count; i++)
        {
            var radio = _radios[i];
            if (!radio.RootNode.IsNone && arena.IsAlive(radio.RootNode))
            {
                ((IAntdCascadeThemedComponent)radio).RegisterThemeCascade(arena, in theme, cache, config);
            }
        }
    }

    protected override void OnUnmounting()
    {
        _radios.Clear();
        base.OnUnmounting();
    }

    private int FindSelectedIndex()
    {
        if (!_hasValue) return -1;
        for (var i = 0; i < _options.Count; i++)
        {
            if (_comparer.Equals(_value!, _options[i].Value))
            {
                return i;
            }
        }
        return -1;
    }

    private void SelectIndex(int index, bool moveFocus)
    {
        if (index < 0 || index >= _options.Count) return;
        var opt = _options[index];
        if (_disabled || opt.Disabled) return;

        var changed = !_hasValue || !_comparer.Equals(_value!, opt.Value);
        _value = opt.Value;
        _hasValue = true;
        SyncSelectionToRadios();

        if (moveFocus && FocusManager is not null && index < _radios.Count && !_radios[index].RootNode.IsNone)
        {
            _ = FocusManager.Focus(_radios[index].RootNode, FocusOrigin.Keyboard);
        }

        if (changed)
        {
            ValueChanged?.Invoke(opt.Value);
        }
    }

    private void SyncSelectionToRadios()
    {
        for (var i = 0; i < _radios.Count && i < _options.Count; i++)
        {
            var opt = _options[i];
            var radio = _radios[i];
            radio.OptionType = _optionType;
            radio.ButtonStyle = _buttonStyle;
            radio.Disabled = _disabled || opt.Disabled;
            radio.Checked = _hasValue && _comparer.Equals(_value!, opt.Value);
        }
    }

    private void SyncLayout()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyLayout(MountedArena, RootNode);
    }

    private void ApplyLayout(NodeArena arena, NodeId node)
    {
        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, node);
        ext.HasFlexDirection = true;
        ext.FlexDirection = FlexDirection.Row;
        ext.FlexWrap = FlexWrap.Wrap;
        ext.SetGap(_optionType == AntRadioOptionType.Button ? 4f : 8f);
    }
}
