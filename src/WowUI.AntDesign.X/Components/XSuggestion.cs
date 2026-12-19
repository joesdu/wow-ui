using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> trigger-aware command and mention suggestion popup
/// (e.g. <c>/</c> slash commands and <c>@</c> mentions) wrapping an input trigger via <see cref="WowComponent.DefaultSlot"/>.
/// </summary>
public sealed class XSuggestion : XDeclarativeComponentBase
{
    private static readonly ComponentStyleKey SuggestionStyleKey = ComponentStyleKey.Register("XSuggestion");
    private static readonly char[] DefaultTriggers = ['/', '@'];

    private static readonly ushort ClassHost = CssAtomRegistry.Intern("x-suggestion");
    private static readonly ushort ClassPopup = CssAtomRegistry.Intern("x-suggestion-popup");
    private static readonly ushort ClassItem = CssAtomRegistry.Intern("x-suggestion-item");
    private static readonly ushort ClassItemActive = CssAtomRegistry.Intern("x-suggestion-item-active");
    private static readonly ushort ClassItemLabel = CssAtomRegistry.Intern("x-suggestion-item-label");
    private static readonly ushort ClassItemExtra = CssAtomRegistry.Intern("x-suggestion-item-extra");

    private readonly Signal<IReadOnlyList<XSuggestionItem>> _items;
    private readonly Signal<bool?> _controlledOpen;
    private readonly Signal<bool> _uncontrolledOpen;
    private readonly Signal<int> _activeIndex;
    private readonly Signal<string> _filterQuery;
    private char? _activeTriggerChar;

