using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Verification suite for built-in <see cref="ArcTextarea"/> syntax highlighting (<see cref="ArcSyntaxLanguage"/>),
/// <see cref="ArcTextSyntaxStyler"/>, and custom <see cref="ArcTextHighlightDecorator"/> overlays.
/// </summary>
public sealed class ArcTextareaSyntaxTests
{
    [Fact]
    public void ArcTextSyntaxStyler_HighlightsMarkdownLosslesslyAndPreservesHashPathsAndSnakeCase()
    {
        var token = ArcThemeConfig.DarkCompact.ResolveArcToken();
        const string input =
            "# Heading\n" +
            "> Quote line\n" +
            "- Check **bold** *italic* ~~old~~ `code` [link](https://wowui.dev) foo_bar_baz\n" +
            "1. Inspect #/etc/profile safely\n" +
            "```bash\n" +
            "echo hi\n" +
            "```";

        var style = ArcTextSyntaxStyler.BuildParagraphStyle(
            input,
            ArcSyntaxLanguage.Markdown,
            in token,
            fontSize: 13f,
            lineHeight: 1.45f,
            fontFamily: "Segoe UI");

        Assert.NotNull(style.Spans);
        var spans = style.Spans!;
        Assert.Equal(input, string.Concat(spans.Select(s => s.Text)));
        Assert.All(spans, s => Assert.Equal(13f, s.FontSize));
        Assert.All(spans, s => Assert.Equal("Segoe UI", s.FontFamily));

        Assert.Contains(spans, s => s.Text == "# Heading" && s.ColorRgba == token.Accent.Packed && s.FontWeight == 700);
        Assert.Contains(spans, s => s.Text == "> Quote line" && s.ColorRgba == token.TextMuted.Packed && s.FontStyle == TextFontStyle.Italic);
        Assert.Contains(spans, s => s.Text == "-" && s.ColorRgba == token.Accent.Packed && s.FontWeight == 600);
        Assert.Contains(spans, s => s.Text == "**bold**" && s.FontWeight == 700);
        Assert.Contains(spans, s => s.Text == "*italic*" && s.FontStyle == TextFontStyle.Italic);
        Assert.Contains(spans, s => s.Text == "~~old~~" && (s.Decorations & TextDecorations.LineThrough) != 0);
        Assert.Contains(spans, s => s.Text == "`code`" && s.ColorRgba == token.Info.Packed && s.BackgroundRgba != 0u);
        Assert.Contains(spans, s => s.Text == "[link](https://wowui.dev)" && s.ColorRgba == token.Accent.Packed && (s.Decorations & TextDecorations.Underline) != 0);
        Assert.Contains(spans, s => s.Text.Contains("foo_bar_baz", StringComparison.Ordinal) && s.FontStyle == TextFontStyle.Normal);
        Assert.Contains(spans, s => s.Text == "1." && s.ColorRgba == token.Accent.Packed);
        Assert.Contains(spans, s => s.Text.Contains("#/etc/profile", StringComparison.Ordinal) && s.FontWeight == 400);
        Assert.Contains(spans, s => s.Text == "echo hi" && s.ColorRgba == token.Info.Packed && s.BackgroundRgba != 0u);
    }

    [Fact]
    public void ArcTextarea_AppliesNativeMarkdownHighlightCustomDecoratorThemeSwitchAndZeroLeakUnmount()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 800;
        builder.Window.Height = 600;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.DarkCompact);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var baseline = arena.ActiveCount;

            static IReadOnlyList<ArcTextHighlightSpan> DecorateTokens(string text, in ArcGlobalToken tok)
            {
                var list = new List<ArcTextHighlightSpan>();
                var fileIdx = text.IndexOf("#/etc/profile", StringComparison.Ordinal);
                if (fileIdx >= 0)
                {
                    list.Add(new ArcTextHighlightSpan(fileIdx, "#/etc/profile".Length, tok.Accent, tok.AccentSubtle, FontWeight: 600));
                }
                var mentionIdx = text.IndexOf("@imagegen", StringComparison.Ordinal);
                if (mentionIdx >= 0)
                {
                    list.Add(new ArcTextHighlightSpan(mentionIdx, "@imagegen".Length, tok.Info, tok.InfoSubtle, FontWeight: 600));
                }
                return list;
            }

            var textarea = new ArcTextarea
            {
                Value = "# Deploy\nCheck `TMOUT=0` in #/etc/profile with @imagegen",
                Placeholder = "Type Markdown...",
                SyntaxLanguage = ArcSyntaxLanguage.Markdown,
                HighlightDecorator = DecorateTokens,
                Rows = 4,
                AutoResize = true
            };

            _ = textarea.Mount(arena, root);
            var darkResolved = ArcThemeConfig.DarkCompact.Resolve();
            var cache = new StyleSheetCache();
            textarea.ApplyTheme(arena, in darkResolved, cache);
            _ = session.RenderFrame(16.0);

            var darkStyle = session.Pipeline.GetNodeTextStyle(textarea.InputNode);
            Assert.NotNull(darkStyle?.Spans);
            Assert.Equal(textarea.Value, string.Concat(darkStyle!.Spans!.Select(s => s.Text)));
            var darkToken = ArcThemeConfig.DarkCompact.ResolveArcToken();
            Assert.Contains(darkStyle.Spans!, s => s.Text == "# Deploy" && s.FontWeight == 700 && s.ColorRgba == darkToken.Accent.Packed);
            Assert.Contains(darkStyle.Spans!, s => s.Text == "`TMOUT=0`" && s.BackgroundRgba != 0u);
            Assert.Contains(darkStyle.Spans!, s => s.Text == "#/etc/profile" && s.BackgroundRgba == darkToken.AccentSubtle.Packed && s.FontWeight == 600);
            Assert.Contains(darkStyle.Spans!, s => s.Text == "@imagegen" && s.BackgroundRgba == darkToken.InfoSubtle.Packed && s.FontWeight == 600);

            // Theme switch automatically re-colors all Markdown and custom decorator spans
            var lightResolved = ArcThemeConfig.LightCompact.Resolve();
            textarea.ApplyTheme(arena, in lightResolved, cache);
            _ = session.RenderFrame(16.0);

            var lightStyle = session.Pipeline.GetNodeTextStyle(textarea.InputNode);
            Assert.NotNull(lightStyle?.Spans);
            var lightToken = ArcThemeConfig.LightCompact.ResolveArcToken();
            Assert.Contains(lightStyle!.Spans!, s => s.Text == "#/etc/profile" && s.BackgroundRgba == lightToken.AccentSubtle.Packed);
            Assert.NotEqual(darkToken.AccentSubtle.Packed, lightToken.AccentSubtle.Packed);

            // Clearing text shows placeholder and removes syntax NodeTextStyle cleanly
            textarea.Clear();
            _ = session.RenderFrame(16.0);
            Assert.True(textarea.IsShowingPlaceholder);
            Assert.Null(session.Pipeline.GetNodeTextStyle(textarea.InputNode));

            textarea.Unmount(arena);
            _ = session.RenderFrame(16.0);
            Assert.Equal(baseline, arena.ActiveCount);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void ArcTextarea_PlainTextDefaultDoesNotAttachSyntaxNodeTextStyle()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var textarea = new ArcTextarea { Value = "# Plain text stays untouched" };

            _ = textarea.Mount(arena, root);
            _ = session.RenderFrame(16.0);
            Assert.Null(session.Pipeline.GetNodeTextStyle(textarea.InputNode));

            textarea.Unmount(arena);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }
}
