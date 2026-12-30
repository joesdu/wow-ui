using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Active filter chip displayed inside <see cref="ArcFilterToolbar"/>.</summary>
public sealed record ArcFilterChip(string Key, string Label, string? Value = null);

/// <summary>
/// Table and list filter toolbar (<c>ArcFilterToolbar.wowui</c> + <c>ArcFilterToolbar.wowui.cs</c>)
/// combining a <see cref="TextEditModel"/>-backed search box, result count summary, removable filter chips,
/// and a clear-all action.
/// </summary>
public partial class ArcFilterToolbar
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<string> _localQuery = new(string.Empty);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private string _lastSyncedQuery = string.Empty;
    private bool _suppressModelSync;

    /// <summary>Optional clipboard implementation for copy/cut/paste shortcuts (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _explicitClipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTablesContentShared.DefaultClipboard;
        set => _explicitClipboard = value;
    }

    /// <summary>Text measurer for pointer caret placement (defaults to ambient GPU text measurer when hosted).</summary>
    public ITextMeasurer TextMeasurer
    {
        get => ArcTextEditHelper.ResolveTextMeasurer(MountedArena, _explicitTextMeasurer);
        set => _explicitTextMeasurer = value;
    }

    /// <summary>Underlying search input node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Current search query string.</summary>
    public string CurrentQuery => _localQuery.Value;

    /// <summary>True while the search input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    internal IReadOnlyList<ArcFilterChip> SafeFilters => ActiveFilters ?? [];

    internal bool HasActiveCriteria => !string.IsNullOrEmpty(CurrentQuery) || SafeFilters.Count > 0;

    internal bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : _localQuery.Value;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    internal string CountSummary
    {
        get
        {
            var inv = CultureInfo.InvariantCulture;
            if (TotalCount > 0 && FilteredCount != TotalCount)
            {
                return string.Create(inv, $"{FilteredCount} / {TotalCount}");
            }
            var count = TotalCount > 0 ? TotalCount : FilteredCount;
            return string.Create(inv, $"{count} items");
        }
    }

    /// <summary>Updates the search query programmatically and invokes <see cref="OnQueryChange"/>.</summary>
    public void SetQuery(string query)
    {
        var next = query ?? string.Empty;
        if (string.Equals(_localQuery.Peek(), next, StringComparison.Ordinal))
        {
            SyncModelFromLocal();
            return;
        }
        _localQuery.Value = next;
        SyncModelFromLocal();
        OnQueryChange?.Invoke(next);
    }

    /// <summary>Clears the search query text.</summary>
    public void ClearQuery() => SetQuery(string.Empty);

    /// <summary>Requests removal of the active filter chip with key <paramref name="key"/>.</summary>
    public void RemoveFilter(string key)
    {
        if (!string.IsNullOrEmpty(key))
        {
            OnRemoveFilter?.Invoke(key);
        }
    }

    /// <summary>Clears the search query and invokes <see cref="OnClearAll"/>.</summary>
    public void ClearAll()
    {
        if (!string.IsNullOrEmpty(_localQuery.Peek()))
        {
            _localQuery.Value = string.Empty;
            SyncModelFromLocal();
            OnQueryChange?.Invoke(string.Empty);
        }
        OnClearAll?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedQuery = Query ?? string.Empty;
        _localQuery.Value = _lastSyncedQuery;
        _localQuery.Attach(ref disposables);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromLocal();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextProp = Query ?? string.Empty;
            if (!string.Equals(nextProp, _lastSyncedQuery, StringComparison.Ordinal))
            {
                _lastSyncedQuery = nextProp;
                _localQuery.Value = nextProp;
                SyncModelFromLocal();
            }
        }, scheduler));

        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;

            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                var next = _editModel.Text;
                _localQuery.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnQueryChange?.Invoke(next);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTablesContentShared.SyncTextInputCaret(arena, inputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            void OnTextInput(RoutedEvent evt)
            {
                if (string.IsNullOrEmpty(evt.Text)) return;
                SyncModelFromLocal();
                if (_editModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            void OnPointerDown(RoutedEvent evt)
            {
                SyncModelFromLocal();
                ArcTextEditHelper.MoveCaretFromPointer(arena, inputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;
            _editModel.CompositionChanged += OnModelSelectionChanged;
            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);
            arena.AddEventListener(inputNode, EventKind.PointerDown, OnPointerDown);

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                if (!_editModel.IsComposing) SyncModelFromLocal();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : _localQuery.Value;
                var placeholder = Placeholder ?? string.Empty;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(placeholder);
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, showingPlaceholder ? placeholder : raw);
                    ArcTablesContentShared.SyncTextInputCaret(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
                _editModel.CompositionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, OnTextInput);
                    arena.RemoveEventListener(inputNode, EventKind.PointerDown, OnPointerDown);
                }
            }));
        }

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Filter Toolbar");
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void SyncModelFromLocal()
    {
        var target = _localQuery.Peek();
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
        SyncModelFromLocal();
        _focused.Value = true;
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            ArcTablesContentShared.SyncTextInputCaret(arena, InputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
        }
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        SyncModelFromLocal();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && !string.IsNullOrEmpty(_localQuery.Peek()))
        {
            evt.PreventDefault();
            ClearQuery();
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private static string FormatChipText(ArcFilterChip chip)
        => string.IsNullOrEmpty(chip.Value) ? chip.Label : $"{chip.Label}: {chip.Value}";
}
