using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Option descriptor for <see cref="AntCheckboxGroup"/>.</summary>
public readonly record struct AntCheckboxOption(string Value, string Label, bool Disabled = false);

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntCheckbox"/> and <see cref="AntCheckboxGroup"/>.</summary>
public static class AntCheckboxStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntCheckbox");
    public static readonly ushort ClassWrapper = CssAtomRegistry.Intern("ant-checkbox-wrapper");
    public static readonly ushort ClassBox = CssAtomRegistry.Intern("ant-checkbox-inner");
    public static readonly ushort ClassIndicator = CssAtomRegistry.Intern("ant-checkbox-indicator");
    public static readonly ushort ClassLabel = CssAtomRegistry.Intern("ant-checkbox-label");
    public static readonly ushort ClassChecked = CssAtomRegistry.Intern("ant-checkbox-checked");
    public static readonly ushort ClassIndeterminate = CssAtomRegistry.Intern("ant-checkbox-indeterminate");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-checkbox-disabled");
    public static readonly ushort ClassGroup = CssAtomRegistry.Intern("ant-checkbox-group");

    private static readonly StyleSelector SelBoxCheckedDisabled = AntSelectorHelpers.Classes(ClassBox, ClassChecked, ClassDisabled);
    private static readonly StyleSelector SelBoxIndetDisabled = AntSelectorHelpers.Classes(ClassBox, ClassIndeterminate, ClassDisabled);

    public static ResolvedStyleSheet Generate(in CheckboxToken token)
    {
        var t = token;
        var a = t.Alias;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassWrapper)
            .FlexRow()
            .AlignCenter()
            .Gap(t.LabelPaddingInline)
            .Color(a.ColorText)
            .FontSize(a.FontSize)
            .LineHeight(a.LineHeight)
            .When(ElementStateFlags.Disabled, r => r.Color(t.DisabledColor));

        css.Rule(ClassWrapper, ClassDisabled)
            .Color(t.DisabledColor);

        css.Rule(ClassBox)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(t.CheckboxSize)
            .Height(t.CheckboxSize)
            .BorderRadius(t.BorderRadius)
            .Background(t.UncheckedBg)
            .Border(t.LineWidth, t.BorderColor)
            .Color(t.CheckmarkColor)
            .When(ElementStateFlags.Hover, r => r.BorderColor(t.HoverBorderColor));

        css.Rule(ClassBox, ClassChecked)
            .Background(t.CheckedBg)
            .BorderColor(t.CheckedBg)
            .Color(t.CheckmarkColor)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.CheckedHoverBg)
                .BorderColor(t.CheckedHoverBg));

        css.Rule(ClassBox, ClassIndeterminate)
            .Background(t.UncheckedBg)
            .BorderColor(t.BorderColor)
            .Color(t.CheckedBg);

        css.Rule(ClassBox, ClassDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.DisabledBorderColor)
            .Color(t.DisabledColor);

        css.Rule(SelBoxCheckedDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.DisabledBorderColor)
            .Color(t.DisabledColor);

        css.Rule(SelBoxIndetDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.DisabledBorderColor)
            .Color(t.DisabledColor);

        css.Rule(ClassIndicator)
            .FontSize(MathF.Max(10f, t.CheckboxSize - 4f))
            .FontWeight(700);

        css.Rule(ClassLabel)
            .FontSize(a.FontSize)
            .LineHeight(a.LineHeight);

        css.Rule(ClassGroup)
            .FlexRow()
            .AlignCenter()
            .Gap(t.LabelPaddingInline);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Checkbox supporting <see cref="Checked"/>, <see cref="Indeterminate"/>,
/// <see cref="Disabled"/>, <see cref="Label"/>, keyboard Space toggling, <see cref="AntWaveEffect"/>,
/// and <see cref="CheckedChanged"/> notifications.
/// </summary>
public sealed partial class AntCheckbox
{
    private bool _checked;
    private bool _indeterminate;
    private bool _disabled;
    private string _label = string.Empty;

    private NodeId _boxNode = NodeId.None;
    private NodeId _indicatorNode = NodeId.None;
    private NodeId _labelNode = NodeId.None;

    /// <summary>Wave ripple effect triggered around <see cref="BoxNode"/> when toggled.</summary>
    public AntWaveEffect Wave { get; } = new();

    /// <summary>Optional explicit <see cref="AnimationController"/> driving <see cref="Wave"/>.</summary>
    public AnimationController? Animations { get; set; }

    /// <summary>Optional value key when participating in an <see cref="AntCheckboxGroup"/>.</summary>
    public string? Value { get; set; }

