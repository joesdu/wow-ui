namespace WowUI.ArcDesign;

/// <summary>Presentation size of an <see cref="ArcRibbonButton"/> command inside an Office Ribbon group.</summary>
public enum ArcRibbonButtonSize : byte
{
    /// <summary>Tall vertical button with stacked icon above label.</summary>
    Large = 0,

    /// <summary>Compact horizontal button with icon beside label (stacks in 2-3 row clusters).</summary>
    Small = 1
}

/// <summary>Immutable descriptor for a single command in <see cref="ArcRibbon"/> or <see cref="ArcQuickAccessToolBar"/>.</summary>
public sealed record ArcRibbonCommandItem(
    string Key,
    string Label,
    ArcIconName Icon = ArcIconName.None,
    ArcRibbonButtonSize Size = ArcRibbonButtonSize.Small,
    bool Active = false,
    bool Disabled = false,
    bool Dropdown = false,
    string? Tooltip = null);

/// <summary>Immutable descriptor for a labeled vertical command group inside an <see cref="ArcRibbonTabModel"/>.</summary>
public sealed record ArcRibbonGroupModel(
    string Key,
    string Title,
    IReadOnlyList<ArcRibbonCommandItem> Items);

/// <summary>Immutable descriptor for one tab page inside <see cref="ArcRibbon"/>.</summary>
public sealed record ArcRibbonTabModel(
    string Key,
    string Title,
    IReadOnlyList<ArcRibbonGroupModel> Groups);
