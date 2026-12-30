using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Discriminates plain text spans from structured inline chips in <see cref="ArcTokenTextEditor"/>.</summary>
public enum ArcTokenSegmentKind : byte
{
    Text = 0,
    Token = 1
}

/// <summary>Structured inline text or chip/token segment inside <see cref="ArcTokenTextEditor"/>.</summary>
public sealed record ArcTextSegment(
    string Id,
    ArcTokenSegmentKind Kind,
    string Value,
    string? Label = null,
    ArcStatus Tone = ArcStatus.Default)
{
    /// <summary>Effective label displayed inside token chips (falls back to <see cref="Value"/>).</summary>
    public string DisplayLabel => string.IsNullOrEmpty(Label) ? Value : Label;

    /// <summary>Creates a plain text segment.</summary>
    public static ArcTextSegment CreateText(string value, string? id = null)
        => new(id ?? Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture), ArcTokenSegmentKind.Text, value ?? string.Empty);

    /// <summary>Creates a structured inline token chip segment.</summary>
    public static ArcTextSegment CreateToken(string value, string? label = null, ArcStatus tone = ArcStatus.Default, string? id = null)
        => new(id ?? Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture), ArcTokenSegmentKind.Token, value ?? string.Empty, label, tone);
}

/// <summary>
/// Arc Design structured text + inline chip/token segments editor (<c>ArcTokenTextEditor.wowui</c> +
/// <c>ArcTokenTextEditor.wowui.cs</c>) supporting inline <c>{{token}}</c> expansion, programmatic
/// <see cref="InsertToken"/>, Backspace segment deletion, and serialized text synchronization.
/// </summary>
public partial class ArcTokenTextEditor : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly record struct IndexedSegment(string Key, int Index, ArcTextSegment Segment)
    {
        public string DisplayLabel => Segment.DisplayLabel;
    }

    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private string _lastSyncedText = string.Empty;
    private int _nextSegmentId;
    private bool _suppressSync;

    /// <summary>Underlying text editing model for trailing live text input.</summary>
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

    /// <summary>True while the editor input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Active non-null list of structured segments.</summary>
    public IReadOnlyList<ArcTextSegment> CurrentSegments => Segments ?? [];

    /// <summary>True when placeholder hint text is shown.</summary>
    public bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            return CurrentSegments.Count == 0 && EditModel.Text.Length == 0 && !string.IsNullOrEmpty(Placeholder);
        }
    }

    private IReadOnlyList<IndexedSegment> IndexedSegments
    {
        get
        {
            var src = CurrentSegments;
            if (src.Count == 0) return [];
            var arr = new IndexedSegment[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var seg = src[i];
                var key = string.Create(CultureInfo.InvariantCulture, $"{i}:{seg.Id}");
                arr[i] = new IndexedSegment(key, i, seg);
            }
            return arr;
        }
    }

    /// <summary>Flushes any pending draft text and appends a structured inline token chip segment.</summary>
    public void InsertToken(string value, string? label = null, ArcStatus tone = ArcStatus.Default)
    {
        if (Disabled || ReadOnly || string.IsNullOrWhiteSpace(value)) return;

        var list = new List<ArcTextSegment>(CurrentSegments.Count + 2);
        for (var i = 0; i < CurrentSegments.Count; i++)
        {
            list.Add(CurrentSegments[i]);
        }

        var draft = EditModel.Text;
        if (!string.IsNullOrEmpty(draft))
        {
            list.Add(new ArcTextSegment(NextId(), ArcTokenSegmentKind.Text, draft));
            _suppressSync = true;
            try
            {
                EditModel.SetText(string.Empty);
            }
            finally
            {
                _suppressSync = false;
            }
        }

        list.Add(new ArcTextSegment(NextId(), ArcTokenSegmentKind.Token, value.Trim(), label, tone));
        CommitSegments(list);
    }

    /// <summary>Appends a plain text segment to <see cref="Segments"/>.</summary>
    public void InsertTextSegment(string text)
    {
        if (Disabled || ReadOnly || string.IsNullOrEmpty(text)) return;
        var list = new List<ArcTextSegment>(CurrentSegments.Count + 1);
        for (var i = 0; i < CurrentSegments.Count; i++)
        {
            list.Add(CurrentSegments[i]);
        }
        list.Add(new ArcTextSegment(NextId(), ArcTokenSegmentKind.Text, text));
        CommitSegments(list);
    }

    /// <summary>Removes the segment at zero-based <paramref name="index"/>.</summary>
    public bool RemoveSegmentAt(int index)
    {
        if (Disabled || ReadOnly) return false;
        var src = CurrentSegments;
        if (index < 0 || index >= src.Count) return false;

        var next = new List<ArcTextSegment>(src.Count - 1);
        for (var i = 0; i < src.Count; i++)
        {
            if (i != index) next.Add(src[i]);
        }
        CommitSegments(next);
        return true;
    }

    /// <summary>Clears all segments and pending draft text.</summary>
    public void Clear()
    {
        if (Disabled || ReadOnly) return;
        _suppressSync = true;
        try
        {
            EditModel.SetText(string.Empty);
        }
        finally
        {
            _suppressSync = false;
        }
        CommitSegments([]);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        if (CurrentSegments.Count == 0 && !string.IsNullOrEmpty(Text))
        {
            var parsed = ParseSegments(Text, NextId);
            if (parsed.Count > 0)
            {
                Segments = parsed;
            }
        }
        else if (CurrentSegments.Count > 0 && string.IsNullOrEmpty(Text))
        {
            Text = Serialize(CurrentSegments, string.Empty);
        }
        _lastSyncedText = Text ?? string.Empty;
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = InputNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressSync) return;
                TryExpandInlineTokens();
                var serialized = Serialize(CurrentSegments, EditModel.Text);
                _lastSyncedText = serialized;
                Text = serialized;
                _editVersion.Value = _editVersion.Peek() + 1;
                OnTextChange?.Invoke(serialized);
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
                var incomingText = Text ?? string.Empty;
                if (!string.Equals(incomingText, _lastSyncedText, StringComparison.Ordinal))
                {
                    _lastSyncedText = incomingText;
                    _suppressSync = true;
                    try
                    {
                        EditModel.SetText(string.Empty);
                    }
                    finally
                    {
                        _suppressSync = false;
                    }
                    Segments = incomingText.Length > 0 ? ParseSegments(incomingText, NextId) : [];
                }

                _ = _editVersion.Value;
                _ = Segments;
                _ = ReadOnly;
                _ = Disabled;
                EditModel.IsReadOnly = Disabled || ReadOnly;

                var raw = EditModel.Text;
                var showingPlaceholder = CurrentSegments.Count == 0 && raw.Length == 0 && !string.IsNullOrEmpty(Placeholder);
                var display = showingPlaceholder ? (Placeholder ?? string.Empty) : raw;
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Placeholder) ? Placeholder : "Token text editor"),
            value: Serialize(CurrentSegments, EditModel.Text),
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void CommitSegments(IReadOnlyList<ArcTextSegment> next)
    {
        Segments = next;
        var serialized = Serialize(next, EditModel.Text);
        _lastSyncedText = serialized;
        Text = serialized;
        _editVersion.Value = _editVersion.Peek() + 1;
        OnSegmentsChange?.Invoke(next);
        OnTextChange?.Invoke(serialized);
    }

    private void TryExpandInlineTokens()
    {
        var draft = EditModel.Text;
        var openIdx = draft.IndexOf("{{", StringComparison.Ordinal);
        if (openIdx < 0) return;
        var closeIdx = draft.IndexOf("}}", openIdx + 2, StringComparison.Ordinal);
        if (closeIdx < 0) return;

        var tokenVal = draft.Substring(openIdx + 2, closeIdx - openIdx - 2).Trim();
        if (tokenVal.Length == 0) return;

        var before = draft[..openIdx];
        var after = draft[(closeIdx + 2)..];

        var list = new List<ArcTextSegment>(CurrentSegments.Count + 2);
        for (var i = 0; i < CurrentSegments.Count; i++)
        {
            list.Add(CurrentSegments[i]);
        }
        if (before.Length > 0)
        {
            list.Add(new ArcTextSegment(NextId(), ArcTokenSegmentKind.Text, before));
        }
        list.Add(new ArcTextSegment(NextId(), ArcTokenSegmentKind.Token, tokenVal));

        _suppressSync = true;
        try
        {
            EditModel.SetText(after);
        }
        finally
        {
            _suppressSync = false;
        }

        Segments = list;
        OnSegmentsChange?.Invoke(list);
    }

    private string NextId()
        => string.Create(CultureInfo.InvariantCulture, $"seg-{++_nextSegmentId}");

    private void HandleFocus()
    {
        if (Disabled) return;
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
        if (EditModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Backspace && EditModel.CaretIndex == 0 && !EditModel.HasSelection && CurrentSegments.Count > 0 && !ReadOnly)
        {
            evt.PreventDefault();
            _ = RemoveSegmentAt(CurrentSegments.Count - 1);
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

    private static string Serialize(IReadOnlyList<ArcTextSegment> segments, string trailingDraft)
    {
        var sb = new StringBuilder(64);
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.Kind == ArcTokenSegmentKind.Token)
            {
                sb.Append("{{").Append(seg.Value).Append("}}");
            }
            else
            {
                sb.Append(seg.Value);
            }
        }
        if (!string.IsNullOrEmpty(trailingDraft))
        {
            sb.Append(trailingDraft);
        }
        return sb.ToString();
    }

    private static List<ArcTextSegment> ParseSegments(string text, Func<string> idFactory)
    {
        var list = new List<ArcTextSegment>();
        var pos = 0;
        while (pos < text.Length)
        {
            var open = text.IndexOf("{{", pos, StringComparison.Ordinal);
            if (open < 0)
            {
                list.Add(new ArcTextSegment(idFactory(), ArcTokenSegmentKind.Text, text[pos..]));
                break;
            }
            var close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                list.Add(new ArcTextSegment(idFactory(), ArcTokenSegmentKind.Text, text[pos..]));
                break;
            }
            if (open > pos)
            {
                list.Add(new ArcTextSegment(idFactory(), ArcTokenSegmentKind.Text, text[pos..open]));
            }
            var tokenVal = text.Substring(open + 2, close - open - 2).Trim();
            if (tokenVal.Length > 0)
            {
                list.Add(new ArcTextSegment(idFactory(), ArcTokenSegmentKind.Token, tokenVal));
            }
            pos = close + 2;
        }
        return list;
    }
}
