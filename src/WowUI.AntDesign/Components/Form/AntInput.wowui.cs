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
            .FontSize(t.InputFontSize)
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
public sealed partial class AntInput : IAntFormStatusTarget
{
    /// <summary>Process-wide shared in-memory clipboard used by default across AntD input controls when no OS clipboard is injected.</summary>
    public static IClipboard DefaultSharedClipboard { get; set; } = new InMemoryClipboard();

    private readonly TextEditModel _editModel;
    private IClipboard? _clipboard;
    private IImeBridge? _imeBridge;
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private ITextMeasurer? _textMeasurer;

    private AntControlSize _size = AntControlSize.Middle;
    private AntFormStatus _status = AntFormStatus.Default;
    private string? _placeholder;
    private bool _allowClear;
    private bool _disabled;
    private bool _readOnly;
    private int? _maxLength;
    private string? _prefixText;
    private string? _suffixText;
    private bool _focused;
    private bool _suppressModelNotification;

    private NodeId _inputNode = NodeId.None;
    private NodeId _prefixNode = NodeId.None;
    private NodeId _suffixNode = NodeId.None;
    private NodeId _clearBtnNode = NodeId.None;

    public AntInput(string? initialValue = null)
    {
        _editModel = new TextEditModel(initialValue);
    }

