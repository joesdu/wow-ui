using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.AntDesign.Mobile;
using WowUI.AntDesign.Web3;
using WowUI.AntDesign.X;
using WowUI.ArcDesign;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Hosting;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Mobile;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Unit and headless host integration tests for M27-02 Part 1 unified zero-reflection localization
/// (<see cref="CultureDirectionHelper"/>, <see cref="LocalizationFormatter"/>, <see cref="DictionaryLocalizationCatalog"/>,
/// <see cref="WowLocalizationService"/>, <see cref="LocalizationAmbient"/>, <see cref="LocalizationDesignSystem"/>,
/// and AntD / ArcDesign / AntDesign.Mobile / AntDesign.X / AntDesign.Web3 locale bridges).
/// </summary>
public sealed class LocalizationTests
{
    private static readonly string[] ExpectedZhHansCnFallback = ["zh-Hans-CN", "zh-Hans", "zh", "en-US", "en"];
    private static readonly string[] ExpectedEnGbFallback = ["en-GB", "en", "en-US"];
    private static readonly string[] ExpectedSameFallback = ["en-US", "en"];
    private static readonly string[] ExpectedEmptyCultureFallback = ["en-US", "en"];

    [Theory]
    [InlineData("ar")]
    [InlineData("ar-SA")]
    [InlineData("AR-eg")]
    [InlineData("ar_AE")]
    [InlineData("he")]
    [InlineData("he-IL")]
    [InlineData("iw")]
    [InlineData("fa")]
    [InlineData("fa-IR")]
    [InlineData("ur")]
    [InlineData("ur-PK")]
    [InlineData("ps")]
    [InlineData("sd")]
    [InlineData("ug")]
    [InlineData("yi")]
    [InlineData("dv")]
    [InlineData("ckb")]
    [InlineData("ckb-IQ")]
    [InlineData("syr")]
    [InlineData("syr-SY")]
    [InlineData("az-Arab")]
    [InlineData("az-Arab-IR")]
    [InlineData("pa_Arab_PK")]
    [InlineData("lad-Hebr")]
    [InlineData("  he-IL  ")]
    public void CultureDirectionHelper_IsRtlCulture_DetectsRtlLanguagesAndScripts(string bcp47)
    {
        Assert.True(CultureDirectionHelper.IsRtlCulture(bcp47.AsSpan()));
        Assert.Equal(LayoutDirection.Rtl, CultureDirectionHelper.GetDirection(bcp47));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("en")]
    [InlineData("en-US")]
    [InlineData("zh-Hans-CN")]
    [InlineData("zh-TW")]
    [InlineData("ja-JP")]
    [InlineData("ko-KR")]
    [InlineData("fr-FR")]
    [InlineData("de-DE")]
    [InlineData("az-Latn-AZ")]
    public void CultureDirectionHelper_IsRtlCulture_ReturnsFalseForLtrCultures(string bcp47)
    {
        Assert.False(CultureDirectionHelper.IsRtlCulture(bcp47.AsSpan()));
        Assert.Equal(LayoutDirection.Ltr, CultureDirectionHelper.GetDirection(bcp47));
    }

    [Fact]
    public void CultureDirectionHelper_GetDirection_NullDefaultsToLtr()
    {
        Assert.Equal(LayoutDirection.Ltr, CultureDirectionHelper.GetDirection(null));
    }

    [Fact]
    public void CultureDirectionHelper_EnumerateFallbackCultures_BuildsNormalizedDeduplicatedChain()
    {
        var chain = CultureDirectionHelper.EnumerateFallbackCultures("zh-Hans-CN", "en-US").ToArray();
        Assert.Equal(ExpectedZhHansCnFallback, chain);

        var underscored = CultureDirectionHelper.EnumerateFallbackCultures("zh_Hans_CN", "en_US").ToArray();
        Assert.Equal(ExpectedZhHansCnFallback, underscored);

        var overlapping = CultureDirectionHelper.EnumerateFallbackCultures("en-GB", "en-US").ToArray();
        Assert.Equal(ExpectedEnGbFallback, overlapping);

        var identical = CultureDirectionHelper.EnumerateFallbackCultures("en-US", "en-US").ToArray();
        Assert.Equal(ExpectedSameFallback, identical);

        var emptyPrimary = CultureDirectionHelper.EnumerateFallbackCultures("   ", "en-US").ToArray();
        Assert.Equal(ExpectedEmptyCultureFallback, emptyPrimary);
    }

