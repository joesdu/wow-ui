using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Ctrl+K searchable AI command palette (<c>ArcAiCommandPalette.wowui</c> + <c>ArcAiCommandPalette.wowui.cs</c>)
/// featuring grouped action sections, live text filtering, Up/Down/Enter/Escape keyboard navigation,
/// crisp AntD panel corners, and zero-reflection accessibility semantics.
/// </summary>
public partial class ArcAiCommandPalette
{
    internal readonly record struct PaletteDisplayRow(
        string RowKey,
        bool IsHeader,
        string GroupName,
        ArcAiCommandItem? Item,
        int FlatIndex);

    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcScopedState<bool> _inputFocused = new(false);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private bool _suppressModelSync;

    /// <summary>Clipboard integration used by the palette search field (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => ArcTextEditHelper.ResolveClipboard(MountedArena, _explicitClipboard);
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer used for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Underlying search input node while open, or <see cref="NodeId.None"/>.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Filtered list of commands matching the active <see cref="Query"/>.</summary>
    public IReadOnlyList<ArcAiCommandItem> FilteredCommands => ComputeFilteredCommands();

    /// <summary>Effective selected index clamped to the grouped display order.</summary>
    public int EffectiveSelectedIndex
    {
        get
        {
            var ordered = ComputeGroupedOrderedCommands();
            if (ordered.Length == 0) return -1;
            var idx = Math.Clamp(SelectedIndex, 0, ordered.Length - 1);
            if (!ordered[idx].Disabled) return idx;
            for (var i = 0; i < ordered.Length; i++)
            {
                if (!ordered[i].Disabled) return i;
            }
            return -1;
        }
    }

    /// <summary>True when placeholder hint text is currently displayed inside the search input.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Query ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    internal PaletteDisplayRow[] DisplayRows
    {
        get
        {
            var filtered = ComputeFilteredCommands();
            if (filtered.Length == 0) return [];

            var groupOrder = new List<string>(4);
            var groupBuckets = new Dictionary<string, List<(ArcAiCommandItem Item, int FlatIndex)>>(StringComparer.Ordinal);
            for (var i = 0; i < filtered.Length; i++)
            {
                var item = filtered[i];
                var grp = string.IsNullOrWhiteSpace(item.Group) ? "Commands" : item.Group.Trim();
                if (!groupBuckets.TryGetValue(grp, out var bucket))
                {
                    bucket = [with(4)];
                    groupBuckets[grp] = bucket;
                    groupOrder.Add(grp);
                }
                bucket.Add((item, i));
            }

            var rows = new List<PaletteDisplayRow>(filtered.Length + groupOrder.Count);
            var flatCursor = 0;
            for (var g = 0; g < groupOrder.Count; g++)
            {
                var grp = groupOrder[g];
                rows.Add(new PaletteDisplayRow($"grp:{grp}", IsHeader: true, grp, null, -1));
                var bucket = groupBuckets[grp];
                for (var j = 0; j < bucket.Count; j++)
                {
                    var item = bucket[j].Item;
                    rows.Add(new PaletteDisplayRow($"cmd:{flatCursor}:{item.Id}", IsHeader: false, grp, item, flatCursor));
                    flatCursor++;
                }
            }
            return rows.ToArray();
        }
    }

    /// <summary>Opens or closes the command palette and raises <see cref="OnOpenChange"/> when changed.</summary>
    public void SetOpen(bool open)
    {
        var prev = Open;
        Open = open;
        if (open)
        {
            SelectedIndex = 0;
        }
        if (prev != open)
        {
            OnOpenChange?.Invoke(open);
        }
    }

    /// <summary>Toggles palette visibility.</summary>
    public void ToggleOpen() => SetOpen(!Open);

    /// <summary>Updates <see cref="Query"/>, resets selection to the first match, and notifies <see cref="OnQueryChange"/>.</summary>
    public void SetQuery(string query)
    {
        var next = query ?? string.Empty;
        Query = next;
        SelectedIndex = 0;
        SyncModelFromQuery();
        _editVersion.Value = _editVersion.Peek() + 1;
        OnQueryChange?.Invoke(next);
    }

    /// <summary>Moves <see cref="SelectedIndex"/> forward (<c>+1</c>) or backward (<c>-1</c>) across enabled filtered commands.</summary>
    public void MoveSelection(int delta)
    {
        var ordered = ComputeGroupedOrderedCommands();
        if (ordered.Length == 0)
        {
            SelectedIndex = 0;
            return;
        }

        var step = delta >= 0 ? 1 : -1;
        var baseIdx = EffectiveSelectedIndex;
        if (baseIdx < 0) return;
        for (var i = 1; i <= ordered.Length; i++)
        {
            var candidate = (((baseIdx + (step * i)) % ordered.Length) + ordered.Length) % ordered.Length;
            if (!ordered[candidate].Disabled)
            {
                SelectedIndex = candidate;
                return;
            }
        }
    }

    /// <summary>Executes the currently highlighted command if enabled.</summary>
    public bool ExecuteSelected()
    {
        var ordered = ComputeGroupedOrderedCommands();
        var idx = EffectiveSelectedIndex;
        if (idx < 0 || idx >= ordered.Length) return false;
        var item = ordered[idx];
        if (item.Disabled) return false;
        ExecuteCommand(item);
        return true;
    }

