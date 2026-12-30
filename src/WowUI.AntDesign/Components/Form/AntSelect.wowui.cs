using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Typed selectable option item for <see cref="AntSelect{TValue}"/>.</summary>
public readonly record struct AntSelectOption<TValue>(TValue Value, string Label, bool Disabled = false);

/// <summary>Non-generic CSS-in-C# stylesheet factory for <see cref="AntSelect{TValue}"/>.</summary>
public static partial class AntSelectStyles
{
    public static readonly ushort ClassSelect = CssAtomRegistry.Intern("ant-select");
    public static readonly ushort ClassSm = CssAtomRegistry.Intern("ant-select-sm");
    public static readonly ushort ClassLg = CssAtomRegistry.Intern("ant-select-lg");
    public static readonly ushort ClassOpen = CssAtomRegistry.Intern("ant-select-open");
    public static readonly ushort ClassFocused = CssAtomRegistry.Intern("ant-select-focused");
    public static readonly ushort ClassDisabled = CssAtomRegistry.Intern("ant-select-disabled");
    public static readonly ushort ClassStatusWarning = CssAtomRegistry.Intern("ant-select-status-warning");
    public static readonly ushort ClassStatusError = CssAtomRegistry.Intern("ant-select-status-error");
    public static readonly ushort ClassSelectionText = CssAtomRegistry.Intern("ant-select-selection-item");
    public static readonly ushort ClassPlaceholder = CssAtomRegistry.Intern("ant-select-selection-placeholder");
    public static readonly ushort ClassClearBtn = CssAtomRegistry.Intern("ant-select-clear");
    public static readonly ushort ClassArrow = CssAtomRegistry.Intern("ant-select-arrow");
    public static readonly ushort ClassDropdown = CssAtomRegistry.Intern("ant-select-dropdown");
    public static readonly ushort ClassSearchInput = CssAtomRegistry.Intern("ant-select-search-input");
    public static readonly ushort ClassOptionList = CssAtomRegistry.Intern("ant-select-item-list");
    public static readonly ushort ClassOption = CssAtomRegistry.Intern("ant-select-item-option");
    public static readonly ushort ClassOptionActive = CssAtomRegistry.Intern("ant-select-item-option-active");
    public static readonly ushort ClassOptionSelected = CssAtomRegistry.Intern("ant-select-item-option-selected");
    public static readonly ushort ClassOptionDisabled = CssAtomRegistry.Intern("ant-select-item-option-disabled");
    public static readonly ushort ClassEmpty = CssAtomRegistry.Intern("ant-select-empty");

    private static readonly StyleSelector SelWarningFocused = AntSelectorHelpers.Classes(ClassSelect, ClassStatusWarning, ClassFocused);
    private static readonly StyleSelector SelWarningOpen = AntSelectorHelpers.Classes(ClassSelect, ClassStatusWarning, ClassOpen);
    private static readonly StyleSelector SelErrorFocused = AntSelectorHelpers.Classes(ClassSelect, ClassStatusError, ClassFocused);
    private static readonly StyleSelector SelErrorOpen = AntSelectorHelpers.Classes(ClassSelect, ClassStatusError, ClassOpen);
    private static readonly StyleSelector SelOptionSelectedActive = AntSelectorHelpers.Classes(ClassOption, ClassOptionSelected, ClassOptionActive);

    public static ResolvedStyleSheet Generate(in SelectToken token)
    {
        var t = token;
        var a = t.Alias;
        var transparent = new ColorRgba(0, 0, 0, 0);
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        // Trigger selector box
        css.Rule(ClassSelect)
            .FlexRow()
            .AlignCenter()
            .Gap(a.PaddingXXS)
            .Height(t.ControlHeight)
            .Padding(0f, MathF.Max(0f, a.PaddingSM - a.LineWidth))
            .Background(t.SelectorBg)
            .Border(a.LineWidth, a.ColorBorder)
            .BorderRadius(t.BorderRadius)
            .Color(a.ColorText)
            .FontSize(a.FontSize)
            .LineHeight(a.LineHeight)
            .When(ElementStateFlags.Hover, r => r.BorderColor(a.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r
                .Background(a.ColorBgContainerDisabled)
                .BorderColor(a.ColorBorder)
                .Color(a.ColorTextDisabled));

        css.Rule(ClassSelect, ClassSm)
            .Height(t.ControlHeightSM)
            .Padding(0f, MathF.Max(0f, a.PaddingXS - a.LineWidth))
            .BorderRadius(a.BorderRadiusSM);

        css.Rule(ClassSelect, ClassLg)
            .Height(t.ControlHeightLG)
            .FontSize(a.FontSizeLG)
            .BorderRadius(a.BorderRadiusLG);

        css.Rule(ClassSelect, ClassFocused)
            .BorderColor(a.ColorPrimary)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.ControlOutlineWidth, a.ControlOutline));

