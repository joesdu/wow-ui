using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Rendering.Web;
using Xunit;

namespace WowUI.Tests;

public sealed class ColorEmojiFallbackTests
{
    private const string GrinningFace = "\uD83D\uDE00"; // 😀 U+1F600
    private const string Rocket = "\uD83D\uDE80"; // 🚀 U+1F680
    private const string PartyPopper = "\uD83C\uDF89"; // 🎉 U+1F389
    private const string RedHeartEmoji = "\u2764\uFE0F"; // ❤️ U+2764 + VS16
    private const string RedHeartText = "\u2764\uFE0E"; // ❤︎ U+2764 + VS15
    private const string WavingHandMedium = "\uD83D\uDC4B\uD83C\uDFFD"; // 👋🏽 U+1F44B + U+1F3FD
    private const string FamilyZwj = "\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67\u200D\uD83D\uDC66"; // 👨‍👩‍👧‍👦
    private const string TechnologistZwj = "\uD83D\uDC69\u200D\uD83D\uDCBB"; // 👩‍💻
    private const string UsFlag = "\uD83C\uDDFA\uD83C\uDDF8"; // 🇺🇸
    private const string GbFlag = "\uD83C\uDDEC\uD83C\uDDE7"; // 🇬🇧
    private const string KeycapOne = "1\uFE0F\u20E3"; // 1️⃣
    private const string KeycapHash = "#\uFE0F\u20E3"; // #️⃣
    private const string KeycapTwoBare = "2\u20E3";
    private const string EnglandFlagTag = "\uD83C\uDFF4\uDB40\uDC67\uDB40\uDC62\uDB40\uDC65\uDB40\uDC6E\uDB40\uDC67\uDB40\uDC7F"; // 🏴󠁧󠁢󠁥󠁮󠁧󠁿