    /// <summary>Underlying grapheme-safe text editing state machine (Undo/Redo, selection, clipboard, IME).</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by Ctrl+C / Ctrl+X / Ctrl+V shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? DefaultSharedClipboard;
        set => _clipboard = value;
    }

    /// <summary>Optional IME bridge wired automatically during mount and focus transitions (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => _imeBridge ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(_imeBridge, value)) return;
            var prev = _attachedImeBridge ?? _imeBridge;
            if (_focused)
            {
                prev?.EndTextInput();
            }
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            _imeBridge = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for IME caret rectangle calculation (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => _textMeasurer ?? InputServicesAmbient.TryGetTextMeasurer(MountedArena) ?? EstimatedTextMeasurer.Instance;
        set => _textMeasurer = value;
    }

    private void AttachEffectiveImeBridge()
    {
        if (MountedArena is not { } arena || _inputNode.IsNone || !arena.IsAlive(_inputNode)) return;
        var effective = ImeBridge;
        if (ReferenceEquals(_attachedImeBridge, effective) && (_imeSubscription is not null || effective is null)) return;
        _imeSubscription?.Dispose();
        _imeSubscription = null;
        _attachedImeBridge = effective;
        if (effective is not null)
        {
            var node = _inputNode;
            _imeSubscription = _editModel.AttachImeBridge(effective, () => ComputeCaretRect(arena, node), isActive: () => _focused);
            if (_focused)
            {
                effective.BeginTextInput(ComputeCaretRect(arena, node));
            }
        }
    }

    /// <summary>Current committed text value.</summary>
    public string Value
    {
        get => _editModel.Text;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_editModel.Text, next, StringComparison.Ordinal))
            {
                SyncInputDisplay();
                return;
            }
            _suppressModelNotification = true;
            try
            {
                _editModel.SetText(next);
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
    public string DisplayedText => !string.IsNullOrEmpty(_editModel.DisplayText)
        ? _editModel.DisplayText
        : (_placeholder ?? string.Empty);

    /// <summary>True when placeholder text is currently displayed.</summary>
    public bool IsShowingPlaceholder => string.IsNullOrEmpty(_editModel.DisplayText) && !string.IsNullOrEmpty(_placeholder);

    /// <summary>Control height / padding size preset.</summary>
    public AntControlSize Size
    {
        get => _size;
        set { if (_size == value) return; _size = value; SyncVisualClasses(); }
    }

    /// <summary>Validation status highlight (<c>Default</c>, <c>Warning</c>, or <c>Error</c>).</summary>
    public AntFormStatus Status
    {
        get => _status;
        set { if (_status == value) return; _status = value; SyncVisualClasses(); }
    }

    /// <summary>Muted hint text rendered when the input value is empty.</summary>
    public string? Placeholder
    {
        get => _placeholder;
        set
        {
            if (string.Equals(_placeholder, value, StringComparison.Ordinal)) return;
            _placeholder = value;
            SyncInputDisplay();
        }
    }

    /// <summary>Shows a clear (<c>×</c>) action button when non-empty, enabled, and editable.</summary>
    public bool AllowClear
    {
        get => _allowClear;
        set { if (_allowClear == value) return; _allowClear = value; SyncClearButton(); }
    }

    /// <summary>Disables editing, focus, and clear interactions.</summary>
    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (_disabled == value) return;
            _disabled = value;
            if (_disabled && _focused)
            {
                _focused = false;
                _editModel.EndComposition();
                (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
            }
            SyncInteractionStates();
            SyncClearButton();
        }
    }

    /// <summary>Prevents text mutations while preserving focus, selection, and Copy.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value) return;
            _readOnly = value;
            _editModel.IsReadOnly = value;
            SyncInteractionStates();
            SyncClearButton();
        }
    }

    /// <summary>Optional maximum UTF-16 length enforced on grapheme boundaries.</summary>
    public int? MaxLength
    {
        get => _maxLength;
        set
        {
            if (_maxLength == value) return;
            _maxLength = value;
            _editModel.MaxLength = value;
        }
    }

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
    public string? PrefixText
    {
        get => _prefixText;
        set
        {
            if (string.Equals(_prefixText, value, StringComparison.Ordinal)) return;
            _prefixText = value;
            if (MountedArena is { } arena && !_prefixNode.IsNone && arena.IsAlive(_prefixNode))
            {
                arena.SetText(_prefixNode, _prefixText ?? string.Empty);
            }
        }
    }

    /// <summary>Convenience static suffix text rendered when no <see cref="SuffixSlot"/> is supplied.</summary>
    public string? SuffixText
    {
        get => _suffixText;
        set
        {
            if (string.Equals(_suffixText, value, StringComparison.Ordinal)) return;
            _suffixText = value;
            if (MountedArena is { } arena && !_suffixNode.IsNone && arena.IsAlive(_suffixNode))
            {
                arena.SetText(_suffixNode, _suffixText ?? string.Empty);
            }
        }
    }

    /// <summary>True while the inner input node currently holds focus.</summary>
    public bool IsFocused => _focused;

    /// <summary>Inner <see cref="ElementTag.Input"/> node receiving keyboard, focus, and text events.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>Prefix container node if rendered, or <see cref="NodeId.None"/>.</summary>
    public NodeId PrefixNode => _prefixNode;

    /// <summary>Suffix container node if rendered, or <see cref="NodeId.None"/>.</summary>
    public NodeId SuffixNode => _suffixNode;

    /// <summary>Clear button node when <see cref="AllowClear"/> is enabled, or <see cref="NodeId.None"/>.</summary>
    public NodeId ClearButtonNode => _clearBtnNode;

    /// <summary>True when the clear button is currently visible and actionable.</summary>
    public bool IsClearVisible => _allowClear && !_disabled && !_readOnly && _editModel.Text.Length > 0;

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
        get => _editModel.OnPasteImage;
        set => _editModel.OnPasteImage = value;
    }

    /// <summary>Clears the input text if enabled and editable, invoking <see cref="OnClear"/> and <see cref="ValueChanged"/>.</summary>
    public bool Clear()
    {
        if (_disabled || _readOnly || _editModel.Text.Length == 0)
        {
            return false;
        }

        _editModel.SetText(string.Empty, recordUndo: true);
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
        _editModel.IsReadOnly = _readOnly;
        _editModel.MaxLength = _maxLength;

        // Optional Prefix slot / text
        if (PrefixSlot is not null || !string.IsNullOrEmpty(_prefixText))
        {
            _prefixNode = ctx.CreateElement(PrefixSlot is not null ? ElementTag.Div : ElementTag.Text, "ant-input-prefix");
            StyleResolver.SetNodeScope(arena, _prefixNode, AntInputStyles.StyleKey.ScopeId);
            arena.ToggleClass(_prefixNode, AntInputStyles.ClassPrefix, true);
            ref var prefixLayout = ref LayoutStyleTable.Edit(arena, _prefixNode);
            prefixLayout.HasFlexShrink = true;
            prefixLayout.FlexShrink = 0f;
            arena.AppendChild(wrapper, _prefixNode);
            if (PrefixSlot is not null)
            {
                var prefixCtx = ctx.ForChildContainer();
                MountSlot("prefix", ref prefixCtx, _prefixNode, ref disposables);
            }
            else
            {
                arena.SetText(_prefixNode, _prefixText);
            }
        }
        else
        {
            _prefixNode = NodeId.None;
        }

        // Core Input node
        _inputNode = ctx.CreateElement(ElementTag.Input, "ant-input");
        StyleResolver.SetNodeScope(arena, _inputNode, AntInputStyles.StyleKey.ScopeId);
        arena.ToggleClass(_inputNode, AntInputStyles.ClassInput, true);
        ref var inputLayout = ref LayoutStyleTable.Edit(arena, _inputNode);
        inputLayout.MinWidth = LayoutLength.Px(0f);
        inputLayout.HasFlexShrink = true;
        inputLayout.FlexShrink = 1f;
        inputLayout.OverflowX = OverflowMode.Hidden;
        inputLayout.OverflowY = OverflowMode.Hidden;
        arena.AppendChild(wrapper, _inputNode);

        // Clear button (retained node toggled via visibility so AllowClear can toggle dynamically with 0 structural churn)
        _clearBtnNode = ctx.CreateElement(ElementTag.Button, "ant-input-clear-btn");
        StyleResolver.SetNodeScope(arena, _clearBtnNode, AntInputStyles.StyleKey.ScopeId);
        arena.ToggleClass(_clearBtnNode, AntInputStyles.ClassClearBtn, true);
        ref var clearLayout = ref LayoutStyleTable.Edit(arena, _clearBtnNode);
        clearLayout.HasFlexShrink = true;
        clearLayout.FlexShrink = 0f;
        arena.SetTabIndex(_clearBtnNode, -1);
        arena.SetText(_clearBtnNode, "×");
        arena.AppendChild(wrapper, _clearBtnNode);

        // Optional Suffix slot / text
        if (SuffixSlot is not null || !string.IsNullOrEmpty(_suffixText))
        {
            _suffixNode = ctx.CreateElement(SuffixSlot is not null ? ElementTag.Div : ElementTag.Text, "ant-input-suffix");
            StyleResolver.SetNodeScope(arena, _suffixNode, AntInputStyles.StyleKey.ScopeId);
            arena.ToggleClass(_suffixNode, AntInputStyles.ClassSuffix, true);
            ref var suffixLayout = ref LayoutStyleTable.Edit(arena, _suffixNode);
            suffixLayout.HasFlexShrink = true;
            suffixLayout.FlexShrink = 0f;
            arena.AppendChild(wrapper, _suffixNode);
            if (SuffixSlot is not null)
            {
                var suffixCtx = ctx.ForChildContainer();
                MountSlot("suffix", ref suffixCtx, _suffixNode, ref disposables);
            }
            else
            {
                arena.SetText(_suffixNode, _suffixText);
            }
        }
        else
        {
            _suffixNode = NodeId.None;
        }

        ApplyVisualClasses(arena, wrapper);
        ApplyInteractionStates(arena, wrapper, _inputNode);
        ApplyInputDisplay(arena, _inputNode);
        ApplyClearButtonVisibility(arena, _clearBtnNode);

        // Subscribe to TextEditModel changes cleanly
        void OnModelTextChanged()
        {
            ApplyInputDisplay(arena, _inputNode);
            ApplyClearButtonVisibility(arena, _clearBtnNode);
            if (!_suppressModelNotification)
            {
                ValueChanged?.Invoke(_editModel.Text);
            }
        }

        void OnModelCompositionChanged()
        {
            ApplyInputDisplay(arena, _inputNode);
        }

        void OnModelSelectionChanged()
        {
            SyncCaretVisualState(arena, _inputNode, forceActivityBump: true);
        }

        _editModel.TextChanged += OnModelTextChanged;
        _editModel.CompositionChanged += OnModelCompositionChanged;
        _editModel.SelectionChanged += OnModelSelectionChanged;
        disposables.Add(new ActionDisposable(() =>
        {
            _editModel.TextChanged -= OnModelTextChanged;
            _editModel.CompositionChanged -= OnModelCompositionChanged;
            _editModel.SelectionChanged -= OnModelSelectionChanged;
        }));

        AttachEffectiveImeBridge();

        void HandleFocus(RoutedEvent _)
        {
            if (_disabled || !arena.IsAlive(wrapper)) return;
            _focused = true;
            arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, true);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, true);
            StyleResolver.ResolveNode(arena, wrapper);
            SyncCaretVisualState(arena, _inputNode, forceActivityBump: true);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(ComputeCaretRect(arena, _inputNode));
        }

        void HandleBlur(RoutedEvent _)
        {
            if (!arena.IsAlive(wrapper)) return;
            _focused = false;
            arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
            StyleResolver.ResolveNode(arena, wrapper);
            _editModel.EndComposition();
            SyncCaretVisualState(arena, _inputNode);
            (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
        }

        void HandleTextInput(RoutedEvent evt)
        {
            if (_disabled || _readOnly || string.IsNullOrEmpty(evt.Text)) return;
            if (_editModel.HandleTextInput(evt.Text))
            {
                evt.PreventDefault();
            }
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (_disabled || evt.IsDefaultPrevented) return;
            var key = (VirtualKey)evt.KeyCode;
            if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
            {
                OnPressEnter?.Invoke(_editModel.Text);
                return;
            }

            if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
            {
                evt.PreventDefault();
            }
        }

        void HandleClearClick(RoutedEvent evt)
        {
            if (!IsClearVisible) return;
            evt.StopPropagation();
            _ = Clear();
        }

        var inputNode = _inputNode;
        var clearBtnNode = _clearBtnNode;

        void HandleInputPointerDown(RoutedEvent evt)
        {
            if (_disabled || !arena.IsAlive(inputNode)) return;
            var fontSize = arena.GetVisualStyle(inputNode).FontSize;
            if (fontSize <= 0f) fontSize = 14f;
            var vp = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
            ref var box = ref arena.GetBoxModel(inputNode);
            var localX = evt.PointerX - (vp.X + box.Border.Left + box.Padding.Left);
            _ = _editModel.MoveCaretToX(TextMeasurer, localX, fontSize, extendSelection: (evt.Modifiers & KeyModifiers.Shift) != 0);
            SyncCaretVisualState(arena, inputNode, forceActivityBump: true);
        }

        void HandleWrapperPointerDown(RoutedEvent evt)
        {
            if (_disabled || !arena.IsAlive(inputNode)) return;
            if (evt.Target == inputNode || evt.Target == clearBtnNode) return;
            var vpInput = OverlayPositioner.ComputeNodeViewportRect(arena, inputNode);
            var extend = (evt.Modifiers & KeyModifiers.Shift) != 0;
            if (evt.PointerX <= vpInput.X)
            {
                _editModel.MoveHome(extendSelection: extend);
            }
            else
            {
                _editModel.MoveEnd(extendSelection: extend);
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
            if (_focused)
            {
                _focused = false;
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
        if (_focused)
        {
            _focused = false;
            _editModel.EndComposition();
            (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
        }
        _attachedImeBridge = null;
        _inputNode = NodeId.None;
        _prefixNode = NodeId.None;
        _suffixNode = NodeId.None;
        _clearBtnNode = NodeId.None;
        base.OnUnmounting();
    }

    private LayoutRect ComputeCaretRect(NodeArena arena, NodeId inputNode)
        => AntInputEditHelper.ComputeViewportCaretRect(arena, inputNode, _editModel, TextMeasurer);

    private void SyncVisualClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyVisualClasses(MountedArena, RootNode);
        StyleResolver.ResolveNode(MountedArena, RootNode);
    }

    private void SyncInteractionStates()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyInteractionStates(MountedArena, RootNode, _inputNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncInputDisplay()
    {
        if (!IsMountedAlive || MountedArena is null || _inputNode.IsNone || !MountedArena.IsAlive(_inputNode)) return;
        ApplyInputDisplay(MountedArena, _inputNode);
    }

    private void SyncClearButton()
    {
        if (!IsMountedAlive || MountedArena is null || _clearBtnNode.IsNone || !MountedArena.IsAlive(_clearBtnNode)) return;
        ApplyClearButtonVisibility(MountedArena, _clearBtnNode);
    }

    private void ApplyVisualClasses(NodeArena arena, NodeId wrapper)
    {
        arena.ToggleClass(wrapper, AntInputStyles.ClassSm, _size == AntControlSize.Small);
        arena.ToggleClass(wrapper, AntInputStyles.ClassLg, _size == AntControlSize.Large);
        arena.ToggleClass(wrapper, AntInputStyles.ClassStatusWarning, _status == AntFormStatus.Warning);
        arena.ToggleClass(wrapper, AntInputStyles.ClassStatusError, _status == AntFormStatus.Error);
        arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, _focused);
        StyleResolver.SetDataAttribute(arena, wrapper, "data-status", _status switch
        {
            AntFormStatus.Warning => "warning",
            AntFormStatus.Error => "error",
            AntFormStatus.Success => "success",
            _ => null
        });
    }

    private void ApplyInteractionStates(NodeArena arena, NodeId wrapper, NodeId inputNode)
    {
        arena.SetStateFlag(wrapper, ElementStateFlags.Disabled, _disabled);
        arena.ToggleClass(wrapper, AntInputStyles.ClassDisabled, _disabled);
        arena.ToggleClass(wrapper, AntInputStyles.ClassReadOnly, _readOnly);
        if (_disabled)
        {
            arena.ToggleClass(wrapper, AntInputStyles.ClassFocused, false);
            arena.SetStateFlag(wrapper, ElementStateFlags.Focus, false);
        }

        if (!inputNode.IsNone && arena.IsAlive(inputNode))
        {
            arena.SetStateFlag(inputNode, ElementStateFlags.Disabled, _disabled);
            arena.ToggleClass(inputNode, AntInputStyles.ClassDisabled, _disabled);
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(_placeholder) ? _placeholder : "Input"),
            value: _editModel.Text,
            helpText: AriaHelpText,
            isEnabled: !_disabled,
            isFocusable: !_disabled,
            isHidden: AriaHidden ? true : null);
    }

    private void SyncCaretVisualState(NodeArena arena, NodeId inputNode, bool forceActivityBump = false)
    {
        if (inputNode.IsNone || !arena.IsAlive(inputNode)) return;
        var showingPlaceholder = IsShowingPlaceholder;
        var caretIdx = showingPlaceholder ? 0 : _editModel.DisplayCaretIndex;
        var selStart = showingPlaceholder || _editModel.IsComposing ? caretIdx : _editModel.SelectionStart;
        var selEnd = showingPlaceholder || _editModel.IsComposing ? caretIdx : _editModel.SelectionEnd;
        TextInputStateTable.For(arena).UpdateCaretAndSelection(
            arena,
            inputNode,
            caretIdx,
            selStart,
            selEnd,
            showingPlaceholder,
            _readOnly,
            hideCaret: _disabled,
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
