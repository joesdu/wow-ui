using Microsoft.Extensions.DependencyInjection;
using WowUI.Desktop;
using WowUIApp;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "WowUI Desktop App";
builder.Window.Width = 960;
builder.Window.Height = 600;
// Frame rate cap: "vsync" (0), a positive FPS (e.g. "30", "60", "120", "144", "240"), or "uncapped" (-1).
// Overridable at launch via --fps <value> or switched live in the UI.
builder.Window.TargetFps = WowUIDesktopOptions.TryParseTargetFps("vsync", out var initialFps)
    ? initialFps
    : WowUIDesktopOptions.VSyncFps;

builder.Services.AddSingleton<AppGreetingService>();
builder.UseDeveloperTools();

using var app = builder.Build();
return app.Run<MainView>();