    /// <summary>Checked state of the checkbox.</summary>
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; SyncVisuals(); }
    }

    /// <summary>Indeterminate (partial selection) visual state.</summary>
    public bool Indeterminate
    {
        get => _indeterminate;
        set { if (_indeterminate == value) return; _indeterminate = value; SyncVisuals(); }
    }

    /// <summary>Disables click and keyboard toggling.</summary>
    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncVisuals(); }
    }

    /// <summary>Text label displayed beside the checkbox indicator.</summary>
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

    /// <summary>Square checkbox indicator node.</summary>
    public NodeId BoxNode => _boxNode;

    /// <summary>Inner checkmark / indeterminate glyph text node.</summary>
    public NodeId IndicatorNode => _indicatorNode;

    /// <summary>Label text node.</summary>
    public NodeId LabelNode => _labelNode;

    /// <summary>Callback invoked whenever the user toggles <see cref="Checked"/>.</summary>
    public Action<bool>? CheckedChanged { get; set; }

    /// <summary>Toggles <see cref="Checked"/> (clearing <see cref="Indeterminate"/>) when enabled.</summary>
    public bool Toggle()
    {
        if (_disabled) return false;
        _indeterminate = false;
        _checked = !_checked;
        SyncVisuals();

        if (IsMountedAlive && MountedArena is not null && !_boxNode.IsNone && MountedArena.IsAlive(_boxNode))
        {
            var theme = CurrentTheme;
            _ = Wave.Trigger(MountedArena, _boxNode, in theme, theme.Alias.ColorPrimary, Animations, _disabled);
        }

        CheckedChanged?.Invoke(_checked);
        return true;
    }

    /// <summary>Applies an explicit <see cref="CheckboxToken"/> (e.g. from <see cref="CheckboxTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in CheckboxToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        var handle = cache.GetOrCreate(in theme, AntCheckboxStyles.StyleKey, in token, componentTokenHash, AntCheckboxStyles.Generate);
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
        _boxNode = ctx.CreateElement(ElementTag.Div, "ant-checkbox-inner");
        StyleResolver.SetNodeScope(arena, _boxNode, AntCheckboxStyles.StyleKey.ScopeId);
        arena.ToggleClass(_boxNode, AntCheckboxStyles.ClassBox, true);
        arena.AppendChild(wrapper, _boxNode);

        _indicatorNode = ctx.CreateText(_boxNode, string.Empty, "ant-checkbox-indicator");
        StyleResolver.SetNodeScope(arena, _indicatorNode, AntCheckboxStyles.StyleKey.ScopeId);
        arena.ToggleClass(_indicatorNode, AntCheckboxStyles.ClassIndicator, true);

        _labelNode = ctx.CreateText(wrapper, _label, "ant-checkbox-label");
        StyleResolver.SetNodeScope(arena, _labelNode, AntCheckboxStyles.StyleKey.ScopeId);
        arena.ToggleClass(_labelNode, AntCheckboxStyles.ClassLabel, true);

        ApplyVisuals(arena, wrapper);

        void HandleClick(RoutedEvent evt)
        {
            if (_disabled) return;
            evt.StopPropagation();
            _ = Toggle();
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (_disabled) return;
            if ((VirtualKey)evt.KeyCode == VirtualKey.Space)
            {
                evt.PreventDefault();
                _ = Toggle();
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
        var patch = config?.ComponentOverrides.Checkbox ?? default;
        var token = CheckboxToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntCheckboxStyles.StyleKey, in token, patch.GetHash(), AntCheckboxStyles.Generate);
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
        _boxNode = NodeId.None;
        _indicatorNode = NodeId.None;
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
        arena.SetTabIndex(wrapper, _disabled ? null : 0);
        arena.SetStateFlag(wrapper, ElementStateFlags.Checked, _checked);
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, _disabled);
        arena.ToggleClass(wrapper, AntCheckboxStyles.ClassChecked, _checked);
        arena.ToggleClass(wrapper, AntCheckboxStyles.ClassIndeterminate, _indeterminate && !_checked);
        arena.ToggleClass(wrapper, AntCheckboxStyles.ClassDisabled, _disabled);
        StyleResolver.SetDataAttribute(arena, wrapper, "data-indeterminate", _indeterminate && !_checked ? "true" : null);

        if (!_boxNode.IsNone && arena.IsAlive(_boxNode))
        {
            arena.SetStateFlag(_boxNode, ElementStateFlags.Checked, _checked);
            arena.SetStateFlag(_boxNode, ElementStateFlags.Disabled, _disabled);
            arena.ToggleClass(_boxNode, AntCheckboxStyles.ClassChecked, _checked);
            arena.ToggleClass(_boxNode, AntCheckboxStyles.ClassIndeterminate, _indeterminate && !_checked);
            arena.ToggleClass(_boxNode, AntCheckboxStyles.ClassDisabled, _disabled);
        }

        if (!_indicatorNode.IsNone && arena.IsAlive(_indicatorNode))
        {
            var glyph = _checked ? "✓" : (_indeterminate ? "−" : string.Empty);
            arena.SetText(_indicatorNode, glyph);
            SemanticsTree.SetSemantics(arena, _indicatorNode, isHidden: true);
        }

        ApplyRootSemantics(
            arena,
            wrapper,
            role: SemanticsRole.CheckBox,
            name: _label,
            helpText: _indeterminate && !_checked ? "Indeterminate" : null,
            isEnabled: !_disabled,
            isFocusable: !_disabled,
            isChecked: _checked);
    }
}

