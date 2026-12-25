using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design multi-line text area (<c>ArcTextarea.wowui</c> + <c>ArcTextarea.wowui.cs</c>) supporting
/// grapheme-safe multiline editing via <see cref="TextEditModel"/>, optional auto-resize, and live character count.
/// </summary>
public partial class ArcTextarea : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: true);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcScopedState<int> _highlightThemeVersion = new(0);
    private ArcGlobalToken _globalToken;
    private bool _hasGlobalToken;
    private bool _ownsSyntaxTextStyle;
    private IClipboard? _clipboard;
    private IImeBridge? _imeBridge;
    private IImeBridge? _attachedImeBridge;
    private IDisposable? _imeSubscription;
    private ITextMeasurer? _textMeasurer;
    private NodeId _inputNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Maximum row count when <see cref="AutoResize"/> is enabled.</summary>
    public int MaxRows { get; set; } = 12;

    /// <summary>Underlying multiline text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>
    /// Optional callback invoked on explicit paste (Ctrl+V / Cmd+V) when the clipboard holds an image.
    /// Return <see langword="true"/> to consume the pasted image and suppress duplicate text paste; return <see langword="false"/> to fall back to text.
    /// </summary>
    public Func<ClipboardImage, bool>? OnPasteImage
    {
        get => _editModel.OnPasteImage;
        set => _editModel.OnPasteImage = value;
    }

    /// <summary>Clipboard integration used for Copy/Cut/Paste shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _clipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTextEditHelper.DefaultSharedClipboard;
        set => _clipboard = value;
    }

    /// <summary>Optional IME bridge wired during mount and focus (defaults to ambient OS IME bridge when hosted).</summary>
    public IImeBridge? ImeBridge
    {
        get => _imeBridge ?? InputServicesAmbient.TryGetImeBridge(MountedArena);
        set
        {
            if (ReferenceEquals(_imeBridge, value)) return;
            var prev = _attachedImeBridge ?? _imeBridge;
            if (_focused.Peek()) prev?.EndTextInput();
            _imeSubscription?.Dispose();
            _imeSubscription = null;
            _attachedImeBridge = null;
            _imeBridge = value;
            AttachEffectiveImeBridge();
        }
    }

    /// <summary>Text measurer used for caret positioning (defaults to ambient GPU text measurer when hosted).</summary>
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
            _imeSubscription = _editModel.AttachImeBridge(
                effective,
                () => ArcTextEditHelper.ComputeViewportCaretRect(arena, node, _editModel, TextMeasurer),
                isActive: () => _focused.Peek());
            if (_focused.Peek())
            {
                effective.BeginTextInput(ArcTextEditHelper.ComputeViewportCaretRect(arena, node, _editModel, TextMeasurer));
            }
        }
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the textarea holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Value ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Formatted character counter label (e.g. <c>"12 / 200"</c> or <c>"12"</c>).</summary>
    public string CountLabel
    {
        get
        {
            var len = (Value ?? string.Empty).Length;
            return MaxLength.HasValue
                ? string.Create(CultureInfo.InvariantCulture, $"{len} / {MaxLength.Value}")
                : len.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>True when <see cref="Value"/> has reached <see cref="MaxLength"/>.</summary>
    public bool IsAtMaxLength => MaxLength.HasValue && (Value ?? string.Empty).Length >= MaxLength.Value;

    /// <summary>Computed height in logical pixels honoring <see cref="Rows"/> and <see cref="AutoResize"/>.</summary>
    public float EffectiveHeight
    {
        get
        {
            _ = _editVersion.Value;
            var minRows = Math.Max(1, Rows);
            var effectiveRows = minRows;
            if (AutoResize)
            {
                var text = Value ?? string.Empty;
                var lines = CountLogicalLines(text);
                var cap = Math.Max(minRows, MaxRows);
                effectiveRows = Math.Clamp(lines, minRows, cap);
            }

            var lineHeight = CurrentTheme.Alias.Map.IsCompact ? 18f : 22f;
            var padVertical = CurrentTheme.Alias.Map.IsCompact ? 10f : 14f;
            return effectiveRows * lineHeight + padVertical;
        }
    }

    /// <summary>Clears all text if enabled and editable.</summary>
    public void Clear()
    {
        if (Disabled || ReadOnly) return;
        _editModel.SetText(string.Empty, recordUndo: true);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        _highlightThemeVersion.Attach(ref disposables);
        SyncModelFromValue();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = _inputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = _editModel.Text;
                if (MaxLength.HasValue && MaxLength.Value >= 0)
                {
                    next = ArcTextEditHelper.TruncateGraphemeSafe(next, MaxLength.Value);
                }
                Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(next);
            }

            void OnModelSelectionOrCompositionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(
                        arena,
                        inputNode,
                        _editModel,
                        IsShowingPlaceholder,
                        ReadOnly,
                        forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

            AttachEffectiveImeBridge();

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = _highlightThemeVersion.Value;
                _ = MaxLength;
                _ = ReadOnly;
                _ = Disabled;
                var syntaxLanguage = SyntaxLanguage;
                var decorator = HighlightDecorator;
                if (!_editModel.IsComposing) SyncModelFromValue();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Value ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    SyncSyntaxHighlight(arena, inputNode, raw, showingPlaceholder, syntaxLanguage, decorator);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
                _editModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
                _imeSubscription?.Dispose();
                _imeSubscription = null;
                if (_focused.Peek()) (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
                _attachedImeBridge = null;
                if (_ownsSyntaxTextStyle && arena.IsAlive(inputNode))
                {
                    NodeImageBinding.TryGetPipeline(arena)?.SetNodeTextStyle(inputNode, null);
                    _ownsSyntaxTextStyle = false;
                }
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        _globalToken = global;
        _hasGlobalToken = true;
        var token = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        _highlightThemeVersion.Value = _highlightThemeVersion.Peek() + 1;
    }

    private void SyncSyntaxHighlight(
        NodeArena arena,
        NodeId inputNode,
        string raw,
        bool showingPlaceholder,
        ArcSyntaxLanguage syntaxLanguage,
        ArcTextHighlightDecorator? decorator)
    {
        var wantsHighlight = syntaxLanguage != ArcSyntaxLanguage.PlainText || decorator is not null;
        if (!wantsHighlight || showingPlaceholder || string.IsNullOrEmpty(raw))
        {
            if (_ownsSyntaxTextStyle)
            {
                NodeImageBinding.TryGetPipeline(arena)?.SetNodeTextStyle(inputNode, null);
                _ownsSyntaxTextStyle = false;
            }
            return;
        }

        if (NodeImageBinding.TryGetPipeline(arena) is not { } pipeline)
        {
            return;
        }

        var currentTheme = CurrentTheme;
        var token = _hasGlobalToken
            ? _globalToken
            : ResolveArcToken(in currentTheme, null, out _);
        var computed = StyleResolver.GetComputedStyle(arena, inputNode);
        var fontSize = computed.FontSize > 0f ? computed.FontSize : token.TypeBase;
        var fontFamily = !string.IsNullOrWhiteSpace(computed.FontFamily)
            ? computed.FontFamily
            : (!RootNode.IsNone && arena.IsAlive(RootNode) ? StyleResolver.GetComputedStyle(arena, RootNode).FontFamily : null);
        var lineHeight = computed.LineHeight > 0f ? computed.LineHeight : 0f;

        var paragraphStyle = ArcTextSyntaxStyler.BuildParagraphStyle(
            raw,
            syntaxLanguage,
            in token,
            fontSize,
            lineHeight,
            fontFamily,
            decorator);
        pipeline.SetNodeTextStyle(inputNode, paragraphStyle);
        _ownsSyntaxTextStyle = true;
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Text area"),
            value: _editModel.Text,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromValue()
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
        _editModel.MaxLength = MaxLength;
        var target = Value ?? string.Empty;
        if (MaxLength.HasValue && MaxLength.Value >= 0 && target.Length > MaxLength.Value)
        {
            target = ArcTextEditHelper.TruncateGraphemeSafe(target, MaxLength.Value);
        }
        if (string.Equals(_editModel.Text, target, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            _editModel.SetText(target);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        SyncModelFromValue();
        _focused.Value = true;
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            ArcTextEditHelper.SyncCaretState(arena, _inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
            SyncInputSemantics(arena, _inputNode);
            AttachEffectiveImeBridge();
            (_attachedImeBridge ?? ImeBridge)?.BeginTextInput(ArcTextEditHelper.ComputeViewportCaretRect(arena, _inputNode, _editModel, TextMeasurer));
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
        (_attachedImeBridge ?? ImeBridge)?.EndTextInput();
        if (MountedArena is { } arena && !_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromValue();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled || evt.IsDefaultPrevented) return;
        SyncModelFromValue();
        var key = (VirtualKey)evt.KeyCode;
        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _inputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }

    private static int CountLogicalLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 1;
        var count = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') count++;
        }
        return count;
    }
}
