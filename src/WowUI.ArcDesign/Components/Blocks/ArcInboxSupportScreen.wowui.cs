using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Two-pane support inbox screen (<c>ArcInboxSupportScreen.wowui</c> + <c>ArcInboxSupportScreen.wowui.cs</c>)
/// combining a status-filtered ticket list, ticket detail viewer, and reply composer.
/// </summary>
public partial class ArcInboxSupportScreen
{
    internal sealed record IndexedTicket(ArcSupportTicket Ticket, bool IsSelected);
    internal sealed record FilterOption(string Status, bool IsActive);

    private static readonly string[] DefaultFilterStatuses = ["All", "Open", "Pending", "Resolved"];

    private readonly ArcScopedState<string?> _lastSentNote = new(null);

    private IReadOnlyList<ArcSupportTicket> SafeTickets => Tickets ?? Array.Empty<ArcSupportTicket>();

    private string NormalizedFilter => string.IsNullOrWhiteSpace(FilterStatus) ? "All" : FilterStatus!.Trim();

    private string? LastSentConfirmation => _lastSentNote.Value;

    private bool CanSendReply => ActiveTicket is not null && !string.IsNullOrWhiteSpace(ReplyDraft);
    private string ActiveTicketSenderName => ActiveTicket?.SenderName ?? string.Empty;
    private string ActiveTicketSubject => ActiveTicket?.Subject ?? string.Empty;
    private string ActiveTicketSenderLine => ActiveTicket is { } t ? $"{t.SenderName} · {t.SenderEmail}" : string.Empty;
    private string ActiveTicketStatus => ActiveTicket?.Status ?? string.Empty;
    private ArcStatus ActiveTicketStatusTone => ArcBlockHelpers.StatusFromTicketState(ActiveTicket?.Status);
    private string ActiveTicketTimestamp => ActiveTicket?.Timestamp ?? string.Empty;
    private string ActiveTicketBody => ActiveTicket?.Body ?? string.Empty;
    private string ActiveTicketReplyLabel => ActiveTicket is { } t ? $"Reply to {t.SenderName}" : "Reply";

    internal FilterOption[] FilterOptions
    {
        get
        {
            var current = NormalizedFilter;
            var result = new FilterOption[DefaultFilterStatuses.Length];
            for (var i = 0; i < DefaultFilterStatuses.Length; i++)
            {
                var status = DefaultFilterStatuses[i];
                result[i] = new FilterOption(status, string.Equals(status, current, StringComparison.OrdinalIgnoreCase));
            }
            return result;
        }
    }

    /// <summary>Currently active ticket matching <see cref="SelectedTicketId"/> within the active filter, or the first matching ticket.</summary>
    public ArcSupportTicket? ActiveTicket
    {
        get
        {
            var filtered = FilterSourceTickets();
            if (filtered.Count == 0) return null;
            var targetId = SelectedTicketId;
            if (!string.IsNullOrEmpty(targetId))
            {
                for (var i = 0; i < filtered.Count; i++)
                {
                    if (string.Equals(filtered[i].Id, targetId, StringComparison.Ordinal))
                    {
                        return filtered[i];
                    }
                }
            }
            return filtered[0];
        }
    }

    internal IndexedTicket[] FilteredTickets
    {
        get
        {
            var filtered = FilterSourceTickets();
            var activeId = ActiveTicket?.Id;
            var result = new IndexedTicket[filtered.Count];
            for (var i = 0; i < filtered.Count; i++)
            {
                var item = filtered[i];
                result[i] = new IndexedTicket(item, string.Equals(item.Id, activeId, StringComparison.Ordinal));
            }
            return result;
        }
    }

    /// <summary>Updates <see cref="FilterStatus"/> to <paramref name="status"/>.</summary>
    public void SetFilter(string status)
    {
        FilterStatus = string.IsNullOrWhiteSpace(status) ? "All" : status.Trim();
        _lastSentNote.Value = null;
    }

    /// <summary>Selects ticket <paramref name="ticketId"/> and invokes <see cref="OnSelectTicket"/>.</summary>
    public void SelectTicket(string ticketId)
    {
        if (string.IsNullOrEmpty(ticketId)) return;
        SelectedTicketId = ticketId;
        _lastSentNote.Value = null;
        OnSelectTicket?.Invoke(ticketId);
    }

    /// <summary>Sends <see cref="ReplyDraft"/> to <see cref="ActiveTicket"/> via <see cref="OnSendReply"/> and clears the draft.</summary>
    public bool SendReply()
    {
        var active = ActiveTicket;
        var draft = (ReplyDraft ?? string.Empty).Trim();
        if (active is null || string.IsNullOrEmpty(draft)) return false;

        ReplyDraft = string.Empty;
        _lastSentNote.Value = $"Sent to {active.SenderName}: \"{draft}\"";
        OnSendReply?.Invoke(active.Id, draft);
        return true;
    }

    private List<ArcSupportTicket> FilterSourceTickets()
    {
        var src = SafeTickets;
        var filter = NormalizedFilter;
        var list = new List<ArcSupportTicket>(src.Count);
        var showAll = string.Equals(filter, "All", StringComparison.OrdinalIgnoreCase);
        for (var i = 0; i < src.Count; i++)
        {
            if (showAll || string.Equals(src[i].Status, filter, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(src[i]);
            }
        }
        return list;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _lastSentNote.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = FilterStatus;
            _ = SelectedTicketId;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Support Inbox",
            value: ActiveTicket?.Subject ?? NormalizedFilter);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleReplyDraftChange(string next)
    {
        ReplyDraft = next;
        if (_lastSentNote.Peek() is not null) _lastSentNote.Value = null;
    }

    private void HandleSendReplyClick()
    {
        _ = SendReply();
    }
}
