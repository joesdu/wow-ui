using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>CSS-in-C# stylesheet factory for <see cref="AntInput"/>.</summary>
public static class AntInputStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntInput");
    public static readonly ushort ClassWrapper = CssAtomRegistry.Intern("ant-input-affix-wrapper");
    public static readonly ushort ClassInput = CssAtomRegistry.Intern("ant-input");
    public static readonly ushort ClassSm = CssAtomRegistry.Intern("ant-input-sm");
    public static readonly ushort ClassLg = CssAtomRegistry.Intern("ant-input-lg");
    public static readonly ushort ClassFocused = CssAtomRegistry.Intern("ant-input-focused");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-input-disabled");
    public static readonly ushort ClassReadOnly = CssAtomRegistry.Intern("ant-input-readonly");
    public static readonly ushort ClassStatusWarning = CssAtomRegistry.Intern("ant-input-status-warning");
    public static readonly ushort ClassStatusError = CssAtomRegistry.Intern("ant-input-status-error");
    public static readonly ushort ClassPlaceholder = CssAtomRegistry.Intern("ant-input-placeholder");
    public static readonly ushort ClassPrefix = CssAtomRegistry.Intern("ant-input-prefix");
    public static readonly ushort ClassSuffix = CssAtomRegistry.Intern("ant-input-suffix");
    public static readonly ushort ClassClearBtn = CssAtomRegistry.Intern("ant-input-clear-btn");

    private static readonly StyleSelector SelWarningFocused = AntSelectorHelpers.Classes(ClassWrapper, ClassStatusWarning, ClassFocused);
    private static readonly StyleSelector SelErrorFocused = AntSelectorHelpers.Classes(ClassWrapper, ClassStatusError, ClassFocused);
    private static readonly StyleSelector SelWrapperDisabled = AntSelectorHelpers.ClassesWithState(ElementStateFlags.Disabled, ClassWrapper);

    public static ResolvedStyleSheet Generate(in InputToken token)
    {
        var t = token;
        var a = t.Alias;
        var transparent = new ColorRgba(0, 0, 0, 0);
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassWrapper)
            .FlexRow()
            .AlignCenter()
            .Gap(a.PaddingXXS)
            .Height(t.ControlHeight)
            .Padding(t.PaddingBlock, t.PaddingInline)
            .Background(t.Bg)
            .Border(a.LineWidth, t.BorderColor)
            .BorderRadius(t.BorderRadius)
            .Color(t.TextColor)
            .FontSize(t.InputFontSize)
            .LineHeight(a.LineHeight)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.HoverBg)
                .BorderColor(t.HoverBorderColor))
            .When(ElementStateFlags.Disabled, r => r
                .Background(t.DisabledBg)
                .BorderColor(t.BorderColor)
                .Color(t.DisabledTextColor));

        css.Rule(ClassWrapper, ClassSm)
            .Height(t.ControlHeightSM)
            .Padding(t.PaddingBlockSM, t.PaddingInlineSM)
            .FontSize(t.InputFontSizeSM)
            .BorderRadius(t.BorderRadiusSM);

        css.Rule(ClassWrapper, ClassLg)
            .Height(t.ControlHeightLG)
            .Padding(t.PaddingBlockLG, t.PaddingInlineLG)
            .FontSize(t.InputFontSizeLG)
            .BorderRadius(t.BorderRadiusLG);

        // Focus ring using ControlOutline
        css.Rule(ClassWrapper, ClassFocused)
            .Background(t.ActiveBg)
            .BorderColor(t.ActiveBorderColor)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.ActiveShadowColor));

        // Warning / Error status colors + focus rings
        css.Rule(ClassWrapper, ClassStatusWarning)
            .BorderColor(a.ColorWarning)
            .When(ElementStateFlags.Hover, r => r.BorderColor(a.ColorWarningBorderHover));

        css.Rule(SelWarningFocused)
            .BorderColor(a.ColorWarning)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.WarningActiveShadowColor));

        css.Rule(ClassWrapper, ClassStatusError)
            .BorderColor(a.ColorError)
            .When(ElementStateFlags.Hover, r => r.BorderColor(a.ColorErrorBorderHover));

        css.Rule(SelErrorFocused)
            .BorderColor(a.ColorError)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, t.ActiveShadowSpread, t.ErrorActiveShadowColor));

        // Disabled overrides focus/status borders
        css.Rule(ClassWrapper, ClassDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.BorderColor)
            .Color(t.DisabledTextColor)
            .BoxShadow(BoxShadowToken.None);

        css.Rule(SelWrapperDisabled)
            .Background(t.DisabledBg)
            .BorderColor(t.BorderColor)
            .Color(t.DisabledTextColor)
            .BoxShadow(BoxShadowToken.None);

        // Inner input field
        css.Rule(ClassInput)
            .FlexGrow(1f)
            .WhiteSpaceNoWrap()
            .Background(transparent)
            .Color(t.TextColor)
            .LineHeight(a.LineHeight);

        css.Rule(ClassInput, ClassPlaceholder)
            .Color(t.PlaceholderColor);

        css.Rule(ClassInput, ClassDisabled)
            .Color(t.DisabledTextColor);

        // Prefix / Suffix / Clear button
        css.Rule(ClassPrefix)
            .Color(a.ColorIcon)
            .Margin(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(a.PaddingXXS), CssLength.Px(0f), CssLength.Px(0f)));

        css.Rule(ClassSuffix)
            .Color(a.ColorIcon)
            .Margin(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(0f), CssLength.Px(0f), CssLength.Px(a.PaddingXXS)));

        css.Rule(ClassClearBtn)
            .Background(transparent)
            .Color(a.ColorTextQuaternary)
            .FontSize(a.FontSizeSM)
            .Padding(0f, 2f)
            .When(ElementStateFlags.Hover, r => r.Color(a.ColorTextTertiary));

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Text Input backed by <see cref="TextEditModel"/>, <see cref="IClipboard"/>, and <see cref="IImeBridge"/>.
/// Supports <see cref="Size"/> (<c>Small</c>/<c>Middle</c>/<c>Large</c>), <see cref="Status"/> (<c>Default</c>/<c>Warning</c>/<c>Error</c>),
/// <see cref="Placeholder"/>, <see cref="AllowClear"/>, <see cref="Disabled"/>, <see cref="ReadOnly"/>, <see cref="MaxLength"/>,
/// <see cref="PrefixSlot"/>/<see cref="SuffixSlot"/>, and <c>ControlOutline</c> focus ring.
/// </summary>
public sealed partial class AntInput(string? initialValue = null) : IAntFormStatusTarget
{
    /// <summary>Process-wide shared in-memory clipboard used by default across AntD input controls when no OS clipboard is injected.</summary>
    public static IClipboard DefaultSharedClipboard { get; set; } = new InMemoryClipboard();

    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private bool _suppressModelNotification;

