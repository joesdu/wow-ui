using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Editor kind for a single row in <see cref="ArcPropertyGrid"/>.</summary>
public enum ArcPropertyValueKind : byte
{
    Text = 0,
    Number = 1,
    Boolean = 2,
    Choice = 3
}

/// <summary>Zero-reflection declarative property descriptor for <see cref="ArcPropertyGrid"/>.</summary>
public sealed record ArcPropertyEntry(
    string Key,
    string Label,
    ArcPropertyValueKind Kind,
    string Value = "",
    string Category = "General",
    string? Description = null,
    IReadOnlyList<string>? Choices = null,
    bool ReadOnly = false);

/// <summary>
/// Zero-reflection categorized property inspector table (<c>ArcPropertyGrid.wowui</c> + <c>ArcPropertyGrid.wowui.cs</c>)
/// supporting Text, Number, Boolean, and Choice editors with live search filtering and collapsible categories.
/// </summary>
public partial class ArcPropertyGrid
{
    internal sealed record ChoiceOptionState(string OptionKey, string Label, bool IsSelected);

    internal sealed record PropertyRowState(
        ArcPropertyEntry Entry,
        string CurrentValue,
        bool BoolValue,
        IReadOnlyList<ChoiceOptionState> Choices);

    internal sealed record PropertyGroupState(
        string Category,
        bool IsCollapsed,
        IReadOnlyList<PropertyRowState> Rows);

    private readonly Dictionary<string, string> _values = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _collapsedCategories = [with(StringComparer.Ordinal)];
    private readonly ArcScopedState<int> _revision = new(0);
    private IReadOnlyList<ArcPropertyEntry>? _lastSyncedEntries;

    internal IReadOnlyList<PropertyGroupState> VisibleGroups
    {
        get
        {
            _ = _revision.Value;
            var entries = Entries ?? [];
            var query = SearchQuery?.Trim();
            var hasQuery = !string.IsNullOrEmpty(query);

            var categoryOrder = new List<string>(4);
            var map = new Dictionary<string, List<PropertyRowState>>(StringComparer.Ordinal);

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (hasQuery && !MatchesSearch(entry, query!))
                {
                    continue;
                }

                var cat = string.IsNullOrWhiteSpace(entry.Category) ? "General" : entry.Category;
                if (!map.TryGetValue(cat, out var bucket))
                {
                    bucket = [with(4)];
                    map[cat] = bucket;
                    categoryOrder.Add(cat);
                }

                var currentVal = _values.TryGetValue(entry.Key, out var stored) ? stored : (entry.Value ?? string.Empty);
                var boolVal = string.Equals(currentVal, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(currentVal, "1", StringComparison.Ordinal);

                IReadOnlyList<ChoiceOptionState> choices = [];
                if (entry.Kind == ArcPropertyValueKind.Choice && entry.Choices is { Count: > 0 } rawChoices)
                {
                    var optArr = new ChoiceOptionState[rawChoices.Count];
                    for (var c = 0; c < rawChoices.Count; c++)
                    {
                        var label = rawChoices[c];
                        optArr[c] = new ChoiceOptionState(
                            $"{entry.Key}::{c}",
                            label,
                            string.Equals(currentVal, label, StringComparison.Ordinal));
                    }
                    choices = optArr;
                }

                bucket.Add(new PropertyRowState(entry, currentVal, boolVal, choices));
            }

            var groups = new PropertyGroupState[categoryOrder.Count];
            for (var i = 0; i < categoryOrder.Count; i++)
            {
                var cat = categoryOrder[i];
                groups[i] = new PropertyGroupState(cat, _collapsedCategories.Contains(cat), map[cat]);
            }
            return groups;
        }
    }

    /// <summary>Looks up the current string value for property <paramref name="key"/>.</summary>
    public bool TryGetValue(string key, out string value)
    {
        if (string.IsNullOrEmpty(key))
        {
            value = string.Empty;
            return false;
        }
        if (_values.TryGetValue(key, out var stored))
        {
            value = stored;
            return true;
        }
        var entry = FindEntry(key);
        if (entry is not null)
        {
            value = entry.Value ?? string.Empty;
            return true;
        }
        value = string.Empty;
        return false;
    }

