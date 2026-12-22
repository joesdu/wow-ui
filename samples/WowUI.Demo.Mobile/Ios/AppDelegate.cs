#if IOS
#pragma warning disable CA1711 // Standard UIKit UIApplicationDelegate / UISceneDelegate entry point naming convention
using Foundation;
using UIKit;
using WowUI.Core;
using WowUI.Mobile;
using WowUI.Mobile.Ios;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;

namespace WowUI.Demo.Mobile.Ios;

/// <summary>
/// iOS <c>UIApplicationDelegate</c> delegating scene creation to <see cref="SceneDelegate"/>.
/// Compiled when building with <c>-p:EnableIosTarget=true -f net11.0-ios</c>.
/// </summary>
[Register("AppDelegate")]
public sealed class AppDelegate : WowUiIosApplicationDelegate
{
    protected override Type SceneDelegateType => typeof(SceneDelegate);

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        Console.WriteLine("[WowUI.iOS] AppDelegate.FinishedLaunching (UIScene lifecycle)");
        return base.FinishedLaunching(application, launchOptions);
    }
}

/// <summary>
/// iOS <c>UIWindowSceneDelegate</c> hosting <see cref="MobileShowcaseHost"/> on top of
/// <see cref="WowUiIosSceneDelegate"/>, retaining the automated <c>--ios-smoke</c> simulator runner.
/// </summary>
[Register("SceneDelegate")]
public sealed class SceneDelegate : WowUiIosSceneDelegate
{
    private MobileShowcaseHost? _showcase;
    private bool _runSmoke;
    private bool _smokeStarted;

    protected override bool OwnsSession => false;