    [Fact]
    public void LocalizationFormatter_Format_SupportsNamedPositionalEscapedAndConvenienceOverloads()
    {
        const string plain = "Static label without placeholders";
        Assert.Same(plain, LocalizationFormatter.Format(plain, ("unused", "value")));

        Assert.Equal(
            "Hello, Alice!",
            LocalizationFormatter.Format("Hello, {name}!", "name", "Alice"));

        Assert.Equal(
            "Page 3 of 10",
            LocalizationFormatter.Format("Page {0} of {1}", ("0", "3"), ("1", "10")));

        Assert.Equal(
            "Alice opened file report.pdf (item 1)",
            LocalizationFormatter.Format("{user} opened file {1} (item {index})", ("user", "Alice"), ("file", "report.pdf"), ("index", "1")));

        Assert.Equal(
            "Count: 42",
            LocalizationFormatter.Format("Count: {count}", "count", 42));

        Assert.Equal(
            "Bytes: 9000000000",
            LocalizationFormatter.Format("Bytes: {bytes}", "bytes", 9_000_000_000L));

        Assert.Equal(
            "{escaped} value {missing} {} {unclosed",
            LocalizationFormatter.Format("{{escaped}} {k} {missing} {} {unclosed", "k", "value"));
    }

    [Fact]
    public void LocalizationFormatter_FormatPlural_SupportsCardinalFormsAndExtraArgs()
    {
        const string threeForm = "No items|1 item|{count} items";
        Assert.Equal("No items", LocalizationFormatter.FormatPlural(threeForm, 0));
        Assert.Equal("1 item", LocalizationFormatter.FormatPlural(threeForm, 1));
        Assert.Equal("5 items", LocalizationFormatter.FormatPlural(threeForm, 5));

        const string twoForm = "1 notification|{count} notifications";
        Assert.Equal("0 notifications", LocalizationFormatter.FormatPlural(twoForm, 0));
        Assert.Equal("1 notification", LocalizationFormatter.FormatPlural(twoForm, 1));
        Assert.Equal("12 notifications", LocalizationFormatter.FormatPlural(twoForm, 12));

        const string singleForm = "{count} 个文件";
        Assert.Equal("0 个文件", LocalizationFormatter.FormatPlural(singleForm, 0));
        Assert.Equal("7 个文件", LocalizationFormatter.FormatPlural(singleForm, 7));

        const string withArgs = "No messages for {user}|{count} message for {user}|{count} messages for {user}";
        Assert.Equal("No messages for Ada", LocalizationFormatter.FormatPlural(withArgs, 0, ("user", "Ada")));
        Assert.Equal("1 message for Ada", LocalizationFormatter.FormatPlural(withArgs, 1, ("user", "Ada")));
        Assert.Equal("4 messages for Ada", LocalizationFormatter.FormatPlural(withArgs, 4, ("user", "Ada")));
    }

