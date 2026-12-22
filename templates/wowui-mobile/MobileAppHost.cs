using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;

namespace WowUIMobileApp;

/// <summary>
/// Cross-platform mobile host mounting <see cref="MobileHomeView"/> through the unified
/// <see cref="__WOWUI_MOBILE_APPLICATION__"/> (<c>IWowUIBuilder</c> + <c>.UseAntDesignMobile()</c>) host.
/// </summary>
public sealed class MobileAppHost : IDisposable
{
    private readonly __WOWUI_MOBILE_APPLICATION__ _app;
    private readonly WowUIMobileSession _session;
    private readonly AdmConfigContext _config;
    private bool _dark;
    private bool _disposed;

    public MobileAppHost(TargetPlatformKind platform = TargetPlatformKind.Android, SafeAreaInsets? safeArea = null)
        : this(new MobilePlatformHost(platform, safeArea), ownsPlatformHost: true)
    {
    }

    public MobileAppHost(MobilePlatformHost platformHost, bool ownsPlatformHost = false)
    {
        ArgumentNullException.ThrowIfNull(platformHost);

        var initialSafeArea = platformHost.CurrentMetrics.SafeArea;
        var builder = __WOWUI_MOBILE_APPLICATION__.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.ExistingPlatformHost = platformHost;
            m.OwnsPlatformHost = ownsPlatformHost;
        });
        builder.UseAntDesignMobile(opts =>
        {
            opts.Locale = AdmLocale.EnUS;
            opts.SafeAreaTop = initialSafeArea.Top;
            opts.SafeAreaBottom = initialSafeArea.Bottom + initialSafeArea.KeyboardHeight;
            opts.SafeAreaLeft = initialSafeArea.Left;
            opts.SafeAreaRight = initialSafeArea.Right;
        });

        _app = builder.Build();
        _session = _app.CreateSession<MobileHomeView>();
        _config = _app.Services.GetRequiredService<AdmConfigContext>();

        View = (MobileHomeView)_session.RootComponent!;
        View.OnToggleTheme = ToggleTheme;
        _session.SafeAreaUpdated += OnSafeAreaUpdated;
        SyncSafeAreaText(initialSafeArea);
        SyncThemePresentation();
    }

    /// <summary>Optional platform hook invoked when Light/Dark theme toggles (syncs OS status bar icon contrast).</summary>
    public Action<bool>? OnThemeChanged { get; set; }

    /// <summary>True when an overlay or app handler can consume a system Back gesture instead of exiting.</summary>
    public bool CanHandleBack => _session.CanHandleBack;

    /// <summary>Routes an OS back button / swipe-back gesture into the mobile session.</summary>
    public bool HandleBackNavigation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _session.HandleBackNavigation();
    }

    public MobilePlatformHost PlatformHost => _session.Platform;
    public ImpellerRenderBackend Backend => _session.Backend;
    public NodeArena Arena => _session.Arena;
    public FlexLayoutEngine Layout => _session.Layout;
    public RenderFramePipeline Pipeline => _session.Pipeline;
    public NodeId RootNode => _session.Context.Root;
    public MobileHomeView View { get; }
    public bool IsDarkTheme => _dark;

    public void ToggleTheme()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _dark = !_dark;
        _config.UpdateTheme(_dark ? AdmThemeRegistry.CreateDarkConfig() : AdmThemeRegistry.CreateLightConfig());
        _session.ApplyTheme();
        SyncThemePresentation();
        OnThemeChanged?.Invoke(_dark);
    }

    public void DispatchTouch(in TouchPoint touch, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.DispatchTouch(in touch, timestampMs);
    }

    public void DispatchTouches(ReadOnlySpan<TouchPoint> touches, double? timestampMs = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.DispatchTouches(touches, timestampMs);
    }

    public FrameMetrics RenderFrame(bool forceRender = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SyncSafeAreaText(PlatformHost.CurrentMetrics.SafeArea);
        return _session.RenderFrame(forceRender);
    }

    private void OnSafeAreaUpdated(SafeAreaInsets safeArea)
    {
        _config.SafeAreaTop = MathF.Max(0f, safeArea.Top);
        _config.SafeAreaRight = MathF.Max(0f, safeArea.Right);
        _config.SafeAreaBottom = MathF.Max(0f, safeArea.Bottom + safeArea.KeyboardHeight);
        _config.SafeAreaLeft = MathF.Max(0f, safeArea.Left);
        SyncSafeAreaText(safeArea);
    }

    private void SyncSafeAreaText(SafeAreaInsets sa)
    {
        View.SafeAreaText.Value = $"SafeArea: Top {sa.Top:F0}dp • Bottom {sa.Bottom:F0}dp • IME {sa.KeyboardHeight:F0}dp";
    }

    private void SyncThemePresentation()
    {
        Pipeline.ClearColorRgba = _config.ResolvedToken.ColorBox.Packed;
        View.IsDarkTheme.Value = _dark;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.SafeAreaUpdated -= OnSafeAreaUpdated;
        _session.Dispose();
        _app.Dispose();
    }
}