        css.Rule(ClassSelect, ClassOpen)
            .BorderColor(a.ColorPrimary)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.ControlOutlineWidth, a.ControlOutline));

        css.Rule(ClassSelect, ClassStatusWarning)
            .BorderColor(a.ColorWarning);

        css.Rule(SelWarningFocused)
            .BorderColor(a.ColorWarning)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.ControlOutlineWidth, a.ColorWarningOutline));

        css.Rule(SelWarningOpen)
            .BorderColor(a.ColorWarning)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.ControlOutlineWidth, a.ColorWarningOutline));

        css.Rule(ClassSelect, ClassStatusError)
            .BorderColor(a.ColorError);

        css.Rule(SelErrorFocused)
            .BorderColor(a.ColorError)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.ControlOutlineWidth, a.ColorErrorOutline));

        css.Rule(SelErrorOpen)
            .BorderColor(a.ColorError)
            .BoxShadow(new BoxShadowLayer(0f, 0f, 0f, a.ControlOutlineWidth, a.ColorErrorOutline));

        css.Rule(ClassSelect, ClassDisabled)
            .Background(a.ColorBgContainerDisabled)
            .BorderColor(a.ColorBorder)
            .Color(a.ColorTextDisabled)
            .BoxShadow(BoxShadowToken.None);

        css.Rule(ClassSelectionText)
            .FlexGrow(1f)
            .Color(a.ColorText)
            .WhiteSpaceNoWrap()
            .TextOverflowEllipsis();

        css.Rule(ClassSelectionText, ClassPlaceholder)
            .Color(a.ColorTextPlaceholder);

        css.Rule(ClassSelectionText, ClassDisabled)
            .Color(a.ColorTextDisabled);

        css.Rule(ClassClearBtn)
            .Background(t.ClearBg)
            .Color(a.ColorTextQuaternary)
            .FontSize(a.FontSizeSM)
            .Padding(0f, 2f)
            .When(ElementStateFlags.Hover, r => r.Color(a.ColorTextTertiary));

        css.Rule(ClassArrow)
            .Color(a.ColorTextQuaternary)
            .FontSize(10f);

        // Dropdown popup card mounted inside PortalOverlayManager
        css.Rule(ClassDropdown)
            .FlexColumn()
            .Padding(a.PaddingXXS)
            .Background(t.DropdownBg)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .BorderRadius(t.DropdownBorderRadius)
            .BoxShadow(t.DropdownShadow)
            .Color(a.ColorText)
            .FontSize(t.OptionFontSize)
            .LineHeight(t.OptionLineHeight);

        css.Rule(ClassSearchInput)
            .FlexRow()
            .AlignCenter()
            .Height(t.ControlHeightSM)
            .Padding(0f, a.PaddingXS)
            .LineHeight(1f)
            .Margin(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(0f), CssLength.Px(a.PaddingXXS), CssLength.Px(0f)))
            .Background(t.SelectorBg)
            .Border(a.LineWidth, a.ColorBorder)
            .BorderRadius(a.BorderRadiusSM)
            .Color(a.ColorText)
            .FontSize(a.FontSize)
            .When(ElementStateFlags.Focus, r => r.BorderColor(a.ColorPrimary));

        css.Rule(ClassOptionList)
            .FlexColumn();

        css.Rule(ClassOption)
            .FlexRow()
            .AlignCenter()
            .Height(t.OptionHeight)
            .Padding(t.OptionPaddingVertical, t.OptionPaddingHorizontal)
            .BorderRadius(a.BorderRadiusSM)
            .Background(transparent)
            .Color(a.ColorText)
            .FontSize(t.OptionFontSize)
            .FontWeight(400)
            .When(ElementStateFlags.Hover, r => r.Background(t.OptionActiveBg));

        css.Rule(ClassOption, ClassOptionActive)
            .Background(t.OptionActiveBg);

        css.Rule(ClassOption, ClassOptionSelected)
            .Background(t.OptionSelectedBg)
            .Color(t.OptionSelectedColor)
            .FontWeight(t.OptionSelectedFontWeight);

        css.Rule(SelOptionSelectedActive)
            .Background(t.OptionSelectedBg)
            .Color(t.OptionSelectedColor)
            .FontWeight(t.OptionSelectedFontWeight);

        css.Rule(ClassOption, ClassOptionDisabled)
            .Background(transparent)
            .Color(a.ColorTextDisabled);

        css.Rule(ClassEmpty)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(a.PaddingSM, a.PaddingSM)
            .Color(a.ColorTextDescription)
            .FontSize(a.FontSize);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 Select dropdown component combining a trigger box with an anchor-positioned
/// <see cref="PortalOverlayManager"/> + <see cref="OverlayPositioner"/> popup menu.
/// Supports typed <see cref="Options"/>, <see cref="Value"/>/<see cref="SelectedLabel"/>, <see cref="Placeholder"/>,
/// <see cref="AllowClear"/>, live <see cref="ShowSearch"/> filtering, Up/Down/Enter/Esc keyboard navigation,
/// and click-outside dismissal without click leakage.
/// </summary>
public sealed partial class AntSelect<TValue> : IAntFormStatusTarget
{
    private readonly List<AntSelectOption<TValue>> _filteredOptions = [];
    private readonly List<NodeId> _optionNodes = [];
    private readonly TextEditModel _searchModel = new();
    private TValue? _value;
    private bool _hasValueAssigned;
    private string _searchText = string.Empty;
    private bool _focused;
    private SelectToken _activeToken;
    private bool _hasToken;
    private PortalOverlayManager? _ownedOverlayManager;
    private NodeId _arrowNode = NodeId.None;
    private NodeId _optionListNode = NodeId.None;
    private NodeId _emptyNode = NodeId.None;

    /// <summary>Selectable options displayed in the dropdown menu.</summary>
    public IReadOnlyList<AntSelectOption<TValue>> Options
    {
        get;
        set
        {
            field = value ?? [];
            if (_hasValueAssigned && !HasValue && HasMatchingOption(_value))
            {
                HasValue = true;
            }
            RebuildFilteredOptions();
            SyncTriggerDisplay();
            if (IsOpen)
            {
                RebuildOpenOptionNodes();
            }
        }
    } = [];

    /// <summary>Currently selected value (or <c>default</c> when unselected).</summary>
    public TValue? Value
    {
        get => _value;
        set
        {
            _value = value;
            _hasValueAssigned = true;
            HasValue = default(TValue) is null
                ? (value is not null || HasMatchingOption(value))
                : (!Comparer.Equals(value!, default!) || HasMatchingOption(value));
            SyncTriggerDisplay();
            SyncClearButton();
            if (IsOpen)
            {
                SyncOptionNodeStates();
            }
        }
    }

    /// <summary>True when a selection is active.</summary>
    public bool HasValue { get; private set; }

    /// <summary>Display label of the currently selected option, or <see langword="null"/> when unselected.</summary>
    public string? SelectedLabel
    {
        get
        {
            if (!HasValue) return null;
            for (var i = 0; i < Options.Count; i++)
            {
                if (Comparer.Equals(_value!, Options[i].Value))
                {
                    return Options[i].Label;
                }
            }
            return _value?.ToString();
        }
    }