/// <summary>
/// Ant Design v5 Checkbox Group managing a multi-select set of <see cref="AntCheckbox"/> items.
/// </summary>
public sealed partial class AntCheckboxGroup
{
    private readonly List<AntCheckbox> _checkboxes = new();
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private IReadOnlyList<AntCheckboxOption> _options = Array.Empty<AntCheckboxOption>();
    private bool _disabled;
    private AntSpaceDirection _direction = AntSpaceDirection.Horizontal;
    private float _gap = 8f;

    /// <summary>Checkbox options rendered in this group.</summary>
    public IReadOnlyList<AntCheckboxOption> Options
    {
        get => _options;
        set => _options = value ?? Array.Empty<AntCheckboxOption>();
    }

    /// <summary>Currently selected option values.</summary>
    public IReadOnlyList<string> SelectedValues
    {
        get
        {
            var list = new List<string>(_selected.Count);
            for (var i = 0; i < _options.Count; i++)
            {
                var val = _options[i].Value;
                if (_selected.Contains(val)) list.Add(val);
            }
            return list;
        }
        set
        {
            _selected.Clear();
            if (value is not null)
            {
                for (var i = 0; i < value.Count; i++)
                {
                    if (value[i] is not null) _selected.Add(value[i]);
                }
            }
            SyncChildStates();
        }
    }

    /// <summary>Disables every checkbox in this group when <see langword="true"/>.</summary>
    public bool Disabled
    {
        get => _disabled;
        set { if (_disabled == value) return; _disabled = value; SyncChildStates(); }
    }

    /// <summary>Layout flow direction for options (default <see cref="AntSpaceDirection.Horizontal"/>).</summary>
    public AntSpaceDirection Direction
    {
        get => _direction;
        set { if (_direction == value) return; _direction = value; SyncLayout(); }
    }

    /// <summary>Spacing gap between options in logical pixels.</summary>
    public float Gap
    {
        get => _gap;
        set { var next = MathF.Max(0f, value); if (_gap == next) return; _gap = next; SyncLayout(); }
    }

    /// <summary>Mounted child <see cref="AntCheckbox"/> instances.</summary>
    public IReadOnlyList<AntCheckbox> Checkboxes => _checkboxes;

    /// <summary>Callback invoked whenever the selected value set changes.</summary>
    public Action<IReadOnlyList<string>>? ValueChanged { get; set; }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var groupNode = rootNode;
        var arena = ctx.Arena;
        ApplyLayout(arena, groupNode);
        ApplyRootSemantics(arena, groupNode, role: SemanticsRole.Group, name: "Checkbox Group", isEnabled: !_disabled);

        _checkboxes.Clear();
        var childCtx = ctx.ForChildContainer();
        for (var i = 0; i < _options.Count; i++)
        {
            var opt = _options[i];
            var cb = new AntCheckbox
            {
                Value = opt.Value,
                Label = opt.Label,
                Checked = _selected.Contains(opt.Value),
                Disabled = _disabled || opt.Disabled
            };
            var capturedValue = opt.Value;
            cb.CheckedChanged = isChecked =>
            {
                if (isChecked) _selected.Add(capturedValue);
                else _selected.Remove(capturedValue);
                ValueChanged?.Invoke(SelectedValues);
            };
            childCtx.MountChild(cb, groupNode, ref disposables);
            _checkboxes.Add(cb);
        }

        BindConfigThemeIfPresent(arena, groupNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Checkbox ?? default;
        var token = CheckboxToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntCheckboxStyles.StyleKey, in token, patch.GetHash(), AntCheckboxStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }

        for (var i = 0; i < _checkboxes.Count; i++)
        {
            var cb = _checkboxes[i];
            if (!cb.RootNode.IsNone && arena.IsAlive(cb.RootNode))
            {
                ((IAntdCascadeThemedComponent)cb).RegisterThemeCascade(arena, in theme, cache, config);
            }
        }
    }

    protected override void OnUnmounting()
    {
        _checkboxes.Clear();
        base.OnUnmounting();
    }

    private void SyncChildStates()
    {
        for (var i = 0; i < _checkboxes.Count && i < _options.Count; i++)
        {
            var opt = _options[i];
            _checkboxes[i].Checked = _selected.Contains(opt.Value);
            _checkboxes[i].Disabled = _disabled || opt.Disabled;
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
        ext.FlexDirection = _direction == AntSpaceDirection.Horizontal ? FlexDirection.Row : FlexDirection.Column;
        ext.FlexWrap = FlexWrap.Wrap;
        ext.SetGap(_gap);
    }
}
