using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Text matching operator for <see cref="ArcTextFilterBox"/>.</summary>
public enum ArcTextFilterOperator : byte
{
    Contains = 0,
    StartsWith = 1,
    Equals = 2,
    NotContains = 3
}

/// <summary>
/// Column text filter control (<c>ArcTextFilterBox.wowui</c> + <c>ArcTextFilterBox.wowui.cs</c>)
/// pairing a selectable text operator (<c>Contains</c>, <c>StartsWith</c>, <c>Equals</c>, <c>NotContains</c>)
/// with a <see cref="TextEditModel"/>-backed input and deterministic predicate evaluation.
/// </summary>
public partial class ArcTextFilterBox
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<ArcTextFilterOperator> _localOperator = new(ArcTextFilterOperator.Contains);
    private readonly ArcScopedState<string> _localValue = new(string.Empty);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private ArcTextFilterOperator _lastSyncedOp;
    private string _lastSyncedValue = string.Empty;
    private bool _suppressModelSync;

    /// <summary>Clipboard integration for keyboard editing shortcuts (defaults to ambient OS clipboard when hosted).</summary>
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

    /// <summary>Underlying <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>Currently active text filter operator.</summary>
    public ArcTextFilterOperator CurrentOperator => _localOperator.Value;

    /// <summary>Currently active filter value.</summary>
    public string CurrentValue => _localValue.Value;

    /// <summary>True while the filter input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    internal bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : _localValue.Value;
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    internal string OperatorLabel => _localOperator.Value switch
    {
        ArcTextFilterOperator.StartsWith => "Starts with",
        ArcTextFilterOperator.Equals => "Equals",
        ArcTextFilterOperator.NotContains => "Excludes",
        _ => "Contains"
    };

    /// <summary>Sets the active operator and raises <see cref="OnFilterChange"/>.</summary>
    public void SetOperator(ArcTextFilterOperator nextOp)
    {
        if (Disabled || _localOperator.Peek() == nextOp) return;
        _localOperator.Value = nextOp;
        OnFilterChange?.Invoke(nextOp, _localValue.Peek());
    }

    /// <summary>Cycles through <c>Contains -&gt; StartsWith -&gt; Equals -&gt; NotContains</c>.</summary>
    public void CycleOperator()
    {
        var next = _localOperator.Peek() switch
        {
            ArcTextFilterOperator.Contains => ArcTextFilterOperator.StartsWith,
            ArcTextFilterOperator.StartsWith => ArcTextFilterOperator.Equals,
            ArcTextFilterOperator.Equals => ArcTextFilterOperator.NotContains,
            _ => ArcTextFilterOperator.Contains
        };
        SetOperator(next);
    }

    /// <summary>Updates the filter value programmatically and raises <see cref="OnFilterChange"/>.</summary>
    public void SetValue(string value)
    {
        if (Disabled) return;
        var next = value ?? string.Empty;
        if (string.Equals(_localValue.Peek(), next, StringComparison.Ordinal))
        {
            SyncModelFromLocal();
            return;
        }
        _localValue.Value = next;
        SyncModelFromLocal();
        OnFilterChange?.Invoke(_localOperator.Peek(), next);
    }

    /// <summary>Clears the filter value.</summary>
    public void Clear() => SetValue(string.Empty);

    /// <summary>Evaluates whether <paramref name="candidate"/> matches the current filter criteria.</summary>
    public bool Matches(string? candidate)
        => Matches(candidate, _localOperator.Peek(), _localValue.Peek());

    /// <summary>Evaluates a text filter predicate using case-insensitive ordinal comparison.</summary>
    public static bool Matches(string? candidate, ArcTextFilterOperator op, string? filterValue)
    {
        if (string.IsNullOrEmpty(filterValue)) return true;
        var text = candidate ?? string.Empty;
        return op switch
        {
            ArcTextFilterOperator.StartsWith => text.StartsWith(filterValue, StringComparison.OrdinalIgnoreCase),
            ArcTextFilterOperator.Equals => string.Equals(text, filterValue, StringComparison.OrdinalIgnoreCase),
            ArcTextFilterOperator.NotContains => !text.Contains(filterValue, StringComparison.OrdinalIgnoreCase),
            _ => text.Contains(filterValue, StringComparison.OrdinalIgnoreCase)
        };
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSyncedOp = Operator;
        _localOperator.Value = Operator;
        _lastSyncedValue = Value ?? string.Empty;
        _localValue.Value = _lastSyncedValue;

        _localOperator.Attach(ref disposables);
        _localValue.Attach(ref disposables);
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
            var nextOp = Operator;
            if (nextOp != _lastSyncedOp)
            {
                _lastSyncedOp = nextOp;
                _localOperator.Value = nextOp;
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            var nextVal = Value ?? string.Empty;
            if (!string.Equals(nextVal, _lastSyncedValue, StringComparison.Ordinal))
            {
                _lastSyncedValue = nextVal;
                _localValue.Value = nextVal;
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
                _localValue.Value = next;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnFilterChange?.Invoke(_localOperator.Peek(), next);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTablesContentShared.SyncTextInputCaret(arena, inputNode, _editModel, IsShowingPlaceholder, Disabled, forceActivityBump: true);
                }
            }

            void OnTextInput(RoutedEvent evt)
            {
                if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
                SyncModelFromLocal();
                if (_editModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            void OnPointerDown(RoutedEvent evt)
            {
                if (Disabled) return;
                SyncModelFromLocal();
                ArcTextEditHelper.MoveCaretFromPointer(arena, inputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, Disabled);
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;
            _editModel.CompositionChanged += OnModelSelectionChanged;
            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);
            arena.AddEventListener(inputNode, EventKind.PointerDown, OnPointerDown);

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _editModel.IsReadOnly = Disabled;
                if (!_editModel.IsComposing) SyncModelFromLocal();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : _localValue.Value;
                var placeholder = Placeholder ?? string.Empty;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(placeholder);
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, showingPlaceholder ? placeholder : raw);
                    ArcTablesContentShared.SyncTextInputCaret(arena, inputNode, _editModel, showingPlaceholder, Disabled);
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

        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "Text Filter", isEnabled: !Disabled);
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
        _editModel.IsReadOnly = Disabled;
        var target = _localValue.Peek();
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
        SyncModelFromLocal();
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        SyncModelFromLocal();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Escape && !string.IsNullOrEmpty(_localValue.Peek()))
        {
            evt.PreventDefault();
            Clear();
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }
}