    protected override WowUIMobileSession CreateCustomSession(
        MobilePlatformHost platformHost,
        IosMobilePermissionService permissions)
    {
        _runSmoke = NSProcessInfo.ProcessInfo.Arguments.Any(
            static a => string.Equals(a, "--ios-smoke", StringComparison.OrdinalIgnoreCase));
        _showcase = new MobileShowcaseHost(
            platformHost,
            ownsPlatformHost: true,
            permissionService: permissions,
            deviceService: platformHost.DeviceFeatures);
        return _showcase.Session;
    }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        try
        {
            base.WillConnect(scene, session, connectionOptions);
            if (scene is UIWindowScene windowScene)
            {
                var bounds = windowScene.CoordinateSpace.Bounds;
                Console.WriteLine(
                    $"[WowUI.iOS] SceneDelegate.WillConnect | Bounds={bounds.Width:F0}x{bounds.Height:F0} @{DisplayScale:F1}x | Smoke={_runSmoke}");
            }
        }
        catch (Exception ex)
        {
            WriteSmokeReport($"[WowUI.iOS] SMOKE FAIL | WillConnect Exception={ex}");
            throw;
        }
    }

    protected override void OnViewDidAppear()
    {
        if (_showcase is null)
        {
            return;
        }

        try
        {
            var frame = RenderAndFlush("ViewDidAppear", forceRender: true);
            var summary = _showcase.GetSummary();
            Console.WriteLine(
                $"[WowUI.iOS] ViewDidAppear | NativeGpu={_showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={_showcase.Backend.GpuPresentedFrames} | Fonts={_showcase.Backend.RegisteredFontCount} | DrawCmds={frame.DrawCommands} | SafeAreaTop={summary.ActiveSafeArea.Top:F0}");

            if (_runSmoke && !_smokeStarted)
            {
                _smokeStarted = true;
                _ = RunAutomatedIosSmokeAsync();
            }
        }
        catch (Exception ex)
        {
            WriteSmokeReport($"[WowUI.iOS] SMOKE FAIL | ViewDidAppear Exception={ex}");
            throw;
        }
    }

    public override void DidDisconnect(UIScene scene)
    {
        base.DidDisconnect(scene);
        _showcase?.Dispose();
        _showcase = null;
    }

    internal static void WriteSmokeReport(string text)
    {
        try
        {
            var docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(docsDir))
            {
                Directory.CreateDirectory(docsDir);
                File.WriteAllText(Path.Combine(docsDir, "ios-smoke-result.txt"), text + Environment.NewLine);
            }
        }
        catch
        {
            // Best-effort diagnostics write
        }
    }

    private async Task RunAutomatedIosSmokeAsync()
    {
        var showcase = _showcase;
        var platformHost = PlatformHost;
        var iosHost = IosHost;
        if (showcase is null || platformHost is null || iosHost is null)
        {
            return;
        }

        try
        {
            await Task.Delay(800);
            var lightPresented = showcase.Backend.GpuPresentedFrames;

            var plusBtn = FindNodeByText(showcase.Arena, showcase.RootNode, "+1 Reactive Click");
            if (!plusBtn.IsNone)
            {
                var box = showcase.Arena.GetBoxModel(plusBtn).BorderBox;
                var cx = box.X + (box.Width * 0.5f);
                var cy = box.Y + (box.Height * 0.5f);
                for (var i = 0; i < 3; i++)
                {
                    showcase.DispatchTouch(new TouchPoint(1, cx, cy, 1f, TouchPhase.Began), timestampMs: 100 + i * 200);
                    showcase.DispatchTouch(new TouchPoint(1, cx, cy, 1f, TouchPhase.Ended), timestampMs: 130 + i * 200);
                    _ = RenderAndFlush("SmokeTap", forceRender: true);
                    await Task.Delay(120);
                }
            }

            var themeBtn = FindNodeByText(showcase.Arena, showcase.RootNode, "Switch Theme (T)");
            if (!themeBtn.IsNone)
            {
                var box = showcase.Arena.GetBoxModel(themeBtn).BorderBox;
                var cx = box.X + (box.Width * 0.5f);
                var cy = box.Y + (box.Height * 0.5f);
                showcase.DispatchTouch(new TouchPoint(2, cx, cy, 1f, TouchPhase.Began), timestampMs: 900);
                showcase.DispatchTouch(new TouchPoint(2, cx, cy, 1f, TouchPhase.Ended), timestampMs: 930);
                _ = RenderAndFlush("SmokeTheme", forceRender: true);
                await Task.Delay(200);
            }

            platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
            platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Stopped);
            await Task.Delay(150);
            platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Started);
            platformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
            var finalFrame = RenderAndFlush("SmokeResume", forceRender: true);
            var summary = showcase.GetSummary();

            var outstanding = iosHost.DrawableSource?.OutstandingDrawableCount ?? -1;
            var passed = showcase.Backend.IsNativeGpuActive
                && showcase.Backend.GpuPresentedFrames > lightPresented
                && showcase.Backend.RegisteredFontCount > 0
                && summary.ClickCount == 3
                && summary.IsDarkTheme
                && outstanding == 0
                && finalFrame.DrawCommands > 10;

            var report =
                $"[WowUI.iOS] SMOKE {(passed ? "PASS" : "FAIL")} | NativeGpu={showcase.Backend.IsNativeGpuActive} | Backend={summary.BackendName} | Presented={showcase.Backend.GpuPresentedFrames} | Fonts={showcase.Backend.RegisteredFontCount} | DrawCmds={finalFrame.DrawCommands} | Clicks={summary.ClickCount} | Theme={(summary.IsDarkTheme ? "Dark" : "Light")} | SafeAreaTop={summary.ActiveSafeArea.Top:F0} | OutstandingDrawables={outstanding}";
            Console.WriteLine(report);
            WriteSmokeReport(report);
        }
        catch (Exception ex)
        {
            var err = $"[WowUI.iOS] SMOKE FAIL | Exception={ex}";
            Console.Error.WriteLine(err);
            WriteSmokeReport(err);
        }
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId root, string expectedText)
    {
        if (root.IsNone || !arena.IsAlive(root))
        {
            return NodeId.None;
        }

        if (string.Equals(arena.GetText(root), expectedText, StringComparison.Ordinal))
        {
            return root;
        }

        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByText(arena, child, expectedText);
            if (!found.IsNone)
            {
                return found;
            }

            child = arena.GetTopology(child).NextSibling;
        }

        return NodeId.None;
    }
}
#pragma warning restore CA1711
#endif