    /// <summary>Creates a new <see cref="XSuggestion"/> trigger popup component.</summary>
    public XSuggestion(ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        _items = new Signal<IReadOnlyList<XSuggestionItem>>(Array.Empty<XSuggestionItem>(), sched);
        _controlledOpen = new Signal<bool?>(null, sched);
        _uncontrolledOpen = new Signal<bool>(false, sched);
        _activeIndex = new Signal<int>(0, sched);
        _filterQuery = new Signal<string>(string.Empty, sched);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => SuggestionStyleKey;

    /// <summary>Characters that open the suggestion popup (default: <c>'/'</c> and <c>'@'</c>).</summary>
    public IReadOnlyList<char> TriggerChars { get; set; } = DefaultTriggers;

    /// <summary>Candidate suggestion items (supports nested <see cref="XSuggestionItem.Children"/>).</summary>
    public IReadOnlyList<XSuggestionItem> Items
    {
        get => _items.Value;
        set
        {
            _items.Value = value ?? Array.Empty<XSuggestionItem>();
            ClampActiveIndex();
        }
    }

    /// <summary>Optional controlled open state; when <see langword="null"/>, visibility is controlled automatically by <see cref="EvaluateInput"/>.</summary>
    public bool? Open
    {
        get => _controlledOpen.Value;
        set => _controlledOpen.Value = value;
    }

    /// <summary>Effective popup visibility state.</summary>
    public bool IsOpen => _controlledOpen.Value ?? _uncontrolledOpen.Value;

    /// <summary>Zero-based highlighted item index inside <see cref="FilteredItems"/>.</summary>
    public int ActiveIndex
    {
        get => _activeIndex.Value;
        set
        {
            var count = FilteredItems.Count;
            _activeIndex.Value = count == 0 ? 0 : Math.Clamp(value, 0, count - 1);
        }
    }

    /// <summary>Most recently matched trigger character (e.g. <c>'/'</c> or <c>'@'</c>), or <see langword="null"/>.</summary>
    public char? ActiveTriggerChar => _activeTriggerChar;

    /// <summary>Current query text following <see cref="ActiveTriggerChar"/> used to filter <see cref="Items"/>.</summary>
    public string FilterQuery => _filterQuery.Value;

    /// <summary>Flattened suggestion items matching <see cref="FilterQuery"/>.</summary>
    public IReadOnlyList<XSuggestionItem> FilteredItems => ComputeFilteredItems(_items.Value, _filterQuery.Value);

    /// <summary>Callback invoked when an item is selected by click or keyboard Enter.</summary>
    public Action<XSuggestionItem>? OnSelect { get; set; }

    /// <summary>Callback invoked whenever the popup opens or closes.</summary>
    public Action<bool>? OnOpenChange { get; set; }

    /// <summary>
    /// Evaluates <paramref name="inputText"/> for a trailing trigger token starting with any character in
    /// <see cref="TriggerChars"/> (at index 0 or after whitespace), updating <see cref="FilterQuery"/> and popup visibility.
    /// Returns <see langword="true"/> when a trigger is active and the popup is open.
    /// </summary>
    public bool EvaluateInput(string? inputText)
    {
        if (string.IsNullOrEmpty(inputText))
        {
            _activeTriggerChar = null;
            _filterQuery.Value = string.Empty;
            SetOpen(false);
            return false;
        }

        // Find start of last whitespace-delimited token.
        var tokenStart = inputText.Length;
        while (tokenStart > 0 && !char.IsWhiteSpace(inputText[tokenStart - 1]))
        {
            tokenStart--;
        }

        if (tokenStart < inputText.Length && IsTriggerChar(inputText[tokenStart]))
        {
            _activeTriggerChar = inputText[tokenStart];
            _filterQuery.Value = inputText[(tokenStart + 1)..];
            _activeIndex.Value = 0;
            SetOpen(true);
            return IsOpen;
        }

        _activeTriggerChar = null;
        _filterQuery.Value = string.Empty;
        SetOpen(false);
        return false;
    }

    /// <summary>Sets popup visibility and fires <see cref="OnOpenChange"/> when changed.</summary>
    public void SetOpen(bool open)
    {
        var wasOpen = IsOpen;
        if (_controlledOpen.Peek() is null)
        {
            _uncontrolledOpen.Value = open;
        }
        if (wasOpen != open)
        {
            OnOpenChange?.Invoke(open);
        }
    }

    /// <summary>Moves <see cref="ActiveIndex"/> by <paramref name="delta"/> with wrap-around across <see cref="FilteredItems"/>.</summary>
    public void MoveSelection(int delta)
    {
        var list = FilteredItems;
        if (list.Count == 0)
        {
            _activeIndex.Value = 0;
            return;
        }
        var next = (_activeIndex.Peek() + delta) % list.Count;
        if (next < 0)
        {
            next += list.Count;
        }
        _activeIndex.Value = next;
    }

    /// <summary>Confirms the currently highlighted item if the popup is open and non-empty.</summary>
    public bool ConfirmSelection()
    {
        if (!IsOpen)
        {
            return false;
        }
        var list = FilteredItems;
        if (list.Count == 0)
        {
            return false;
        }
        var idx = Math.Clamp(_activeIndex.Peek(), 0, list.Count - 1);
        SelectItem(list[idx]);
        return true;
    }

    /// <summary>Selects <paramref name="item"/>, closes the popup, and raises <see cref="OnSelect"/>.</summary>
    public void SelectItem(XSuggestionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        SetOpen(false);
        OnSelect?.Invoke(item);
    }

    /// <summary>Handles keyboard navigation (<c>Down</c>, <c>Up</c>, <c>Enter</c>, <c>Escape</c>) while open.</summary>
    public bool HandleKeyDown(RoutedEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (!IsOpen)
        {
            return false;
        }

        switch ((VirtualKey)evt.KeyCode)
        {
            case VirtualKey.Down:
                MoveSelection(1);
                evt.PreventDefault();
                return true;
            case VirtualKey.Up:
                MoveSelection(-1);
                evt.PreventDefault();
                return true;
            case VirtualKey.Enter:
                if (ConfirmSelection())
                {
                    evt.PreventDefault();
                    return true;
                }
                return false;
            case VirtualKey.Escape:
                SetOpen(false);
                evt.PreventDefault();
                return true;
            default:
                return false;
        }
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("x-suggestion", b =>
        {
            b.If(
                () => IsOpen,
                () => Ui.Div("x-suggestion-popup", popup =>
                {
                    popup.Dynamic(list =>
                    {
                        var filtered = FilteredItems;
                        var active = _activeIndex.Value;
                        for (var i = 0; i < filtered.Count; i++)
                        {
                            var item = filtered[i];
                            var isActive = i == active;
                            var btn = list.Button(row =>
                            {
                                row.Text(item.Label).Class("x-suggestion-item-label");
                                if (!string.IsNullOrEmpty(item.Extra))
                                {
                                    row.Text(item.Extra).Class("x-suggestion-item-extra");
                                }
                            })
                            .Class("x-suggestion-item")
                            .Data("suggestion-value", item.Value)
                            .TabIndex(0)
                            .OnClick(() => SelectItem(item));

                            if (isActive)
                            {
                                btn.Class("x-suggestion-item-active");
                            }
                        }
                    });
                }));

            b.Slot();
        })
        .Data("open", () => IsOpen ? "true" : "false");

        return BindRoot(root);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var isOpen = IsOpen;
        var filtered = FilteredItems;
        var query = _filterQuery.Value;
        var activeIdx = _activeIndex.Value;
        var activeLabel = isOpen && (uint)activeIdx < (uint)filtered.Count
            ? filtered[activeIdx].Label
            : null;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Suggestions",
            value: activeLabel ?? (isOpen ? filtered.Count.ToString(CultureInfo.InvariantCulture) : null),
            helpText: !string.IsNullOrEmpty(query) ? query : null);
    }

