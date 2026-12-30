using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Formatting and history commands supported by <see cref="ArcRichTextEditor.ApplyFormat"/>.</summary>
public enum ArcRichFormat : byte
{
    Bold = 0,
    Italic = 1,
    Heading = 2,
    BulletList = 3,
    Quote = 4,
    InlineCode = 5,
    Link = 6,
    Undo = 7,
    Redo = 8
}

/// <summary>
/// Block rich-text Markdown editor (<c>ArcRichTextEditor.wowui</c> + <c>ArcRichTextEditor.wowui.cs</c>)
/// equipped with a formatting toolbar (Bold, Italic, Heading, Bullet List, Quote, Inline Code, Link, Undo/Redo),
/// multiline <see cref="TextEditModel"/> editing, keyboard shortcuts, and live <see cref="ArcMarkdown"/> preview.
/// </summary>
public partial class ArcRichTextEditor
{
    private readonly TextEditModel _editModel = new(isMultiline: true);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<bool> _showPreview = new(true);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private string _lastSyncedMarkdown = string.Empty;
    private bool _suppressModelSync;
    private IClipboard _clipboard = ArcEditorsProShared.DefaultClipboard;
    private bool _hasExplicitClipboard;

    /// <summary>Clipboard implementation for copy/cut/paste keyboard shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _hasExplicitClipboard ? _clipboard : (InputServicesAmbient.TryGetClipboard(MountedArena) ?? _clipboard);
        set
        {
            _clipboard = value ?? ArcEditorsProShared.DefaultClipboard;
            _hasExplicitClipboard = value is not null;
        }
    }

    /// <summary>Underlying multiline <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode { get; private set; } = NodeId.None;

    /// <summary>True while the rich text editor input holds focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True when the live formatted block preview pane is shown.</summary>
    public bool ShowPreview => _showPreview.Value;

    /// <summary>True when an undo step is available in edit history.</summary>
    public bool CanUndo
    {
        get
        {
            _ = _editVersion.Value;
            return _editModel.CanUndo;
        }
    }

    /// <summary>True when a redo step is available in edit history.</summary>
    public bool CanRedo
    {
        get
        {
            _ = _editVersion.Value;
            return _editModel.CanRedo;
        }
    }

    /// <summary>Number of top-level Markdown blocks parsed from <see cref="MarkdownValue"/>.</summary>
    public int BlockCount => ArcMarkdown.Parse(MarkdownValue).Count;

    internal string BlockSummaryText
    {
        get
        {
            var count = BlockCount;
            var inv = CultureInfo.InvariantCulture;
            return count == 1
                ? "1 block"
                : string.Create(inv, $"{count} blocks");
        }
    }

    internal bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (MarkdownValue ?? string.Empty);
            return string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(Placeholder);
        }
    }

    /// <summary>Toggles visibility of the live rich block preview pane.</summary>
    public void TogglePreview() => _showPreview.Value = !_showPreview.Peek();

    /// <summary>Applies a rich-text formatting or Undo/Redo command to <see cref="MarkdownValue"/>.</summary>
    public void ApplyFormat(ArcRichFormat format)
    {
        if (ReadOnly) return;

        EnsureModelSynced();
        _editModel.IsReadOnly = false;

        if (format == ArcRichFormat.Undo)
        {
            bool changed;
            _suppressModelSync = true;
            try
            {
                changed = _editModel.Undo();
            }
            finally
            {
                _suppressModelSync = false;
            }
            if (changed)
            {
                CommitFromModel();
            }
            RefocusInput();
            return;
        }

        if (format == ArcRichFormat.Redo)
        {
            bool changed;
            _suppressModelSync = true;
            try
            {
                changed = _editModel.Redo();
            }
            finally
            {
                _suppressModelSync = false;
            }
            if (changed)
            {
                CommitFromModel();
            }
            RefocusInput();
            return;
        }

        switch (format)
        {
            case ArcRichFormat.Bold:
                ApplyInlineWrap("**", "**", "bold");
                break;
            case ArcRichFormat.Italic:
                ApplyInlineWrap("*", "*", "italic");
                break;
            case ArcRichFormat.InlineCode:
                ApplyInlineWrap("`", "`", "code");
                break;
            case ArcRichFormat.Link:
                ApplyInlineWrap("[", "](https://example.com)", "link");
                break;
            case ArcRichFormat.Heading:
                ApplyLinePrefix("## ", "Heading");
                break;
            case ArcRichFormat.BulletList:
                ApplyLinePrefix("- ", "List item");
                break;
            case ArcRichFormat.Quote:
                ApplyLinePrefix("> ", "Quote");
                break;
        }

        RefocusInput();
    }

    private void RefocusInput()
    {
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            PortalOverlayManager.TryGetForArena(arena)?.FocusManager?.Focus(InputNode);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _showPreview.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        EnsureModelSynced();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!InputNode.IsNone)
        {
            var inputNode = InputNode;

            void OnModelTextChanged()
            {
                if (_suppressModelSync || ReadOnly) return;
                CommitFromModel();
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcEditorsProShared.SyncTextInputCaret(arena, inputNode, _editModel, IsShowingPlaceholder, ReadOnly, forceActivityBump: true);
                }
            }

            void OnTextInput(RoutedEvent evt)
            {
                if (ReadOnly || string.IsNullOrEmpty(evt.Text)) return;
                EnsureModelSynced();
                if (_editModel.HandleTextInput(evt.Text))
                {
                    evt.PreventDefault();
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;
            _editModel.CompositionChanged += OnModelSelectionChanged;
            arena.AddEventListener(inputNode, EventKind.TextInput, OnTextInput);

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                _ = MarkdownValue;
                _ = ReadOnly;
                _editModel.IsReadOnly = ReadOnly;
                if (!_editModel.IsComposing) EnsureModelSynced();
                var raw = _editModel.IsComposing ? _editModel.DisplayText : _editModel.Text;
                var placeholder = Placeholder ?? string.Empty;
                var showingPlaceholder = string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(placeholder);
                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, showingPlaceholder ? placeholder : raw);
                    ArcEditorsProShared.SyncTextInputCaret(arena, inputNode, _editModel, showingPlaceholder, ReadOnly);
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
                }
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = MarkdownValue;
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
            name: "Rich Text Editor",
            value: BlockSummaryText,
            isEnabled: !ReadOnly,
            isFocusable: true);
    }

    private void EnsureModelSynced()
    {
        var current = MarkdownValue ?? string.Empty;
        if (string.Equals(_lastSyncedMarkdown, current, StringComparison.Ordinal)
            && string.Equals(_editModel.Text, current, StringComparison.Ordinal))
        {
            return;
        }

        _lastSyncedMarkdown = current;
        _suppressModelSync = true;
        try
        {
            _editModel.SetText(current, recordUndo: false);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void CommitFromModel()
    {
        var next = _editModel.Text;
        _lastSyncedMarkdown = next;
        _suppressModelSync = true;
        try
        {
            MarkdownValue = next;
        }
        finally
        {
            _suppressModelSync = false;
        }
        _editVersion.Value = _editVersion.Peek() + 1;
        OnChange?.Invoke(next);
    }

    private void ApplyInlineWrap(string prefix, string suffix, string fallbackText)
    {
        _suppressModelSync = true;
        try
        {
            if (_editModel.HasSelection)
            {
                _editModel.InsertText($"{prefix}{_editModel.SelectedText}{suffix}");
            }
            else
            {
                var current = _editModel.Text;
                var caret = _editModel.CaretIndex;
                var needsLeadingSpace = caret > 0
                    && caret <= current.Length
                    && !char.IsWhiteSpace(current[caret - 1]);
                var insertion = needsLeadingSpace
                    ? $" {prefix}{fallbackText}{suffix}"
                    : $"{prefix}{fallbackText}{suffix}";
                _editModel.InsertText(insertion);
            }
        }
        finally
        {
            _suppressModelSync = false;
        }

        CommitFromModel();
    }

    private void ApplyLinePrefix(string prefix, string fallbackText)
    {
        var current = _editModel.Text;
        _suppressModelSync = true;
        try
        {
            if (current.Length == 0)
            {
                _editModel.InsertText($"{prefix}{fallbackText}");
            }
            else
            {
                var caret = Math.Clamp(_editModel.CaretIndex, 0, current.Length);
                var lineStart = caret > 0 ? current.LastIndexOf('\n', caret - 1) + 1 : 0;
                var lineEnd = current.IndexOf('\n', caret);
                if (lineEnd < 0) lineEnd = current.Length;

                var lineText = current[lineStart..lineEnd];
                string next;
                int nextCaret;
                if (lineText.Length == 0)
                {
                    next = string.Concat(current.AsSpan(0, lineStart), prefix, fallbackText, current.AsSpan(lineEnd));
                    nextCaret = lineStart + prefix.Length + fallbackText.Length;
                }
                else if (lineText.StartsWith(prefix, StringComparison.Ordinal))
                {
                    next = string.Concat(current.AsSpan(0, lineStart), lineText.AsSpan(prefix.Length), current.AsSpan(lineEnd));
                    nextCaret = Math.Max(lineStart, caret - prefix.Length);
                }
                else
                {
                    next = string.Concat(current.AsSpan(0, lineStart), prefix, current.AsSpan(lineStart));
                    nextCaret = caret + prefix.Length;
                }

                _editModel.SetText(next, recordUndo: true);
                _editModel.SetCaret(Math.Clamp(nextCaret, 0, next.Length));
            }
        }
        finally
        {
            _suppressModelSync = false;
        }

        CommitFromModel();
    }

    private void HandleInputPointerDown(RoutedEvent evt)
    {
        if (MountedArena is { } arena && !InputNode.IsNone && arena.IsAlive(InputNode))
        {
            EnsureModelSynced();
            ArcTextEditHelper.MoveCaretFromPointer(
                arena,
                InputNode,
                _editModel,
                ArcTextEditHelper.ResolveTextMeasurer(arena),
                evt,
                IsShowingPlaceholder,
                ReadOnly);
        }
    }

    private void HandleFocus()
    {
        if (ReadOnly) return;
        EnsureModelSynced();
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _editModel.EndComposition();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (ReadOnly) return;
        EnsureModelSynced();
        var key = (VirtualKey)evt.KeyCode;
        var hasAccel = (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

        if (hasAccel)
        {
            if (key == VirtualKey.B)
            {
                evt.PreventDefault();
                ApplyFormat(ArcRichFormat.Bold);
                return;
            }
            if (key == VirtualKey.I)
            {
                evt.PreventDefault();
                ApplyFormat(ArcRichFormat.Italic);
                return;
            }
            if (key == VirtualKey.K)
            {
                evt.PreventDefault();
                ApplyFormat(ArcRichFormat.Link);
                return;
            }
            if (key == VirtualKey.Z)
            {
                evt.PreventDefault();
                ApplyFormat((evt.Modifiers & KeyModifiers.Shift) != 0 ? ArcRichFormat.Redo : ArcRichFormat.Undo);
                return;
            }
            if (key == VirtualKey.Y)
            {
                evt.PreventDefault();
                ApplyFormat(ArcRichFormat.Redo);
                return;
            }
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }
}
