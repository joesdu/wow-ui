using System.Globalization;
using System.Text;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single styled text span parsed from VT100/ANSI SGR sequences in <see cref="ArcTerminalView"/>.</summary>
public sealed record ArcTerminalSpan(
    string SpanKey,
    string Text,
    ColorRgba Color,
    int AnsiColorCode,
    bool Bold,
    bool Dim);

/// <summary>Single rendered line in <see cref="ArcTerminalView"/>.</summary>
public sealed record ArcTerminalLine(
    int Sequence,
    IReadOnlyList<ArcTerminalSpan> Spans,
    bool IsCommand = false);

/// <summary>
/// Pure managed VT100/ANSI terminal view (<c>ArcTerminalView.wowui</c> + <c>ArcTerminalView.wowui.cs</c>)
/// parsing ANSI SGR color &amp; weight escape codes (<c>0</c>, <c>1</c>, <c>2</c>, <c>30-37</c>, <c>39</c>, <c>90-97</c>)
/// into styled spans, with interactive command input, command history navigation, and ring-buffered line limits.
/// </summary>
public partial class ArcTerminalView
{
    private const string InputPlaceholder = "Type command and press Enter...";

    private static readonly ColorRgba DefaultForeground = ColorRgba.FromHex("#E6E8EE");
    private static readonly ColorRgba PromptAccent = ColorRgba.FromHex("#4ADE80");

    private static readonly ColorRgba[] StandardAnsiColors =
    [
        ColorRgba.FromHex("#4B5563"), // 30 Black
        ColorRgba.FromHex("#EF4444"), // 31 Red
        ColorRgba.FromHex("#22C55E"), // 32 Green
        ColorRgba.FromHex("#EAB308"), // 33 Yellow
        ColorRgba.FromHex("#3B82F6"), // 34 Blue
        ColorRgba.FromHex("#A855F7"), // 35 Magenta
        ColorRgba.FromHex("#06B6D4"), // 36 Cyan
        ColorRgba.FromHex("#E5E7EB")  // 37 White
    ];

    private static readonly ColorRgba[] BrightAnsiColors =
    [
        ColorRgba.FromHex("#6B7280"), // 90 Bright Black
        ColorRgba.FromHex("#F87171"), // 91 Bright Red
        ColorRgba.FromHex("#4ADE80"), // 92 Bright Green
        ColorRgba.FromHex("#FACC15"), // 93 Bright Yellow
        ColorRgba.FromHex("#60A5FA"), // 94 Bright Blue
        ColorRgba.FromHex("#C084FC"), // 95 Bright Magenta
        ColorRgba.FromHex("#22D3EE"), // 96 Bright Cyan
        ColorRgba.FromHex("#FFFFFF")  // 97 Bright White
    ];

    private readonly List<ArcTerminalLine> _lines = [with(32)];
    private readonly List<string> _history = [with(16)];
    private readonly TextEditModel _inputModel = new(isMultiline: false);
    private readonly ArcScopedState<int> _bufferRevision = new(0);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ArcScopedState<bool> _focused = new(false);
    private NodeId _outputNode = NodeId.None;
    private int _nextSequence = 1;
    private int _historyCursor = -1;
    private int _cachedSnapshotRevision = -1;
    private ArcTerminalLine[] _cachedSnapshot = [];
    private ReactiveScheduler? _mountedScheduler;
    private IClipboard _clipboard = ArcEditorsProShared.DefaultClipboard;
    private bool _hasExplicitClipboard;