    /// <inheritdoc />
    protected override void BuildXStyles(StyleSheetBuilder css, in XThemeToken token)
    {
        var t = token;
        css.Rule(ClassHost)
            .FlexColumn()
            .Gap(6f);

        css.Rule(ClassPopup)
            .FlexColumn()
            .Gap(2f)
            .Padding(6f)
            .BorderRadius(t.Alias.BorderRadiusLG)
            .Border(1f, t.BubbleBorderColor)
            .Background(t.Alias.ColorBgElevated)
            .BoxShadow(t.Alias.BoxShadowSecondary);

        css.Rule(ClassItem)
            .FlexRow()
            .AlignCenter()
            .Gap(8f)
            .Padding(6f, 10f)
            .BorderRadius(t.Alias.BorderRadiusSM)
            .Background(new ColorRgba(0, 0, 0, 0))
            .Color(t.Alias.ColorText)
            .When(ElementStateFlags.Hover, r => r.Background(t.Alias.ControlItemBgHover));

        css.Rule(ClassItem, ClassItemActive)
            .Background(t.Alias.ControlItemBgActive)
            .Color(t.Alias.ColorPrimary);

        css.Rule(ClassItemLabel)
            .FlexGrow(1f)
            .FontSize(t.Alias.FontSize)
            .FontWeight(500);

        css.Rule(ClassItemExtra)
            .FontSize(t.Alias.FontSizeSM)
            .Color(t.Alias.ColorTextTertiary);
    }

    private bool IsTriggerChar(char ch)
    {
        var triggers = TriggerChars;
        for (var i = 0; i < triggers.Count; i++)
        {
            if (triggers[i] == ch)
            {
                return true;
            }
        }
        return false;
    }

    private void ClampActiveIndex()
    {
        var count = FilteredItems.Count;
        if (count == 0)
        {
            _activeIndex.Value = 0;
        }
        else if (_activeIndex.Peek() >= count)
        {
            _activeIndex.Value = count - 1;
        }
    }

    private static List<XSuggestionItem> ComputeFilteredItems(IReadOnlyList<XSuggestionItem> source, string query)
    {
        var result = new List<XSuggestionItem>(source.Count);
        CollectMatching(source, query, result);
        return result;
    }

    private static void CollectMatching(
        IReadOnlyList<XSuggestionItem> source,
        string query,
        List<XSuggestionItem> output)
    {
        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            if (item.Children is { Count: > 0 })
            {
                CollectMatching(item.Children, query, output);
                continue;
            }

            if (string.IsNullOrEmpty(query)
                || item.Value.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                output.Add(item);
            }
        }
    }
}
