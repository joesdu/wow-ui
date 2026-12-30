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
    public bool Disabled { get; set { if (field == value) return; field = value; SyncVisuals(); } }

    /// <summary>Text label.</summary>
    public string Label { get; set
        {
            var next = value ?? string.Empty;
            if (string.Equals(field, next, StringComparison.Ordinal)) return;
            field = next;
            if (MountedArena is { } arena && !LabelNode.IsNone && arena.IsAlive(LabelNode))
            {
                arena.SetText(LabelNode, field);
            }
        } } = string.Empty;

    /// <summary>Standard radio circle or segmented button presentation.</summary>
    public AntRadioOptionType OptionType { get; set { if (field == value) return; field = value; SyncVisuals(); } } = AntRadioOptionType.Default;

    /// <summary>Outline or solid fill when <see cref="OptionType"/> is <see cref="AntRadioOptionType.Button"/>.</summary>
    public AntRadioButtonStyle ButtonStyle { get; set { if (field == value) return; field = value; SyncVisuals(); } } = AntRadioButtonStyle.Outline;

    /// <summary>Outer radio circle node (hidden in <see cref="AntRadioOptionType.Button"/> mode).</summary>
    public NodeId CircleNode { get; private set; } = NodeId.None;

    /// <summary>Inner radio dot node.</summary>
    public NodeId DotNode { get; private set; } = NodeId.None;

    /// <summary>Label text node.</summary>
    public NodeId LabelNode { get; private set; } = NodeId.None;

    /// <summary>Callback invoked when selected.</summary>
    public Action<bool>? CheckedChanged { get; set; }

    /// <summary>Internal/group selection notification fired on user activation.</summary>
    public Action? OnSelect { get; set; }

    /// <summary>Selects this radio when enabled and not already checked.</summary>
    public bool Select()
    {
        if (Disabled) return false;
        if (!_checked)
        {
            _checked = true;
            SyncVisuals();

            if (IsMountedAlive && MountedArena is not null)
            {
                var waveTarget = OptionType == AntRadioOptionType.Button ? RootNode : CircleNode;
                if (!waveTarget.IsNone && MountedArena.IsAlive(waveTarget))
                {
                    var theme = CurrentTheme;
                    _ = Wave.Trigger(MountedArena, waveTarget, in theme, theme.Alias.ColorPrimary, Animations, Disabled);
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
        CircleNode = ctx.CreateElement(ElementTag.Div, "ant-radio-inner");
        StyleResolver.SetNodeScope(arena, CircleNode, AntRadioStyles.StyleKey.ScopeId);
        arena.ToggleClass(CircleNode, AntRadioStyles.ClassCircle, true);
        arena.AppendChild(wrapper, CircleNode);

        DotNode = ctx.CreateElement(ElementTag.Div, "ant-radio-dot");
        StyleResolver.SetNodeScope(arena, DotNode, AntRadioStyles.StyleKey.ScopeId);
        arena.ToggleClass(DotNode, AntRadioStyles.ClassDot, true);
        arena.AppendChild(CircleNode, DotNode);

        if (HasSlot())
        {
            var slotWrap = ctx.CreateElement(ElementTag.Span, "ant-radio-label");
            StyleResolver.SetNodeScope(arena, slotWrap, AntRadioStyles.StyleKey.ScopeId);
            arena.ToggleClass(slotWrap, AntRadioStyles.ClassLabel, true);
            arena.AppendChild(wrapper, slotWrap);
            LabelNode = slotWrap;
            var childCtx = ctx.ForChildContainer();
            MountSlot(ref childCtx, slotWrap, ref disposables);
        }
        else
        {
            LabelNode = ctx.CreateText(wrapper, Label, "ant-radio-label");
            StyleResolver.SetNodeScope(arena, LabelNode, AntRadioStyles.StyleKey.ScopeId);
            arena.ToggleClass(LabelNode, AntRadioStyles.ClassLabel, true);
        }

        ApplyVisuals(arena, wrapper);

        void HandleClick(RoutedEvent evt)
        {
            if (Disabled) return;
            evt.StopPropagation();
            _ = Select();
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (Disabled) return;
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
        CircleNode = NodeId.None;
        DotNode = NodeId.None;
        LabelNode = NodeId.None;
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
        var isButton = OptionType == AntRadioOptionType.Button;
        arena.SetTabIndex(wrapper, Disabled ? null : 0);
        arena.SetStateFlag(wrapper, ElementStateFlags.Checked, _checked);
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, Disabled);

        arena.ToggleClass(wrapper, AntRadioStyles.ClassWrapper, !isButton);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassButton, isButton);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassButtonSolid, isButton && ButtonStyle == AntRadioButtonStyle.Solid);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassChecked, _checked);
        arena.ToggleClass(wrapper, AntRadioStyles.ClassDisabled, Disabled);

        ApplyRootSemantics(
            arena,
            wrapper,
            role: SemanticsRole.RadioButton,
            name: Label,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isChecked: _checked);

        if (!CircleNode.IsNone && arena.IsAlive(CircleNode))
        {
            arena.ToggleClass(CircleNode, AntRadioStyles.ClassChecked, _checked);
            arena.ToggleClass(CircleNode, AntRadioStyles.ClassDisabled, Disabled);
            if (isButton)
            {
                StyleResolver.SetInlineStyle(arena, CircleNode, new StyleDeclaration
                {
                    Width = 0f,
                    Height = 0f,
                    Border = EdgeInsets.Zero,
                    Opacity = 0f
                });
            }
            else
            {
                StyleResolver.ClearInlineStyle(arena, CircleNode);
            }
        }

        if (!DotNode.IsNone && arena.IsAlive(DotNode))
        {
            arena.ToggleClass(DotNode, AntRadioStyles.ClassChecked, _checked);
            arena.ToggleClass(DotNode, AntRadioStyles.ClassDisabled, Disabled);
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
    private readonly List<AntRadio> _radios = [];
    private TValue? _value;

    private DisposableBag _itemsBag;

    /// <summary>Selectable options in this radio group.</summary>
    public IReadOnlyList<AntRadioOption<TValue>> Options
    {
        get;
        set
        {
            field = value ?? [];
            if (IsMountedAlive && MountedArena is { } arena)
            {
                RebuildRadios(arena, RootNode);
            }
        }
    } = [];

    /// <summary>Currently selected value (mutually exclusive across all options).</summary>
    public TValue? Value
    {
        get => _value;
        set
        {
            _value = value;
            HasValue = value is not null || default(TValue) is not null;
            SyncSelectionToRadios();
        }
    }

    /// <summary>True when a selection has been explicitly assigned.</summary>
    public bool HasValue { get; private set; }

    /// <summary>Disables every radio in this group.</summary>
    public bool Disabled { get; set { if (field == value) return; field = value; SyncSelectionToRadios(); } }

    /// <summary>Standard circular radios or segmented button style.</summary>
    public AntRadioOptionType OptionType { get; set { if (field == value) return; field = value; SyncSelectionToRadios(); SyncLayout(); } } = AntRadioOptionType.Default;

    /// <summary>Outline or solid fill when <see cref="OptionType"/> is <see cref="AntRadioOptionType.Button"/>.</summary>
    public AntRadioButtonStyle ButtonStyle { get; set { if (field == value) return; field = value; SyncSelectionToRadios(); } } = AntRadioButtonStyle.Outline;

    /// <summary>Value equality comparer used to match <see cref="Value"/> against <see cref="Options"/>.</summary>
    public IEqualityComparer<TValue> Comparer { get; set => field = value ?? EqualityComparer<TValue>.Default; } = EqualityComparer<TValue>.Default;

    /// <summary>Optional <see cref="FocusManager"/> updated during arrow-key navigation.</summary>
    public FocusManager? FocusManager { get; set; }

    /// <summary>Mounted child <see cref="AntRadio"/> instances.</summary>
    public IReadOnlyList<AntRadio> Radios => _radios;

    /// <summary>Callback invoked when the selected value changes through user click or keyboard navigation.</summary>
    public Action<TValue>? ValueChanged { get; set; }

    /// <summary>Moves selection forward (<paramref name="delta"/> &gt; 0) or backward (<paramref name="delta"/> &lt; 0), skipping disabled options.</summary>
    public bool MoveSelection(int delta)
    {
        if (Disabled || Options.Count == 0) return false;

        var currentIndex = FindSelectedIndex();
        var count = Options.Count;
        var start = currentIndex < 0 ? (delta > 0 ? -1 : count) : currentIndex;

        for (var step = 1; step <= count; step++)
        {
            var idx = (((start + (delta * step)) % count) + count) % count;
            if (!Options[idx].Disabled)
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
        ApplyRootSemantics(arena, groupNode, role: SemanticsRole.Group, name: "Radio Group", isEnabled: !Disabled);

        RebuildRadios(arena, groupNode);
        disposables.Add(new ActionDisposable(() =>
        {
            _itemsBag.Dispose();
            _itemsBag = default;
            _radios.Clear();
        }));

        void HandleKeyDown(RoutedEvent evt)
        {
            if (Disabled) return;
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
        if (!HasValue) return -1;
        for (var i = 0; i < Options.Count; i++)
        {
            if (Comparer.Equals(_value!, Options[i].Value))
            {
                return i;
            }
        }
        return -1;
    }

    private void RebuildRadios(NodeArena arena, NodeId groupNode)
    {
        _itemsBag.Dispose();
        _itemsBag = default;
        for (var i = 0; i < _radios.Count; i++)
        {
            var oldRoot = _radios[i].RootNode;
            if (!oldRoot.IsNone && arena.IsAlive(oldRoot))
            {
                arena.DestroySubtree(oldRoot);
            }
        }
        _radios.Clear();

        var childCtx = new ComponentMountContext(arena);
        var theme = CurrentTheme;
        var cache = ResolveStyleCache();
        for (var i = 0; i < Options.Count; i++)
        {
            var opt = Options[i];
            var isChecked = HasValue && Comparer.Equals(_value!, opt.Value);
            var radio = new AntRadio
            {
                Label = opt.Label,
                Checked = isChecked,
                Disabled = Disabled || opt.Disabled,
                OptionType = OptionType,
                ButtonStyle = ButtonStyle
            };
            var capturedIndex = i;
            radio.OnSelect = () => SelectIndex(capturedIndex, moveFocus: false);
            childCtx.MountChild(radio, groupNode, ref _itemsBag);
            radio.ApplyTheme(arena, in theme, cache);
            _radios.Add(radio);
        }
    }

    private void SelectIndex(int index, bool moveFocus)
    {
        if (index < 0 || index >= Options.Count) return;
        var opt = Options[index];
        if (Disabled || opt.Disabled) return;

        var changed = !HasValue || !Comparer.Equals(_value!, opt.Value);
        _value = opt.Value;
        HasValue = true;
        SyncSelectionToRadios();

        var fm = FocusManager ?? (MountedArena is { } arena ? WowUI.Controls.PortalOverlayManager.TryGetForArena(arena)?.FocusManager : null);
        if (moveFocus && fm is not null && index < _radios.Count && !_radios[index].RootNode.IsNone)
        {
            _ = fm.Focus(_radios[index].RootNode, FocusOrigin.Keyboard);
        }

        if (changed)
        {
            ValueChanged?.Invoke(opt.Value);
        }
    }

    private void SyncSelectionToRadios()
    {
        for (var i = 0; i < _radios.Count && i < Options.Count; i++)
        {
            var opt = Options[i];
            var radio = _radios[i];
            radio.OptionType = OptionType;
            radio.ButtonStyle = ButtonStyle;
            radio.Disabled = Disabled || opt.Disabled;
            radio.Checked = HasValue && Comparer.Equals(_value!, opt.Value);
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
        ext.SetGap(OptionType == AntRadioOptionType.Button ? 4f : 8f);
    }
}
