namespace WowUI.ArcDesign;

/// <summary>Conversation sidebar entry rendered by <see cref="ArcAiChatScreen"/>.</summary>
public sealed record ArcChatSessionSummary(
    string Id,
    string Title,
    string? Preview = null,
    string? UpdatedAt = null,
    int UnreadCount = 0);

/// <summary>Single execution trace step displayed inside <see cref="ArcAgentWorkspaceScreen"/>.</summary>
public sealed record ArcWorkspaceTraceStep(
    string Id,
    string Title,
    string? Detail = null,
    ArcStatus Status = ArcStatus.Default,
    string? Duration = null);

/// <summary>Agent task descriptor managed by <see cref="ArcAgentWorkspaceScreen"/>.</summary>
public sealed record ArcWorkspaceTask(
    string Id,
    string Title,
    string? Summary = null,
    ArcStatus Status = ArcStatus.Default,
    string? Assignee = null,
    string? Output = null,
    IReadOnlyList<ArcWorkspaceTraceStep>? Trace = null);

/// <summary>Head-to-head voting verdict for <see cref="ArcModelComparisonBlock"/>.</summary>
public enum ArcModelWinner : byte
{
    /// <summary>No winner selected yet.</summary>
    None = 0,

    /// <summary>Left model response won.</summary>
    Left = 1,

    /// <summary>Right model response won.</summary>
    Right = 2,

    /// <summary>Both responses judged equally strong.</summary>
    Tie = 3
}

/// <summary>Executive KPI metric entry shared by <see cref="ArcKpiOverviewBlock"/> and <see cref="ArcAnalyticsDashboardScreen"/>.</summary>
public sealed record ArcDashboardKpi(
    string Id,
    string Label,
    string Value,
    string? Delta = null,
    ArcMetricTrend Trend = ArcMetricTrend.Flat,
    ArcIconName Icon = ArcIconName.Activity,
    string? Caption = null);

/// <summary>Recent activity feed entry displayed by <see cref="ArcAnalyticsDashboardScreen"/>.</summary>
public sealed record ArcDashboardActivity(
    string Id,
    string Title,
    string? Detail = null,
    string? Timestamp = null,
    ArcStatus Status = ArcStatus.Default);

/// <summary>Sidebar navigation item rendered inside <see cref="ArcAppShellBlock"/>.</summary>
public sealed record ArcAppNavItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.LayoutGrid,
    string? Badge = null,
    bool Disabled = false);

/// <summary>Task card rendered inside a stage lane of <see cref="ArcProjectBoardScreen"/>.</summary>
public sealed record ArcKanbanCard(
    string Id,
    string Title,
    string? Tag = null,
    ArcStatus Priority = ArcStatus.Default,
    string? Assignee = null,
    string? DueText = null);

/// <summary>Kanban workflow stage column rendered by <see cref="ArcProjectBoardScreen"/>.</summary>
public sealed record ArcKanbanColumn(
    string Id,
    string Title,
    ArcStatus Accent = ArcStatus.Default,
    IReadOnlyList<ArcKanbanCard>? Cards = null);

/// <summary>Support inbox ticket rendered by <see cref="ArcInboxSupportScreen"/>.</summary>
public sealed record ArcSupportTicket(
    string Id,
    string Subject,
    string SenderName,
    string SenderEmail,
    string Status,
    string Preview,
    string Body,
    string? Timestamp = null,
    ArcStatus Priority = ArcStatus.Info,
    bool Unread = false);

/// <summary>Team directory member rendered by <see cref="ArcTeamMembersBlock"/>.</summary>
public sealed record ArcTeamMember(
    string Id,
    string Name,
    string Email,
    string Role = "Member",
    ArcPresenceStatus Presence = ArcPresenceStatus.Online,
    bool CanRemove = true);

/// <summary>Headline key-value metric shown in the <see cref="ArcHeroSectionBlock"/> metric strip.</summary>
public sealed record ArcHeroMetric(
    string Value,
    string Label);

/// <summary>Subscription pricing tier card rendered by <see cref="ArcPricingTableBlock"/>.</summary>
public sealed record ArcPricingTier(
    string Id,
    string Name,
    string Description,
    decimal MonthlyPrice,
    decimal AnnualPrice,
    IReadOnlyList<string> Features,
    bool Recommended = false,
    string? BadgeText = null,
    string CtaText = "Get started");

/// <summary>Shared validation and formatting helpers for Arc Design page blocks.</summary>
internal static class ArcBlockHelpers
{
    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var trimmed = email.Trim();
        var at = trimmed.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at >= trimmed.Length - 2) return false;
        var dot = trimmed.IndexOf('.', at + 1);
        return dot > at + 1 && dot < trimmed.Length - 1;
    }

    public static ArcStatus StatusFromTicketState(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return ArcStatus.Default;
        var s = status.Trim();
        if (string.Equals(s, "Open", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Danger;
        if (string.Equals(s, "Pending", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Warning;
        if (string.Equals(s, "Resolved", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Success;
        return ArcStatus.Info;
    }

    public static ArcStatus StatusFromRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return ArcStatus.Default;
        var r = role.Trim();
        if (string.Equals(r, "Owner", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Warning;
        if (string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Info;
        if (string.Equals(r, "Editor", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Success;
        return ArcStatus.Default;
    }
}
