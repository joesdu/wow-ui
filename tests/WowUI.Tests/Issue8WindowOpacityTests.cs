using Microsoft.Extensions.DependencyInjection;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless unit &amp; regression tests for Issue #8:
/// Runtime native window opacity probing, mutation, clamping, persistence across resize/maximize,
/// desktop options/configuration binding, and explicit unsupported-backend behavior.
/// </summary>
public sealed class Issue8WindowOpacityTests
{
    private sealed class MinimalLegacyChromeController : IWindowChromeController
    {
        public TargetPlatformKind Platform => TargetPlatformKind.Linux;
        public WindowChromeMode ChromeMode => WindowChromeMode.Borderless;
        public WindowVisualState WindowState => WindowVisualState.Normal;
        public bool UsesNativeTrafficLights => false;
        public float NativeTitleBarHeight => 0f;
        public event Action<WindowVisualState>? WindowStateChanged { add { } remove { } }
        public Func<LayoutRect?>? MaximizeButtonRectProvider { get; set; }
        public event Action<bool>? MaximizeButtonNcHoverChanged { add { } remove { } }
        public void SetTitle(string title) { }
        public void Minimize() { }
        public void Maximize() { }
        public void Restore() { }
        public void RequestClose() { }
        public void BeginMoveDrag() { }
        public void BeginResizeDrag(WindowResizeEdge edge) { }
    }

    [Fact]
    public void WindowOpacityMath_NormalizesClampsAndEncodesAlphaAcrossPlatforms()
    {
        Assert.True(WindowOpacityMath.TryNormalize(0.6f, out var v));
        Assert.Equal(0.6f, v, precision: 5);

        Assert.True(WindowOpacityMath.TryNormalize(-0.5f, out v));
        Assert.Equal(0f, v);

        Assert.True(WindowOpacityMath.TryNormalize(1.8f, out v));
        Assert.Equal(1f, v);

        Assert.False(WindowOpacityMath.TryNormalize(float.NaN, out _));
        Assert.False(WindowOpacityMath.TryNormalize(float.PositiveInfinity, out _));
        Assert.False(WindowOpacityMath.TryNormalize(float.NegativeInfinity, out _));

        // Win32 LWA_ALPHA byte quantization
        Assert.Equal((byte)0, WindowOpacityMath.ToAlphaByte(0f));
        Assert.Equal((byte)26, WindowOpacityMath.ToAlphaByte(0.1f));
        Assert.Equal((byte)153, WindowOpacityMath.ToAlphaByte(0.6f));
        Assert.Equal((byte)255, WindowOpacityMath.ToAlphaByte(1f));
        Assert.Equal((byte)255, WindowOpacityMath.ToAlphaByte(float.NaN));

        // X11 _NET_WM_WINDOW_OPACITY 32-bit cardinal quantization
        Assert.Equal(0u, WindowOpacityMath.ToX11Cardinal(0f));
        Assert.Equal(uint.MaxValue, WindowOpacityMath.ToX11Cardinal(1f));
        Assert.InRange(WindowOpacityMath.ToX11Cardinal(0.6f), 2_576_980_000u, 2_576_981_000u);
    }

    [Fact]
    public void ChromeController_DefaultInterfaceMembers_ReportUnsupportedCleanly()
    {
        IWindowChromeController legacy = new MinimalLegacyChromeController();
        Assert.False(legacy.SupportsWindowOpacity);
        Assert.Equal(1f, legacy.WindowOpacity);
        Assert.False(legacy.TrySetWindowOpacity(0.6f));
        Assert.Equal(1f, legacy.WindowOpacity);
    }

