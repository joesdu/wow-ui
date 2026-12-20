using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single comment node (with optional nested replies) rendered inside <see cref="ArcCommentThread"/>.</summary>
public sealed record ArcCommentItem(
    string Id,
    string Author,
    string Body,
    string Timestamp = "",
    string? AuthorInitials = null,
    string? AuthorImageUrl = null,
    int Likes = 0,
    bool Liked = false,
    IReadOnlyList<ArcCommentItem>? Replies = null);

/// <summary>
/// Threaded discussion component (<c>ArcCommentThread.wowui</c> + <c>ArcCommentThread.wowui.cs</c>)
/// supporting nested replies, interactive likes, targeted reply selection, and inline reply submission.
/// </summary>
public partial class ArcCommentThread
{
    private const int MaxReplyDepth = 4;

    internal sealed record FlattenedCommentRow(
        string Key,
        ArcCommentItem Item,
        int Depth,
        EdgeInsets IndentMargin,
        bool IsLiked,
        int LikeCount,
        string LikeCountText);

    private readonly ArcScopedState<IReadOnlyList<ArcCommentItem>> _comments = new(Array.Empty<ArcCommentItem>());
    private readonly ArcScopedState<string?> _activeReplyParentId = new(null);
    private readonly ArcScopedState<string> _replyDraft = new(string.Empty);
    private readonly ArcScopedState<int> _likeVersion = new(0);
    private readonly Dictionary<string, bool> _likeOverrides = new(StringComparer.Ordinal);
    private NodeId _composerInputNode = NodeId.None;
    private NodeId _placeholderNode = NodeId.None;

    private bool ShowReplyPlaceholder => string.IsNullOrEmpty(_replyDraft.Value) && !string.IsNullOrEmpty(ReplyPlaceholder);

    /// <summary>Top-level comments (each may contain nested <see cref="ArcCommentItem.Replies"/>).</summary>
    public IReadOnlyList<ArcCommentItem> Comments
    {
        get => _comments.Value;
        set
        {
            _likeOverrides.Clear();
            _comments.Value = value ?? Array.Empty<ArcCommentItem>();
        }
    }

    /// <summary>Comment identifier currently targeted by the inline reply composer, or <see langword="null"/> for a top-level comment.</summary>
    public string? ActiveReplyParentId
    {
        get => _activeReplyParentId.Value;
        set => _activeReplyParentId.Value = value;
    }

    /// <summary>Current draft text inside the inline reply input.</summary>
    public string ReplyDraft
    {
        get => _replyDraft.Value;
        set => _replyDraft.Value = value ?? string.Empty;
    }

    /// <summary>Total number of comments including all nested replies.</summary>
    public int TotalCommentCount => FlattenedComments.Count;

    private string? ActiveReplyBanner
    {
        get
        {
            var targetId = _activeReplyParentId.Value;
            if (string.IsNullOrEmpty(targetId)) return null;
            var author = FindAuthorById(_comments.Value, targetId, 0);
            return author is not null ? $"Replying to {author}" : null;
        }
    }

    internal IReadOnlyList<FlattenedCommentRow> FlattenedComments
    {
        get
        {
            _ = _likeVersion.Value;
            var src = _comments.Value;
            if (src.Count == 0) return Array.Empty<FlattenedCommentRow>();

            var list = new List<FlattenedCommentRow>(src.Count * 2);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            FlattenRecursive(src, 0, list, visited);
            return list;
        }
    }

    /// <summary>Targets <paramref name="parentCommentId"/> in the reply composer.</summary>
    public void StartReply(string? parentCommentId)
    {
        if (!AllowReply) return;
        _activeReplyParentId.Value = parentCommentId;
    }

    /// <summary>Clears the targeted parent comment in the reply composer.</summary>
    public void CancelReply()
    {
        _activeReplyParentId.Value = null;
    }