    /// <summary>Underlying grapheme-safe text editing state machine (Undo/Redo, selection, clipboard, IME).</summary>
    public TextEditModel EditModel { get; } = new TextEditModel(initialValue);

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard { get => field ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? DefaultSharedClipboard; set; }

    /// <summary>Optional IME bridge wired automatically during mount and focus transitions (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => field ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(field, value)) return;
            var prev = _attachedImeBridge ?? field;
            if (IsFocused)
            {
                prev?.EndTextInput();
            }
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            field = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for IME caret rectangle calculation (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer { get => field ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance; set; }

    private void AttachEffectiveImeBridge()
    {
        if (MountedArena is not { } arena || InputNode.IsNone || !arena.IsAlive(InputNode)) return;
        var effective = ImeBridge;
        if (ReferenceEquals(_attachedImeBridge, effective) && (_imeSubscription is not null || effective is null)) return;
        _imeSubscription?.Dispose();
        _imeSubscription = null;
        _attachedImeBridge = effective;
        if (effective is not null)
        {
            var node = InputNode;
            _imeSubscription = EditModel.AttachImeBridge(effective, () => ComputeCaretRect(arena, node), isActive: () => IsFocused);
            if (IsFocused)
            {
                effective.BeginTextInput(ComputeCaretRect(arena, node));
            }
        }
    }

    /// <summary>Current committed text value.</summary>
    public string Value
    {
        get => EditModel.Text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(EditModel.Text, next, StringComparison.Ordinal))
            {
                SyncInputDisplay();
                return;
            }
            _suppressModelNotification = true;
            try
            {
                EditModel.SetText(next);
            }
            finally
            {
                _suppressModelNotification = false;
            }
            SyncInputDisplay();
            SyncClearButton();
        }
    }

    /// <summary>Effective display text (includes live IME preedit while composing, or <see cref="Placeholder"/> when empty).</summary>
    public string DisplayedText => !string.IsNullOrEmpty(EditModel.DisplayText)
        ? EditModel.DisplayText
        : (Placeholder ?? string.Empty);

    /// <summary>True when placeholder text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(EditModel.DisplayText) && !string.IsNullOrEmpty(Placeholder);

    /// <summary>Control height / padding size preset.</summary>
    public AntControlSize Size { get; set { if (field == value) return; field = value; SyncVisualClasses(); } } = AntControlSize.Middle;

    /// <summary>Validation status highlight (<c>Default</c>, <c>Warning</c>, or <c>Error</c>).</summary>
    public AntFormStatus Status { get; set { if (field == value) return; field = value; SyncVisualClasses(); } } = AntFormStatus.Default;

    /// <summary>Muted hint text rendered when the input value is empty.</summary>
    public string? Placeholder { get; set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            SyncInputDisplay();
        } }

    /// <summary>Shows a clear (<c>×</c>) action button when non-empty, enabled, and editable.</summary>
    public bool AllowClear { get; set { if (field == value) return; field = value; SyncClearButton(); } }

    /// <summary>Disables editing, focus, and clear interactions.</summary>
    public bool Disabled { get; set
        {
            if (field == value) return;
            field = value;
            if (field && IsFocused)
            {
                IsFocused = false;
                EditModel.EndComposition();
                (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
            }
            SyncInteractionStates();
            SyncClearButton();
        } }

    /// <summary>Prevents text mutations while preserving focus, selection, and Copy.</summary>
    public bool ReadOnly { get; set
        {
            if (field == value) return;
            field = value;
            EditModel.IsReadOnly = value;
            SyncInteractionStates();
            SyncClearButton();
        } }

    /// <summary>Optional maximum UTF-16 length enforced on grapheme boundaries.</summary>
    public int? MaxLength { get; set
        {
            if (field == value) return;
            field = value;
            EditModel.MaxLength = value;
        } }

    /// <summary>Optional prefix slot content mounted inside the left edge of the input wrapper.</summary>
    public WowSlot? PrefixSlot
    {
        get => GetSlot("prefix");
        set => SetSlot("prefix", value);
    }

    /// <summary>Optional suffix slot content mounted inside the right edge of the input wrapper.</summary>
    public WowSlot? SuffixSlot
    {
        get => GetSlot("suffix");
        set => SetSlot("suffix", value);
    }

    /// <summary>Convenience static prefix text rendered when no <see cref="PrefixSlot"/> is supplied.</summary>
    public string? PrefixText { get; set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            if (MountedArena is { } arena && !PrefixNode.IsNone && arena.IsAlive(PrefixNode))
            {
                arena.SetText(PrefixNode, field ?? string.Empty);
            }
        } }

    /// <summary>Convenience static suffix text rendered when no <see cref="SuffixSlot"/> is supplied.</summary>
    public string? SuffixText { get; set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            if (MountedArena is { } arena && !SuffixNode.IsNone && arena.IsAlive(SuffixNode))
            {
                arena.SetText(SuffixNode, field ?? string.Empty);
            }
        } }

    /// <summary>True while the inner input node currently holds focus.</summary>
    public bool IsFocused { get; private set; }

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Prefix container node if rendered, or <see cref="NodeId.None"/>.</summary>
    public NodeId PrefixNode { get; private set; } = NodeId.None;

    /// <summary>Suffix container node if rendered, or <see cref="NodeId.None"/>.</summary>
    public NodeId SuffixNode { get; private set; } = NodeId.None;

    /// <summary>Clear button node when <see cref="AllowClear"/> is enabled, or <see cref="NodeId.None"/>.</summary>
    public NodeId ClearButtonNode { get; private set; } = NodeId.None;

    /// <summary>True when the clear button is currently visible and actionable.</summary>
    public bool IsClearVisible => AllowClear && !Disabled && !ReadOnly && EditModel.Text.Length > 0;

    /// <summary>Callback invoked whenever the committed text value changes through user input or <see cref="Clear"/>.</summary>
    public Action<string>? ValueChanged { get; set; }

    /// <summary>Callback invoked when Enter is pressed while focused.</summary>
    public Action<string>? OnPressEnter { get; set; }

    /// <summary>Callback invoked when cleared via the clear button or <see cref="Clear"/>.</summary>
    public Action? OnClear { get; set; }

    /// <summary>
    /// Optional callback invoked on explicit paste (Ctrl+V / Cmd+V) when the clipboard holds an image.
    /// Return <see langword="true"/> to consume the pasted image and suppress duplicate text paste; return <see langword="false"/> to fall back to text.
    /// </summary>
    public Func<ClipboardImage, bool>? OnPasteImage
    {
        get => EditModel.OnPasteImage;
        set => EditModel.OnPasteImage = value;
    }

    /// <summary>Clears the input text if enabled and editable, invoking <see cref="OnClear"/> and <see cref="ValueChanged"/>.</summary>
    public bool Clear()
    {
        if (Disabled || ReadOnly || EditModel.Text.Length == 0)
        {
            return false;
        }

        EditModel.SetText(string.Empty, recordUndo: true);
        OnClear?.Invoke();
        return true;
    }

    /// <summary>Applies an explicit <see cref="InputToken"/> (e.g. from <see cref="InputTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in InputToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        var handle = cache.GetOrCreate(in theme, AntInputStyles.StyleKey, in token, componentTokenHash, AntInputStyles.Generate);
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
        EditModel.IsReadOnly = ReadOnly;
        EditModel.MaxLength = MaxLength;

        // Optional Prefix slot / text
        if (PrefixSlot is not null || !string.IsNullOrEmpty(PrefixText))
        {
            PrefixNode = ctx.CreateElement(PrefixSlot is not null ? ElementTag.Div : ElementTag.Text, "ant-input-prefix");
            StyleResolver.SetNodeScope(arena, PrefixNode, AntInputStyles.StyleKey.ScopeId);
            arena.ToggleClass(PrefixNode, AntInputStyles.ClassPrefix, true);
            ref var prefixLayout = ref LayoutStyleTable.Edit(arena, PrefixNode);
            prefixLayout.HasFlexShrink = true;
            prefixLayout.FlexShrink = 0f;
            arena.AppendChild(wrapper, PrefixNode);
            if (PrefixSlot is not null)
            {
                var prefixCtx = ctx.ForChildContainer();
                MountSlot("prefix", ref prefixCtx, PrefixNode, ref disposables);
            }
            else
            {
                arena.SetText(PrefixNode, PrefixText);
            }
        }
        else
        {
            PrefixNode = NodeId.None;
        }

        // Core Input node
        InputNode = ctx.CreateElement(ElementTag.Input, "ant-input");
        StyleResolver.SetNodeScope(arena, InputNode, AntInputStyles.StyleKey.ScopeId);
        arena.ToggleClass(InputNode, AntInputStyles.ClassInput, true);
        ref var inputLayout = ref LayoutStyleTable.Edit(arena, InputNode);
        inputLayout.MinWidth = LayoutLength.Px(0f);
        inputLayout.HasFlexShrink = true;
        inputLayout.FlexShrink = 1f;
        inputLayout.OverflowX = OverflowMode.Hidden;
        inputLayout.OverflowY = OverflowMode.Hidden;
        arena.AppendChild(wrapper, InputNode);

        // Clear button (retained node toggled via visibility so AllowClear can toggle dynamically with 0 structural churn)
        ClearButtonNode = ctx.CreateElement(ElementTag.Button, "ant-input-clear-btn");
        StyleResolver.SetNodeScope(arena, ClearButtonNode, AntInputStyles.StyleKey.ScopeId);
        arena.ToggleClass(ClearButtonNode, AntInputStyles.ClassClearBtn, true);
        ref var clearLayout = ref LayoutStyleTable.Edit(arena, ClearButtonNode);
        clearLayout.HasFlexShrink = true;
        clearLayout.FlexShrink = 0f;
        arena.SetTabIndex(ClearButtonNode, -1);
        arena.SetText(ClearButtonNode, "×");
        arena.AppendChild(wrapper, ClearButtonNode);

        // Optional Suffix slot / text
        if (SuffixSlot is not null || !string.IsNullOrEmpty(SuffixText))
        {
            SuffixNode = ctx.CreateElement(SuffixSlot is not null ? ElementTag.Div : ElementTag.Text, "ant-input-suffix");
            StyleResolver.SetNodeScope(arena, SuffixNode, AntInputStyles.StyleKey.ScopeId);
            arena.ToggleClass(SuffixNode, AntInputStyles.ClassSuffix, true);
            ref var suffixLayout = ref LayoutStyleTable.Edit(arena, SuffixNode);
            suffixLayout.HasFlexShrink = true;
            suffixLayout.FlexShrink = 0f;
            arena.AppendChild(wrapper, SuffixNode);
            if (SuffixSlot is not null)
            {
                var suffixCtx = ctx.ForChildContainer();
                MountSlot("suffix", ref suffixCtx, SuffixNode, ref disposables);
            }
            else
            {
                arena.SetText(SuffixNode, SuffixText);
            }
        }
        else
        {
            SuffixNode = NodeId.None;
        }

        ApplyVisualClasses(arena, wrapper);
        ApplyInteractionStates(arena, wrapper, InputNode);
        ApplyInputDisplay(arena, InputNode);
        ApplyClearButtonVisibility(arena, ClearButtonNode);

        // Subscribe to TextEditModel changes cleanly
        void OnModelTextChanged()
        {
            ApplyInputDisplay(arena, InputNode);
            ApplyClearButtonVisibility(arena, ClearButtonNode);
            if (!_suppressModelNotification)
            {
                ValueChanged?.Invoke(EditModel.Text);
            }
        }

        void OnModelCompositionChanged()
        {
            ApplyInputDisplay(arena, InputNode);
        }

        void OnModelSelectionChanged()
        {
            SyncCaretVisualState(arena, InputNode, forceActivityBump: true);
        }

        EditModel.TextChanged += OnModelTextChanged;
        EditModel.CompositionChanged += OnModelCompositionChanged;
        EditModel.SelectionChanged += OnModelSelectionChanged;
        disposables.Add(new ActionDisposable(() =>
        {
            EditModel.TextChanged -= OnModelTextChanged;
            EditModel.CompositionChanged -= OnModelCompositionChanged;
            EditModel.SelectionChanged -= OnModelSelectionChanged;
        }));

        AttachEffectiveImeBridge();

        void HandleFocus(RoutedEvent _)
        {
            if (Disabled || !arena.IsAlive(wrapper)) return;
            IsFocused = true;
            arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, true);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, true);
            StyleResolver.ResolveNode(arena, wrapper);
            SyncCaretVisualState(arena, InputNode, forceActivityBump: true);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(ComputeCaretRect(arena, InputNode));
        }

        void HandleBlur(RoutedEvent _)
        {
            if (!arena.IsAlive(wrapper)) return;
            IsFocused = false;
            arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
            StyleResolver.ResolveNode(arena, wrapper);
            EditModel.EndComposition();
            SyncCaretVisualState(arena, InputNode);
            (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
        }

        void HandleTextInput(RoutedEvent evt)
        {
            if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
            if (EditModel.HandleTextInput(evt.Text))
            {
                evt.PreventDefault();
            }
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (Disabled || evt.IsDefaultPrevented) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
            {
                OnPressEnter?.Invoke(EditModel.Text);
                return;
            }

            if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
            {
                evt.PreventDefault();
            }
        }

        void HandleClearClick(RoutedEvent evt)
        {
            if (!IsClearVisible) return;
            evt.StopPropagation();
            _ = Clear();
            AntInputEditHelper.RefocusInput(arena, InputNode);
        }

        var inputNode = InputNode;
        var clearBtnNode = ClearButtonNode;

        void HandleInputPointerDown(RoutedEvent evt)
        {
            if (Disabled || !arena.IsAlive(inputNode)) return;
            var fontSize = arena.GetVisualStyle(inputNode).FontSize;
            if (fontSize <= 0f) fontSize = 14f;
            var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
            ref var box = ref arena.GetBoxModel(inputNode);
            var localX = evt.PointerX - (vp.X + box.Border.Left + box.Padding.Left);
            _ = EditModel.MoveCaretToX(TextMeasurer, localX, fontSize, extendSelection: (evt.Modifiers & KeyModifiers.Shift) != 0);
            SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        }

        void HandleWrapperPointerDown(RoutedEvent evt)
        {
            if (Disabled || !arena.IsAlive(inputNode)) return;
            if (evt.Target == inputNode || evt.Target == clearBtnNode) return;
            var vpInput = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
            var extend = (evt.Modifiers & KeyModifiers.Shift) != 0;
            if (evt.PointerX <= vpInput.X)
            {
                EditModel.MoveHome(extendSelection: extend);
            }
            else
            {
                EditModel.MoveEnd(extendSelection: extend);
            }
            SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        }

        arena.AddEventListener(inputNode, EventKind.Focus, HandleFocus);
        arena.AddEventListener(inputNode, EventKind.Blur, HandleBlur);
        arena.AddEventListener(inputNode, EventKind.TextInput, HandleTextInput);
        arena.AddEventListener(inputNode, EventKind.KeyDown, HandleKeyDown);
        arena.AddEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
        arena.AddEventListener(wrapper, EventKind.PointerDown, HandleWrapperPointerDown);
        arena.AddEventListener(clearBtnNode, EventKind.Click, HandleClearClick);

        disposables.Add(new ActionDisposable(() =>
        {
            if (IsFocused)
            {
                IsFocused = false;
                (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
            }
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
            if (arena.IsAlive(inputNode))
            {
                arena.RemoveEventListener(inputNode, EventKind.Focus, HandleFocus);
                arena.RemoveEventListener(inputNode, EventKind.Blur, HandleBlur);
                arena.RemoveEventListener(inputNode, EventKind.TextInput, HandleTextInput);
                arena.RemoveEventListener(inputNode, EventKind.KeyDown, HandleKeyDown);
                arena.RemoveEventListener(inputNode, EventKind.PointerDown, HandleInputPointerDown);
            }
            if (arena.IsAlive(wrapper))
            {
                arena.RemoveEventListener(wrapper, EventKind.PointerDown, HandleWrapperPointerDown);
            }
            if (arena.IsAlive(clearBtnNode))
            {
                arena.RemoveEventListener(clearBtnNode, EventKind.Click, HandleClearClick);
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
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntInputStyles.StyleKey, in token, patch.GetHash(), AntInputStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    protected override void OnUnmounting()
    {
        if (IsFocused)
        {
            IsFocused = false;
            EditModel.EndComposition();
            (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
        }
        _attachedImeBridge = null;
        InputNode = NodeId.None;
        PrefixNode = NodeId.None;
        SuffixNode = NodeId.None;
        ClearButtonNode = NodeId.None;
        base.OnUnmounting();
    }

    private LayoutRect ComputeCaretRect(NodeArena arena, NodeId inputNode)
        => AntInputEditHelper.ComputeViewportCaretRect(arena, inputNode, EditModel, TextMeasurer);

    private void SyncVisualClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyVisualClasses(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
    }

    private void SyncInteractionStates()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyInteractionStates(MountedArena, RootNode, InputNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncInputDisplay()
    {
        if (!IsMountedAlive || MountedArena is null || InputNode.IsNone || !MountedArena.IsAlive(InputNode)) return;
        ApplyInputDisplay(MountedArena, InputNode);
    }

    private void SyncClearButton()
    {
        if (!IsMountedAlive || MountedArena is null || ClearButtonNode.IsNone || !MountedArena.IsAlive(ClearButtonNode)) return;
        ApplyClearButtonVisibility(MountedArena, ClearButtonNode);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId wrapper)
    {
        arena.ToggleClass(wrapper, AntInputStyles.ClassSm, Size == AntControlSize.Small);
        arena.ToggleClass(wrapper, AntInputStyles.ClassLg, Size == AntControlSize.Large);
        arena.ToggleClass(wrapper, AntInputStyles.ClassStatusWarning, Status == AntFormStatus.Warning);
        arena.ToggleClass(wrapper, AntInputStyles.ClassStatusError, Status == AntFormStatus.Error);
        arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, IsFocused);
        StyleResolver.SetDataAttribute(arena, wrapper, "data-status", Status switch
        {
            AntFormStatus.Warning => "warning",
            AntFormStatus.Error => "error",
            AntFormStatus.Success => "success",
            _ => null
        });
    }

    private void ApplyInteractionStates(NodeArena arena, NodeId wrapper, NodeId inputNode)
    {
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, Disabled);
        arena.ToggleClass(wrapper, AntInputStyles.ClassDisabled, Disabled);
        arena.ToggleClass(wrapper, AntInputStyles.ClassReadOnly, ReadOnly);
        if (Disabled)
        {
            arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
        }

        if (!inputNode.IsNone && arena.IsAlive(inputNode))
        {
            arena.SetStateFlag(inputNode, ElementStateFlags.Disabled, Disabled);
            arena.ToggleClass(inputNode, AntInputStyles.ClassDisabled, Disabled);
            SyncCaretVisualState(arena, inputNode);
            SyncInputSemantics(arena, inputNode);
        }
    }

    private void ApplyInputDisplay(NodeArena arena, NodeId inputNode)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        var showingPlaceholder = IsShowingPlaceholder;
        arena.SetText(inputNode, DisplayedText);
        arena.ToggleClass(inputNode, AntInputStyles.ClassPlaceholder, showingPlaceholder);
        StyleResolver.ResolveNode(arena, inputNode);
        SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        SyncInputSemantics(arena, inputNode);
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Input"),
            value: EditModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isHidden: AriaHidden ? true : null);
    }

    private void SyncCaretVisualState(NodeArena arena, NodeId inputNode, bool forceActivityBump = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        var showingPlaceholder = IsShowingPlaceholder;
        var caretIdx = showingPlaceholder ? 0 : EditModel.DisplayCaretIndex;
        var selStart = showingPlaceholder || EditModel.IsComposing ? caretIdx : EditModel.SelectionStart;
        var selEnd = showingPlaceholder || EditModel.IsComposing ? caretIdx : EditModel.SelectionEnd;
        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIdx,
            selStart,
            selEnd,
            showingPlaceholder,
            ReadOnly,
            hideCaret: Disabled,
            forceActivityBump: forceActivityBump);
    }

    private void ApplyClearButtonVisibility(NodeArena arena, NodeId clearBtn)
    {
        if (clearBtn.IsNone || !arena.IsAlive(clearBtn)) return;
        var visible = IsClearVisible;
        StyleResolver.SetDataAttribute(arena, clearBtn, "data-visible", visible ? "true" : "false");
        if (visible)
        {
            StyleResolver.ClearInlineStyle(arena, clearBtn);
        }
        else
        {
            StyleResolver.SetInlineStyle(arena, clearBtn, new StyleDeclaration
            {
                Width = 0f,
                Height = 0f,
                Padding = EdgeInsets.Zero,
                Opacity = 0f
            });
        }
    }
}