    /// <summary>Updates the value of property <paramref name="key"/> and invokes <see cref="OnPropertyChanged"/>.</summary>
    public void SetValue(string key, string value)
    {
        var entry = FindEntry(key);
        if (entry is null || entry.ReadOnly) return;

        var next = value ?? string.Empty;
        var current = _values.TryGetValue(key, out var existing) ? existing : (entry.Value ?? string.Empty);
        if (string.Equals(current, next, StringComparison.Ordinal)) return;

        _values[key] = next;
        _revision.Value = _revision.Peek() + 1;
        OnPropertyChanged?.Invoke(key, next);
    }

    /// <summary>Toggles a boolean property entry.</summary>
    public void ToggleBool(string key)
    {
        if (!TryGetValue(key, out var cur)) return;
        var isTrue = string.Equals(cur, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(cur, "1", StringComparison.Ordinal);
        SetValue(key, isTrue ? "false" : "true");
    }

    /// <summary>Increments or decrements a numeric property entry by <paramref name="delta"/>.</summary>
    public void StepNumber(string key, double delta)
    {
        if (!TryGetValue(key, out var cur)) return;
        var parsed = double.TryParse(cur, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && double.IsFinite(val)
            ? val
            : 0.0;
        var next = (parsed + delta).ToString("0.######", CultureInfo.InvariantCulture);
        SetValue(key, next);
    }

    /// <summary>Expands or collapses a category group by name.</summary>
    public void ToggleCategory(string category)
    {
        if (string.IsNullOrEmpty(category)) return;
        if (!_collapsedCategories.Remove(category))
        {
            _collapsedCategories.Add(category);
        }
        _revision.Value = _revision.Peek() + 1;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        SyncEntriesFromProp(Entries);
        _revision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            var next = Entries;
            if (!ReferenceEquals(next, _lastSyncedEntries))
            {
                SyncEntriesFromProp(next);
                _revision.Value = _revision.Peek() + 1;
            }
        }, scheduler));

        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Property Grid");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcEditorToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void SyncEntriesFromProp(IReadOnlyList<ArcPropertyEntry>? entries)
    {
        _lastSyncedEntries = entries;
        _values.Clear();
        if (entries is null) return;
        for (var i = 0; i < entries.Count; i++)
        {
            _values[entries[i].Key] = entries[i].Value ?? string.Empty;
        }
    }

    private ArcPropertyEntry? FindEntry(string key)
    {
        var list = Entries;
        if (list is null) return null;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
            {
                return list[i];
            }
        }
        return null;
    }

    private void HandleTextInput(RoutedEvent evt, string key, bool numericOnly)
    {
        if (string.IsNullOrEmpty(evt.Text)) return;
        if (!TryGetValue(key, out var current)) return;

        var incoming = evt.Text;
        if (numericOnly)
        {
            Span<char> buf = incoming.Length <= 64 ? stackalloc char[incoming.Length] : new char[incoming.Length];
            var len = 0;
            for (var i = 0; i < incoming.Length; i++)
            {
                var c = incoming[i];
                if (c is >= '0' and <= '9' or '.' or '-' or '+')
                {
                    buf[len++] = c;
                }
            }
            if (len == 0) return;
            incoming = new string(buf[..len]);
        }

        var next = evt.IsIncrementalTextInput ? current + incoming : incoming;
        evt.PreventDefault();
        SetValue(key, next);
    }

    private void HandleKeyDown(RoutedEvent evt, string key, bool isNumber)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk == VirtualKey.Backspace)
        {
            if (TryGetValue(key, out var cur) && cur.Length > 0)
            {
                evt.PreventDefault();
                var prev = WowUI.Controls.TextEditModel.SnapToGraphemeBoundary(cur, cur.Length - 1, roundUp: false);
                SetValue(key, cur[..prev]);
            }
        }
        else if (isNumber && vk == VirtualKey.Up)
        {
            evt.PreventDefault();
            StepNumber(key, 1.0);
        }
        else if (isNumber && vk == VirtualKey.Down)
        {
            evt.PreventDefault();
            StepNumber(key, -1.0);
        }
    }

    private static bool MatchesSearch(ArcPropertyEntry entry, string query)
        => entry.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
           || entry.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
           || (!string.IsNullOrEmpty(entry.Category) && entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
           || (!string.IsNullOrEmpty(entry.Description) && entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
}
