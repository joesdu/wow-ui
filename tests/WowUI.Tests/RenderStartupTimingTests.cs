using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

public sealed class RenderStartupTimingTests
{
    [Fact]
    public void ImpellerStartupTimings_ComputesTotalsAndDefaultsToZeroInHeadlessMode()
    {
        using var backend = new ImpellerRenderBackend();
        Assert.Equal(0.0, backend.StartupTimings.TotalAttachMs);
        Assert.Equal(0, backend.StartupTimings.FontsLoaded);
        Assert.Equal(0L, backend.StartupTimings.FontBytesLoaded);

        var sample = new ImpellerStartupTimings(
            VulkanLoaderMs: 2.5,
            VulkanContextMs: 45.0,
            SwapchainCreateMs: 12.5,
            FontFileReadMs: 14.0,
            FontRegisterMs: 18.0,
            FontBytesLoaded: 22_000_000,
            FontsLoaded: 4);

        Assert.Equal(32.0, sample.TotalFontLoadMs, precision: 4);
        Assert.Equal(92.0, sample.TotalAttachMs, precision: 4);
    }
}