    /// <summary>Clipboard implementation for terminal command input copy/paste shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _hasExplicitClipboard ? _clipboard : (InputServicesAmbient.TryGetClipboard(MountedArena) ?? _clipboard);
        set
        {
            _clipboard = value ?? ArcEditorsProShared.DefaultClipboard;
            _hasExplicitClipboard = value is not null;
        }
    }

    /// <summary>Underlying command input <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the terminal command input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>Current buffered terminal output lines.</summary>
    public IReadOnlyList<ArcTerminalLine> Lines
    {
        get
        {
            var rev = _bufferRevision.Value;
            if (_cachedSnapshotRevision != rev)
            {
                _cachedSnapshotRevision = rev;
                _cachedSnapshot = _lines.Count == 0 ? [] : _lines.ToArray();
            }
            return _cachedSnapshot;
        }
    }

    /// <summary>Current number of buffered terminal lines.</summary>
    public int LineCount
    {
        get
        {
            _ = _bufferRevision.Value;
            return _lines.Count;
        }
    }

    /// <summary>Number of commands recorded in interactive shell history.</summary>
    public int HistoryCount
    {
        get
        {
            _ = _bufferRevision.Value;
            return _history.Count;
        }
    }

    /// <summary>Chronological list of commands submitted through <see cref="SubmitCommand"/>.</summary>
    public IReadOnlyList<string> CommandHistory
    {
        get
        {
            _ = _bufferRevision.Value;
            return _history;
        }
    }

    internal IReadOnlyList<ArcTerminalLine> RenderedLines => Lines;

    internal string StatsText
    {
        get
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Create(inv, $"{LineCount} lines · {HistoryCount} cmds");
        }
    }

    internal bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _inputModel.IsComposing ? _inputModel.DisplayText : _inputModel.Text;
            return string.IsNullOrEmpty(raw);
        }
    }

    /// <summary>
    /// Appends raw text (potentially containing multiple lines and ANSI SGR escape sequences)
    /// into the terminal buffer, trimming oldest lines beyond <see cref="MaxLines"/>.
    /// </summary>
    public void WriteOutput(string text)
    {
        if (text is null) return;

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (normalized.Length > 1 && normalized[^1] == '\n')
        {
            normalized = normalized[..^1];
        }

        var rawLines = normalized.Split('\n');
        for (var i = 0; i < rawLines.Length; i++)
        {
            var seq = _nextSequence++;
            var spans = ParseAnsiLine(seq, rawLines[i]);
            _lines.Add(new ArcTerminalLine(seq, spans, IsCommand: false));
        }

        TrimToMaxLines();
        _bufferRevision.Value = _bufferRevision.Peek() + 1;
        ScrollOutputToBottom();
    }

    /// <summary>
    /// Records <paramref name="command"/> in history, echoes it with <see cref="Prompt"/>,
    /// clears the input box, and invokes <see cref="OnCommand"/>.
    /// </summary>
    public void SubmitCommand(string command)
    {
        var trimmed = (command ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        _history.Add(trimmed);
        _historyCursor = _history.Count;

        var seq = _nextSequence++;
        var inv = CultureInfo.InvariantCulture;
        var promptText = string.IsNullOrEmpty(Prompt) ? "$" : Prompt;
        var spans = new ArcTerminalSpan[]
        {
            new(string.Create(inv, $"t{seq}_p"), $"{promptText} ", PromptAccent, 92, Bold: true, Dim: false),
            new(string.Create(inv, $"t{seq}_c"), trimmed, DefaultForeground, 0, Bold: false, Dim: false)
        };
        _lines.Add(new ArcTerminalLine(seq, spans, IsCommand: true));
        TrimToMaxLines();

        _inputModel.SetText(string.Empty);
        _editVersion.Value = _editVersion.Peek() + 1;
        _bufferRevision.Value = _bufferRevision.Peek() + 1;
        ScrollOutputToBottom();

        OnCommand?.Invoke(trimmed);
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(InputNode);
        }
    }

    /// <summary>Clears all visible terminal output lines while preserving command history.</summary>
    public void Clear()
    {
        if (_lines.Count == 0) return;
        _lines.Clear();
        _bufferRevision.Value = _bufferRevision.Peek() + 1;
    }

    /// <summary>Parses a single VT100/ANSI SGR encoded line into styled <see cref="ArcTerminalSpan"/> segments.</summary>
    public static IReadOnlyList<ArcTerminalSpan> ParseAnsiLine(int sequence, string line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return [];
        }

        var spans = new List<ArcTerminalSpan>(4);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(line.Length);

        var currentColor = DefaultForeground;
        var currentCode = 0;
        var bold = false;
        var dim = false;

        void Flush()
        {
            if (sb.Length == 0) return;
            spans.Add(new ArcTerminalSpan(
                string.Create(inv, $"t{sequence}_{spans.Count}"),
                sb.ToString(),
                currentColor,
                currentCode,
                bold,
                dim));
            sb.Clear();
        }

        var i = 0;
        var len = line.Length;
        while (i < len)
        {
            if (line[i] == '\x1b' && i + 1 < len && line[i + 1] == '[')
            {
                var seqStart = i + 2;
                var seqEnd = seqStart;
                while (seqEnd < len && line[seqEnd] is (>= '0' and <= '9') or ';' or '?')
                {
                    seqEnd++;
                }

                if (seqEnd < len)
                {
                    var finalChar = line[seqEnd];
                    if (finalChar == 'm')
                    {
                        Flush();
                        ApplySgrCodes(line.AsSpan(seqStart, seqEnd - seqStart), ref currentColor, ref currentCode, ref bold, ref dim);
                    }
                    i = seqEnd + 1;
                    continue;
                }
            }

            sb.Append(line[i]);
            i++;
        }

        Flush();
        return spans;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _bufferRevision.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        _focused.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        _mountedScheduler = scheduler;
        disposables.Add(new ActionDisposable(() => _mountedScheduler = null));

        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;

            void OnModelChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcEditorsProShared.SyncTextInputCaret(arena, inputNode, _inputModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
                }
            }

            void OnTextInput(RoutedEvent evt)
            {
                if (string.IsNullOrEmpty(evt.Text)) return;
                if (_inputModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            _inputModel.TextChanged += OnModelChanged;
            _inputModel.SelectionChanged += OnModelChanged;
            _inputModel.CompositionChanged += OnModelChanged;
            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var raw = _inputModel.IsComposing ? _inputModel.DisplayText : _inputModel.Text;
                var showingPlaceholder = string.IsNullOrEmpty(raw);
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, showingPlaceholder ? InputPlaceholder : raw);
                    ArcEditorsProShared.SyncTextInputCaret(arena, inputNode, _inputModel, showingPlaceholder, isReadOnly: false);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                _inputModel.TextChanged -= OnModelChanged;
                _inputModel.SelectionChanged -= OnModelChanged;
                _inputModel.CompositionChanged -= OnModelChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
                if (arena.IsAlive(inputNode))
                {
                    arena.RemoveEventListener(inputNode, EventKind.TextInput, OnTextInput);
                }
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _bufferRevision.Value;
            _ = Title;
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
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(Title) ? "Terminal" : Title,
            value: StatsText);
    }

    private void ScrollOutputToBottom()
    {
        if (MountedArena is { } arena && !_outputNode.IsNone && arena.IsAlive(_outputNode))
        {
            var estHeight = MathF.Max(0f, (_lines.Count * (Compact ? 20f : 24f)) + 64f);
            var bounds = LayoutStyleTable.GetScrollBounds(arena, _outputNode);
            var targetY = MathF.Max(estHeight, bounds.MaxScrollY);
            _ = LayoutStyleTable.SetScrollOffset(arena, _outputNode, 0f, targetY);
            _mountedScheduler?.PostToFrame(() =>
            {
                if (MountedArena is { } postArena && !_outputNode.IsNone && postArena.IsAlive(_outputNode))
                {
                    var postBounds = LayoutStyleTable.GetScrollBounds(postArena, _outputNode);
                    var postY = postBounds.MaxScrollY > 0f ? postBounds.MaxScrollY : estHeight;
                    _ = LayoutStyleTable.SetScrollOffset(postArena, _outputNode, 0f, postY);
                }
            });
        }
    }

    private void TrimToMaxLines()
    {
        var limit = Math.Max(1, MaxLines);
        if (_lines.Count > limit)
        {
            _lines.RemoveRange(0, _lines.Count - limit);
        }
    }

    private void HandleInputPointerDown(RoutedEvent evt)
    {
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            ArcTextEditHelper.MoveCaretFromPointer(
                arena,
                InputNode,
                _inputModel,
                ArcTextEditHelper.ResolveTextMeasurer(arena),
                evt,
                IsShowingPlaceholder,
                isReadOnly: false);
        }
    }

    private void HandleFocus() => _focused.Value = true;

    private void HandleBlur()
    {
        _focused.Value = false;
        _inputModel.EndComposition();
    }

    private void HandleSubmitInput()
    {
        var cmd = _inputModel.Text;
        if (!string.IsNullOrWhiteSpace(cmd))
        {
            SubmitCommand(cmd);
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            HandleSubmitInput();
            return;
        }
        if (key == VirtualKey.Up && _history.Count > 0)
        {
            evt.PreventDefault();
            if (_historyCursor < 0 || _historyCursor > _history.Count)
            {
                _historyCursor = _history.Count;
            }
            if (_historyCursor > 0)
            {
                _historyCursor--;
                _inputModel.SetText(_history[_historyCursor]);
                _editVersion.Value = _editVersion.Peek() + 1;
            }
            return;
        }
        if (key == VirtualKey.Down && _history.Count > 0)
        {
            evt.PreventDefault();
            if (_historyCursor >= 0 && _historyCursor < _history.Count - 1)
            {
                _historyCursor++;
                _inputModel.SetText(_history[_historyCursor]);
            }
            else
            {
                _historyCursor = _history.Count;
                _inputModel.SetText(string.Empty);
            }
            _editVersion.Value = _editVersion.Peek() + 1;
            return;
        }

        if (_inputModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private static void ApplySgrCodes(
        ReadOnlySpan<char> codes,
        ref ColorRgba currentColor,
        ref int currentCode,
        ref bool bold,
        ref bool dim)
    {
        if (codes.IsEmpty)
        {
            currentColor = DefaultForeground;
            currentCode = 0;
            bold = false;
            dim = false;
            return;
        }

        var pos = 0;
        while (pos <= codes.Length)
        {
            var sep = codes[pos..].IndexOf(';');
            var token = sep < 0 ? codes[pos..] : codes.Slice(pos, sep);
            var code = 0;
            if (!token.IsEmpty)
            {
                _ = int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
            }

            if (code == 0)
            {
                currentColor = DefaultForeground;
                currentCode = 0;
                bold = false;
                dim = false;
            }
            else if (code == 1)
            {
                bold = true;
            }
            else if (code == 2)
            {
                dim = true;
            }
            else if (code == 22)
            {
                bold = false;
                dim = false;
            }
            else if (code == 39)
            {
                currentColor = DefaultForeground;
                currentCode = 0;
            }
            else if (code is >= 30 and <= 37)
            {
                currentColor = StandardAnsiColors[code - 30];
                currentCode = code;
            }
            else if (code is >= 90 and <= 97)
            {
                currentColor = BrightAnsiColors[code - 90];
                currentCode = code;
            }

            if (sep < 0) break;
            pos += sep + 1;
        }
    }
}
