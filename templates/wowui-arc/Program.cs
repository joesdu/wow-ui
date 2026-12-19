using WowUI.ArcDesign;
using WowUI.Desktop;
using WowUIArcApp;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "WowUI Arc Design App";
builder.Window.Width = 1040;
builder.Window.Height = 680;

builder.UseArcDesign();
builder.UseDeveloperTools();

using var app = builder.Build();
return app.Run<MainView>();
