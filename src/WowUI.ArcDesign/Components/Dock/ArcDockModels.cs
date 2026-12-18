using System.Text.Json.Serialization;
using WowUI.Core;

namespace WowUI.ArcDesign;

/// <summary>Primary split axis for arranging multiple dock groups inside <see cref="ArcDockLayout"/>.</summary>
public enum ArcDockSplitOrientation : byte
{
    /// <summary>Side-by-side left/right split.</summary>
    Horizontal = 0,

    /// <summary>Stacked top/bottom split.</summary>
    Vertical = 1
}

/// <summary>Workspace edge hosting a collapsed <see cref="ArcDockAutoHide"/> tool strip.</summary>
public enum ArcDockAutoHideEdge : byte
{
    Left = 0,
    Right = 1,
    Bottom = 2
}

/// <summary>Immutable descriptor for a single dockable IDE tool or document pane.</summary>
public sealed record ArcDockPaneModel(
    string PaneId,
    string Title,
    ArcIconName Icon = ArcIconName.None,
    bool CanClose = true,
    bool CanPin = true,
    bool Pinned = false,
    bool Modified = false,
    string? Subtitle = null,
    string? ContentText = null,
    WowSlot? Content = null);

/// <summary>Immutable descriptor for a tabbed dock group hosting one or more panes.</summary>
public sealed record ArcDockGroupModel(
    string GroupId,
    IReadOnlyList<ArcDockPaneModel> Panes,
    string? ActivePaneId = null,
    float Weight = 1f);

/// <summary>AOT-safe JSON snapshot DTO for a single dock pane.</summary>
public sealed record ArcDockPaneSnapshot(
    string PaneId,
    string Title,
    int Icon = 0,
    bool CanClose = true,
    bool CanPin = true,
    bool Pinned = false,
    bool Modified = false,
    string? Subtitle = null,
    string? ContentText = null)
{
    /// <summary>Creates a serializable snapshot from <paramref name="pane"/>.</summary>
    public static ArcDockPaneSnapshot FromModel(ArcDockPaneModel pane)
    {
        ArgumentNullException.ThrowIfNull(pane);
        return new ArcDockPaneSnapshot(
            PaneId: pane.PaneId,
            Title: pane.Title,
            Icon: (int)pane.Icon,
            CanClose: pane.CanClose,
            CanPin: pane.CanPin,
            Pinned: pane.Pinned,
            Modified: pane.Modified,
            Subtitle: pane.Subtitle,
            ContentText: pane.ContentText);
    }

    /// <summary>Restores an <see cref="ArcDockPaneModel"/> without reflection.</summary>
    public ArcDockPaneModel ToModel()
    {
        var icon = Icon >= 0 && Icon <= ArcIconCatalog.BuiltInCount
            ? (ArcIconName)Icon
            : ArcIconName.None;
        return new ArcDockPaneModel(
            PaneId: PaneId ?? string.Empty,
            Title: Title ?? string.Empty,
            Icon: icon,
            CanClose: CanClose,
            CanPin: CanPin,
            Pinned: Pinned,
            Modified: Modified,
            Subtitle: Subtitle,
            ContentText: ContentText);
    }
}

/// <summary>AOT-safe JSON snapshot DTO for a dock group.</summary>
public sealed record ArcDockGroupSnapshot(
    string GroupId,
    string? ActivePaneId,
    float Weight,
    ArcDockPaneSnapshot[] Panes)
{
    /// <summary>Creates a serializable snapshot from <paramref name="group"/>.</summary>
    public static ArcDockGroupSnapshot FromModel(ArcDockGroupModel group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var src = group.Panes;
        var panes = new ArcDockPaneSnapshot[src?.Count ?? 0];
        if (src is not null)
        {
            for (var i = 0; i < src.Count; i++)
            {
                panes[i] = ArcDockPaneSnapshot.FromModel(src[i]);
            }
        }
        return new ArcDockGroupSnapshot(
            GroupId: group.GroupId,
            ActivePaneId: group.ActivePaneId,
            Weight: float.IsFinite(group.Weight) && group.Weight > 0f ? group.Weight : 1f,
            Panes: panes);
    }

    /// <summary>Restores an <see cref="ArcDockGroupModel"/> without reflection.</summary>
    public ArcDockGroupModel ToModel()
    {
        var src = Panes;
        var panes = new ArcDockPaneModel[src?.Length ?? 0];
        if (src is not null)
        {
            for (var i = 0; i < src.Length; i++)
            {
                panes[i] = src[i].ToModel();
            }
        }
        return new ArcDockGroupModel(
            GroupId: GroupId ?? string.Empty,
            Panes: panes,
            ActivePaneId: ActivePaneId,
            Weight: float.IsFinite(Weight) && Weight > 0f ? Weight : 1f);
    }
}

/// <summary>
/// AOT-safe serializable snapshot of an entire <see cref="ArcDockLayout"/> workspace
/// (split orientation, split ratio, active group, docked groups, and auto-hide panes).
/// </summary>
public sealed record ArcDockLayoutSnapshot(
    int Version,
    int SplitOrientation,
    float SplitRatio,
    string? ActiveGroupId,
    ArcDockGroupSnapshot[] Groups,
    ArcDockPaneSnapshot[] AutoHidePanes);

/// <summary>
/// Zero-reflection <see cref="System.Text.Json"/> source generation context for persisting and restoring
/// <see cref="ArcDockLayoutSnapshot"/> payloads with zero Native AOT / trimming warnings.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ArcDockLayoutSnapshot))]
[JsonSerializable(typeof(ArcDockGroupSnapshot))]
[JsonSerializable(typeof(ArcDockGroupSnapshot[]))]
[JsonSerializable(typeof(ArcDockPaneSnapshot))]
[JsonSerializable(typeof(ArcDockPaneSnapshot[]))]
public partial class ArcDockJsonContext : JsonSerializerContext;
