using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign.Mobile;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUIMobileApp;

/// <summary>
/// Shared cross-platform setup for <see cref="MobileHomeView"/> used by Android (<c>MainActivity</c>),
/// iOS (<c>SceneDelegate</c>), and headless <c>net11.0</c> verification (<c>Program.cs</c>).
/// </summary>
public sealed class MobileAppHost : IDisposable
{
    private readonly __WOWUI_MOBILE_APPLICATION__ _app;

    public MobileAppHost(TargetPlatformKind platform = TargetPlatformKind.Android, SafeAreaInsets? safeArea = null)
    {
        var builder = __WOWUI_MOBILE_APPLICATION__.CreateBuilder();
        builder.ConfigureMobile(m =>
        {
            m.Platform = platform;
            m.InitialSafeArea = safeArea;
        });
        Configure(builder);
        _app = builder.Build();
        Session = CreateSession(_app);
    }

    public WowUIMobileSession Session { get; }

    public static void Configure(__WOWUI_MOBILE_APPLICATION_BUILDER__ builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseAntDesignMobile(opts => opts.Locale = AdmLocale.EnUS);
    }

    public static WowUIMobileSession CreateSession(__WOWUI_MOBILE_APPLICATION__ app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var session = app.CreateSession<MobileHomeView>();
        var config = app.Services.GetRequiredService<AdmConfigContext>();
        var view = (MobileHomeView)session.RootComponent!;

        view.IsDarkTheme.Value = session.IsDarkTheme;
        view.SafeAreaText.Value = FormatSafeArea(session.SafeArea);
        session.SafeAreaUpdated += sa => view.SafeAreaText.Value = FormatSafeArea(sa);
        view.OnToggleTheme = () =>
        {
            var nextDark = !session.IsDarkTheme;
            config.UpdateTheme(nextDark ? AdmThemeRegistry.CreateDarkConfig() : AdmThemeRegistry.CreateLightConfig());
            session.ApplyTheme();
            view.IsDarkTheme.Value = session.IsDarkTheme;
        };

        return session;
    }

    public FrameMetrics RenderFrame(bool forceRender = false) => Session.RenderFrame(forceRender);

    public void Dispose()
    {
        Session.Dispose();
        _app.Dispose();
    }

    private static string FormatSafeArea(SafeAreaInsets sa)
        => $"SafeArea: Top {sa.Top:F0}dp • Bottom {sa.Bottom:F0}dp • IME {sa.KeyboardHeight:F0}dp";
}