    [Fact]
    public void InMemoryWindowChromeController_SupportsProbingEventsResizeMaximizeAndUnsupportedMode()
    {
        var supported = new InMemoryWindowChromeController(supportsWindowOpacity: true);
        var events = new List<float>();
        supported.WindowOpacityChanged += events.Add;

        Assert.True(supported.SupportsWindowOpacity);
        Assert.Equal(1f, supported.WindowOpacity);

        Assert.True(supported.TrySetWindowOpacity(0.6f));
        Assert.Equal(0.6f, supported.WindowOpacity, precision: 5);
        Assert.Single(events);

        // Setting the same value succeeds without firing duplicate change notifications
        Assert.True(supported.TrySetWindowOpacity(0.6f));
        Assert.Single(events);

        // Non-finite values are rejected without changing opacity
        Assert.False(supported.TrySetWindowOpacity(float.NaN));
        Assert.False(supported.TrySetWindowOpacity(float.NegativeInfinity));
        Assert.Equal(0.6f, supported.WindowOpacity, precision: 5);

        // Maximize / Restore / Minimize do not alter WindowOpacity
        supported.Maximize();
        Assert.Equal(0.6f, supported.WindowOpacity, precision: 5);
        supported.Restore();
        Assert.Equal(0.6f, supported.WindowOpacity, precision: 5);
        supported.Minimize();
        Assert.Equal(0.6f, supported.WindowOpacity, precision: 5);

        // Restore 1.0
        Assert.True(supported.TrySetWindowOpacity(1.0f));
        Assert.Equal(1f, supported.WindowOpacity);
        Assert.Equal(2, events.Count);

        // Unsupported mode explicitly returns false and leaves opacity at 1.0
        var unsupported = new InMemoryWindowChromeController(supportsWindowOpacity: false);
        var unsupEvents = 0;
        unsupported.WindowOpacityChanged += _ => unsupEvents++;
        Assert.False(unsupported.SupportsWindowOpacity);
        Assert.False(unsupported.TrySetWindowOpacity(0.6f));
        Assert.Equal(1f, unsupported.WindowOpacity);
        Assert.Equal(0, unsupEvents);
    }

    [Fact]
    public void DesktopOptions_AndHeadlessWindow_BindOpacityClampAndExposeExplicitSupportState()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless", "--WowUI:Opacity=0.6"]);
        builder.Window.ChromeMode = WindowChromeMode.Borderless;
        using var app = builder.Build();

        Assert.Equal(0.6f, app.Options.Opacity, precision: 5);
        var cloned = app.Options.Clone();
        Assert.Equal(0.6f, cloned.Opacity, precision: 5);

        // Out-of-range finite option clamps to [0, 1] via configuration
        var clampBuilder = WowUIDesktopApplication.CreateSlimBuilder(["--headless", "--WowUI:Opacity=1.75"]);
        using var clampApp = clampBuilder.Build();
        Assert.Equal(1f, clampApp.Options.Opacity);

        // Headless desktop window defaults to SupportsWindowOpacity == false and reports unsupported explicitly
        using var session = app.CreateSession();
        var desktopServices = app.Services.GetRequiredService<IWowUIDesktopServices>();
        var headlessWindow = Assert.IsType<HeadlessDesktopWindow>(session.Window);
        Assert.Same(headlessWindow, desktopServices.Window);
        Assert.False(headlessWindow.SupportsWindowOpacity);
        Assert.Equal(1f, headlessWindow.WindowOpacity);
        Assert.False(headlessWindow.TrySetWindowOpacity(0.6f));
        Assert.Equal(1f, headlessWindow.WindowOpacity);

        // Toggling SupportsWindowOpacity = true enables runtime testing on HeadlessDesktopWindow
        var opacityChanges = new List<float>();
        headlessWindow.WindowOpacityChanged += opacityChanges.Add;
        headlessWindow.SupportsWindowOpacity = true;

        Assert.True(headlessWindow.TrySetWindowOpacity(0.6f));
        Assert.Equal(0.6f, headlessWindow.WindowOpacity, precision: 5);
        headlessWindow.SimulateResize(1024, 600);
        headlessWindow.Maximize();
        headlessWindow.Restore();
        Assert.Equal(0.6f, headlessWindow.WindowOpacity, precision: 5);

        Assert.True(headlessWindow.TrySetWindowOpacity(1.0f));
        Assert.Equal(1f, headlessWindow.WindowOpacity);
        Assert.Equal([0.6f, 1.0f], opacityChanges);

        // Secondary window options preserve explicit Opacity override
        var secondary = app.Windows.OpenWindow(options: new WowUIWindowOpenOptions
        {
            Title = "Secondary",
            Opacity = 0.45f,
            Headless = true
        });
        try
        {
            Assert.False(secondary.Window.SupportsWindowOpacity);
            Assert.Equal(1f, secondary.Window.WindowOpacity);
        }
        finally
        {
            secondary.Dispose();
        }
    }
}
