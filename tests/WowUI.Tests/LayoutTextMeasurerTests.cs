using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

public sealed class LayoutTextMeasurerTests
{
    private sealed class RecordingTextMeasurer : ITextMeasurer
    {
        public List<TextMeasureRequest> Requests { get; } = new();
        public bool IsNativeBacked => true;

        public TextMetrics Measure(in TextMeasureRequest request)
        {
            Requests.Add(request);
            var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
            var singleLineW = request.Text.Length * 10f;
            var lineH = fontSize * 1.5f;

            if (float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f && singleLineW > request.MaxWidth)
            {
                var lines = (int)MathF.Ceiling(singleLineW / request.MaxWidth);
                return new TextMetrics(request.MaxWidth, lines * lineH, fontSize * 0.8f, lines, 10f, singleLineW);
            }

            return new TextMetrics(singleLineW, lineH, fontSize * 0.8f, 1, 10f, singleLineW);
        }
    }

    [Fact]
    public void EstimatedTextMeasurer_HandlesEmptySingleLineExplicitNewlinesAndWrapping()
    {
        var measurer = EstimatedTextMeasurer.Instance;
        Assert.False(measurer.IsNativeBacked);

        // Empty text produces zero width with a single line height
        var empty = measurer.Measure(new TextMeasureRequest(string.Empty, 14f));
        Assert.Equal(0f, empty.Width);
        Assert.Equal(1, empty.LineCount);
        Assert.True(empty.Height > 0f);
        Assert.True(empty.AlphabeticBaseline > 0f);

        // Proportional width: "WWWW" is wider than "iiii"
        var narrow = measurer.Measure(new TextMeasureRequest("iiii", 16f));
        var wide = measurer.Measure(new TextMeasureRequest("WWWW", 16f));
        Assert.True(wide.Width > narrow.Width * 1.8f);

        // CJK wide glyphs are wider than ASCII of same character count
        var ascii = measurer.Measure(new TextMeasureRequest("abcd", 16f));
        var cjk = measurer.Measure(new TextMeasureRequest("中文测试", 16f));
        Assert.True(cjk.Width > ascii.Width);

        // Explicit newlines split lines and multiply height
        var twoLines = measurer.Measure(new TextMeasureRequest("Line1\nLine2", 14f));
        Assert.Equal(2, twoLines.LineCount);
        Assert.Equal(empty.Height * 2f, twoLines.Height, precision: 3);

        // Width constraint triggers word wrapping and increases height & line count
        var longSentence = "WowUI declarative native GPU layout engine supports width-constrained text wrapping";
        var unconstrained = measurer.Measure(new TextMeasureRequest(longSentence, 14f));
        var wrapped = measurer.Measure(new TextMeasureRequest(longSentence, 14f, MaxWidth: 160f));

        Assert.Equal(1, unconstrained.LineCount);
        Assert.True(wrapped.LineCount >= 3);
        Assert.True(wrapped.Width <= 160f);
        Assert.True(wrapped.Height > unconstrained.Height * 2.5f);
        Assert.True(wrapped.MaxIntrinsicWidth >= unconstrained.Width - 0.01f);
        Assert.True(wrapped.MinIntrinsicWidth > 0f && wrapped.MinIntrinsicWidth <= wrapped.MaxIntrinsicWidth);
    }

    [Fact]
    public void FlexLayoutEngine_UsesInjectedMeasurer_ForRowIntrinsicWidthAndColumnWrappedHeight()
    {
        var arena = new NodeArena();
        var measurer = new RecordingTextMeasurer();
        var layout = new FlexLayoutEngine(measurer);

        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Column container (width 100px) with wrapped text (25 chars * 10px = 250px -> 3 lines at 100px) + following sibling
        var column = arena.CreateNode(ElementTag.Div, "Column");
        arena.GetLayoutSpec(column) = new NodeLayoutSpec
        {
            HasExplicitWidth = true,
            Width = 100f,
            Gap = 8f
        };
        arena.AppendChild(root, column);

        var wrappedText = arena.CreateNode(ElementTag.Text, "Wrapped");
        arena.GetVisualStyle(wrappedText).FontSize = 16f;
        arena.SetText(wrappedText, "1234567890123456789012345"); // 25 chars -> 250px -> 3 lines @ 100px -> height 72px
        arena.AppendChild(column, wrappedText);

        var sibling = arena.CreateNode(ElementTag.Div, "Sibling");
        arena.GetLayoutSpec(sibling) = new NodeLayoutSpec { HasExplicitHeight = true, Height = 20f };
        arena.AppendChild(column, sibling);

        // Row container with auto-sized text (10 chars * 10px = 100px)
        var row = arena.CreateNode(ElementTag.Div, "Row");
        arena.GetLayoutSpec(row) = new NodeLayoutSpec { IsFlexRow = true, HasExplicitHeight = true, Height = 40f };
        arena.AppendChild(root, row);

        var inlineText = arena.CreateNode(ElementTag.Text, "Inline");
        arena.GetVisualStyle(inlineText).FontSize = 14f;
        arena.SetText(inlineText, "1234567890");
        arena.AppendChild(row, inlineText);

        layout.ComputeLayout(arena, root, 600f, 400f);

        var wrappedBox = arena.GetBoxModel(wrappedText).BorderBox;
        var siblingBox = arena.GetBoxModel(sibling).BorderBox;
        var inlineBox = arena.GetBoxModel(inlineText).BorderBox;

        Assert.Equal(100f, wrappedBox.Width);
        Assert.Equal(72f, wrappedBox.Height); // 3 lines * (16 * 1.5)
        Assert.Equal(80f, siblingBox.Y);      // 72 + 8 gap
        Assert.Equal(100f, inlineBox.Width);  // 10 chars * 10px
        Assert.Contains(measurer.Requests, r => r.Text == "1234567890123456789012345" && MathF.Abs(r.MaxWidth - 100f) < 0.01f);
    }