    [Fact]
    public void DictionaryLocalizationCatalog_AddAndSourceGeneratedJsonLoading_WorkWithoutReflection()
    {
        const string multiCultureJson = """
        {
          // Leading comment allowed by LocalizationJsonContext
          "en-US": {
            "app.title": "WowUI Studio",
            "app.items": "No items|1 item|{count} items",
          },
          "zh_CN": {
            "app.title": "WowUI 工作室",
          },
          "ar-SA": {
            "app.title": "استوديو WowUI",
          },
        }
        """;

        var parsed = JsonSerializer.Deserialize(multiCultureJson, LocalizationJsonContext.Default.CultureCatalogMap);
        Assert.NotNull(parsed);
        Assert.Equal(3, parsed!.Count);

        var catalog = new DictionaryLocalizationCatalog()
            .AddFromJson(multiCultureJson)
            .AddCulture("fr-FR", new Dictionary<string, string> { ["app.title"] = "Atelier WowUI" })
            .AddCultureFromJson("ja-JP", """{ "app.title": "WowUI スタジオ" }""")
            .Add("en-US", "app.ok", "OK");

        Assert.True(catalog.TryGetString("EN-us", "app.title", out var enTitle));
        Assert.Equal("WowUI Studio", enTitle);
        Assert.True(catalog.TryGetString("zh-CN", "app.title", out var zhTitle));
        Assert.Equal("WowUI 工作室", zhTitle);
        Assert.True(catalog.TryGetString("ar-SA", "app.title", out var arTitle));
        Assert.Equal("استوديو WowUI", arTitle);
        Assert.True(catalog.TryGetString("fr-FR", "app.title", out var frTitle));
        Assert.Equal("Atelier WowUI", frTitle);
        Assert.True(catalog.TryGetString("ja-JP", "app.title", out var jaTitle));
        Assert.Equal("WowUI スタジオ", jaTitle);
        Assert.True(catalog.TryGetString("en-US", "app.ok", out var okText));
        Assert.Equal("OK", okText);
        Assert.False(catalog.TryGetString("de-DE", "app.title", out _));
        Assert.Equal(5, catalog.Cultures.Count);
    }

    [Fact]
    public void WowLocalizationService_ReactiveCultureDirectionFallbackAndRuntimeCatalogOverride()
    {
        var scheduler = new ReactiveScheduler();
        var options = new WowLocalizationOptions
        {
            DefaultCulture = "zh-Hans-CN",
            FallbackCulture = "en-US"
        }
            .AddString("en-US", "common.ok", "OK")
            .AddString("en-US", "common.welcome", "Welcome, {name}!")
            .AddString("en-US", "common.files", "No files|1 file|{count} files")
            .AddString("zh", "common.ok", "确定")
            .AddString("zh-Hans", "common.welcome", "欢迎，{name}！")
            .AddString("ar-SA", "common.ok", "موافق");

        var localizer = new WowLocalizationService(options, scheduler);

        // BCP-47 chain fallback: zh-Hans-CN -> zh-Hans -> zh -> en-US
        Assert.Equal("zh-Hans-CN", localizer.Culture);
        Assert.Equal(LayoutDirection.Ltr, localizer.Direction);
        Assert.Equal("确定", localizer["common.ok"]);
        Assert.Equal("欢迎，Joe！", localizer.Format("common.welcome", "name", "Joe"));
        Assert.Equal("3 files", localizer.Plural("common.files", 3));
        Assert.Equal("missing.key", localizer.GetString("missing.key"));

        var observedRuns = 0;
        var lastSnapshot = string.Empty;
        using var effect = new ReactiveEffect(() =>
        {
            observedRuns++;
            lastSnapshot = $"{localizer.Culture}:{localizer.Direction}:{localizer["common.ok"]}";
        }, scheduler);

        Assert.Equal(1, observedRuns);
        Assert.Equal("zh-Hans-CN:Ltr:确定", lastSnapshot);

        // SetCulture batches Culture + Direction atomically -> effect executes once.
        localizer.SetCulture("ar-SA");
        scheduler.FlushFrame();
        Assert.Equal(2, observedRuns);
        Assert.Equal("ar-SA:Rtl:موافق", lastSnapshot);

        // Direction override independently toggles Direction without changing Culture.
        localizer.SetDirectionOverride(LayoutDirection.Ltr);
        scheduler.FlushFrame();
        Assert.Equal(3, observedRuns);
        Assert.Equal("ar-SA:Ltr:موافق", lastSnapshot);

        // Clearing override restores automatic BCP-47 RTL detection.
        localizer.SetDirectionOverride(null);
        scheduler.FlushFrame();
        Assert.Equal(4, observedRuns);
        Assert.Equal("ar-SA:Rtl:موافق", lastSnapshot);

        // Runtime AddCatalog overrides earlier catalogs and notifies observers.
        localizer.AddCatalog(new DictionaryLocalizationCatalog().Add("ar-SA", "common.ok", "حسناً"));
        scheduler.FlushFrame();
        Assert.Equal(5, observedRuns);
        Assert.Equal("ar-SA:Rtl:حسناً", lastSnapshot);
    }

