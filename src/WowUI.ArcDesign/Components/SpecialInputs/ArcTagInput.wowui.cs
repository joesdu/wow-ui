using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design multi-tag token input (<c>ArcTagInput.wowui</c> + <c>ArcTagInput.wowui.cs</c>)
/// supporting Enter/Comma tag creation, Backspace/click removal, deduplication, and <see cref="MaxTags"/> capacity limits.
/// </summary>
public partial class ArcTagInput : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly record struct IndexedTag(string Key, int Index, string Label);

    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;

    /// <summary>Underlying text editing model for the pending tag draft.</summary>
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

    /// <summary>True while the draft input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Active non-null list of committed tags.</summary>
    public IReadOnlyList<string> CurrentTags => Tags ?? [];

    /// <summary>True when <see cref="MaxTags"/> has been reached.</summary>
    public bool IsAtCapacity => MaxTags.HasValue && CurrentTags.Count >= Math.Max(0, MaxTags.Value);

    /// <summary>True when placeholder hint text is displayed in the draft input.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            return EditModel.Text.Length == 0 && !string.IsNullOrEmpty(Placeholder);
        }
    }

    private IReadOnlyList<IndexedTag> IndexedTags
    {
        get
        {
            var src = CurrentTags;
            if (src.Count == 0) return [];
            var list = new IndexedTag[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var label = src[i] ?? string.Empty;
                list[i] = new IndexedTag(string.Create(CultureInfo.InvariantCulture, $"{i}:{label}"), i, label);
            }
            return list;
        }
    }

    /// <summary>Attempts to add <paramref name="rawTag"/> respecting <see cref="AllowDuplicates"/> and <see cref="MaxTags"/>.</summary>
    public bool TryAddTag(string rawTag)
    {
        if (Disabled || string.IsNullOrWhiteSpace(rawTag)) return false;
        var candidate = rawTag.Trim();
        var current = CurrentTags;
        if (MaxTags.HasValue && current.Count >= Math.Max(0, MaxTags.Value)) return false;

        if (!AllowDuplicates)
        {
            for (var i = 0; i < current.Count; i++)
            {
                if (string.Equals(current[i], candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        var next = new string[current.Count + 1];
        for (var i = 0; i < current.Count; i++)
        {
            next[i] = current[i];
        }
        next[current.Count] = candidate;
        Tags = next;
        OnTagsChange?.Invoke(next);
        return true;
    }

    /// <summary>Removes the tag at zero-based <paramref name="index"/>.</summary>
    public bool RemoveTagAt(int index)
    {
        if (Disabled) return false;
        var current = CurrentTags;
        if (index < 0 || index >= current.Count) return false;

        var next = new string[current.Count - 1];
        var dst = 0;
        for (var i = 0; i < current.Count; i++)
        {
            if (i == index) continue;
            next[dst++] = current[i];
        }
        Tags = next;
        OnTagsChange?.Invoke(next);
        return true;
    }

    /// <summary>Removes the first matching <paramref name="tag"/>.</summary>
    public bool RemoveTag(string tag)
    {
        if (Disabled || string.IsNullOrEmpty(tag)) return false;
        var current = CurrentTags;
        for (var i = 0; i < current.Count; i++)
        {
            if (string.Equals(current[i], tag, StringComparison.OrdinalIgnoreCase))
            {
                return RemoveTagAt(i);
            }
        }
        return false;
    }

    /// <summary>Removes all tags and clears the draft text.</summary>
    public void ClearTags()
    {
        if (Disabled) return;
        EditModel.SetText(string.Empty);
        if (CurrentTags.Count == 0) return;
        var empty = Array.Empty<string>();
        Tags = empty;
        OnTagsChange?.Invoke(empty);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
            }

            EditModel.TextChanged += OnModelChanged;
            EditModel.SelectionChanged += OnModelChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = Tags;
                _ = MaxTags;
                _ = Disabled;
                EditModel.IsReadOnly = Disabled || IsAtCapacity;

                var raw = EditModel.Text;
                var showingPlaceholder = raw.Length == 0 && !string.IsNullOrEmpty(Placeholder);
                var display = raw.Length == 0 ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, EditModel, showingPlaceholder, isReadOnly: EditModel.IsReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                EditModel.TextChanged -= OnModelChanged;
                EditModel.SelectionChanged -= OnModelChanged;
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
        if (!InputNode.IsNone && arena.IsAlive(InputNode))
        {
            SyncInputSemantics(arena, InputNode);
        }
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        var tags = CurrentTags;
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Tags"),
            value: tags.Count > 0 ? string.Join(", ", tags) : string.Empty,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void CommitDraft()
    {
        var text = EditModel.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        _ = TryAddTag(text);
        EditModel.SetText(string.Empty);
        _editVersion.Value = _editVersion.Peek() + 1;
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        CommitDraft();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || IsAtCapacity || string.IsNullOrEmpty(evt.Text)) return;
        var text = evt.Text;
        if (text.Contains(','))
        {
            var combined = EditModel.Text + text;
            var parts = combined.Split(',');
            for (var i = 0; i < parts.Length - 1; i++)
            {
                _ = TryAddTag(parts[i]);
            }
            EditModel.SetText(parts[^1]);
            _editVersion.Value = _editVersion.Peek() + 1;
            evt.PreventDefault();
            return;
        }

        if (EditModel.HandleTextInput(text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            CommitDraft();
            return;
        }
        if (key == VirtualKey.Backspace && EditModel.Text.Length == 0 && CurrentTags.Count > 0)
        {
            evt.PreventDefault();
            _ = RemoveTagAt(CurrentTags.Count - 1);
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
        ArcTextEditHelper.MoveCaretFromPointer(arena, InputNode, EditModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: EditModel.IsReadOnly);
    }
}
