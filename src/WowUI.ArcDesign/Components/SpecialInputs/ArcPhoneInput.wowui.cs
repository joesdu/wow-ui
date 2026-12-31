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
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<bool> _dropdownOpen = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcPopupPortalHost _popupHost = new("ArcPhoneInputPopup")
    {
        AutoSizeWidth = true,
        AutoSizeHeight = true,
        EstimatedWidth = 220f,
        EstimatedHeight = 220f
    };
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private NodeId _wrapperNode = NodeId.None;
    private NodeId _popupNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Optional external <see cref="PortalOverlayManager"/>; automatically discovers ambient manager when unset.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get => _popupHost.ExplicitManager;
        set => _popupHost.ExplicitManager = value;
    }

    /// <summary>Optional explicit viewport bounds used for anchor flip/shift calculations.</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Active portal overlay entry while open, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay => _popupHost.ActiveOverlay;

    /// <summary>Selectable country dial codes (defaults to a curated international list).</summary>
    public IReadOnlyList<ArcDialCodeOption> DialCodeOptions { get; set; } = DefaultDialCodes;

    /// <summary>Underlying text editing model for the subscriber number portion.</summary>
    public TextEditModel EditModel { get; } = new(isMultiline: false);

    /// <summary>Clipboard integration used by editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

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
            var raw = EditModel.IsComposing ? EditModel.DisplayText : (Number ?? string.Empty);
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
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        _popupHost.Attach(
            arena,
            rootNode,
            ref disposables,
            isOpen: () => IsDropdownOpen,
            getPopupNode: () => _popupNode,
            getAnchorNode: () => !_wrapperNode.IsNone ? _wrapperNode : rootNode,
            getViewportRect: () => ResolveViewportRect(ViewportRect),
            refreshPopup: (a, popup) =>
            {
                var theme = CurrentTheme;
                var global = ResolveArcToken(in theme, ResolveActiveConfigProvider(), out _);
                var token = ArcFieldToken.FromGlobal(in global);
                ApplyExtendedLayoutTree(a, popup, in token);
                StyleResolver.ResolveTree(a, popup);
            },
            onDismissed: CloseDropdown,
            isBlocked: () => Disabled || ReadOnly || AmbientDisabled);

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = EditModel.Text;
                Number = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnChange?.Invoke(FullNumber);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            EditModel.TextChanged += OnModelTextChanged;
            EditModel.SelectionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = DialCode;
                _ = ReadOnly;
                _ = Disabled;
                if (!EditModel.IsComposing) SyncModelFromNumber();
                var raw = EditModel.IsComposing ? EditModel.DisplayText : (Number ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, ReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelTextChanged;
                EditModel.SelectionChanged -= OnModelSelectionChanged;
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
        _popupHost.RefreshTheme(arena, (a, popup) =>
        {
            ApplyExtendedLayoutTree(a, popup, in token);
            StyleResolver.ResolveTree(a, popup);
        });
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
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
        EditModel.IsReadOnly = Disabled || ReadOnly;
        var target = Number ?? string.Empty;
        if (string.Equals(EditModel.Text, target, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            EditModel.SetText(target);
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
        EditModel.EndComposition();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
        var filtered = ArcTextEditHelper.FilterChars(evt.Text, ArcTextEditHelper.IsPhoneChar);
        if (filtered.Length > 0 && EditModel.HandleTextInput(filtered))
        {
            evt.PreventDefault();
        }
    }

    private void HandleRootKeyDown(RoutedEvent evt)
    {
        if (Disabled || evt.IsDefaultPrevented) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && _dropdownOpen.Peek())
        {
            evt.PreventDefault();
            CloseDropdown();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled || evt.IsDefaultPrevented) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && _dropdownOpen.Peek())
        {
            evt.PreventDefault();
            CloseDropdown();
            return;
        }

        if (EditModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandlePointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || InputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, ReadOnly);
    }
}