    /// <summary>Submits the trimmed <see cref="ReplyDraft"/> via <see cref="OnSubmitReply"/> and clears the composer.</summary>
    public bool SubmitReply()
    {
        if (!AllowReply) return false;
        var text = (_replyDraft.Peek() ?? string.Empty).Trim();
        if (text.Length == 0) return false;

        var parentId = _activeReplyParentId.Peek();
        _replyDraft.Value = string.Empty;
        _activeReplyParentId.Value = null;
        OnSubmitReply?.Invoke(parentId, text);
        return true;
    }

    /// <summary>Toggles like state for <paramref name="item"/> and notifies <see cref="OnLike"/>.</summary>
    public void ToggleLike(ArcCommentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var current = _likeOverrides.TryGetValue(item.Id, out var overridden) ? overridden : item.Liked;
        var next = !current;
        _likeOverrides[item.Id] = next;
        _likeVersion.Value = _likeVersion.Peek() + 1;

        var delta = next == item.Liked ? 0 : (next ? 1 : -1);
        var updated = item with { Liked = next, Likes = Math.Max(0, item.Likes + delta) };
        OnLike?.Invoke(updated);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _comments.Attach(ref disposables);
        _activeReplyParentId.Attach(ref disposables);
        _replyDraft.Attach(ref disposables);
        _likeVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _comments.Value;
            _ = AllowReply;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = ShowReplyPlaceholder;
            if (!_placeholderNode.IsNone && arena.IsAlive(_placeholderNode))
            {
                arena.SetBoundaries(_placeholderNode, arena.GetBoundaries(_placeholderNode) | NodeBoundaryFlags.IgnoreHitTest);
            }
        }, scheduler));

        disposables.Add(new ReactiveEffect(() =>
        {
            if (!_composerInputNode.IsNone && arena.IsAlive(_composerInputNode))
            {
                SemanticsTree.SetSemantics(
                    arena,
                    _composerInputNode,
                    role: SemanticsRole.TextBox,
                    name: !string.IsNullOrEmpty(ReplyPlaceholder) ? ReplyPlaceholder : "Reply",
                    value: _replyDraft.Value,
                    isEnabled: AllowReply,
                    isFocusable: AllowReply);
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = TotalCommentCount;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: string.Create(CultureInfo.InvariantCulture, $"Comments ({count})"));
    }

    private void HandleSubmitClick() => _ = SubmitReply();

    private void HandleComposerKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter && (evt.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            if (SubmitReply())
            {
                evt.PreventDefault();
            }
        }
        else if (key == VirtualKey.Escape && _activeReplyParentId.Peek() is not null)
        {
            evt.PreventDefault();
            CancelReply();
        }
    }

    private void FlattenRecursive(
        IReadOnlyList<ArcCommentItem> items,
        int depth,
        List<FlattenedCommentRow> sink,
        HashSet<string> visited)
    {
        var clampedDepth = Math.Min(depth, MaxReplyDepth);
        var indent = clampedDepth > 0 ? new EdgeInsets(0f, 0f, 0f, clampedDepth * 28f) : EdgeInsets.Zero;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!visited.Add(item.Id)) continue;

            var isLiked = _likeOverrides.TryGetValue(item.Id, out var overridden) ? overridden : item.Liked;
            var delta = isLiked == item.Liked ? 0 : (isLiked ? 1 : -1);
            var likeCount = Math.Max(0, item.Likes + delta);
            var likeText = likeCount.ToString(CultureInfo.InvariantCulture);

            sink.Add(new FlattenedCommentRow(
                item.Id,
                item,
                clampedDepth,
                indent,
                isLiked,
                likeCount,
                likeText));

            if (item.Replies is { Count: > 0 } replies && depth < MaxReplyDepth)
            {
                FlattenRecursive(replies, depth + 1, sink, visited);
            }
        }
    }

    private static string? FindAuthorById(IReadOnlyList<ArcCommentItem> items, string id, int depth)
    {
        if (depth > MaxReplyDepth) return null;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (string.Equals(item.Id, id, StringComparison.Ordinal)) return item.Author;
            if (item.Replies is { Count: > 0 } replies)
            {
                var nested = FindAuthorById(replies, id, depth + 1);
                if (nested is not null) return nested;
            }
        }
        return null;
    }
}