    [Fact]
    public void LocalizationAmbient_IsolatesSiblingSubtreeScopesAndCleansUpOnDispose()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var ltrBranch = arena.CreateNode(ElementTag.Div, "ltr-branch");
        var ltrLeaf = arena.CreateNode(ElementTag.Text, "ltr-leaf");
        var rtlBranch = arena.CreateNode(ElementTag.Div, "rtl-branch");
        var rtlLeaf = arena.CreateNode(ElementTag.Text, "rtl-leaf");
        arena.AppendChild(root, ltrBranch);
        arena.AppendChild(ltrBranch, ltrLeaf);
        arena.AppendChild(root, rtlBranch);
        arena.AppendChild(rtlBranch, rtlLeaf);

        var enLocalizer = new WowLocalizationService(new WowLocalizationOptions { DefaultCulture = "en-US" }, scheduler);
        var arLocalizer = new WowLocalizationService(new WowLocalizationOptions { DefaultCulture = "ar-SA" }, scheduler);

        using (var arenaHandle = LocalizationAmbient.Register(arena, enLocalizer))
        {
            Assert.Same(enLocalizer, LocalizationAmbient.TryGet(arena));
            Assert.Same(enLocalizer, LocalizationAmbient.TryGetForNode(arena, ltrLeaf));

            using (var pushHandle = LocalizationAmbient.PushSubtree(arena, arLocalizer))
            {
                Assert.Same(arLocalizer, LocalizationAmbient.TryGet(arena));
            }
            Assert.Same(enLocalizer, LocalizationAmbient.TryGet(arena));

            using (var subtreeHandle = LocalizationAmbient.RegisterSubtreeScope(arena, rtlBranch, arLocalizer))
            {
                Assert.Same(arLocalizer, LocalizationAmbient.TryGetForNode(arena, rtlLeaf));
                Assert.Same(enLocalizer, LocalizationAmbient.TryGetForNode(arena, ltrLeaf));
            }

            Assert.Same(enLocalizer, LocalizationAmbient.TryGetForNode(arena, rtlLeaf));
        }

