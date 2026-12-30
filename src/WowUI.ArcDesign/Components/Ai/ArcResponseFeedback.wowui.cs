using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// AI response feedback toolbar (<c>ArcResponseFeedback.wowui</c> + <c>ArcResponseFeedback.wowui.cs</c>)
/// combining thumbs up/down sentiment toggles, copy &amp; regenerate triggers, tag chips, and optional comment submission.
/// </summary>
public partial class ArcResponseFeedback
{
    private const string CommentPlaceholder = "Add optional feedback...";

    internal readonly record struct FeedbackTagRow(string Key, string Label, bool IsSelected);

    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _copied = new(false);
    private readonly ArcScopedState<bool> _submitted = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private IClipboard? _explicitClipboard;
    private ITextMeasurer? _explicitTextMeasurer;
    private NodeId _commentInputNode = NodeId.None;
    private bool _suppressModelSync;

    /// <summary>Optional response text written to <see cref="Clipboard"/> when <see cref="TriggerCopy"/> is invoked.</summary>
    public string? ResponseText { get; set; }

    /// <summary>Clipboard integration used by copy actions and the optional feedback input (defaults to ambient OS clipboard when hosted).</summary>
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

    /// <summary>True immediately after <see cref="TriggerCopy"/> is invoked.</summary>
    public bool IsCopied => _copied.Value;

    /// <summary>True after feedback comment/tag has been submitted.</summary>
    public bool IsSubmitted => _submitted.Value;

    private bool ShowTagDrawer => Rating == ArcFeedbackRating.Down && !IsSubmitted;

    private bool IsShowingPlaceholder
    {
        get
        {
            _ = _editVersion.Value;
            var raw = _editModel.IsComposing ? _editModel.DisplayText : (Comment ?? string.Empty);
            return string.IsNullOrEmpty(raw);
        }
    }

    internal FeedbackTagRow[] TagItems
    {
        get
        {
            var src = FeedbackTags;
            if (src is null || src.Count == 0) return [];
            var sel = SelectedTag;
            var rows = new FeedbackTagRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var label = src[i];
                rows[i] = new FeedbackTagRow(
                    $"{i}:{label}",
                    label,
                    !string.IsNullOrEmpty(sel) && string.Equals(label, sel, StringComparison.Ordinal));
            }
            return rows;
        }
    }

    /// <summary>Toggles or applies a sentiment <paramref name="rating"/> and raises <see cref="OnRate"/>.</summary>
    public void Rate(ArcFeedbackRating rating)
    {
        var next = Rating == rating ? ArcFeedbackRating.None : rating;
        Rating = next;
        _submitted.Value = false;
        OnRate?.Invoke(next);
    }

    /// <summary>Copies optional <see cref="ResponseText"/> to <see cref="Clipboard"/>, marks copied feedback, and raises <see cref="OnCopy"/>.</summary>
    public void TriggerCopy()
    {
        if (!string.IsNullOrEmpty(ResponseText))
        {
            _ = Clipboard.SetText(ResponseText);
        }
        _copied.Value = true;
        OnCopy?.Invoke();
    }

    /// <summary>Raises <see cref="OnRegenerate"/>.</summary>
    public void TriggerRegenerate() => OnRegenerate?.Invoke();

    /// <summary>Toggles selection of a feedback tag chip.</summary>
    public void SelectTag(string tag)
    {
        SelectedTag = string.Equals(SelectedTag, tag, StringComparison.Ordinal) ? null : tag;
    }

    /// <summary>Submits the active <see cref="SelectedTag"/> and <see cref="Comment"/> to <see cref="OnSubmitComment"/>.</summary>
    public void SubmitComment()
    {
        var tag = SelectedTag;
        var comment = Comment ?? string.Empty;
        _submitted.Value = true;
        OnSubmitComment?.Invoke(tag, comment);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _copied.Attach(ref disposables);
        _submitted.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelFromComment();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        void OnModelTextChanged()
        {
            if (_suppressModelSync) return;
            Comment = _editModel.Text;
            _editVersion.Value = _editVersion.Peek() + 1;
        }

        void OnModelSelectionChanged()
        {
            _editVersion.Value = _editVersion.Peek() + 1;
            if (!_commentInputNode.IsNone && arena.IsAlive(_commentInputNode))
            {
                ArcTextEditHelper.SyncCaretState(arena, _commentInputNode, _editModel, IsShowingPlaceholder, isReadOnly: false, forceActivityBump: true);
            }
        }

        _editModel.TextChanged += OnModelTextChanged;
        _editModel.SelectionChanged += OnModelSelectionChanged;
        _editModel.CompositionChanged += OnModelSelectionChanged;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Rating;
            _ = SelectedTag;
            _ = Comment;
            _ = _submitted.Value;
            _ = _editVersion.Value;

            if (!_editModel.IsComposing) SyncModelFromComment();
            var inputNode = _commentInputNode;
            if (!inputNode.IsNone && arena.IsAlive(inputNode))
            {
                var raw = _editModel.IsComposing ? _editModel.DisplayText : (Comment ?? string.Empty);
                var showingPlaceholder = string.IsNullOrEmpty(raw);
                arena.SetText(inputNode, showingPlaceholder ? CommentPlaceholder : raw);
                ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, showingPlaceholder, isReadOnly: false, forceActivityBump: true);
            }

            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _editModel.TextChanged -= OnModelTextChanged;
            _editModel.SelectionChanged -= OnModelSelectionChanged;
            _editModel.CompositionChanged -= OnModelSelectionChanged;
            if (!_commentInputNode.IsNone && arena.IsAlive(_commentInputNode))
            {
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, _commentInputNode);
            }
            _commentInputNode = NodeId.None;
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
        var val = Rating switch
        {
            ArcFeedbackRating.Up => "Helpful",
            ArcFeedbackRating.Down => "Not helpful",
            _ => "Unrated"
        };
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Response feedback",
            value: val);
    }

    private void SyncModelFromComment()
    {
        var target = Comment ?? string.Empty;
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

    private void HandleInputFocus() => SyncModelFromComment();

    private void HandleInputBlur() => _editModel.EndComposition();

    private void HandleInputKeyDown(RoutedEvent evt)
    {
        SyncModelFromComment();
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            SubmitComment();
            return;
        }
        if (_editModel.HandleKeyDown(key, evt.Modifiers, Clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (string.IsNullOrEmpty(evt.Text)) return;
        SyncModelFromComment();
        if (_editModel.HandleTextInput(evt.Text))
        {
            evt.PreventDefault();
        }
    }

    private void HandleInputPointerDown(RoutedEvent evt)
    {
        if (MountedArena is not { } arena || _commentInputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _commentInputNode, _editModel, TextMeasurer, evt, IsShowingPlaceholder, isReadOnly: false);
    }
}
