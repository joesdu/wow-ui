using WowUI.Core;

namespace WowUI.PreviewHost.Tests;

[WowPreview("Compact Dark Fixture", Width = 420, Height = 260, Theme = "dark-compact", PrimaryColor = "#722ED1")]
public partial class PreviewFixtureCard
{
    [WowPreview("Preloaded Count 42", Width = 480, Height = 280, Theme = "light")]
    public static WowComponent CreatePreloaded() => new PreviewFixtureCard
    {
        Heading = "Preloaded Scenario",
        InitialCount = 42
    };
}

public static class PreviewFixtureCompanionScenarios
{
    [WowPreview("Companion Mobile", Width = 390, Height = 320, Theme = "dark", TargetComponent = typeof(PreviewFixtureCard))]
    public static WowComponent CreateMobile() => new PreviewFixtureCard
    {
        Heading = "Companion Mobile Card",
        InitialCount = 99
    };
}
