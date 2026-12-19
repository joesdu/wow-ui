using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign;
using WowUI.Desktop;
using WowUI.Router;
using WowUIAntdApp;
using WowUIAntdApp.Pages;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "WowUI Ant Design App";
builder.Window.Width = 1040;
builder.Window.Height = 680;
// Frame rate cap: "vsync" (0), a positive FPS (e.g. "30", "60", "120", "144", "240"), or "uncapped" (-1).
// Overridable at launch via --fps <value> or switched live on the Settings page.
builder.Window.TargetFps = WowUIDesktopOptions.TryParseTargetFps("vsync", out var initialFps)
    ? initialFps
    : WowUIDesktopOptions.VSyncFps;

builder.UseAntDesign()
    .UseRouter(routes => routes
        .Map<HomePage>("/")
        .Map("/settings", static ctx => new SettingsPage(ctx.Services!.GetRequiredService<IWowUIDesktopServices>()))
        .MapFallback<HomePage>())
    .UseDeveloperTools();

using var app = builder.Build();
return app.Run<AppShell>();
