using Microsoft.Extensions.DependencyInjection;
using WowUI.ArcDesign;
using WowUI.Demo.ArcGallery;
using WowUI.Desktop;
using WowUI.Rendering.Impeller;

var themeArg = GetOption(args, "--theme") ?? "light";
var accentArg = GetOption(args, "--accent") ?? "neutral";
var cornersArg = GetOption(args, "--corners") ?? "antd";
var initialConfig = BuildConfig(themeArg, accentArg, cornersArg);
var initialPage = ArcGalleryShowcase.ParsePage(GetOption(args, "--page") ?? "overview");

var builder = WowUIDesktopApplication.CreateSlimBuilder(args);
builder.Window.Title = "WowUI.ArcDesign Gallery (276 Components · AntD Corners · Compact Mode · Vulkan Impeller)";
builder.Window.Width = 1280;
builder.Window.Height = 820;
builder.Window.MinWidth = 960f;
builder.Window.MinHeight = 600f;
if (GetOption(args, "--screenshot") is not null && GetOption(args, "--smoke-test") is null)
{
    builder.Window.AutoExitAfterFrames = 12;
}

builder.UseArcDesign(o => o.Theme = initialConfig);
builder.Services.AddSingleton(sp => new ArcGalleryShowcase
{
    Config = sp.GetRequiredService<ArcConfigProvider>(),
    ActivePage = initialPage,
    TelemetryText = "Vulkan Impeller | 276 ArcDesign Components | AntD Corners | Compact Mode Ready"
});

using var app = builder.Build();
return app.Run(app.Options.Headless ? RunHeadless : RunWindow);

int RunWindow(WowUIDesktopSession session)
{
    var showcase = app.Services.GetRequiredService<ArcGalleryShowcase>();
    var config = app.Services.GetRequiredService<ArcConfigProvider>();
    // Page switches mount new components and theme switches update the provider; both re-apply the design system.
    showcase.ThemeChanged = () =>
    {
        var cur = config.CurrentConfig;
        showcase.TelemetryText = $"Vulkan Impeller | {cur.Appearance} | {cur.Density} | {cur.Accent}";
        session.Context.InvalidateTheme();
    };
    session.FrameRendered += metrics =>
    {
        if (session.RenderedFrames == 1)
        {
            Console.WriteLine($"[ArcGalleryStartup] Backend={session.Backend.BackendName} | ActiveNodes={session.Arena.ActiveCount} | DrawCmds={metrics.DrawCommands}");
        }
    };
    session.Mount(showcase, ownsComponent: false);

    var exit = session.Run();
    var presented = session.Backend is ImpellerRenderBackend impeller ? impeller.GpuPresentedFrames : session.RenderedFrames;
    Console.WriteLine($"[ArcGallerySmoke] {(exit == 0 ? "PASS" : "FAIL")} | Rendered={session.RenderedFrames} | Presented={presented} | Appearance={initialConfig.Appearance} | Density={initialConfig.Density} | Accent={initialConfig.Accent}");
    return exit;
}

int RunHeadless(WowUIDesktopSession session)
{
    var showcase = app.Services.GetRequiredService<ArcGalleryShowcase>();
    var config = app.Services.GetRequiredService<ArcConfigProvider>();
    showcase.TelemetryText = "Headless Verification | 276 ArcDesign Components";
    var baselineNodes = session.Arena.ActiveCount;
    session.Mount(showcase, ownsComponent: false);
    var m1 = session.RenderFrame(16.0);

    // Cycle all gallery pages to guarantee zero-exception mounting and theme switching.
    var pages = Enum.GetValues<ArcGalleryPage>();
    foreach (var page in pages)
    {
        showcase.ActivePage = page;
        session.Context.InvalidateTheme();
        _ = session.RenderFrame(16.0);
    }

    config.UpdateTheme(ArcThemeConfig.DarkCompact with { Accent = ArcAccentPreset.Violet });
    _ = session.RenderFrame(16.0);
    var m2 = session.RenderFrame(16.0);

    var activeNodes = session.Arena.ActiveCount;
    showcase.Unmount(session.Arena);
    var leaked = session.Arena.ActiveCount - baselineNodes;
    Console.WriteLine($"[ArcGalleryHeadless] {(leaked == 0 ? "PASS" : "FAIL")} | Pages={pages.Length}/{pages.Length} | Nodes={activeNodes} | Frame1Cmds={m1.DrawCommands} | Frame2Cmds={m2.DrawCommands} | Leaked={leaked}");
    return leaked == 0 ? 0 : 1;
}

static string? GetOption(string[] arguments, string name)
{
    var idx = Array.FindIndex(arguments, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
    return idx >= 0 && idx + 1 < arguments.Length ? arguments[idx + 1] : null;
}

static ArcThemeConfig BuildConfig(string theme, string accent, string corners)
{
    var appearance = theme.Contains("dark", StringComparison.OrdinalIgnoreCase)
        ? ArcAppearance.Dark
        : ArcAppearance.Light;
    var density = theme.Contains("compact", StringComparison.OrdinalIgnoreCase)
        ? ArcDensity.Compact
        : ArcDensity.Default;
    var preset = accent.Trim().ToLowerInvariant() switch
    {
        "violet" => ArcAccentPreset.Violet,
        "blue" => ArcAccentPreset.Blue,
        "green" => ArcAccentPreset.Green,
        "amber" => ArcAccentPreset.Amber,
        "orange" => ArcAccentPreset.Orange,
        "coral" => ArcAccentPreset.Coral,
        "rose" => ArcAccentPreset.Rose,
        _ => ArcAccentPreset.Neutral
    };
    var cornerStyle = corners.Trim().ToLowerInvariant() switch
    {
        "compact" => ArcCornerStyle.Compact,
        "square" => ArcCornerStyle.Square,
        "original" => ArcCornerStyle.ArcOriginal,
        _ => ArcCornerStyle.AntD
    };
    return new ArcThemeConfig
    {
        Appearance = appearance,
        Accent = preset,
        Density = density,
        CornerStyle = cornerStyle
    };
}