        Assert.Null(LocalizationAmbient.TryGet(arena));
        Assert.Null(LocalizationAmbient.TryGetForNode(arena, ltrLeaf));
    }

    [Fact]
    public void UseLocalization_DesktopHeadlessSession_WiresDiAmbientAndSyncsRootDirection()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        builder.UseLocalization(opts => opts
            .AddJsonCatalog("""
            {
              "en-US": { "banner.title": "Dashboard" },
              "ar-SA": { "banner.title": "لوحة التحكم" }
            }
            """));

        using var app = builder.Build();
        NodeArena? capturedArena;
        WowUIContext? capturedContext;

        using (var session = app.CreateSession<LocalizedProbeRoot>())
        {
            capturedArena = session.Arena;
            capturedContext = session.Context;

            var localizer = app.Services.GetRequiredService<IWowLocalizer>();
            var concrete = app.Services.GetRequiredService<WowLocalizationService>();
            Assert.Same(concrete, localizer);
            Assert.Same(localizer, session.Context.Localizer);
            Assert.Same(localizer, LocalizationAmbient.TryGet(session.Arena));

            var root = Assert.IsType<LocalizedProbeRoot>(session.RootComponent);
            Assert.Same(localizer, root.Localizer);
            Assert.Equal("Dashboard", session.Arena.GetText(root.LabelNode));
            Assert.Equal(LayoutDirection.Ltr, session.Context.Direction);

            var ltrInline = StyleResolver.GetInlineStyle(session.Arena, session.Context.Root);
            Assert.NotNull(ltrInline);
            Assert.True(ltrInline!.Direction.HasValue);
            Assert.Equal(LayoutDirection.Ltr, ltrInline.Direction.Value);

            // Switch to Arabic RTL at runtime: direction, root inline style, and reactive text update.
            localizer.SetCulture("ar-SA");
            session.Scheduler.FlushFrame();
            Assert.Equal(LayoutDirection.Rtl, session.Context.Direction);
            Assert.True(session.Context.IsThemeInvalidated);

            var rtlFrame = session.RenderFrame(16.0);
            Assert.False(rtlFrame.Skipped);
            Assert.Equal("لوحة التحكم", session.Arena.GetText(root.LabelNode));

            var rtlInline = StyleResolver.GetInlineStyle(session.Arena, session.Context.Root);
            Assert.NotNull(rtlInline);
            Assert.True(rtlInline!.Direction.HasValue);
            Assert.Equal(LayoutDirection.Rtl, rtlInline.Direction.Value);

            // Override direction back to LTR while keeping Arabic culture.
            localizer.SetDirectionOverride(LayoutDirection.Ltr);
            session.Scheduler.FlushFrame();
            _ = session.RenderFrame(16.0);
            Assert.Equal("ar-SA", localizer.Culture);
            Assert.Equal(LayoutDirection.Ltr, session.Context.Direction);
            Assert.Equal(LayoutDirection.Ltr, StyleResolver.GetInlineStyle(session.Arena, session.Context.Root)!.Direction.Value);
        }

        Assert.Null(LocalizationAmbient.TryGet(capturedArena));
        Assert.Null(capturedContext!.Localizer);
    }

    [Fact]
    public void UseLocalization_BrowserHeadlessSession_SyncsInitialRtlAndRuntimeCultureSwitch()
    {
        var jsHost = new InMemoryBrowserJsHost { AutoFlushAnimationFrames = false };
        var builder = WowUIBrowserApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.ConfigureBrowser(b =>
        {
            b.Width = 640f;
            b.Height = 400f;
            b.DevicePixelRatio = 1f;
            b.JsHost = jsHost;
        });
        builder.UseLocalization(opts =>
        {
            opts.DefaultCulture = "ar-SA";
            opts.AddString("en-US", "banner.title", "Browser App")
                .AddString("ar-SA", "banner.title", "تطبيق المتصفح")
                .AddString("zh-CN", "banner.title", "浏览器应用");
        });

        using var app = builder.Build();
        using var session = app.CreateSession<LocalizedProbeRoot>();

        var localizer = app.Services.GetRequiredService<IWowLocalizer>();
        Assert.Same(localizer, session.Context.Localizer);
        Assert.Same(localizer, LocalizationAmbient.TryGet(session.Arena));
        Assert.Equal(LayoutDirection.Rtl, session.Context.Direction);

        var initialFrame = session.RenderFrame(forceRender: true);
        Assert.False(initialFrame.Skipped);
        var root = Assert.IsType<LocalizedProbeRoot>(session.RootComponent);
        Assert.Equal("تطبيق المتصفح", session.Arena.GetText(root.LabelNode));
        Assert.Equal(LayoutDirection.Rtl, StyleResolver.GetInlineStyle(session.Arena, session.Context.Root)!.Direction.Value);

        using (session.EnterSchedulerScope())
        {
            localizer.SetCulture("zh-CN");
            session.Scheduler.FlushFrame();
        }
        _ = session.RenderFrame(forceRender: true);

        Assert.Equal(LayoutDirection.Ltr, session.Context.Direction);
        Assert.Equal("浏览器应用", session.Arena.GetText(root.LabelNode));
        Assert.Equal(LayoutDirection.Ltr, StyleResolver.GetInlineStyle(session.Arena, session.Context.Root)!.Direction.Value);
    }

    [Fact]
    public void UseLocalization_MobileHeadlessSession_SyncsDirectionWhilePreservingSafeAreaPadding()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.ConfigureMobile(m =>
        {
            m.Platform = TargetPlatformKind.IOS;
            m.InitialSafeArea = new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f);
        });
        builder.UseLocalization(opts => opts.DefaultCulture = "ar-SA");

        using var app = builder.Build();
        using var session = app.CreateSession<LocalizedProbeRoot>();

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        session.Platform.OnSurfaceCreated(0x3001, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
        _ = session.RenderFrame(forceRender: true);

        Assert.Equal(LayoutDirection.Rtl, session.Context.Direction);
        Assert.Equal(LayoutDirection.Rtl, StyleResolver.GetInlineStyle(session.Arena, session.Context.Root)!.Direction.Value);
        Assert.Equal(47f, session.RootPadding.Top, 0.5f);
        Assert.Equal(34f, session.RootPadding.Bottom, 0.5f);

        session.Platform.OnSafeAreaChanged(new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 240f));
        _ = session.RenderFrame(forceRender: true);
        Assert.Equal(274f, session.RootPadding.Bottom, 0.5f);
        Assert.Equal(LayoutDirection.Rtl, StyleResolver.GetInlineStyle(session.Arena, session.Context.Root)!.Direction.Value);
    }

    [Fact]
    public void LibraryLocaleBridges_MapCulturesAndFollowLocalizationAmbient()
    {
        // Direct FromCulture / ResolveFromCulture mappings across all 5 libraries.
        Assert.Equal(AntLocale.EnUS, AntLocale.FromCulture(null));
        Assert.Equal(AntLocale.EnUS, AntLocale.FromCulture("en-US"));
        Assert.Equal(AntLocale.ZhCN, AntLocale.FromCulture("zh-Hans-CN"));
        Assert.Equal(AntLocale.ArSA, AntLocale.FromCulture("ar-EG"));
        Assert.Equal("ar-SA", AntLocale.ArSA.LocaleCode);
        Assert.Equal("موافق", AntLocale.ArSA.OkText);

        Assert.Equal(ArcLocale.EnUS, ArcLocale.FromCulture(null));
        Assert.Equal(ArcLocale.ZhCN, ArcLocale.FromCulture("zh_CN"));
        Assert.Equal(ArcLocale.ArSA, ArcLocale.FromCulture("ar-SA"));
        Assert.Equal("ar-SA", ArcLocale.ArSA.Tag);
        Assert.Equal("موافق", ArcLocale.ArSA.OkText);

        Assert.Equal(AdmLocale.EnUS, AdmConfigContext.ResolveFromCulture("en-US"));
        Assert.Equal(AdmLocale.ZhCN, AdmConfigContext.ResolveFromCulture("zh-Hans-CN"));
        Assert.Equal(AdmLocale.EnUS, AdmConfigContext.ResolveFromCulture("ar-SA"));

        Assert.Equal(XLocale.EnUS, XLocale.FromCulture("en-US"));
        Assert.Equal(XLocale.ZhCN, XLocale.FromCulture("zh-CN"));

        Assert.Equal(Web3Locale.EnUS, Web3Locale.FromCulture("en-US"));
        Assert.Equal(Web3Locale.ZhCN, Web3Locale.FromCulture("zh-CN"));

        // Arena without localization preserves backward-compatible defaults.
        var bareArena = new NodeArena();
        Assert.Equal(AntLocale.EnUS, AntConfigContext.GetLocale(bareArena));
        Assert.Equal(ArcLocale.EnUS, ArcThemeContext.GetLocale(bareArena));
        Assert.Equal(AdmLocale.ZhCN, AdmConfigContext.Resolve(arena: bareArena).Locale);
        Assert.Equal(XLocale.EnUS, XConfigContext.GetLocale(bareArena));
        Assert.Equal(Web3Locale.EnUS, Web3Context.GetLocale(bareArena));

        // Arena with LocalizationAmbient bridges automatically across all 5 UI libraries.
        var scheduler = new ReactiveScheduler();
        var localizer = new WowLocalizationService(new WowLocalizationOptions { DefaultCulture = "ar-SA" }, scheduler);
        using (LocalizationAmbient.Register(bareArena, localizer))
        {
            Assert.Equal(AntLocale.ArSA, AntConfigContext.GetLocale(bareArena));
            Assert.Equal(ArcLocale.ArSA, ArcThemeContext.GetLocale(bareArena));
            Assert.Equal(AdmLocale.EnUS, AdmConfigContext.Resolve(arena: bareArena).Locale);
            Assert.Equal(AdmLocale.EnUS, AdmConfigContext.GetLocale(bareArena));
            Assert.Equal(XLocale.EnUS, XConfigContext.GetLocale(bareArena));
            Assert.Equal(Web3Locale.EnUS, Web3Context.GetLocale(bareArena));

            localizer.SetCulture("zh-CN");
            Assert.Equal(AntLocale.ZhCN, AntConfigContext.GetLocale(bareArena));
            Assert.Equal(ArcLocale.ZhCN, ArcThemeContext.GetLocale(bareArena));
            Assert.Equal(AdmLocale.ZhCN, AdmConfigContext.Resolve(arena: bareArena).Locale);
            Assert.Equal(AdmLocale.ZhCN, AdmConfigContext.GetLocale(bareArena));
            Assert.Equal(XLocale.ZhCN, XConfigContext.GetLocale(bareArena));
            Assert.Equal(Web3Locale.ZhCN, Web3Context.GetLocale(bareArena));

            // Explicit provider overrides still take precedence over ambient localizer.
            var root = bareArena.CreateNode(ElementTag.Root, "override-root");
            var antProvider = new AntConfigProvider { Locale = AntLocale.EnUS };
            antProvider.Mount(bareArena, root);
            Assert.Equal(AntLocale.EnUS, AntConfigContext.GetLocale(bareArena, antProvider.RootNode));
            antProvider.Unmount(bareArena);

            var explicitAdm = new AdmConfigContext(locale: AdmLocale.EnUS);
            using (explicitAdm.EnterScope())
            {
                Assert.Equal(AdmLocale.EnUS, AdmConfigContext.Resolve(arena: bareArena).Locale);
            }
        }
    }

    [Fact]
    public void UseArcDesign_ExplicitLocaleAndDirectionOptions_ApplyToSessionContextAndAmbient()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.UseArcDesign(opts =>
        {
            opts.Locale = ArcLocale.ArSA;
            opts.Direction = ArcDirection.Rtl;
        });

        using var app = builder.Build();
        using var session = app.CreateSession();

        Assert.Equal(ArcLocale.ArSA, ArcThemeContext.GetLocale(session.Arena));
        Assert.Equal(LayoutDirection.Rtl, session.Context.Direction);
        Assert.Equal(LayoutDirection.Rtl, StyleResolver.GetInlineStyle(session.Arena, session.Context.Root)!.Direction.Value);
    }

    private sealed class LocalizedProbeRoot(IWowLocalizer localizer) : WowComponent
    {
        public IWowLocalizer Localizer { get; } = localizer;
        public NodeId LabelNode { get; private set; } = NodeId.None;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var arena = ctx.Arena;
            var root = ctx.CreateElement(ElementTag.Div, "localized-probe-root");
            var label = ctx.CreateElement(ElementTag.Text, "localized-probe-label");
            ctx.AttachChild(root, label);
            LabelNode = label;

            disposables.Add(new ReactiveEffect(() =>
            {
                if (arena.IsAlive(label))
                {
                    arena.SetText(label, Localizer["banner.title"]);
                }
            }, ReactiveScheduler.Current));

            return root;
        }
    }
}
