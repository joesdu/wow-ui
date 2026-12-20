using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Multi-line syntax-highlighted code editor (<c>ArcCodeEditor.wowui</c> + <c>ArcCodeEditor.wowui.cs</c>)
/// powered by <see cref="ArcSyntaxHighlighter"/> and <see cref="TextEditModel"/> active-line editing,
/// featuring line-number gutters, active-line highlighting, search match navigation, and compact density.
/// </summary>
public partial class ArcCodeEditor
{
    internal sealed record RenderedSyntaxSpan(string SpanKey, ArcSyntaxTokenKind Kind, string Text);

    internal sealed record RenderedCodeLine(
        int Number,
        string NumberText,
        bool IsActive,
        bool HasMatch,
        IReadOnlyList<RenderedSyntaxSpan> Spans);

    private readonly TextEditModel _lineEditModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcScopedState<int> _activeMatchIndex = new(0);
    private NodeId _lineInputNode = NodeId.None;
    private IClipboard _clipboard = ArcEditorsProShared.DefaultClipboard;
    private int _matchCursor = -1;
    private string _lastSearchQuery = string.Empty;
    private bool _suppressModelSync;

    /// <summary>Clipboard implementation used for active-line copy/cut/paste shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcEditorsProShared.DefaultClipboard;
    }

    /// <summary>Underlying <see cref="ElementTag.Input"/> node for active-line editing.</summary>
    public NodeId InputNode => _lineInputNode;

    /// <summary>True while the active-line editor input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Total number of lines in <see cref="Code"/> (minimum 1).</summary>
    public int LineCount => SplitLines(Code).Length;

    /// <summary>1-based active line clamped to <c>[1, LineCount]</c>.</summary>
    public int CurrentActiveLine => Math.Clamp(ActiveLine, 1, LineCount);

    /// <summary>Total occurrences of <see cref="SearchQuery"/> across <see cref="Code"/> (case-insensitive).</summary>
    public int MatchCount => CollectMatchLines(Code, SearchQuery).Count;

    /// <summary>1-based index of the currently focused search match (<c>0</c> when none navigated).</summary>
    public int ActiveMatchIndex => _activeMatchIndex.Value;

    internal string LanguageLabel => ArcSyntaxHighlighter.GetLanguageDisplayName(Language);

    internal string LineStatusText
    {
        get
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Create(inv, $"Ln {CurrentActiveLine} / {LineCount}");
        }
    }

    internal string EditLinePrefix
    {
        get
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Create(inv, $"L{CurrentActiveLine}:");
        }
    }

    internal string MatchSummaryText
    {
        get
        {
            var count = MatchCount;
            var inv = CultureInfo.InvariantCulture;
            if (count == 0) return "0 matches";
            var idx = _activeMatchIndex.Value;
            return idx > 0 && idx <= count
                ? string.Create(inv, $"{idx} / {count}")
                : string.Create(inv, $"{count} matches");
        }
    }

    internal IReadOnlyList<RenderedCodeLine> RenderedLines
    {
        get
        {
            var lines = SplitLines(Code);
            var lang = Language;
            var active = Math.Clamp(ActiveLine, 1, lines.Length);
            var query = SearchQuery;
            var hasQuery = !string.IsNullOrEmpty(query);
            var inv = CultureInfo.InvariantCulture;
            var result = new RenderedCodeLine[lines.Length];

            for (var i = 0; i < lines.Length; i++)
            {
                var lineNum = i + 1;
                var rawLine = lines[i];
                var tokens = ArcSyntaxHighlighter.TokenizeLine(rawLine, lang);
                var spans = new RenderedSyntaxSpan[tokens.Count];
                for (var s = 0; s < tokens.Count; s++)
                {
                    var tok = tokens[s];
                    spans[s] = new RenderedSyntaxSpan(
                        string.Create(inv, $"{lineNum}_{s}_{tok.Start}"),
                        tok.Kind,
                        tok.Text);
                }

                var hasMatch = hasQuery && rawLine.Contains(query, StringComparison.OrdinalIgnoreCase);
                result[i] = new RenderedCodeLine(
                    lineNum,
                    lineNum.ToString(inv),
                    lineNum == active,
                    hasMatch,
                    spans);
            }

            return result;
        }
    }

    /// <summary>Replaces the 1-based line <paramref name="lineNumber"/> with <paramref name="text"/> and notifies <see cref="OnCodeChange"/>.</summary>
    public void SetLine(int lineNumber, string text)
    {
        if (ReadOnly) return;

        var lines = SplitLines(Code);
        if (lineNumber < 1 || lineNumber > lines.Length)
        {
            return;
        }

        var sanitized = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (string.Equals(lines[lineNumber - 1], sanitized, StringComparison.Ordinal))
        {
            return;
        }

        lines[lineNumber - 1] = sanitized;
        var nextCode = string.Join('\n', lines);
        Code = nextCode;

        if (lineNumber == Math.Clamp(ActiveLine, 1, lines.Length))
        {
            SyncModelToActiveLine();
        }

        OnCodeChange?.Invoke(nextCode);
    }

    /// <summary>Moves <see cref="ActiveLine"/> to <paramref name="lineNumber"/> (clamped to valid 1-based range).</summary>
    public void GoToLine(int lineNumber)
    {
        var count = LineCount;
        var clamped = Math.Clamp(lineNumber, 1, count);
        ActiveLine = clamped;
        SyncModelToActiveLine();
        if (!ReadOnly && MountedArena is { } arena && !_lineInputNode.IsNone && arena.IsAlive(_lineInputNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(_lineInputNode);
        }
    }

    /// <summary>
    /// Advances to the next match of <see cref="SearchQuery"/> (wrapping around), calls <see cref="GoToLine"/>,
    /// and returns the 1-based matched line number (or <c>0</c> when no matches exist).
    /// </summary>
    public int FindNext()
    {
        var query = SearchQuery ?? string.Empty;
        if (!string.Equals(_lastSearchQuery, query, StringComparison.Ordinal))
        {
            _lastSearchQuery = query;
            _matchCursor = -1;
        }

        var matches = CollectMatchLines(Code, query);
        if (matches.Count == 0)
        {
            _matchCursor = -1;
            _activeMatchIndex.Value = 0;
            return 0;
        }

        _matchCursor = (_matchCursor + 1) % matches.Count;
        _activeMatchIndex.Value = _matchCursor + 1;
        var targetLine = matches[_matchCursor];
        GoToLine(targetLine);
        return targetLine;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        _activeMatchIndex.Attach(ref disposables);
        SyncModelToActiveLine();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!_lineInputNode.IsNone)
        {
            var inputNode = _lineInputNode;

            void OnModelTextChanged()
            {
                if (_suppressModelSync || ReadOnly) return;
                _editVersion.Value = _editVersion.Peek() + 1;
                SetLine(CurrentActiveLine, _lineEditModel.Text);
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcEditorsProShared.SyncTextInputCaret(arena, inputNode, _lineEditModel, isShowingPlaceholder: false, ReadOnly, forceActivityBump: true);
                }
            }

            void OnTextInput(RoutedEvent evt)
            {
                if (ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
                SyncModelToActiveLine();
                if (_lineEditModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            _lineEditModel.TextChanged += OnModelTextChanged;
            _lineEditModel.SelectionChanged += OnModelSelectionChanged;
            _lineEditModel.CompositionChanged += OnModelSelectionChanged;
            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = Code;
                _ = ActiveLine;
                _ = ReadOnly;
                _lineEditModel.IsReadOnly = ReadOnly;
                if (!_lineEditModel.IsComposing) SyncModelToActiveLine();
                if (arena.IsAlive(inputNode))
                {
                    var text = _lineEditModel.IsComposing ? _lineEditModel.DisplayText : _lineEditModel.Text;
                    arena.SetText(inputNode, text);
                    ArcEditorsProShared.SyncTextInputCaret(arena, inputNode, _lineEditModel, isShowingPlaceholder: false, ReadOnly);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _lineEditModel.TextChanged -= OnModelTextChanged;
                _lineEditModel.SelectionChanged -= OnModelSelectionChanged;
                _lineEditModel.CompositionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, OnTextInput);
                }
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Code;
            _ = Language;
            _ = ActiveLine;
            _ = ReadOnly;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcCodeEditorToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.TextBox,
            name: $"{LanguageLabel} Code Editor",
            value: LineStatusText,
            isEnabled: !ReadOnly,
            isFocusable: true);
    }

    private void SyncModelToActiveLine()
    {
        var lines = SplitLines(Code);
        var idx = Math.Clamp(ActiveLine, 1, lines.Length) - 1;
        var target = lines[idx];
        _lineEditModel.IsReadOnly = ReadOnly;
        if (string.Equals(_lineEditModel.Text, target, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            _lineEditModel.SetText(target);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void HandleFindNextClick() => _ = FindNext();

    private void HandleFocus()
    {
        SyncModelToActiveLine();
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _lineEditModel.EndComposition();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Up)
        {
            evt.PreventDefault();
            GoToLine(CurrentActiveLine - 1);
            return;
        }
        if (key == VirtualKey.Down)
        {
            evt.PreventDefault();
            GoToLine(CurrentActiveLine + 1);
            return;
        }
        if (key == VirtualKey.Enter && !ReadOnly)
        {
            evt.PreventDefault();
            InsertLineAfterActive();
            return;
        }
        if (ReadOnly) return;

        SyncModelToActiveLine();
        if (_lineEditModel.HandleKeyDown(key, evt.Modifiers, _clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void InsertLineAfterActive()
    {
        var lines = SplitLines(Code);
        var active = Math.Clamp(ActiveLine, 1, lines.Length);
        var nextLines = new List<string>(lines.Length + 1);
        for (var i = 0; i < lines.Length; i++)
        {
            nextLines.Add(lines[i]);
            if (i == active - 1)
            {
                nextLines.Add(string.Empty);
            }
        }
        var nextCode = string.Join('\n', nextLines);
        Code = nextCode;
        ActiveLine = active + 1;
        SyncModelToActiveLine();
        OnCodeChange?.Invoke(nextCode);
    }

    private static string[] SplitLines(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return [string.Empty];
        }
        var normalized = code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return normalized.Split('\n');
    }

    private static List<int> CollectMatchLines(string? code, string? query)
    {
        var result = new List<int>();
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(query))
        {
            return result;
        }

        var lines = SplitLines(code);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var pos = 0;
            while (pos <= line.Length - query.Length)
            {
                var found = line.IndexOf(query, pos, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                result.Add(i + 1);
                pos = found + query.Length;
            }
        }
        return result;
    }
}
