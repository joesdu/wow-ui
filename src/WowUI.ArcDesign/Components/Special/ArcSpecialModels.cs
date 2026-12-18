using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Menu item descriptor rendered inside <see cref="ArcGlassMenu"/>.</summary>
public sealed record ArcSpecialMenuItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    string? Shortcut = null,
    string? Description = null,
    bool Danger = false,
    bool Disabled = false,
    bool IsDivider = false);

/// <summary>Tab descriptor rendered inside <see cref="ArcGlassTabBar"/>, <see cref="ArcLiquidTabBar"/>, and <see cref="ArcMorphNav"/>.</summary>
public sealed record ArcSpecialTabItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    string? Badge = null,
    string? Description = null,
    bool Disabled = false);

/// <summary>Icon item descriptor rendered inside <see cref="ArcMagnifyDock"/> and <see cref="ArcToolDock"/>.</summary>
public sealed record ArcDockIconItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.Box,
    string? Badge = null,
    ColorRgba? AccentColor = null,
    bool Disabled = false);

/// <summary>Table-of-contents heading item rendered inside <see cref="ArcTocProgress"/>.</summary>
public sealed record ArcTocItem(
    string Id,
    string Title,
    int Level = 1,
    bool Disabled = false);

/// <summary>Lifecycle stage of <see cref="ArcActionMorph"/>.</summary>
public enum ArcActionMorphState : byte
{
    /// <summary>Ready to trigger.</summary>
    Idle = 0,

    /// <summary>Action is actively executing.</summary>
    Running = 1,

    /// <summary>Action completed successfully.</summary>
    Done = 2,

    /// <summary>Action failed with an error.</summary>
    Error = 3
}

/// <summary>Single concentric KPI ring descriptor rendered inside <see cref="ArcActivityRings"/>.</summary>
public sealed record ArcRingMetric(
    string Label,
    double Progress,
    ColorRgba? Color = null,
    string? ValueText = null);

/// <summary>Commit node descriptor rendered inside <see cref="ArcBranchGraph"/>.</summary>
public sealed record ArcBranchCommit(
    string Sha,
    string Message,
    string Branch = "main",
    int Lane = 0,
    IReadOnlyList<string>? ParentShas = null,
    string? Author = null,
    string? Timestamp = null,
    ColorRgba? Color = null);

/// <summary>Operational health state of a server blade inside <see cref="ArcServerRack"/>.</summary>
public enum ArcServerUnitStatus : byte
{
    /// <summary>Unit is healthy and serving traffic.</summary>
    Online = 0,

    /// <summary>Unit is experiencing elevated latency or partial degradation.</summary>
    Degraded = 1,

    /// <summary>Unit is unreachable or halted.</summary>
    Offline = 2,

    /// <summary>Unit is intentionally cordoned for maintenance.</summary>
    Maintenance = 3
}

/// <summary>Blade/node descriptor rendered inside <see cref="ArcServerRack"/>.</summary>
public sealed record ArcServerUnit(
    string Id,
    string Name,
    ArcServerUnitStatus Status = ArcServerUnitStatus.Online,
    double CpuLoad = 0.0,
    double MemoryLoad = 0.0,
    string? Role = null,
    string? Region = null);

/// <summary>Gallery media photo descriptor rendered inside <see cref="ArcLightboxGallery"/>.</summary>
public sealed record ArcGalleryPhoto(
    string Key,
    string Title,
    string? Caption = null,
    string? ImageUrl = null,
    ColorRgba? AccentColor = null,
    string? AspectLabel = null);

/// <summary>Reactive audio state of <see cref="ArcVoiceOrb"/>.</summary>
public enum ArcVoiceOrbState : byte
{
    /// <summary>Passive resting orb state.</summary>
    Idle = 0,

    /// <summary>Actively listening to user microphone input.</summary>
    Listening = 1,

    /// <summary>Processing or synthesizing a response.</summary>
    Thinking = 2,

    /// <summary>Actively outputting synthesized speech.</summary>
    Speaking = 3
}

/// <summary>Built-in searchable emoji entry surfaced by <see cref="ArcEmojiPicker"/>.</summary>
public readonly record struct ArcEmojiEntry(
    string Glyph,
    string Name,
    string Category,
    string Keywords);