    /// <summary>Muted hint text shown when no option is selected.</summary>
    public string? Placeholder { get; set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            SyncTriggerDisplay();
        } }

    /// <summary>Displays a clear (<c>×</c>) button when an option is selected and enabled.</summary>
    public bool AllowClear { get; set { if (field == value) return; field = value; SyncClearButton(); } }

    /// <summary>Enables live text search filtering inside the open dropdown.</summary>
    public bool ShowSearch { get; set; }

    /// <summary>Current search filter query string (cleared automatically when the dropdown closes).</summary>
    public string SearchText
    {
        get => _searchText;
        set => SetSearchText(value ?? string.Empty);
    }

    /// <summary>Optional custom option filter predicate; defaults to case-insensitive label substring match.</summary>
    public Func<string, AntSelectOption<TValue>, bool>? FilterOption { get; set; }

    /// <summary>Text displayed when no options match the active search filter.</summary>
    public string EmptyText { get; set => field = value ?? "No Data"; } = "No Data";

    /// <summary>Control height preset.</summary>
    public AntControlSize Size { get; set { if (field == value) return; field = value; SyncTriggerClasses(); } } = AntControlSize.Middle;

    /// <summary>Validation status highlight (<c>Default</c>/<c>Warning</c>/<c>Error</c>).</summary>
    public AntFormStatus Status { get; set { if (field == value) return; field = value; SyncTriggerClasses(); } } = AntFormStatus.Default;

    /// <summary>Disables opening, clearing, and keyboard selection.</summary>
    public bool Disabled { get; set
        {
            if (field == value) return;
            field = value;
            if (field)
            {
                _focused = false;
                if (IsOpen)
                {
                    _ = CloseDropdown(OverlayDismissReason.Programmatic);
                }
            }
            SyncTriggerClasses();
            SyncClearButton();
        } }

    /// <summary>Preferred popup placement evaluated by <see cref="OverlayPositioner"/> (default <see cref="OverlayPlacement.BottomLeft"/>).</summary>
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.BottomLeft;

    /// <summary>Viewport bounds passed to <see cref="OverlayPositioner"/> (auto-detected from live root bounds when unset; overridden by <see cref="ViewportRectProvider"/> when set).</summary>
    public LayoutRect ViewportRect { get; set; }

    /// <summary>Optional dynamic viewport provider queried whenever the dropdown opens or repositions.</summary>
    public Func<LayoutRect>? ViewportRectProvider { get; set; }

    /// <summary>Optional fixed dropdown width override (defaults to the trigger's laid-out width).</summary>
    public float? DropdownWidth { get; set; }

    /// <summary>Shared <see cref="PortalOverlayManager"/> hosting the dropdown popup.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Value equality comparer used to match <see cref="Value"/> against <see cref="Options"/>.</summary>
    public IEqualityComparer<TValue> Comparer { get; set => field = value ?? EqualityComparer<TValue>.Default; } = EqualityComparer<TValue>.Default;

    /// <summary>True while the dropdown overlay is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Currently highlighted index within <see cref="FilteredOptions"/>, or <c>-1</c> if none.</summary>
    public int ActiveOptionIndex { get; private set; } = -1;

    /// <summary>Current filtered option list honoring <see cref="SearchText"/>.</summary>
    public IReadOnlyList<AntSelectOption<TValue>> FilteredOptions => _filteredOptions;

    /// <summary>Active <see cref="OverlayEntry"/> while open, or <see langword="null"/> when closed.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Most recent <see cref="OverlayPlacementResult"/> computed by <see cref="OverlayPositioner"/> while open.</summary>
    public OverlayPlacementResult? LastPlacementResult => ActiveOverlay?.PlacementResult;

    /// <summary>Selection label / placeholder node inside the trigger.</summary>
    public NodeId SelectionTextNode { get; private set; } = NodeId.None;

    /// <summary>Clear button node inside the trigger.</summary>
    public NodeId ClearButtonNode { get; private set; } = NodeId.None;

    /// <summary>Dropdown card node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId DropdownNode { get; private set; } = NodeId.None;

    /// <summary>Live search input node inside the dropdown while <see cref="ShowSearch"/> and <see cref="IsOpen"/> are true.</summary>
    public NodeId SearchInputNode { get; private set; } = NodeId.None;

    /// <summary>Currently mounted option nodes inside the open dropdown.</summary>
    public IReadOnlyList<NodeId> OptionNodes => _optionNodes;

    /// <summary>True when the clear button is currently visible and actionable.</summary>
    public bool IsClearVisible => AllowClear && !Disabled && HasValue;

    /// <summary>Callback invoked when the selected value changes or is cleared.</summary>
    public Action<TValue?>? ValueChanged { get; set; }

    /// <summary>Callback invoked when cleared via <see cref="Clear"/> or the clear button.</summary>
    public Action? OnClear { get; set; }

    /// <summary>Callback invoked whenever the dropdown opens or closes.</summary>
    public Action<bool>? OpenChanged { get; set; }

    /// <summary>Callback invoked whenever <see cref="SearchText"/> changes.</summary>
    public Action<string>? OnSearch { get; set; }

    /// <summary>Clears the active selection when enabled and selected.</summary>
    public bool Clear()
    {
        if (Disabled || !HasValue) return false;
        _value = default;
        _hasValueAssigned = false;
        HasValue = false;
        SyncTriggerDisplay();
        SyncClearButton();
        if (IsOpen)
        {
            SyncOptionNodeStates();
        }
        OnClear?.Invoke();
        ValueChanged?.Invoke(default);
        return true;
    }

    /// <summary>Toggles the dropdown popup open or closed.</summary>
    public bool ToggleDropdown() => IsOpen ? CloseDropdown() : OpenDropdown();

    /// <summary>Opens the dropdown popup via <see cref="PortalOverlayManager.OpenAnchored"/> and <see cref="OverlayPositioner"/>.</summary>
    public bool OpenDropdown()
    {
        if (Disabled || !IsMountedAlive || MountedArena is null) return false;
        if (IsOpen) return true;

        var arena = MountedArena;
        var manager = ResolveOverlayManager(arena);
        var token = GetEffectiveToken();

        EnsureSelectStyleRegistered(arena, in token);
        RebuildFilteredOptions();
        ActiveOptionIndex = FindInitialActiveIndex();

        var viewport = GetEffectiveViewportRect();
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(arena, RootNode);
        var popupWidth = DropdownWidth ?? MathF.Max(180f, anchorRect.Width > 1f ? anchorRect.Width : 200f);
        var popupHeight = ComputePopupHeight(in token);

        var overlay = manager.OpenAnchored(
            kind: OverlayKind.Dropdown,
            anchorNode: RootNode,
            viewportRect: viewport,
            popupWidth: popupWidth,
            popupHeight: popupHeight,
            placement: Placement,
            offset: 4f,
            viewportPadding: 8f,
            autoFlip: true,
            autoShift: true,
            dismissOnClickOutside: true,
            dismissOnEscape: true,
            restoreFocusOnClose: true,
            renderContent: (ref ComponentMountContext ctx, NodeId contentParent, NodeId insertBefore, ref DisposableBag overlayDisposables) =>
            {
                MountDropdownContent(ref ctx, contentParent, insertBefore, ref overlayDisposables, in token, popupWidth);
            },
            onClosed: (_, _) => HandleOverlayClosed());

        ActiveOverlay = overlay;
        IsOpen = overlay.IsOpen;
        if (!IsOpen)
        {
            return false;
        }

        SyncTriggerClasses();
        if (!_arrowNode.IsNone && arena.IsAlive(_arrowNode))
        {
            arena.SetText(_arrowNode, "▲");
        }

        if (ShowSearch && !SearchInputNode.IsNone && arena.IsAlive(SearchInputNode) && manager.FocusManager is { } fm)
        {
            _ = fm.Focus(SearchInputNode, FocusOrigin.Programmatic);
        }

        OpenChanged?.Invoke(true);
        return true;
    }

    /// <summary>Closes the dropdown popup if currently open.</summary>
    public bool CloseDropdown(OverlayDismissReason reason = OverlayDismissReason.Programmatic)
    {
        if (!IsOpen) return false;

        if (ActiveOverlay is { IsOpen: true } entry)
        {
            return entry.Close(reason);
        }

        HandleOverlayClosed();
        return true;
    }

    /// <summary>Updates the live search filter query and refreshes visible dropdown options.</summary>
    public void SetSearchText(string text)
    {
        var next = text ?? string.Empty;
        if (string.Equals(_searchText, next, StringComparison.Ordinal)) return;
        _searchText = next;
        if (!string.Equals(_searchModel.Text, next, StringComparison.Ordinal))
        {
            _searchModel.SetText(next);
        }

        RebuildFilteredOptions();
        ActiveOptionIndex = FindFirstEnabledFilteredIndex();
        OnSearch?.Invoke(_searchText);

        if (IsOpen)
        {
            RebuildOpenOptionNodes();
            RepositionDropdown();
        }
    }

    /// <summary>Selects the option at <paramref name="filteredIndex"/> within <see cref="FilteredOptions"/> and closes the dropdown.</summary>
    public bool SelectOption(int filteredIndex)
    {
        if (Disabled || filteredIndex < 0 || filteredIndex >= _filteredOptions.Count) return false;
        var opt = _filteredOptions[filteredIndex];
        if (opt.Disabled) return false;

        var changed = !HasValue || !Comparer.Equals(_value!, opt.Value);
        _value = opt.Value;
        HasValue = true;
        SyncTriggerDisplay();
        SyncClearButton();
        _ = CloseDropdown(OverlayDismissReason.Programmatic);

        if (changed)
        {
            ValueChanged?.Invoke(_value);
        }

        return true;
    }

    /// <summary>Recomputes dropdown coordinates via <see cref="OverlayPositioner"/> against the live anchor position.</summary>
    public void RepositionDropdown(LayoutRect? viewportRect = null)
    {
        if (!IsOpen || ActiveOverlay is null || !ActiveOverlay.IsOpen || !IsMountedAlive || MountedArena is null)
        {
            return;
        }

        var manager = OverlayManager ?? PortalOverlayManager.TryGetForArena(MountedArena) ?? _ownedOverlayManager;
        if (manager is null) return;

        var token = GetEffectiveToken();
        var viewport = viewportRect ?? GetEffectiveViewportRect();
        var anchorRect = OverlayPositioner.ComputeNodeViewportRect(MountedArena, RootNode);
        var popupWidth = DropdownWidth ?? MathF.Max(180f, anchorRect.Width > 1f ? anchorRect.Width : 200f);
        var popupHeight = ComputePopupHeight(in token);

        if (!DropdownNode.IsNone && MountedArena.IsAlive(DropdownNode))
        {
            LayoutStyleTable.Edit(MountedArena, DropdownNode).Width = LayoutLength.Px(popupWidth);
        }

        _ = manager.RepositionToAnchor(
            ActiveOverlay,
            viewport,
            placement: Placement,
            popupWidth: popupWidth,
            popupHeight: popupHeight);
    }

    /// <summary>Applies an explicit <see cref="SelectToken"/> (e.g. from <see cref="SelectTokenPatch"/>).</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        in SelectToken token,
        StyleSheetCache cache,
        uint componentTokenHash = 0u)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);
        if (RootNode.IsNone || !arena.IsAlive(RootNode)) return;

        RecordTheme(in theme);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntSelectStyles.StyleKey, in token, componentTokenHash, AntSelectStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            StyleResolver.ResolveTree(arena, RootNode);
            if (IsOpen && !DropdownNode.IsNone && arena.IsAlive(DropdownNode))
            {
                StyleResolver.ResolveTree(arena, DropdownNode);
            }
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var trigger = rootNode;
        var arena = ctx.Arena;
        RebuildFilteredOptions();

        SelectionTextNode = ctx.CreateText(trigger, string.Empty, "ant-select-selection");
        StyleResolver.SetNodeScope(arena, SelectionTextNode, AntSelectStyles.StyleKey.ScopeId);
        arena.ToggleClass(SelectionTextNode, AntSelectStyles.ClassSelectionText, true);
        ref var selExt = ref LayoutStyleTable.Edit(arena, SelectionTextNode);
        selExt.MinWidth = LayoutLength.Px(0f);
        selExt.OverflowX = OverflowMode.Hidden;

        ClearButtonNode = ctx.CreateElement(ElementTag.Button, "ant-select-clear");
        StyleResolver.SetNodeScope(arena, ClearButtonNode, AntSelectStyles.StyleKey.ScopeId);
        arena.ToggleClass(ClearButtonNode, AntSelectStyles.ClassClearBtn, true);
        arena.SetTabIndex(ClearButtonNode, -1);
        arena.SetText(ClearButtonNode, "×");
        arena.AppendChild(trigger, ClearButtonNode);

        _arrowNode = ctx.CreateText(trigger, "▼", "ant-select-arrow");
        StyleResolver.SetNodeScope(arena, _arrowNode, AntSelectStyles.StyleKey.ScopeId);
        arena.ToggleClass(_arrowNode, AntSelectStyles.ClassArrow, true);

        ApplyTriggerClasses(arena, trigger);
        ApplyTriggerDisplay(arena);
        ApplyClearButtonVisibility(arena);

        void HandleTriggerClick(RoutedEvent evt)
        {
            if (Disabled) return;
            evt.StopPropagation();
            _ = ToggleDropdown();
        }

        void HandleClearClick(RoutedEvent evt)
        {
            if (!IsClearVisible) return;
            evt.StopPropagation();
            _ = Clear();
        }

        void HandleFocus(RoutedEvent evt)
        {
            _ = evt;
            if (Disabled || !arena.IsAlive(trigger)) return;
            _focused = true;
            ApplyTriggerClasses(arena, trigger);
            StyleResolver.ResolveNode(arena, trigger);
        }

        void HandleBlur(RoutedEvent evt)
        {
            _ = evt;
            if (!arena.IsAlive(trigger)) return;
            _focused = false;
            ApplyTriggerClasses(arena, trigger);
            StyleResolver.ResolveNode(arena, trigger);
        }

        void HandleKeyDown(RoutedEvent evt)
        {
            if (Disabled) return;
            HandleNavigationKeyDown(evt, fromSearchInput: false);
        }

        var clearBtnNode = ClearButtonNode;
        arena.AddEventListener(trigger, EventKind.Click, HandleTriggerClick);
        arena.AddEventListener(trigger, EventKind.Focus, HandleFocus);
        arena.AddEventListener(trigger, EventKind.Blur, HandleBlur);
        arena.AddEventListener(trigger, EventKind.KeyDown, HandleKeyDown);
        arena.AddEventListener(clearBtnNode, EventKind.Click, HandleClearClick);

        disposables.Add(new ActionDisposable(() =>
        {
            if (arena.IsAlive(trigger))
            {
                arena.RemoveEventListener(trigger, EventKind.Click, HandleTriggerClick);
                arena.RemoveEventListener(trigger, EventKind.Focus, HandleFocus);
                arena.RemoveEventListener(trigger, EventKind.Blur, HandleBlur);
                arena.RemoveEventListener(trigger, EventKind.KeyDown, HandleKeyDown);
            }
            if (arena.IsAlive(clearBtnNode))
            {
                arena.RemoveEventListener(clearBtnNode, EventKind.Click, HandleClearClick);
            }
        }));

        BindConfigThemeIfPresent(arena, trigger, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Select ?? default;
        var token = SelectToken.FromAlias(theme.Alias, in patch);
        _activeToken = token;
        _hasToken = true;

        var handle = cache.GetOrCreate(in theme, AntSelectStyles.StyleKey, in token, patch.GetHash(), AntSelectStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (IsOpen && !DropdownNode.IsNone && arena.IsAlive(DropdownNode))
            {
                StyleResolver.ResolveTree(arena, DropdownNode);
            }
        }
    }

    protected override void OnUnmounting()
    {
        if (IsOpen)
        {
            _ = CloseDropdown(OverlayDismissReason.Programmatic);
        }
        if (_ownedOverlayManager is not null)
        {
            var ownedLayerRoot = _ownedOverlayManager.OverlayLayerRoot;
            var ownedArena = _ownedOverlayManager.Arena;
            _ownedOverlayManager.Dispose();
            _ownedOverlayManager = null;
            if (!ownedLayerRoot.IsNone && ownedArena.IsAlive(ownedLayerRoot))
            {
                ownedArena.DestroySubtree(ownedLayerRoot);
            }
        }

        SelectionTextNode = NodeId.None;
        ClearButtonNode = NodeId.None;
        _arrowNode = NodeId.None;
        DropdownNode = NodeId.None;
        SearchInputNode = NodeId.None;
        _optionListNode = NodeId.None;
        _emptyNode = NodeId.None;
        _optionNodes.Clear();
        _focused = false;
        base.OnUnmounting();
    }

    private void MountDropdownContent(
        ref ComponentMountContext ctx,
        NodeId contentParent,
        NodeId insertBefore,
        ref DisposableBag overlayDisposables,
        in SelectToken token,
        float popupWidth)
    {
        var arena = ctx.Arena;
        DropdownNode = ctx.CreateElement(ElementTag.Div, "ant-select-dropdown");
        StyleResolver.SetNodeScope(arena, DropdownNode, AntSelectStyles.StyleKey.ScopeId);
        arena.ToggleClass(DropdownNode, AntSelectStyles.ClassDropdown, true);
        ctx.AttachChild(contentParent, DropdownNode, insertBefore);

        ref var dropExt = ref LayoutStyleTable.Edit(arena, DropdownNode);
        dropExt.Width = LayoutLength.Px(popupWidth);
        dropExt.MaxHeight = LayoutLength.Px(token.DropdownMaxHeight);
        dropExt.SetOverflow(OverflowMode.Hidden, OverflowMode.Scroll);

        var dropNode = DropdownNode;
        var dropScroller = new ScrollViewController(arena, dropNode, ScrollPhysicsProfile.DesktopSmooth, OverflowMode.Hidden, OverflowMode.Scroll, attachWheelListener: false);
        overlayDisposables.Add(dropScroller);
        void OnDropWheel(RoutedEvent evt)
        {
            if (evt.DeltaY == 0f) return;
            dropScroller.ScrollTo(0f, dropScroller.ScrollOffsetY + evt.DeltaY, animated: false);
            evt.StopPropagation();
        }
        arena.AddEventListener(dropNode, EventKind.Scroll, OnDropWheel);
        overlayDisposables.Add(new ActionDisposable(() => { if (arena.IsAlive(dropNode)) arena.RemoveEventListener(dropNode, EventKind.Scroll, OnDropWheel); }));

        if (ShowSearch)
        {
            SearchInputNode = ctx.CreateElement(ElementTag.Input, "ant-select-search-input");
            StyleResolver.SetNodeScope(arena, SearchInputNode, AntSelectStyles.StyleKey.ScopeId);
            arena.ToggleClass(SearchInputNode, AntSelectStyles.ClassSearchInput, true);
            arena.SetText(SearchInputNode, _searchText);
            arena.AppendChild(DropdownNode, SearchInputNode);

            var searchInputNode = SearchInputNode;

            void SyncSearchCaret(bool forceActivity = false)
            {
                if (!arena.IsAlive(searchInputNode)) return;
                TextInputStateTable.For(arena).UpdateCaretAndSelection(
                    arena,
                    searchInputNode,
                    _searchModel.DisplayCaretIndex,
                    _searchModel.SelectionStart,
                    _searchModel.SelectionEnd,
                    isShowingPlaceholder: false,
                    isReadOnly: false,
                    hideCaret: false,
                    forceActivityBump: forceActivity);
            }

            void OnSearchSelectionChanged() => SyncSearchCaret(forceActivity: true);

            void HandleSearchFocus(RoutedEvent _) => SyncSearchCaret(forceActivity: true);

            void HandleSearchTextInput(RoutedEvent evt)
            {
                if (string.IsNullOrEmpty(evt.Text)) return;
                if (_searchModel.HandleTextInput(evt.Text))
                {
                    SetSearchText(_searchModel.Text);
                    if (arena.IsAlive(searchInputNode))
                    {
                        arena.SetText(searchInputNode, _searchText);
                        SyncSearchCaret(forceActivity: true);
                    }
                    evt.PreventDefault();
                }
            }

            void HandleSearchKeyDown(RoutedEvent evt)
            {
                if (HandleNavigationKeyDown(evt, fromSearchInput: true))
                {
                    return;
                }
                if (_searchModel.HandleKeyDown((VirtualKey)evt.KeyCode, evt.Modifiers))
                {
                    SetSearchText(_searchModel.Text);
                    if (arena.IsAlive(searchInputNode))
                    {
                        arena.SetText(searchInputNode, _searchText);
                        SyncSearchCaret(forceActivity: true);
                    }
                    evt.PreventDefault();
                }
            }

            SyncSearchCaret();
            _searchModel.SelectionChanged += OnSearchSelectionChanged;
            arena.AddEventListener(searchInputNode, EventKind.Focus, HandleSearchFocus);
            arena.AddEventListener(searchInputNode, EventKind.TextInput, HandleSearchTextInput);
            arena.AddEventListener(searchInputNode, EventKind.KeyDown, HandleSearchKeyDown);
            overlayDisposables.Add(new ActionDisposable(() =>
            {
                _searchModel.SelectionChanged -= OnSearchSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, searchInputNode);
                if (arena.IsAlive(searchInputNode))
                {
                    arena.RemoveEventListener(searchInputNode, EventKind.Focus, HandleSearchFocus);
                    arena.RemoveEventListener(searchInputNode, EventKind.TextInput, HandleSearchTextInput);
                    arena.RemoveEventListener(searchInputNode, EventKind.KeyDown, HandleSearchKeyDown);
                }
            }));
        }
        else
        {
            SearchInputNode = NodeId.None;
        }

        _optionListNode = ctx.CreateElement(ElementTag.Div, "ant-select-item-list");
        StyleResolver.SetNodeScope(arena, _optionListNode, AntSelectStyles.StyleKey.ScopeId);
        arena.ToggleClass(_optionListNode, AntSelectStyles.ClassOptionList, true);
        arena.AppendChild(DropdownNode, _optionListNode);

        PopulateOptionList(arena);
        StyleResolver.ResolveTree(arena, DropdownNode);
    }

    private void RebuildOpenOptionNodes()
    {
        if (!IsOpen || MountedArena is not { } arena || _optionListNode.IsNone || !arena.IsAlive(_optionListNode))
        {
            return;
        }

        // Destroy existing option & empty nodes cleanly before repopulating filtered results
        var child = arena.GetTopology(_optionListNode).FirstChild;
        while (!child.IsNone)
        {
            var next = arena.GetTopology(child).NextSibling;
            arena.DestroySubtree(child);
            child = next;
        }

        _optionNodes.Clear();
        _emptyNode = NodeId.None;

        PopulateOptionList(arena);
        StyleResolver.ResolveTree(arena, _optionListNode);
    }

    private void PopulateOptionList(NodeArena arena)
    {
        _optionNodes.Clear();
        _emptyNode = NodeId.None;

        if (_filteredOptions.Count == 0)
        {
            _emptyNode = arena.CreateNode(ElementTag.Text, "ant-select-empty");
            StyleResolver.SetNodeScope(arena, _emptyNode, AntSelectStyles.StyleKey.ScopeId);
            arena.ToggleClass(_emptyNode, AntSelectStyles.ClassEmpty, true);
            arena.SetText(_emptyNode, EmptyText);
            arena.AppendChild(_optionListNode, _emptyNode);
            return;
        }

        for (var i = 0; i < _filteredOptions.Count; i++)
        {
            var opt = _filteredOptions[i];
            var optNode = arena.CreateNode(ElementTag.Div, "ant-select-item-option");
            StyleResolver.SetNodeScope(arena, optNode, AntSelectStyles.StyleKey.ScopeId);
            arena.ToggleClass(optNode, AntSelectStyles.ClassOption, true);
            arena.SetText(optNode, opt.Label);
            arena.AppendChild(_optionListNode, optNode);

            var capturedIndex = i;
            arena.AddEventListener(optNode, EventKind.Click, evt =>
            {
                if (opt.Disabled) return;
                evt.StopPropagation();
                _ = SelectOption(capturedIndex);
            });
            arena.AddEventListener(optNode, EventKind.PointerEnter, _ =>
            {
                if (!opt.Disabled && ActiveOptionIndex != capturedIndex)
                {
                    ActiveOptionIndex = capturedIndex;
                    SyncOptionNodeStates();
                }
            });

            var isSelected = HasValue && Comparer.Equals(_value!, opt.Value);
        SemanticsTree.SetSemantics(arena, optNode, role: SemanticsRole.ListItem, name: opt.Label, isEnabled: !opt.Disabled, isChecked: isSelected);
        _optionNodes.Add(optNode);
        }

        SyncOptionNodeStates();
    }

    private void SyncOptionNodeStates()
    {
        if (MountedArena is not { } arena) return;
        for (var i = 0; i < _optionNodes.Count && i < _filteredOptions.Count; i++)
        {
            var node = _optionNodes[i];
            if (!arena.IsAlive(node)) continue;
            var opt = _filteredOptions[i];
            var isSelected = HasValue && Comparer.Equals(_value!, opt.Value);
            var isActive = i == ActiveOptionIndex && !opt.Disabled;

            arena.ToggleClass(node, AntSelectStyles.ClassOptionSelected, isSelected);
            arena.ToggleClass(node, AntSelectStyles.ClassOptionActive, isActive);
            arena.ToggleClass(node, AntSelectStyles.ClassOptionDisabled, opt.Disabled);
            arena.SetStateFlag(node, ElementStateFlags.Selected, isSelected);
            arena.SetStateFlag(node, ElementStateFlags.Disabled, opt.Disabled);
            StyleResolver.ResolveNode(arena, node);
        }
    }

    private bool HandleNavigationKeyDown(RoutedEvent evt, bool fromSearchInput)
    {
        var key = (VirtualKey)evt.KeyCode;
        switch (key)
        {
            case VirtualKey.Down:
                evt.PreventDefault();
                if (!IsOpen)
                {
                    _ = OpenDropdown();
                }
                else
                {
                    MoveActiveOption(+1);
                }
                return true;

            case VirtualKey.Up:
                evt.PreventDefault();
                if (!IsOpen)
                {
                    _ = OpenDropdown();
                }
                else
                {
                    MoveActiveOption(-1);
                }
                return true;

            case VirtualKey.Enter:
                evt.PreventDefault();
                if (!IsOpen)
                {
                    _ = OpenDropdown();
                }
                else if (ActiveOptionIndex >= 0 && ActiveOptionIndex < _filteredOptions.Count)
                {
                    _ = SelectOption(ActiveOptionIndex);
                }
                return true;

            case VirtualKey.Escape:
                if (IsOpen)
                {
                    evt.PreventDefault();
                    _ = CloseDropdown(OverlayDismissReason.EscapeKey);
                    return true;
                }
                return false;

            case VirtualKey.Space when !fromSearchInput && !ShowSearch:
                evt.PreventDefault();
                _ = ToggleDropdown();
                return true;

            default:
                return false;
        }
    }

    private void MoveActiveOption(int delta)
    {
        if (_filteredOptions.Count == 0)
        {
            ActiveOptionIndex = -1;
            return;
        }

        var count = _filteredOptions.Count;
        var start = ActiveOptionIndex < 0 ? (delta > 0 ? -1 : count) : ActiveOptionIndex;
        for (var step = 1; step <= count; step++)
        {
            var idx = (((start + (delta * step)) % count) + count) % count;
            if (!_filteredOptions[idx].Disabled)
            {
                ActiveOptionIndex = idx;
                SyncOptionNodeStates();
                return;
            }
        }
    }

    private void HandleOverlayClosed()
    {
        var wasOpen = IsOpen;
        IsOpen = false;
        ActiveOverlay = null;
        DropdownNode = NodeId.None;
        SearchInputNode = NodeId.None;
        _optionListNode = NodeId.None;
        _emptyNode = NodeId.None;
        _optionNodes.Clear();
        ActiveOptionIndex = -1;

        if (_searchText.Length > 0)
        {
            _searchText = string.Empty;
            _searchModel.SetText(string.Empty);
            RebuildFilteredOptions();
        }

        if (IsMountedAlive && MountedArena is { } arena)
        {
            ApplyTriggerClasses(arena, RootNode);
            StyleResolver.ResolveNode(arena, RootNode);
            if (!_arrowNode.IsNone && arena.IsAlive(_arrowNode))
            {
                arena.SetText(_arrowNode, "▼");
            }
        }

        if (wasOpen)
        {
            OpenChanged?.Invoke(false);
        }
    }

    private void RebuildFilteredOptions()
    {
        _filteredOptions.Clear();
        var hasQuery = !string.IsNullOrEmpty(_searchText);
        for (var i = 0; i < Options.Count; i++)
        {
            var opt = Options[i];
            if (!hasQuery || MatchesSearch(_searchText, opt))
            {
                _filteredOptions.Add(opt);
            }
        }
    }

    private bool MatchesSearch(string query, AntSelectOption<TValue> option)
    {
        if (FilterOption is not null)
        {
            return FilterOption(query, option);
        }
        return option.Label.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private bool HasMatchingOption(TValue? value)
    {
        for (var i = 0; i < Options.Count; i++)
        {
            if (Comparer.Equals(value!, Options[i].Value))
            {
                return true;
            }
        }
        return false;
    }

    private int FindInitialActiveIndex()
    {
        if (HasValue)
        {
            for (var i = 0; i < _filteredOptions.Count; i++)
            {
                if (!_filteredOptions[i].Disabled && Comparer.Equals(_value!, _filteredOptions[i].Value))
                {
                    return i;
                }
            }
        }
        return FindFirstEnabledFilteredIndex();
    }

    private int FindFirstEnabledFilteredIndex()
    {
        for (var i = 0; i < _filteredOptions.Count; i++)
        {
            if (!_filteredOptions[i].Disabled)
            {
                return i;
            }
        }
        return -1;
    }

    private float ComputePopupHeight(in SelectToken token)
    {
        var searchH = ShowSearch ? (token.ControlHeightSM + token.Alias.PaddingXXS) : 0f;
        var listH = _filteredOptions.Count > 0
            ? _filteredOptions.Count * token.OptionHeight
            : token.OptionHeight;
        var total = searchH + listH + (token.Alias.PaddingXXS * 2f) + (token.Alias.LineWidth * 2f);
        return MathF.Min(token.DropdownMaxHeight, total);
    }

    private LayoutRect GetEffectiveViewportRect()
        => ViewportRectProvider is not null ? ViewportRectProvider() : ResolveViewportRect(ViewportRect);

    private SelectToken GetEffectiveToken()
        => _hasToken
            ? _activeToken
            : (Config is not null ? Config.ResolveSelectToken() : SelectToken.FromAlias(CurrentTheme.Alias));

    private void EnsureSelectStyleRegistered(NodeArena arena, in SelectToken token)
    {
        if (ActiveStyleSheet is not null)
        {
            return;
        }

        // Preserve any stylesheet already registered externally (e.g. via AntdThemeRegistry / ThemeSwitchCoordinator).
        StyleResolver.ResolveNode(arena, RootNode);
        if (arena.GetLayoutSpec(RootNode).Height > 0f || arena.GetVisualStyle(RootNode).BackgroundRgba != 0u)
        {
            return;
        }

        var sheet = AntSelectStyles.Generate(in token);
        ActiveStyleSheet = sheet;
        StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        StyleResolver.ResolveTree(arena, RootNode);
    }

    private PortalOverlayManager ResolveOverlayManager(NodeArena arena)
    {
        if (OverlayManager is not null) return OverlayManager;
        if (PortalOverlayManager.TryGetForArena(arena) is { } ambient) return ambient;
        if (_ownedOverlayManager is not null) return _ownedOverlayManager;

        // Walk to tree root so fallback standalone usage still renders overlays in a fixed top layer without overwriting AmbientManagers.
        var root = RootNode;
        while (!root.IsNone && arena.IsAlive(root))
        {
            var parent = arena.GetTopology(root).Parent;
            if (parent.IsNone) break;
            root = parent;
        }

        var fallbackLayerRoot = arena.CreateNode(ElementTag.Portal, "ant-select-portal");
        arena.AppendChild(root, fallbackLayerRoot);
        _ownedOverlayManager = new PortalOverlayManager(arena, fallbackLayerRoot);
        return _ownedOverlayManager;
    }

    private void SyncTriggerClasses()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyTriggerClasses(MountedArena, RootNode);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncTriggerDisplay()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyTriggerDisplay(MountedArena);
    }

    private void SyncClearButton()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyClearButtonVisibility(MountedArena);
    }

    private void ApplyTriggerClasses(NodeArena arena, NodeId trigger)
    {
        arena.SetTabIndex(trigger, Disabled ? null : 0);
        arena.SetStateFlag(trigger, ElementStateFlags.Disabled, Disabled);
        arena.SetStateFlag(trigger, ElementStateFlags.Focus, _focused);
        arena.ToggleClass(trigger, AntSelectStyles.ClassSm, Size == AntControlSize.Small);
        arena.ToggleClass(trigger, AntSelectStyles.ClassLg, Size == AntControlSize.Large);
        arena.ToggleClass(trigger, AntSelectStyles.ClassOpen, IsOpen);
        arena.ToggleClass(trigger, AntSelectStyles.ClassFocused, _focused);
        arena.ToggleClass(trigger, AntSelectStyles.ClassDisabled, Disabled);
        arena.ToggleClass(trigger, AntSelectStyles.ClassStatusWarning, Status == AntFormStatus.Warning);
        arena.ToggleClass(trigger, AntSelectStyles.ClassStatusError, Status == AntFormStatus.Error);
        ApplyRootSemantics(
            arena,
            trigger,
            role: SemanticsRole.Button,
            name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Select",
            value: SelectedLabel ?? string.Empty,
            isEnabled: !Disabled,
            isFocusable: !Disabled);
    }

    private void ApplyTriggerDisplay(NodeArena arena)
    {
        if (SelectionTextNode.IsNone || !arena.IsAlive(SelectionTextNode)) return;
        var label = SelectedLabel;
        var showingPlaceholder = !HasValue || label is null;
        arena.SetText(SelectionTextNode, showingPlaceholder ? (Placeholder ?? string.Empty) : label);
        arena.ToggleClass(SelectionTextNode, AntSelectStyles.ClassPlaceholder, showingPlaceholder);
        arena.ToggleClass(SelectionTextNode, AntSelectStyles.ClassDisabled, Disabled);
        StyleResolver.ResolveNode(arena, SelectionTextNode);
        if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            ApplyRootSemantics(
                arena,
                RootNode,
                role: SemanticsRole.Button,
                name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Select",
                value: label ?? string.Empty,
                isEnabled: !Disabled,
                isFocusable: !Disabled);
        }
    }

    private void ApplyClearButtonVisibility(NodeArena arena)
    {
        if (ClearButtonNode.IsNone || !arena.IsAlive(ClearButtonNode)) return;
        var visible = IsClearVisible;
        StyleResolver.SetDataAttribute(arena, ClearButtonNode, "data-visible", visible ? "true" : "false");
        if (visible)
        {
            StyleResolver.ClearInlineStyle(arena, ClearButtonNode);
        }
        else
        {
            StyleResolver.SetInlineStyle(arena, ClearButtonNode, new StyleDeclaration
            {
                Width = 0f,
                Height = 0f,
                Padding = EdgeInsets.Zero,
                Opacity = 0f
            });
        }
    }
}
