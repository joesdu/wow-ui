using WowUI.Core;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using Xunit;

namespace WowUI.Tests;

public sealed class AppleCoreTextGlyphTests
{
    [Theory]
    [InlineData(1f, 400)]
    [InlineData(2f, 400)]
    [InlineData(2f, 700)]
    public void Rasterization_PreservesCjkStrokeDirectionAcrossScales(float scale, int weight)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(options: null, out var engine));
        using (engine)
        {
            var atlas = new GpuShelfAtlas();
            var glyphs = new List<PositionedGlyphQuad>();
            var style = new TextParagraphStyle { FontWeight = weight };
            var box = new LayoutRect(0f, 0f, 200f, 80f);

            engine.LayoutAndRasterizeParagraph("一丨", box, 14f, 0xFFFF_FFFFu, scale, style, atlas, glyphs, []);

            // A wrong glyph can still produce a valid quad. Check the horizontal and vertical
            // strokes without depending on the glyph numbering of a particular PingFang version.
            Assert.Equal(2, glyphs.Count);
            Assert.True(glyphs[0].PhysWidth > 2 * glyphs[0].PhysHeight, $"Expected a horizontal 一, got {glyphs[0]}");
            Assert.True(glyphs[1].PhysHeight > 2 * glyphs[1].PhysWidth, $"Expected a vertical 丨, got {glyphs[1]}");

            var cached = new List<PositionedGlyphQuad>();
            engine.LayoutAndRasterizeParagraph("一丨", box, 14f, 0xFFFF_FFFFu, scale, style, atlas, cached, []);
            Assert.Equal(glyphs, cached);
            Assert.Equal(2, atlas.CachedGlyphCount);
        }
    }

    [Fact]
    public void Rasterization_DistinguishesColorGlyphsSharingAHighSurrogate()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(options: null, out var engine));
        using (engine)
        {
            var atlas = new GpuShelfAtlas();
            var glyphs = new List<PositionedGlyphQuad>();
            engine.LayoutAndRasterizeParagraph("🚀🚢", new LayoutRect(0f, 0f, 200f, 80f),
                14f, 0xFFFF_FFFFu, 2f, null, atlas, glyphs, []);

            Assert.Equal(2, glyphs.Count);
            Assert.All(glyphs, glyph => Assert.True(glyph.IsColorGlyph));
            Assert.Equal(2, atlas.CachedGlyphCount);
        }
    }
}
