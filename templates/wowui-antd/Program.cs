using WowUI.AntDesign;
using WowUI.Desktop;
using WowUI.Router;
using WowUIAntdApp;
using WowUIAntdApp.Pages;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "WowUI Ant Design App";
builder.Window.Width = 1040;
builder.Window.Height = 680;

builder.UseAntDesign()
    .UseRouter(routes => routes
        .Map<HomePage>("/")
        .Map<SettingsPage>("/settings")
        .MapFallback<HomePage>())
    .UseDeveloperTools();

using var app = builder.Build();
return app.Run<AppShell>();
