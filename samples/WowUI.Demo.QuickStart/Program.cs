using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign;
using WowUI.Demo.QuickStart;
using WowUI.Desktop;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "WowUI QuickStart";
builder.Window.Width = 960;
builder.Window.Height = 600;

builder.Services.AddSingleton<GreetingService>();
builder.UseAntDesign();
builder.UseDeveloperTools();

using var app = builder.Build();
return app.Run<MainView>();