    [Fact]
    public void FlexLayoutEngine_WideningColumnReducesWrappedTextHeight()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine(EstimatedTextMeasurer.Instance);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var text = arena.CreateNode(ElementTag.Text, "Paragraph");
        arena.GetVisualStyle(text).FontSize = 14f;
        arena.SetText(text, "The quick brown fox jumps over the lazy dog and wraps nicely across narrow columns.");
        arena.AppendChild(root, text);

        layout.ComputeLayout(arena, root, viewportWidth: 160f, viewportHeight: 500f);
        var narrowHeight = arena.GetBoxModel(text).BorderBox.Height;

        arena.MarkDirty(root, DirtyFlags.Layout);
        layout.ComputeLayout(arena, root, viewportWidth: 900f, viewportHeight: 500f);
        var wideHeight = arena.GetBoxModel(text).BorderBox.Height;

        Assert.True(narrowHeight > wideHeight * 2f, $"Expected wrapped narrow height ({narrowHeight}) > 2x wide height ({wideHeight}).");
    }

    [Fact]
    public void FlexLayoutEngine_AutoSizesTextBearingButtonWithPaddingAndBorder()
    {
        var arena = new NodeArena();
        var measurer = new RecordingTextMeasurer();
        var layout = new FlexLayoutEngine(measurer);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        arena.GetLayoutSpec(root) = new NodeLayoutSpec { IsFlexRow = true };

        var button = arena.CreateNode(ElementTag.Button, "AutoBtn");
        arena.GetLayoutSpec(button) = new NodeLayoutSpec
        {
            Padding = EdgeInsets.Symmetric(vertical: 6f, horizontal: 12f),
            Border = EdgeInsets.All(1f)
        };
        arena.GetVisualStyle(button).FontSize = 14f;
        arena.SetText(button, "Submit"); // 6 chars * 10px = 60px + 24 padding + 2 border = 86px
        arena.AppendChild(root, button);

        layout.ComputeLayout(arena, root, 400f, 100f);

        Assert.Equal(86f, arena.GetBoxModel(button).BorderBox.Width);
    }

    [Fact]
    public void ImpellerRenderBackend_HeadlessFallbackAndPipelineAutoWiring()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var backend = new ImpellerRenderBackend();

        // Headless Impeller backend exposes a non-native fallback measurer
        Assert.NotNull(backend.TextMeasurer);
        Assert.False(backend.TextMeasurer.IsNativeBacked);
        var metrics = backend.TextMeasurer.Measure(new TextMeasureRequest("Hello WowUI", 14f));
        Assert.True(metrics.Width > 0f);
        Assert.True(metrics.Height > 0f);
        Assert.False(backend.TryMeasureParagraphDirect(new TextMeasureRequest("Hello", 14f), out _));

        // Pipeline auto-wires backend.TextMeasurer when FlexLayoutEngine uses default EstimatedTextMeasurer
        var defaultLayout = new FlexLayoutEngine();
        _ = new RenderFramePipeline(arena, scheduler, defaultLayout, backend);
        Assert.Same(backend.TextMeasurer, defaultLayout.TextMeasurer);

        // Pipeline preserves an explicitly injected custom ITextMeasurer
        var customMeasurer = new RecordingTextMeasurer();
        var customLayout = new FlexLayoutEngine(customMeasurer);
        _ = new RenderFramePipeline(arena, scheduler, customLayout, backend);
        Assert.Same(customMeasurer, customLayout.TextMeasurer);
    }
}