    /// <summary>Executes <paramref name="item"/>, closes the palette, and raises <see cref="OnExecute"/>.</summary>
    public void ExecuteCommand(ArcAiCommandItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Disabled) return;
        OnExecute?.Invoke(item);
        SetOpen(false);
    }

    /// <summary>Handles global <c>Ctrl+K</c> / <c>Meta+K</c> and palette navigation keys.</summary>
    public bool HandleShortcutKeyDown(RoutedEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var key = (VirtualKey)evt.KeyCode;
        var hasCtrlOrMeta = (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (hasCtrlOrMeta && key == VirtualKey.K)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            ToggleOpen();
            return true;
        }

        if (!Open) return false;

        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            SetOpen(false);
            return true;
        }
        if (key == VirtualKey.Down)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            MoveSelection(1);
            return true;
        }
        if (key == VirtualKey.Up)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            MoveSelection(-1);
            return true;
        }
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            _ = ExecuteSelected();
            return true;
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _editVersion.Attach(ref disposables);
        _inputFocused.Attach(ref disposables);
        SyncModelFromQuery();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        void OnModelTextChanged()
        {
            if (_suppressModelSync) return;
            var next = _editModel.Text;
            Query = next;
            SelectedIndex = 0;
            _editVersion.Value = _editVersion.Peek() + 1;
            OnQueryChange?.Invoke(next);
        }

        void OnModelSelectionOrCompositionChanged()
        {
            _editVersion.Value = _editVersion.Peek() + 1;
            if (!InputNode.IsNone && arena.IsAlive(InputNode))
            {
                ArcTextEditHelper.SyncCaretState(arena, InputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            }
        }

        _editModel.TextChanged += OnModelTextChanged;
        _editModel.SelectionChanged += OnModelSelectionOrCompositionChanged;
        _editModel.CompositionChanged += OnModelSelectionOrCompositionChanged;

        var wasOpen = false;
        disposables.Add(new ReactiveEffect(() =>
        {
            var isOpen = Open;
            _ = Query;
            _ = Commands;
            _ = SelectedIndex;
            _ = _editVersion.Value;

            if (!_editModel.IsComposing) SyncModelFromQuery();
            var inputNode = InputNode;
            if (!inputNode.IsNone && arena.IsAlive(inputNode))
            {
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Query ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
                var display = string.IsNullOrEmpty(raw) ? (Placeholder ?? string.Empty) : raw;
                arena.SetText(inputNode, display);
                ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
                SemanticsTree.SetSemantics(
                    arena,
                    inputNode,
                    role: SemanticsRole.TextBox,
                    name: !string.IsNullOrEmpty(Placeholder) ? Placeholder : "Command search",
                    value: _editModel.Text,
                    isEnabled: true,
                    isFocusable: true,
                    isFocused: _inputFocused.Peek());
                if (isOpen && !wasOpen)
                {
                    PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(inputNode);
                }
            }
            wasOpen = isOpen;

            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _editModel.TextChanged -= OnModelTextChanged;
            _editModel.SelectionChanged -= OnModelSelectionOrCompositionChanged;
            _editModel.CompositionChanged -= OnModelSelectionOrCompositionChanged;
            if (!InputNode.IsNone && arena.IsAlive(InputNode))
            {
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, InputNode);
            }
            InputNode = NodeId.None;
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = ComputeFilteredCommands().Length;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: Open ? SemanticsRole.Dialog : SemanticsRole.Group,
            name: "AI Command Palette",
            value: Open ? string.Create(CultureInfo.InvariantCulture, $"{count} commands") : "Closed");
    }

    private ArcAiCommandItem[] ComputeFilteredCommands()
    {
        var src = Commands;
        if (src is null || src.Count == 0) return [];

        var q = Query?.Trim();
        if (string.IsNullOrEmpty(q))
        {
            var all = new ArcAiCommandItem[src.Count];
            for (var i = 0; i < src.Count; i++) all[i] = src[i];
            return all;
        }

        var list = new List<ArcAiCommandItem>(src.Count);
        for (var i = 0; i < src.Count; i++)
        {
            var item = src[i];
            if (item.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.Group.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(item.Description) && item.Description.Contains(q, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(item);
            }
        }
        return list.ToArray();
    }

    private ArcAiCommandItem[] ComputeGroupedOrderedCommands()
    {
        var rows = DisplayRows;
        if (rows.Length == 0) return [];
        var list = new List<ArcAiCommandItem>(rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            if (!rows[i].IsHeader && rows[i].Item is { } item)
            {
                list.Add(item);
            }
        }
        return list.ToArray();
    }

    private void SyncModelFromQuery()
    {
        var target = Query ?? string.Empty;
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

    private void HandleHostKeyDown(RoutedEvent evt) => _ = HandleShortcutKeyDown(evt);

    private void HandleBackdropClick() => SetOpen(false);

    private static void HandleSurfaceClick(RoutedEvent evt) => evt.StopPropagation();

    private void HandleInputFocus() => _inputFocused.Value = true;

    private void HandleInputBlur()
    {
        _inputFocused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleInputKeyDown(RoutedEvent evt)
    {
        if (HandleShortcutKeyDown(evt)) return;
        SyncModelFromQuery();
        var key = (VirtualKey)evt.KeyCode;
        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromQuery();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleInputPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || InputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
    }

    private void HandleClearQuery(RoutedEvent evt)
    {
        evt.StopPropagation();
        SetQuery(string.Empty);
    }

    private void HandleItemPointerEnter(int flatIndex, bool disabled)
    {
        if (!disabled && flatIndex >= 0)
        {
            SelectedIndex = flatIndex;
        }
    }

    private void HandleItemKeyDown(RoutedEvent evt, ArcAiCommandItem item)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Space && !item.Disabled)
        {
            evt.PreventDefault();
            evt.StopPropagation();
            ExecuteCommand(item);
            return;
        }
        _ = HandleShortcutKeyDown(evt);
    }
}
