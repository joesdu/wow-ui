using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Country dial-code entry presented in <see cref="ArcPhoneInput"/>'s selector dropdown.</summary>
public sealed record ArcDialCodeOption(string CountryCode, string CountryName, string DialCode);

/// <summary>
/// Arc Design international phone input (<c>ArcPhoneInput.wowui</c> + <c>ArcPhoneInput.wowui.cs</c>)
/// pairing a country dial-code selector with a filtered phone number text input and computed <see cref="FullNumber"/>.
/// </summary>
public partial class ArcPhoneInput : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private static readonly IReadOnlyList<ArcDialCodeOption> DefaultDialCodes =
    [
        new("US", "United States", "+1"),
        new("CN", "China", "+86"),
        new("GB", "United Kingdom", "+44"),
        new("DE", "Germany", "+49"),
        new("FR", "France", "+33"),
        new("JP", "Japan", "+81"),
        new("KR", "South Korea", "+82"),
        new("SG", "Singapore", "+65"),
        new("AU", "Australia", "+61"),
        new("IN", "India", "+91"),
        new("CA", "Canada", "+1"),
        new("BR", "Brazil", "+55")
    ];

    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<bool> _dropdownOpen = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private NodeId _inputNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Selectable country dial codes (defaults to a curated international list).</summary>
    public IReadOnlyList<ArcDialCodeOption> DialCodeOptions { get; set; } = DefaultDialCodes;

    /// <summary>Underlying text editing model for the subscriber number portion.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the phone number input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True while the country dial-code dropdown is open.</summary>
    public bool IsDropdownOpen => _dropdownOpen.Value;

    /// <summary>Combined international phone number (<c>"{DialCode} {Number}"</c>), or empty when <see cref="Number"/> is blank.</summary>
    public string FullNumber
    {
        get
        {
            var trimmed = (Number ?? string.Empty).Trim();
            if (trimmed.Length == 0) return string.Empty;
            var code = (DialCode ?? string.Empty).Trim();
            return code.Length == 0 ? trimmed : $"{code} {trimmed}";
        }
    }

    /// <summary>True when placeholder hint text is currently displayed.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Number ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Toggles visibility of the country dial-code dropdown.</summary>
    public void ToggleDropdown()
    {
        if (Disabled || ReadOnly) return;
        _dropdownOpen.Value = !_dropdownOpen.Peek();
    }

    /// <summary>Closes the country dial-code dropdown.</summary>
    public void CloseDropdown() => _dropdownOpen.Value = false;

    /// <summary>Selects <paramref name="dialCode"/>, closes the dropdown, and notifies <see cref="OnDialCodeChange"/> and <see cref="OnChange"/>.</summary>
    public void SelectDialCode(string dialCode)
    {
        if (Disabled || ReadOnly || string.IsNullOrWhiteSpace(dialCode)) return;
        var next = dialCode.Trim();
        _dropdownOpen.Value = false;
        if (string.Equals(DialCode, next, StringComparison.Ordinal)) return;
        DialCode = next;
        OnDialCodeChange?.Invoke(next);
        OnChange?.Invoke(FullNumber);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _dropdownOpen.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromNumber();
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
                Number = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(FullNumber);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = DialCode;
                _ = ReadOnly;
                _ = Disabled;
                if (!_editModel.IsComposing) SyncModelFromNumber();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Number ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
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
        var token = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Phone number"),
            value: FullNumber,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelFromNumber()
    {
        _editModel.IsReadOnly = Disabled || ReadOnly;
        var target = Number ?? string.Empty;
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
        _dropdownOpen.Value = false;
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        var filtered = ArcTextEditHelper.FilterChars(evt.Text, ArcTextEditHelper.IsPhoneChar);
        if (filtered.Length > 0 && _editModel.HandleTextInput(filtered))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && _dropdownOpen.Peek())
        {
            evt.PreventDefault();
            CloseDropdown();
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, _clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _inputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, _textMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }
}
