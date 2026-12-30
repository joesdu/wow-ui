using WowUI.Core;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AppleCoreTextElementTests
{
    [Theory]
    [InlineData("👩‍💻")]
    [InlineData("👨‍👩‍👧‍👦")]
    [InlineData("🇨🇳")]
    [InlineData("👍🏽")]
    [InlineData("1️⃣")]
    public void Emoji_IsMeasuredAndRasterizedAsOneElement(string text)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(null, out var engine));
        using (engine)
        {
            var style = new TextParagraphStyle { WordBreak = CssWordBreak.BreakAll };
            var metrics = engine.MeasureRichText(text, 18f, 1f, style);
            Assert.Equal(1, metrics.LineCount);
            Assert.True(metrics.Width > 0f);
            var atlas = new GpuShelfAtlas();
            var glyphs = new List<PositionedGlyphQuad>();
            engine.LayoutAndRasterizeParagraph(text, new LayoutRect(0, 0, 160, 80), 18, 0xFFFFFFFFu,
                2f, style, atlas, glyphs, []);
            Assert.True(Assert.Single(glyphs).IsColorGlyph);
            Assert.True(atlas.HasRgbaData);
        }
    }

    [Fact]
    public void CombiningAccent_HasNoExtraAdvanceOrLetterSpacing()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS(), "Requires Apple CoreText.");
        Assert.True(AppleCoreTextEngine.TryCreate(null, out var engine));
        using (engine)
        {
            var style = new TextParagraphStyle { LetterSpacing = 2f };
            var composed = engine.MeasureRichText("éx", 18f, 200f, style);
            var decomposed = engine.MeasureRichText("e\u0301x", 18f, 200f, style);
            Assert.Equal(composed.Width, decomposed.Width, precision: 2);
            var atlas = new GpuShelfAtlas();
            var glyphs = new List<PositionedGlyphQuad>();
            engine.LayoutAndRasterizeParagraph("e\u0301e\u0300", new LayoutRect(0, 0, 160, 80),
                18, 0xFFFFFFFFu, 1f, style, atlas, glyphs, []);
            Assert.Equal(2, glyphs.Count);
            Assert.Equal(2, atlas.CachedGlyphCount);
            Assert.True(atlas.HasR8Data);
        }
    }
}
