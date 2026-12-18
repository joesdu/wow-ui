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

    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private NodeId _inputNode = NodeId.None;

    /// <summary>Underlying text editing model for the pending tag draft.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>True while the draft input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Active non-null list of committed tags.</summary>
    public IReadOnlyList<string> CurrentTags => Tags ?? Array.Empty<string>();

    /// <summary>True when <see cref="MaxTags"/> has been reached.</summary>
    public bool IsAtCapacity => MaxTags.HasValue && CurrentTags.Count >= Math.Max(0, MaxTags.Value);

    /// <summary>True when placeholder hint text is displayed in the draft input.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            return _editModel.Text.Length == 0 && !string.IsNullOrEmpty(Placeholder);
        }
    }

    private IReadOnlyList<IndexedTag> IndexedTags
    {
        get
        {
            var src = CurrentTags;
            if (src.Count == 0) return Array.Empty<IndexedTag>();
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
        _editModel.SetText(string.Empty);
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
        var inputNode = _inputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
            }

            _editModel.TextChanged += OnModelChanged;
            _editModel.SelectionChanged += OnModelChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = Tags;
                _ = MaxTags;
                _ = Disabled;
                _editModel.IsReadOnly = Disabled || IsAtCapacity;

                var raw = _editModel.Text;
                var showingPlaceholder = raw.Length == 0 && !string.IsNullOrEmpty(Placeholder);
                var display = raw.Length == 0 ? (Placeholder ?? string.Empty) : raw;
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, display);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: _editModel.IsReadOnly, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _editModel.TextChanged -= OnModelChanged;
                _editModel.SelectionChanged -= OnModelChanged;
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
        var text = _editModel.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        _ = TryAddTag(text);
        _editModel.SetText(string.Empty);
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
            var combined = _editModel.Text + text;
            var parts = combined.Split(',');
            for (var i = 0; i < parts.Length - 1; i++)
            {
                _ = TryAddTag(parts[i]);
            }
            _editModel.SetText(parts[^1]);
            _editVersion.Value = _editVersion.Peek() + 1;
            evt.PreventDefault();
            return;
        }

        if (_editModel.HandleTextInput(text))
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
        if (key == VirtualKey.Backspace && _editModel.Text.Length == 0 && CurrentTags.Count > 0)
        {
            evt.PreventDefault();
            _ = RemoveTagAt(CurrentTags.Count - 1);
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
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, _textMeasurer, evt, IsShowingPlaceholder, isReadOnly: _editModel.IsReadOnly);
    }
}
