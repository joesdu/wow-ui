using Microsoft.Extensions.DependencyInjection;
using WowUI.Desktop;
using WowUIApp;

var builder = WowUIDesktopApplication.CreateBuilder(args);
builder.Window.Title = "WowUI Desktop App";
builder.Window.Width = 960;
builder.Window.Height = 600;

builder.Services.AddSingleton<AppGreetingService>();
builder.UseDeveloperTools();

using var app = builder.Build();
return app.Run<MainView>();