    [Fact]
    public void FontFallbackResolver_DetectsEmojiCodePointsAndClusterLengthsAccurately()
    {
        // Supplementary emoji blocks & regional indicators
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x1F600)); // 😀
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x1F680)); // 🚀
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x1F1FA)); // 🇺
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x1F9E0)); // 🧠
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x1FA70)); // 🩰

        // BMP emoji symbols
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x2600)); // ☀
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x2705)); // ✅
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x2764)); // ❤
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x231A)); // ⌚
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x23F0)); // ⏰
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x2B50)); // ⭐
        Assert.True(FontFallbackResolver.IsEmojiCodePoint(0x2B55)); // ⭕

        // Exclusions: CJK symbols (without VS16), variation selectors, joiners, Latin/em-dash, UI shortcut glyphs
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x3030)); // 〰
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x303D)); // 〽
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x3297)); // ㊗
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x3299)); // ㊙
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0xFE0E)); // VS15
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0xFE0F)); // VS16
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x200D)); // ZWJ
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x2014)); // — em-dash
        Assert.False(FontFallbackResolver.IsEmojiCodePoint('A'));
        Assert.False(FontFallbackResolver.IsEmojiCodePoint('1'));
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x4E2D)); // 中
        Assert.False(FontFallbackResolver.IsEmojiCodePoint(0x2318)); // ⌘

        // Cluster lengths across every Unicode emoji sequence form
        Assert.Equal(2, FontFallbackResolver.TryReadEmojiClusterLength(GrinningFace.AsSpan(), 0));
        Assert.Equal(2, FontFallbackResolver.TryReadEmojiClusterLength(Rocket.AsSpan(), 0));
        Assert.Equal(2, FontFallbackResolver.TryReadEmojiClusterLength(RedHeartEmoji.AsSpan(), 0));
        Assert.Equal(0, FontFallbackResolver.TryReadEmojiClusterLength(RedHeartText.AsSpan(), 0));
        Assert.Equal(4, FontFallbackResolver.TryReadEmojiClusterLength(WavingHandMedium.AsSpan(), 0));
        Assert.Equal(11, FontFallbackResolver.TryReadEmojiClusterLength(FamilyZwj.AsSpan(), 0));
        Assert.Equal(5, FontFallbackResolver.TryReadEmojiClusterLength(TechnologistZwj.AsSpan(), 0));
        Assert.Equal(4, FontFallbackResolver.TryReadEmojiClusterLength(UsFlag.AsSpan(), 0));
        Assert.Equal(3, FontFallbackResolver.TryReadEmojiClusterLength(KeycapOne.AsSpan(), 0));
        Assert.Equal(3, FontFallbackResolver.TryReadEmojiClusterLength(KeycapHash.AsSpan(), 0));
        Assert.Equal(2, FontFallbackResolver.TryReadEmojiClusterLength(KeycapTwoBare.AsSpan(), 0));
        Assert.Equal(14, FontFallbackResolver.TryReadEmojiClusterLength(EnglandFlagTag.AsSpan(), 0));

        // Adjacent regional indicator flags pair cleanly as 4 + 4 without merging
        var twoFlags = UsFlag + GbFlag;
        Assert.Equal(4, FontFallbackResolver.TryReadEmojiClusterLength(twoFlags.AsSpan(), 0));
        Assert.Equal(4, FontFallbackResolver.TryReadEmojiClusterLength(twoFlags.AsSpan(), 4));

        // CJK symbols only promote to emoji when followed by VS16 (U+FE0F)
        Assert.Equal(0, FontFallbackResolver.TryReadEmojiClusterLength("\u3030".AsSpan(), 0));
        Assert.Equal(2, FontFallbackResolver.TryReadEmojiClusterLength("\u3030\uFE0F".AsSpan(), 0));
        Assert.Equal(0, FontFallbackResolver.TryReadEmojiClusterLength("\u3297".AsSpan(), 0));
        Assert.Equal(2, FontFallbackResolver.TryReadEmojiClusterLength("\u3297\uFE0F".AsSpan(), 0));

        // ContainsEmojiGlyph positive & negative checks (including malformed UTF-16 surrogates)
        Assert.True(FontFallbackResolver.ContainsEmojiGlyph($"Hello {Rocket}".AsSpan()));
        Assert.True(FontFallbackResolver.ContainsEmojiGlyph($"Vote {KeycapOne}".AsSpan()));
        Assert.True(FontFallbackResolver.ContainsEmojiGlyph($"Love {RedHeartEmoji}".AsSpan()));
        Assert.True(FontFallbackResolver.ContainsEmojiGlyph(FamilyZwj.AsSpan()));
        Assert.False(FontFallbackResolver.ContainsEmojiGlyph(RedHeartText.AsSpan()));
        Assert.False(FontFallbackResolver.ContainsEmojiGlyph("WowUI Native GPU Window \u2014 .NET 11 (Vulkan)".AsSpan()));
        Assert.False(FontFallbackResolver.ContainsEmojiGlyph("中文排版 日本語テスト 한국어 123 #*".AsSpan()));
        Assert.False(FontFallbackResolver.ContainsEmojiGlyph("\u3030\u303D\u3297\u3299".AsSpan()));
        Assert.False(FontFallbackResolver.ContainsEmojiGlyph("BadHigh:\uD800 BadLow:\uDC00".AsSpan()));
    }

    [Fact]
    public void FontFallbackResolver_NormalizesEmojiFamiliesAndSegmentsMixedLatinCjkEmojiText()
    {
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, FontFallbackResolver.NormalizeFamilyName("emoji"));
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, FontFallbackResolver.NormalizeFamilyName("Segoe UI Emoji"));
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, FontFallbackResolver.NormalizeFamilyName("'Apple Color Emoji'"));
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, FontFallbackResolver.NormalizeFamilyName("\"Noto Color Emoji\""));
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, FontFallbackResolver.NormalizeFamilyName("Twemoji Mozilla"));

        Assert.Contains(FontRegistryOptions.DefaultEmojiFamily, FontRegistryOptions.Default.DefaultFallbackChain);
        Assert.True(FontRegistryOptions.Default.LazyLoadEmojiFonts);
        Assert.False(FontRegistryOptions.EagerSystemFonts.LazyLoadEmojiFonts);

        static FontScriptCoverage Coverage(string family) => family switch
        {
            FontRegistryOptions.DefaultSansFamily => FontScriptCoverage.Latin,
            FontRegistryOptions.DefaultMonoFamily => FontScriptCoverage.Monospace | FontScriptCoverage.Latin,
            FontRegistryOptions.DefaultCjkFamily => FontScriptCoverage.Cjk | FontScriptCoverage.Latin,
            FontRegistryOptions.DefaultEmojiFamily => FontScriptCoverage.Emoji,
            _ => FontScriptCoverage.None
        };

        // Mixed Latin + CJK + Color Emoji ("Hi 你好 🚀") segments cleanly across all three scripts
        var mixed = $"Hi 你好 {Rocket}";
        var runs = new List<ScriptFontRun>();
        FontFallbackResolver.SegmentTextByScript(
            mixed.AsSpan(),
            FontRegistryOptions.Default.DefaultFallbackChain,
            Coverage,
            runs);

        Assert.Equal(4, runs.Count);
        Assert.Equal(new ScriptFontRun(0, 3, FontRegistryOptions.DefaultSansFamily, RequiresCjk: false, RequiresEmoji: false), runs[0]);
        Assert.Equal(new ScriptFontRun(3, 2, FontRegistryOptions.DefaultCjkFamily, RequiresCjk: true, RequiresEmoji: false), runs[1]);
        Assert.Equal(new ScriptFontRun(5, 1, FontRegistryOptions.DefaultSansFamily, RequiresCjk: false, RequiresEmoji: false), runs[2]);
        Assert.Equal(new ScriptFontRun(6, 2, FontRegistryOptions.DefaultEmojiFamily, RequiresCjk: false, RequiresEmoji: true), runs[3]);

        // Complex emoji clusters (ZWJ, skin tone, flag, keycap, BMP+VS16) stay intact inside emoji runs
        var complex = $"A {FamilyZwj}{WavingHandMedium}{UsFlag}{KeycapOne}{RedHeartEmoji} B";
        runs.Clear();
        FontFallbackResolver.SegmentTextByScript(
            complex.AsSpan(),
            FontRegistryOptions.Default.DefaultFallbackChain,
            Coverage,
            runs);

        Assert.Equal(3, runs.Count);
        Assert.Equal(FontRegistryOptions.DefaultSansFamily, runs[0].FontFamily);
        Assert.False(runs[0].RequiresEmoji);
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, runs[1].FontFamily);
        Assert.True(runs[1].RequiresEmoji);
        Assert.False(runs[1].RequiresCjk);
        Assert.Equal(FamilyZwj + WavingHandMedium + UsFlag + KeycapOne + RedHeartEmoji, complex.Substring(runs[1].Start, runs[1].Length));
        Assert.Equal(FontRegistryOptions.DefaultSansFamily, runs[2].FontFamily);
        Assert.False(runs[2].RequiresEmoji);

        // VS15 text-presentation heart remains in Latin font (single run)
        var textHeart = $"Hi {RedHeartText} OK";
        runs.Clear();
        FontFallbackResolver.SegmentTextByScript(
            textHeart.AsSpan(),
            FontRegistryOptions.Default.DefaultFallbackChain,
            Coverage,
            runs);
        var singleTextRun = Assert.Single(runs);
        Assert.Equal(FontRegistryOptions.DefaultSansFamily, singleTextRun.FontFamily);
        Assert.False(singleTextRun.RequiresEmoji);

        // CJK symbol without VS16 stays CJK; with VS16 promotes to Emoji
        runs.Clear();
        FontFallbackResolver.SegmentTextByScript("中\u3030文".AsSpan(), FontRegistryOptions.Default.DefaultFallbackChain, Coverage, runs);
        var bareCjkRun = Assert.Single(runs);
        Assert.Equal(FontRegistryOptions.DefaultCjkFamily, bareCjkRun.FontFamily);
        Assert.True(bareCjkRun.RequiresCjk);
        Assert.False(bareCjkRun.RequiresEmoji);

        runs.Clear();
        FontFallbackResolver.SegmentTextByScript("中\u3030\uFE0F文".AsSpan(), FontRegistryOptions.Default.DefaultFallbackChain, Coverage, runs);
        Assert.Equal(3, runs.Count);
        Assert.Equal(FontRegistryOptions.DefaultCjkFamily, runs[0].FontFamily);
        Assert.Equal(FontRegistryOptions.DefaultEmojiFamily, runs[1].FontFamily);
        Assert.True(runs[1].RequiresEmoji);
        Assert.Equal(FontRegistryOptions.DefaultCjkFamily, runs[2].FontFamily);
    }

    [Fact]
    public void ImpellerRenderBackend_DefersEmojiFontsUntilNeededAndIsolatesFromCjk()
    {
        // Default configuration defers both CJK and color emoji fonts
        using var emojiBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.Default);

        Assert.False(emojiBackend.IsCjkFontLoaded);
        Assert.False(emojiBackend.IsEmojiFontLoaded);
        Assert.True(emojiBackend.DeferredFontCount >= 2);
        Assert.False(emojiBackend.GetFontRegistryMetrics().IsEmojiLoaded);

        // Pure Latin + em-dash + VS15 text heart must NOT trigger lazy CJK or emoji loading
        _ = emojiBackend.TextMeasurer.Measure(new TextMeasureRequest($"Hello WowUI \u2014 {RedHeartText}", 16f));
        var latinList = new DisplayList();
        latinList.DrawText(new LayoutRect(0, 0, 300, 30), "Pure Latin UI — 123", 16f, 0xFFFFFFFFu);
        emojiBackend.SubmitFrame(latinList, 400f, 200f, 1f);
        Assert.False(emojiBackend.IsCjkFontLoaded);
        Assert.False(emojiBackend.IsEmojiFontLoaded);

        // Emoji-only text loads emoji font on demand while keeping CJK deferred!
        _ = emojiBackend.TextMeasurer.Measure(new TextMeasureRequest($"Ship it {Rocket} {FamilyZwj}", 16f));
        Assert.True(emojiBackend.IsEmojiFontLoaded);
        Assert.True(emojiBackend.GetFontRegistryMetrics().IsEmojiLoaded);
        Assert.False(emojiBackend.IsCjkFontLoaded);

        // CJK-only backend loads CJK while keeping emoji deferred!
        using var cjkOnlyBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.Default);
        _ = cjkOnlyBackend.TextMeasurer.Measure(new TextMeasureRequest("中英混排 Typography", 16f));
        Assert.True(cjkOnlyBackend.IsCjkFontLoaded);
        Assert.False(cjkOnlyBackend.IsEmojiFontLoaded);

        // Explicit EnsureEmojiFontsLoaded() loads emoji without forcing CJK
        using var explicitBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.Default);
        Assert.True(explicitBackend.EnsureEmojiFontsLoaded());
        Assert.True(explicitBackend.IsEmojiFontLoaded);
        Assert.False(explicitBackend.IsCjkFontLoaded);

        // Eager configuration loads both CJK and color emoji immediately
        using var eagerBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            FontRegistryOptions.EagerSystemFonts);
        Assert.True(eagerBackend.IsCjkFontLoaded);
        Assert.True(eagerBackend.IsEmojiFontLoaded);

        // Custom lazy emoji font triggered via DrawRichText span
        var customSans = new FontRegistration("AppSans", FontData: new byte[] { 1, 2, 3, 4 }, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin);
        var customEmoji = new FontRegistration("AppEmoji", FontData: new byte[] { 10, 20, 30, 40, 50, 60 }, LazyLoad: true, ScriptCoverage: FontScriptCoverage.Emoji);
        using var customBackend = new ImpellerRenderBackend(
            ImpellerGraphicsApi.Vulkan,
            RenderExecutionMode.SingleThreaded,
            new FontRegistryOptions
            {
                PrimaryFamily = "AppSans",
                IncludeSystemDefaultFonts = false,
                DefaultFallbackChain = ["AppSans", "AppEmoji"],
                CustomFonts = [customSans, customEmoji]
            });

        Assert.Equal(1, customBackend.RegisteredFontCount);
        Assert.Equal(1, customBackend.DeferredFontCount);
        Assert.False(customBackend.IsEmojiFontLoaded);

        var richList = new DisplayList();
        richList.DrawRichText(
            new LayoutRect(0, 0, 320, 40),
            [new TextSpanRun("Done ", 0xFFFFFFFFu, 16f), new TextSpanRun(PartyPopper, 0xFFFFFFFFu, 16f)],
            defaultFontSize: 16f,
            defaultColorRgba: 0xFFFFFFFFu);
        customBackend.SubmitFrame(richList, 400f, 200f, 1f);

        Assert.True(customBackend.IsEmojiFontLoaded);
        Assert.Equal(2, customBackend.RegisteredFontCount);
        Assert.Equal(0, customBackend.DeferredFontCount);
        Assert.Equal(6L, customBackend.LazyFontBytesLoaded);
    }

    [Fact]
    public void SkiaFontManagerAndBackend_LazyLoadsEmojiAndRasterizesComplexEmojiCleanly()
    {
        // 1. Default SkiaFontManager defers both CJK and emoji fonts on startup
        using var backend = new SkiaWasmRenderBackend(FontRegistryOptions.Default);
        var fm = backend.FontManager;

        Assert.False(fm.IsCjkLoaded);
        Assert.False(fm.IsEmojiLoaded);

        // Pure Latin text leaves both CJK and emoji deferred
        _ = backend.TextMeasurer.Measure(new TextMeasureRequest("Pure Latin UI \u2014 .NET 11", 16f));
        Assert.False(fm.IsCjkLoaded);
        Assert.False(fm.IsEmojiLoaded);

        // Emoji-only text triggers emoji font load (when a system emoji font exists on host) without loading CJK
        var hasSystemEmoji = OperatingSystem.IsWindows()
            && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf"));
        var emojiText = $"Hi {Rocket} {RedHeartEmoji} {FamilyZwj} {UsFlag} {KeycapOne}";
        var metrics = backend.TextMeasurer.Measure(new TextMeasureRequest(emojiText, 24f));
        Assert.True(metrics.Width > 0f && float.IsFinite(metrics.Width));
        Assert.True(metrics.Height > 0f && float.IsFinite(metrics.Height));
        Assert.False(fm.IsCjkLoaded);
        if (hasSystemEmoji)
        {
            Assert.True(fm.IsEmojiLoaded);
        }

        // Verify preferEmoji resolves distinct typeface from Latin when emoji font is present
        var latinTf = fm.ResolveTypeface(FontRegistryOptions.DefaultSansFamily, 400, TextFontStyle.Normal, preferCjk: false, preferEmoji: false);
        var emojiTf = fm.ResolveTypeface(FontRegistryOptions.DefaultEmojiFamily, 400, TextFontStyle.Normal, preferCjk: false, preferEmoji: true);
        Assert.NotNull(latinTf);
        Assert.NotNull(emojiTf);
        if (hasSystemEmoji)
        {
            Assert.NotSame(latinTf, emojiTf);
        }

        // 2. Real Skia CPU rasterization of mixed Latin + CJK + multi-codepoint emoji clusters
        var dl = new DisplayList { ClearColorRgba = 0xFF101010u };
        dl.DrawText(new LayoutRect(12f, 12f, 420f, 48f), $"Hi 你好 {Rocket} {RedHeartEmoji} {WavingHandMedium} {UsFlag} {KeycapOne}", 24f, 0xFFFFFFFFu);
        backend.SubmitFrame(dl, 460f, 80f, scaleFactor: 1f);

        var litPixels = 0;
        for (var y = 12; y < 60; y++)
        {
            for (var x = 12; x < 432; x++)
            {
                var (r, g, b, _) = backend.SamplePixelRgba(x, y);
                if (r > 24 || g > 24 || b > 24)
                {
                    litPixels++;
                }
            }
        }
        Assert.True(litPixels > 100, $"Expected rasterized emoji/text pixels > 100, observed {litPixels}.");

        // 3. Narrow wrap width (smaller than a single emoji) never splits surrogate pairs or ZWJ sequences
        var narrowEmoji = backend.MeasureRichText($"{GrinningFace}{Rocket}{FamilyZwj}", 20f, maxWidth: 8f, style: null);
        Assert.True(narrowEmoji.LineCount >= 3);
        Assert.True(narrowEmoji.Width > 0f && float.IsFinite(narrowEmoji.Width));

        // 4. Deterministic lazy emoji font registration with real TTF bytes (works on any OS)
        var anyTtf = FindAnySystemTtf();
        if (anyTtf is not null)
        {
            var bytes = File.ReadAllBytes(anyTtf);
            using var customFm = new SkiaFontManager(new FontRegistryOptions
            {
                PrimaryFamily = "BaseSans",
                IncludeSystemDefaultFonts = false,
                DefaultFallbackChain = ["BaseSans", "CustomEmoji"],
                CustomFonts =
                [
                    new FontRegistration("BaseSans", FontData: bytes, LazyLoad: false, ScriptCoverage: FontScriptCoverage.Latin),
                    new FontRegistration("CustomEmoji", FontData: bytes, LazyLoad: true, ScriptCoverage: FontScriptCoverage.Emoji)
                ]
            });

            Assert.False(customFm.IsEmojiLoaded);
            Assert.Equal(1, customFm.DeferredFontCount);
            Assert.False(customFm.EnsureFontsLoadedFor("Latin only".AsSpan(), customFm.Options.DefaultFallbackChain));
            Assert.False(customFm.IsEmojiLoaded);
            Assert.True(customFm.EnsureEmojiFontsLoaded());
            Assert.True(customFm.IsEmojiLoaded);
            Assert.Equal(0, customFm.DeferredFontCount);
        }
    }

    [Fact]
    public void ImpellerFontRegistry_DiscoverSystemFonts_ProbesColorEmojiAcrossAllPlatforms()
    {
        // Windows: seguiemj.ttf (lazy by default, eager when LazyLoadEmojiFonts = false)
        var winDir = @"C:\Windows\Fonts";
        var winFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(winDir, "segoeui.ttf"),
            Path.Combine(winDir, "consola.ttf"),
            Path.Combine(winDir, "msyh.ttc"),
            Path.Combine(winDir, "seguiemj.ttf")
        };
        var winLazy = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Windows,
            FontRegistryOptions.Default,
            winFiles.Contains,
            d => string.Equals(d, winDir, StringComparison.OrdinalIgnoreCase),
            winDir);
        Assert.Contains(winLazy, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == Path.Combine(winDir, "seguiemj.ttf")
            && f.LazyLoad
            && f.ScriptCoverage == FontScriptCoverage.Emoji);

        var winEager = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Windows,
            FontRegistryOptions.EagerSystemFonts,
            winFiles.Contains,
            d => string.Equals(d, winDir, StringComparison.OrdinalIgnoreCase),
            winDir);
        Assert.Contains(winEager, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == Path.Combine(winDir, "seguiemj.ttf")
            && !f.LazyLoad);

        // macOS: /System/Library/Fonts/Apple Color Emoji.ttc
        var macFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/System/Library/Fonts/SFNS.ttf",
            "/System/Library/Fonts/Menlo.ttc",
            "/System/Library/Fonts/PingFang.ttc",
            "/System/Library/Fonts/Apple Color Emoji.ttc"
        };
        var macFonts = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.MacOS,
            FontRegistryOptions.Default,
            macFiles.Contains);
        Assert.Contains(macFonts, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/System/Library/Fonts/Apple Color Emoji.ttc"
            && f.LazyLoad
            && f.ScriptCoverage == FontScriptCoverage.Emoji);

        // iOS: primary @2x path and fallback to AppleColorEmoji-160px.ttc
        var iosPrimaryFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/System/Library/Fonts/CoreUI/SFUI.ttf",
            "/System/Library/Fonts/Core/AppleColorEmoji@2x.ttc"
        };
        var iosPrimary = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.IOS,
            FontRegistryOptions.Default,
            iosPrimaryFiles.Contains);
        Assert.Contains(iosPrimary, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/System/Library/Fonts/Core/AppleColorEmoji@2x.ttc"
            && f.LazyLoad);

        var iosFallbackFiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "/System/Library/Fonts/Core/AppleColorEmoji-160px.ttc"
        };
        var iosFallback = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.IOS,
            FontRegistryOptions.Default,
            iosFallbackFiles.Contains);
        Assert.Contains(iosFallback, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/System/Library/Fonts/Core/AppleColorEmoji-160px.ttc"
            && f.LazyLoad);

        // Linux: NotoColorEmoji.ttf, TwemojiMozilla.ttf fallback, and metadata fallback when missing
        var linuxNoto = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Linux,
            FontRegistryOptions.Default,
            p => p is "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf");
        Assert.Contains(linuxNoto, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/usr/share/fonts/truetype/noto/NotoColorEmoji.ttf"
            && f.LazyLoad);

        var linuxTwemoji = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Linux,
            FontRegistryOptions.Default,
            p => p is "/usr/share/fonts/truetype/twemoji/TwemojiMozilla.ttf");
        Assert.Contains(linuxTwemoji, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/usr/share/fonts/truetype/twemoji/TwemojiMozilla.ttf"
            && f.LazyLoad);

        var linuxMinimal = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Linux,
            FontRegistryOptions.Default,
            _ => false);
        Assert.Contains(linuxMinimal, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath is null
            && f.LazyLoad
            && f.ScriptCoverage == FontScriptCoverage.Emoji);

        // Android: NotoColorEmoji.ttf and SamsungColorEmoji.ttf fallback
        var androidNoto = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Android,
            FontRegistryOptions.Default,
            p => p is "/system/fonts/NotoColorEmoji.ttf");
        Assert.Contains(androidNoto, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/system/fonts/NotoColorEmoji.ttf"
            && f.LazyLoad);

        var androidSamsung = ImpellerFontRegistry.DiscoverSystemFonts(
            SystemFontPlatform.Android,
            FontRegistryOptions.Default,
            p => p is "/system/fonts/SamsungColorEmoji.ttf");
        Assert.Contains(androidSamsung, f =>
            f.FamilyAlias == FontRegistryOptions.DefaultEmojiFamily
            && f.FilePath == "/system/fonts/SamsungColorEmoji.ttf"
            && f.LazyLoad);
    }

    [Fact]
    public void EstimatedTextMeasurer_MeasuresEmojiClustersAtOneEmWithoutSplittingSurrogates()
    {
        var measurer = EstimatedTextMeasurer.Instance;
        const float fontSize = 16f;

        // Every single emoji cluster (surrogate pair, skin tone, ZWJ chain, flag, keycap, BMP+VS16, tag flag) measures ~1.0em
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(GrinningFace, fontSize)).Width, precision: 3);
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(WavingHandMedium, fontSize)).Width, precision: 3);
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(FamilyZwj, fontSize)).Width, precision: 3);
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(UsFlag, fontSize)).Width, precision: 3);
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(KeycapOne, fontSize)).Width, precision: 3);
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(RedHeartEmoji, fontSize)).Width, precision: 3);
        Assert.Equal(fontSize, measurer.Measure(new TextMeasureRequest(EnglandFlagTag, fontSize)).Width, precision: 3);

        // Three adjacent emoji clusters measure 3.0em and wrap cleanly at cluster boundaries
        var threeEmojis = GrinningFace + Rocket + PartyPopper;
        var unconstrained = measurer.Measure(new TextMeasureRequest(threeEmojis, fontSize));
        Assert.Equal(fontSize * 3f, unconstrained.Width, precision: 3);
        Assert.Equal(fontSize, unconstrained.MinIntrinsicWidth, precision: 3);
        Assert.Equal(1, unconstrained.LineCount);

        var wrappedTwo = measurer.Measure(new TextMeasureRequest(threeEmojis, fontSize, MaxWidth: 34f));
        Assert.Equal(2, wrappedTwo.LineCount);
        Assert.Equal(fontSize * 2f, wrappedTwo.Width, precision: 3);

        // Even when maxWidth is narrower than a single emoji, each cluster stays intact (never split mid-surrogate or mid-ZWJ)
        var narrowThree = measurer.Measure(new TextMeasureRequest(threeEmojis, fontSize, MaxWidth: 10f));
        Assert.Equal(3, narrowThree.LineCount);
        Assert.Equal(fontSize, narrowThree.Width, precision: 3);

        var narrowZwj = measurer.Measure(new TextMeasureRequest(FamilyZwj, fontSize, MaxWidth: 8f));
        Assert.Equal(1, narrowZwj.LineCount);
        Assert.Equal(fontSize, narrowZwj.Width, precision: 3);

        // Malformed unpaired surrogates do not throw
        var malformed = measurer.Measure(new TextMeasureRequest("BadHigh:\uD800 BadLow:\uDC00", fontSize));
        Assert.True(malformed.Width > 0f && float.IsFinite(malformed.Width));
    }

    private static string? FindAnySystemTtf()
    {
        if (OperatingSystem.IsWindows())
        {
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            var candidate = Path.Combine(dir, "segoeui.ttf");
            if (File.Exists(candidate)) return candidate;
            candidate = Path.Combine(dir, "arial.ttf");
            if (File.Exists(candidate)) return candidate;
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (File.Exists("/System/Library/Fonts/SFNS.ttf")) return "/System/Library/Fonts/SFNS.ttf";
        }
        else if (OperatingSystem.IsLinux())
        {
            if (File.Exists("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")) return "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
        }
        return null;
    }
}
