using Microsoft.Extensions.DependencyInjection;
using WowUI.AntDesign.Mobile;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Demo.Mobile;
using WowUI.Demo.Mobile.Components;
using WowUI.Layout;
using WowUI.Mobile;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Gpu;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive deterministic verification suite for <c>MOB-11</c> (<c>D-15</c>):
/// <list type="bullet">
///   <item><c>@liveActivity</c> <c>.wowui</c> dual-target compiler (C# <see cref="IWowLiveActivityComponent"/> + SwiftUI <c>ActivityKit</c> + <c>@_cdecl</c> C-ABI transpilation &amp; zero impact on standard components).</item>
///   <item><see cref="IMobileLiveActivityService"/> 4 KB ActivityKit budget enforcement, pure-CPU sparkline PNG App Group persistence, <see cref="IosMobileLiveActivityService"/> native driver interop, and <see cref="AdmDynamicIsland"/> UI lifecycle.</item>
///   <item><see cref="IMobileSensorService"/> (gyroscope, accelerometer, magnetometer, quaternion attitude, barometer, cooldown shake detector), <see cref="IMobileBiometricService"/>, and <see cref="IMobileLocationService"/> (Haversine distance, permission request, and background lifecycle suspension).</item>
///   <item><see cref="VideoFrameBuffer"/> triple-buffered YUV420 (90°/270° rotation + stride + mirror) &amp; BGRA8888 conversions, <see cref="PngImageEncoder"/> round-trip decoding, and <see cref="AdmCameraView"/> live viewfinder lifecycle.</item>
/// </list>
/// </summary>
public sealed class Mob11LiveActivitySensorsCameraTests
{
    [Fact]
    public void LiveActivityCompiler_TranspilesWowUiToSwiftUiAndCAbi_WhilePreservingStandardComponentOutputByteForByte()
    {
        const string standardWowUi = """
            @namespace MyApp.Views
            @param string Greeting = "Hello"
            <template>
              <div class="box"><text>{Greeting}</text></div>
            </template>
            <style scoped>
            .box { padding: 8px; }
            </style>
            """;

        var plainDoc = WowUiParser.Parse("PlainCard.wowui", standardWowUi);
        Assert.Null(plainDoc.LiveActivity);
        var plainCode = WowUiCodeEmitter.EmitComponentCode(plainDoc);
        Assert.DoesNotContain("IWowLiveActivityComponent", plainCode, StringComparison.Ordinal);

        const string islandWowUi = """
            @namespace MyApp.Islands
            @liveActivity "RideTracker" appGroup="group.com.myapp.shared"
            @param string DriverTitle = "Tesla Model 3"
            @param string EtaLabel = "3 min"
            @param float Progress = 0.72f
            @param int RemainingSec = 180
            @param bool ShowChart = true

            <template>
              <div class="root">
                <div data-island-region="compact-leading" class="lead"><text>RIDE</text></div>
                <div data-island-region="compact-trailing" class="trail"><text>{EtaLabel}</text></div>
                <div data-island-region="minimal"><text>{EtaLabel}</text></div>
                <div data-island-region="expanded" class="exp">
                  <div class="row">
                    <text class="title">{DriverTitle}</text>
                    <text data-timer-seconds={RemainingSec}>{EtaLabel}</text>
                  </div>
                  <progress value={Progress} />
                  @if (ShowChart) {
                    <img data-snapshot-slot="routeChart" />
                  }
                </div>
              </div>
            </template>

            <style scoped>
            .exp {
              flex-direction: column;
              gap: 8px;
              padding: 12px;
              border-radius: 18px;
              background: linear-gradient(90deg, #0F172A, #1E293B);
            }
            .row {
              flex-direction: row;
              justify-content: space-between;
            }
            .title {
              font-size: 15px;
              font-weight: 700;
              color: #FFFFFF;
            }
            </style>
            """;

        var islandDoc = WowUiParser.Parse("RideTrackerIsland.wowui", islandWowUi);
        Assert.Empty(islandDoc.Diagnostics);
        Assert.NotNull(islandDoc.LiveActivity);
        Assert.Equal("RideTracker", islandDoc.LiveActivity!.ActivityTypeId);
        Assert.Equal("group.com.myapp.shared", islandDoc.LiveActivity.AppGroup);

        var csharpCode = WowUiCodeEmitter.EmitComponentCode(islandDoc);
        Assert.Contains("global::WowUI.Core.IWowLiveActivityComponent", csharpCode, StringComparison.Ordinal);
        Assert.Contains("sink.WriteString(\"DriverTitle\", this.DriverTitle);", csharpCode, StringComparison.Ordinal);
        Assert.Contains("sink.WriteDouble(\"Progress\", (double)this.Progress);", csharpCode, StringComparison.Ordinal);
        Assert.Contains("sink.WriteInt64(\"RemainingSec\", (long)this.RemainingSec);", csharpCode, StringComparison.Ordinal);
        Assert.Contains("sink.WriteBoolean(\"ShowChart\", this.ShowChart);", csharpCode, StringComparison.Ordinal);

        var swiftCode = WowUiLiveActivitySwiftEmitter.EmitSwiftWidgetSource(islandDoc);
        Assert.Contains("public struct RideTrackerAttributes: ActivityAttributes", swiftCode, StringComparison.Ordinal);
        Assert.Contains("public var DriverTitle: String = \"Tesla Model 3\"", swiftCode, StringComparison.Ordinal);
        Assert.Contains("public var Progress: Double = 0.72", swiftCode, StringComparison.Ordinal);
        Assert.Contains("public var RemainingSec: Int = 180", swiftCode, StringComparison.Ordinal);
        Assert.Contains("DynamicIslandExpandedRegion(.bottom)", swiftCode, StringComparison.Ordinal);
        Assert.Contains("Spacer(minLength: 0)", swiftCode, StringComparison.Ordinal);
        Assert.Contains("LinearGradient(colors:", swiftCode, StringComparison.Ordinal);
        Assert.Contains("Text(timerInterval: Date.now...Date.now.addingTimeInterval", swiftCode, StringComparison.Ordinal);
        Assert.Contains("ProgressView(value:", swiftCode, StringComparison.Ordinal);
        Assert.Contains("WowUiAppGroupSnapshotView(appGroupId: context.attributes.appGroupId, fileName: context.state.__snapshots?[\"routeChart\"])", swiftCode, StringComparison.Ordinal);
        Assert.Contains("@_cdecl(\"wowui_live_activity_upsert_utf8\")", swiftCode, StringComparison.Ordinal);
        Assert.Contains("@_cdecl(\"wowui_live_activity_end_utf8\")", swiftCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LiveActivityService_SerializesCompiledWowUiComponent_PersistsAppGroupPngSnapshots_AndEnforces4KbCeiling()
    {
        var tempGroupDir = Path.Combine(Path.GetTempPath(), $"wowui-test-appgroup-{Guid.NewGuid():N}");
        try
        {
            var fakeIosDriver = new FakeIosLiveActivityDriver(tempGroupDir);
            using var iosService = new IosMobileLiveActivityService(fakeIosDriver, defaultAppGroupId: "group.dev.wowui.demo.mobile");

            var island = new DeliveryLiveIsland
            {
                Title = "Gpu Coffee Run",
                Subtitle = "2 blocks away",
                CompactLeading = "BREW",
                CompactTrailing = "2 min",
                MinimalText = "2m",
                Progress = 0.85f,
                CountdownSeconds = 120,
                IsExpress = true
            };

            Assert.Equal("WowUiDelivery", ((IWowLiveActivityComponent)island).LiveActivityTypeId);
            Assert.Contains("WowUiDeliveryLiveActivityWidget", DeliveryLiveIsland.TranspiledSwiftLiveActivitySource, StringComparison.Ordinal);

            var sparkline = LiveActivityMiniChartRasterizer.RenderSparkline([12f, 28f, 24f, 45f, 64f, 88f], width: 120, height: 40);
            var snapshots = new Dictionary<string, DecodedImage> { ["sparkline"] = sparkline };

            var upsert = await iosService.StartOrUpdateComponentAsync(
                "coffee-88",
                island,
                offscreenSnapshots: snapshots,
                deepLinkUri: "wowui://detail/coffee");

            Assert.True(upsert.Success);
            Assert.True(upsert.DispatchedToNativeOs);
            Assert.InRange(upsert.PayloadBytes, 40, IMobileLiveActivityService.MaxActivityKitPayloadBytes);
            Assert.Equal(1, fakeIosDriver.UpsertCallCount);
            Assert.Equal("coffee-88", fakeIosDriver.LastActivityId);
            Assert.Contains("\"Title\":\"Gpu Coffee Run\"", fakeIosDriver.LastJson, StringComparison.Ordinal);
            Assert.Contains("\"sparkline\":\"coffee-88_sparkline.png\"", fakeIosDriver.LastJson, StringComparison.Ordinal);

            // Verify offscreen PNG snapshot was written atomically to the App Group folder and decodes cleanly
            var primary = iosService.PrimaryActivity;
            Assert.NotNull(primary);
            Assert.True(primary!.PersistedSnapshotPaths.TryGetValue("sparkline", out var pngPath));
            Assert.True(File.Exists(pngPath));
            var encodedBytes = await File.ReadAllBytesAsync(pngPath!);
            var decodedBack = SimdCodecsImageDecoder.Default.Decode(encodedBytes);
            Assert.Equal(120, decodedBack.Width);
            Assert.Equal(40, decodedBack.Height);

            // Enforce Apple's 4,096-byte ActivityKit ContentState ceiling
            var oversized = await iosService.StartOrUpdateAsync(new MobileLiveActivitySpec
            {
                ActivityId = "oversized-1",
                Title = new string('X', 4500)
            });
            Assert.False(oversized.Success);
            Assert.True(oversized.PayloadBytes > IMobileLiveActivityService.MaxActivityKitPayloadBytes);
            Assert.Contains("4096", oversized.Message, StringComparison.Ordinal);

            Assert.True(await iosService.EndAsync("coffee-88"));
            Assert.Null(iosService.PrimaryActivity);
            Assert.Equal(1, fakeIosDriver.EndCallCount);
        }
        finally
        {
            if (Directory.Exists(tempGroupDir))
            {
                Directory.Delete(tempGroupDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SensorsBiometricsAndLocation_ResolveViaDi_HandleGesturesAndMath_AndSuspendAcrossBackgroundLifecycle()
    {
        var builder = WowUIMobileApplication.CreateBuilder();
        builder.UseAntDesignMobile();
        using var app = builder.Build();
        using var session = app.CreateSession();

        var sensors = app.Services.GetRequiredService<IMobileSensorService>();
        var biometrics = app.Services.GetRequiredService<IMobileBiometricService>();
        var location = app.Services.GetRequiredService<IMobileLocationService>();
        var cameraPreview = app.Services.GetRequiredService<IMobileCameraPreviewService>();
        var liveActivities = app.Services.GetRequiredService<IMobileLiveActivityService>();

        Assert.Same(sensors, MobileSensorsAmbient.TryGet(session.Arena));
        Assert.Same(biometrics, MobileBiometricsAmbient.TryGet(session.Arena));
        Assert.Same(location, MobileLocationAmbient.TryGet(session.Arena));
        Assert.Same(cameraPreview, MobileCameraPreviewAmbient.TryGet(session.Arena));
        Assert.Same(liveActivities, MobileLiveActivityAmbient.TryGet(session.Arena));

        var headlessSensors = Assert.IsType<HeadlessMobileSensorService>(sensors);
        var shakeEvents = 0;
        MobileBarometerSample lastBaro = default;
        sensors.ShakeDetected += _ => shakeEvents++;
        sensors.BarometerChanged += b => lastBaro = b;

        var activeMask = sensors.Start(MobileSensorMask.All, MobileSensorSampleRate.Game);
        Assert.Equal(MobileSensorMask.All, activeMask);
        Assert.True(headlessSensors.PushGyroscope(0.5f, -0.25f, 1.1f, timestampMillis: 1000L));
        Assert.Equal(0.5f, sensors.LatestGyroscope.X);

        // First 3g jolt triggers shake; second within 600ms cooldown is suppressed; third after 700ms triggers again
        Assert.True(headlessSensors.PushAccelerometer(0f, 0f, 30f, timestampMillis: 1000L));
        Assert.True(headlessSensors.PushAccelerometer(0f, 0f, 30f, timestampMillis: 1250L));
        Assert.True(headlessSensors.PushAccelerometer(0f, 0f, 30f, timestampMillis: 1750L));
        Assert.Equal(2, shakeEvents);

        // Quaternion attitude & barometer relative altitude
        Assert.True(headlessSensors.PushAttitudeQuaternion(0f, 0f, 0.7071068f, 0.7071068f, compassHeadingDegrees: 270f, timestampMillis: 1800L));
        Assert.Equal(270f, sensors.LatestAttitude.CompassHeadingDegrees, precision: 2);
        Assert.True(headlessSensors.PushBarometer(1013.25f, timestampMillis: 1800L));
        Assert.True(headlessSensors.PushBarometer(1001.25f, timestampMillis: 1900L));
        Assert.True(lastBaro.RelativeAltitudeMeters > 95f);

        // Biometrics prompt
        var bioRes = await biometrics.AuthenticateAsync(new MobileBiometricPromptOptions { Title = "Pay $12" });
        Assert.True(bioRes.IsAuthenticated);

        // GPS location auto-requests permission + Haversine great-circle distance verification
        var locRes = await location.GetCurrentLocationAsync(MobileLocationAccuracy.Best);
        Assert.True(locRes.Success);
        Assert.Equal(MobilePermissionStatus.Granted, session.Platform.Permissions.CheckStatus(MobilePermissionKind.Location));
        var shanghai = new MobileGeoCoordinate(31.2304, 121.4737, null, 5f, null, null, 1000L);
        var bund = new MobileGeoCoordinate(31.2400, 121.4905, null, 5f, null, null, 1000L);
        Assert.InRange(shanghai.DistanceToMeters(in bund), 1850.0, 2000.0);

        // Start location tracking and camera preview, then transition host to Paused -> verify all 3 suspend automatically
        Assert.True(location.StartTracking());
        Assert.True(await cameraPreview.StartAsync());
        Assert.True(cameraPreview.IsRunning);

        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Paused);
        Assert.True(sensors.IsSuspended);
        Assert.True(location.IsSuspended);
        Assert.True(cameraPreview.IsSuspended);
        Assert.False(cameraPreview.IsRunning);
        Assert.False(headlessSensors.PushGyroscope(9f, 9f, 9f, timestampMillis: 3000L));

        // Resume foreground -> automatically un-suspends and restarts camera preview
        session.Platform.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        Assert.False(sensors.IsSuspended);
        Assert.False(location.IsSuspended);
        Assert.False(cameraPreview.IsSuspended);
        Assert.True(cameraPreview.IsRunning);
        Assert.True(headlessSensors.PushGyroscope(1.2f, 0.4f, -0.3f, timestampMillis: 3100L));
    }

    [Fact]
    public void VideoFrameBuffer_ConvertsRotatedYuv420AndPaddedBgra_AndDrivesAdmCameraViewZeroLeak()
    {
        var buffer = new VideoFrameBuffer();

        // 1. 4x2 YUV420 frame rotated 90 degrees clockwise -> upright 2x4 RGBA8888 output
        byte[] yPlane =
        [
            235, 235, 16, 16,
            235, 235, 16, 16
        ];
        byte[] uPlane = [128, 0, 128, 0]; // uvPixelStride = 2 (interleaved NV12/NV21 layout)
        byte[] vPlane = [128, 0, 128, 0];

        var seq1 = buffer.PublishYuv420(
            srcWidth: 4,
            srcHeight: 2,
            yPlane,
            yRowStride: 4,
            uPlane,
            uRowStride: 4,
            uvPixelStride: 2,
            vPlane,
            vRowStride: 4,
            rotationDegrees: 90,
            mirrorHorizontal: false);

        Assert.Equal(1L, seq1);
        Assert.Equal(2, buffer.Width);
        Assert.Equal(4, buffer.Height);

        var snapYuv = buffer.CloneLatestSnapshot();
        Assert.NotNull(snapYuv);
        // Top rows come from bright Y=235 left source columns; bottom rows come from dark Y=16 right source columns
        Assert.True(snapYuv!.Rgba8888Pixels[0] > 240);
        Assert.True(snapYuv.Rgba8888Pixels[(3 * 2 * 4)] < 10);

        // 2. Padded BGRA8888 with horizontal front-camera mirror (2x1 image with 16-byte stride)
        byte[] paddedBgra = new byte[16];
        // Pixel 0: Blue (B=255, G=0, R=0, A=255); Pixel 1: Red (B=0, G=0, R=255, A=255)
        paddedBgra[0] = 255; paddedBgra[3] = 255;
        paddedBgra[4] = 0; paddedBgra[6] = 255; paddedBgra[7] = 255;

        _ = buffer.PublishBgra8888(2, 1, paddedBgra, srcRowStrideBytes: 16, mirrorHorizontal: true);
        var snapBgra = buffer.CloneLatestSnapshot()!;
        // Mirrored: Pixel 0 is now Red (R=255, G=0, B=0), Pixel 1 is now Blue (R=0, G=0, B=255)
        Assert.Equal((byte)255, snapBgra.Rgba8888Pixels[0]);
        Assert.Equal((byte)0, snapBgra.Rgba8888Pixels[2]);
        Assert.Equal((byte)0, snapBgra.Rgba8888Pixels[4]);
        Assert.Equal((byte)255, snapBgra.Rgba8888Pixels[6]);

        // 3. Mount AdmCameraView & AdmDynamicIsland inside Demo.Mobile host, exercise live frame tap, lens flip, snapshot, and clean unmount
        using var host = new MobileShowcaseHost(TargetPlatformKind.Android, useGpuRenderer: true);
        var baselineNodes = host.Session.Arena.ActiveCount;

        var tappedFrames = 0;
        DecodedImage? capturedSnap = null;
        var camView = new AdmCameraView
        {
            Height = 200f,
            OnFrame = frame =>
            {
                if (frame.Width > 0 && frame.PremultipliedRgba8888.Length == frame.Width * frame.Height * 4)
                {
                    tappedFrames++;
                }
            },
            OnSnapshot = img => capturedSnap = img
        };

        camView.Mount(host.Session.Arena, host.Session.Context.Root);
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.True(host.Session.Platform.CameraPreview.IsRunning);

        var headlessCam = Assert.IsType<HeadlessMobileCameraPreviewService>(host.Session.Platform.CameraPreview);
        _ = headlessCam.StepSyntheticFrame();
        _ = host.Session.RenderFrame(forceRender: false);
        Assert.True(tappedFrames >= 1);

        _ = camView.CaptureSnapshot();
        Assert.NotNull(capturedSnap);

        camView.Unmount(host.Session.Arena);
        camView.Dispose();
        Assert.False(host.Session.Platform.CameraPreview.IsRunning);
        Assert.Equal(baselineNodes, host.Session.Arena.ActiveCount);

        // Also exercise Demo.Mobile showcase integration end-to-end
        host.App.StartOrAdvanceLiveIsland();
        host.App.ToggleMotionSensors();
        host.App.TriggerBiometricAuth();
        host.App.RequestCurrentGpsLocation();
        host.App.ToggleLiveCameraViewfinder();
        _ = host.Session.RenderFrame(forceRender: true);
        host.App.ToggleLiveCameraViewfinder();
        host.App.EndLiveIsland();
        _ = host.Session.RenderFrame(forceRender: true);
    }

    [Fact]
    public async Task DemoMobile_HardwareLabPage_ExercisesAllSections_LiveFrameWakeup_AndBackNavigation()
    {
        using var host = new MobileShowcaseHost(TargetPlatformKind.Android, useGpuRenderer: true);
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.False(host.App.IsLabRoute.Value);

        // 1. Navigate to /lab via wowui://lab deep link (and verify back navigation stack)
        Assert.True(host.Session.HandleDeepLink("wowui://lab"));
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.True(host.App.IsLabRoute.Value);

        // 2. Dynamic Island presets, .wowui subtree mount mode, and expand/collapse toggle
        host.App.StartOrAdvanceLiveIsland();
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.True(host.App.LiveIslandActive.Value);
        host.App.SetIslandScenario("nav");
        host.App.SetIslandMountWowUiSubtree(true);
        host.App.ToggleLiveIslandExpanded();
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.True(host.App.LiveIslandExpanded.Value);

        // 3. Live camera viewfinder: verify passive VSync wakeup (RenderRequested raised automatically on new frame!)
        var renderWakeCount = 0;
        host.Session.RenderRequested += () => renderWakeCount++;

        host.App.ToggleLiveCameraViewfinder();
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.True(host.App.LiveCameraVisible.Value);

        var headlessCam = Assert.IsType<HeadlessMobileCameraPreviewService>(host.Session.Platform.CameraPreview);
        var wakesBeforeStep = renderWakeCount;
        for (var i = 0; i < 4; i++)
        {
            _ = headlessCam.StepSyntheticFrame();
        }
        Assert.True(renderWakeCount > wakesBeforeStep);
        Assert.Contains("Luma", host.App.LiveCameraProbeLine.Value, StringComparison.Ordinal);
        Assert.Contains("#", host.App.LiveCameraProbeLine.Value, StringComparison.Ordinal);

        host.App.UpdateLiveCameraZoomSlider(25f);
        Assert.Equal(2.5f, headlessCam.ZoomRatio, precision: 2);
        host.App.SaveLiveCameraPngSnapshot();
        Assert.False(string.IsNullOrEmpty(host.App.LiveCameraSnappedPath.Value));
        Assert.True(File.Exists(host.App.LiveCameraSnappedPath.Value));
        try
        {
            File.Delete(host.App.LiveCameraSnappedPath.Value);
        }
        catch
        {
        }
        host.App.ClearLiveCameraSnapshot();

        // 4. Multi-rate IMU sensors, barometer, and shake reset
        host.App.ToggleMotionSensors();
        host.App.SetSensorSampleRate("game");
        var headlessSensors = Assert.IsType<HeadlessMobileSensorService>(host.Session.Platform.Sensors);
        _ = headlessSensors.PushGyroscope(1.4f, -0.6f, 0.2f, timestampMillis: 1000L);
        _ = headlessSensors.PushAccelerometer(0f, 0f, 28f, timestampMillis: 1100L);
        _ = headlessSensors.PushBarometer(1013.25f, timestampMillis: 1100L);
        _ = headlessSensors.PushBarometer(1009.50f, timestampMillis: 1200L);
        Assert.Equal(1, host.App.ShakeCount.Value);
        Assert.Contains("hPa", host.App.BarometerReadoutText.Value, StringComparison.Ordinal);
        host.App.ResetShakeCounter();
        Assert.Equal(0, host.App.ShakeCount.Value);

        // 5. Strict vs fallback biometric auth and continuous GPS tracking + clipboard copy
        host.App.TriggerBiometricAuthWithMode(allowDeviceCredentialFallback: false);
        host.App.SetGpsAccuracy("nav");
        host.App.ToggleGpsTracking();
        Assert.True(host.App.GpsTrackingActive.Value);
        var headlessLoc = Assert.IsType<HeadlessMobileLocationService>(host.Session.Platform.Location);
        _ = headlessLoc.PushLocation(new MobileGeoCoordinate(31.2304, 121.4737, 15.0, 3.2f, 2.5f, 90f, 2000L));
        _ = headlessLoc.PushLocation(new MobileGeoCoordinate(31.2314, 121.4747, 16.0, 3.0f, 2.8f, 95f, 3000L));
        Assert.True(host.App.GpsFixCount.Value >= 2);
        Assert.Contains("Moved", host.App.GpsKinematicsLine.Value, StringComparison.Ordinal);
        host.App.CopyGpsCoordinatesToClipboard();
        var copiedText = await host.Session.Platform.Clipboard.GetTextAsync();
        Assert.Contains("31.231400", copiedText, StringComparison.Ordinal);

        // 6. Section filter tabs & system back navigation back to Home
        foreach (var sec in new[] { "island", "camera", "sensors", "biogps", "all" })
        {
            host.App.LabSectionKey.Value = sec;
            _ = host.Session.RenderFrame(forceRender: true);
        }

        host.App.ToggleGpsTracking();
        host.App.ToggleMotionSensors();
        host.App.ToggleLiveCameraViewfinder();
        host.App.EndLiveIsland();

        Assert.True(host.HandleBackNavigation());
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.False(host.App.IsLabRoute.Value);
    }

    [Fact]
    public void AdmDynamicIsland_RetainedDom_PolishedButtons_SpringAnimation_FloatingOverlay_AndCleanWowUiRegionFiltering()
    {
        Assert.True(typeof(IThemeableComponent).IsAssignableFrom(typeof(DeliveryLiveIsland)));

        using var host = new MobileShowcaseHost(
            TargetPlatformKind.Android,
            new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 24f, Left: 0f),
            useGpuRenderer: true);
        var clock = new ManualIslandTimeProvider();
        host.Pipeline.AnimationClock = clock;

        host.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        host.PlatformHost.OnSurfaceCreated(0xD151, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
        _ = host.RenderFrame(forceRender: true);

        Assert.True(host.Session.HandleDeepLink("wowui://lab"));
        _ = host.RenderFrame(forceRender: true);

        // 1. Verify zero raw "&amp;" HTML entity leakage anywhere in mounted text nodes
        Assert.False(ContainsSubtreeText(host.Arena, host.RootNode, "&amp;"));
        Assert.False(FindNodeByText(host.Arena, host.RootNode, "1. Dynamic Island & Live Updates (.wowui)").IsNone);

        // 2. Launch Dynamic Island and verify zero-destroy retained DOM across telemetry steps & expand/collapse
        host.App.StartOrAdvanceLiveIsland();
        _ = host.RenderFrame(forceRender: true);
        Assert.True(host.App.LiveIslandActive.Value);
        Assert.False(host.App.LiveIslandExpanded.Value);

        var scrollContainer = FindNodeWithClass(host.Arena, host.RootNode, "mobile-scroll");
        Assert.False(scrollContainer.IsNone);
        var compactScrollBox = host.Arena.GetBoxModel(scrollContainer).BorderBox;

        var destroyedCount = 0;
        void OnDestroyed(NodeId _) => destroyedCount++;
        host.Arena.NodeDestroyed += OnDestroyed;
        try
        {
            // Four consecutive +25% live updates in compact & expanded states must destroy 0 nodes
            for (var step = 0; step < 4; step++)
            {
                host.App.StartOrAdvanceLiveIsland();
                clock.AdvanceMs(20);
                _ = host.Session.RenderFrame(forceRender: false, deltaMs: 20.0);
            }
            Assert.Equal(0, destroyedCount);

            // Expand pill via real touch hit-test on compact capsule
            var compactPill = FindNodeWithClass(host.Arena, host.RootNode, "adm-island-compact");
            Assert.False(compactPill.IsNone);
            var pillBox = host.Arena.GetBoxModel(compactPill).BorderBox;
            Assert.True(pillBox.Width > pillBox.Height * 2.5f, $"Compact pill should be horizontal capsule, got {pillBox.Width}x{pillBox.Height}");

            TapCenter(host, pointerId: 10, pillBox, startMs: 100.0);
            _ = host.Session.RenderFrame(forceRender: true, deltaMs: 16.0);
            Assert.True(host.App.LiveIslandExpanded.Value);
            Assert.Equal(0, destroyedCount);

            // 3. Floating overlay isolation: expanding the Dynamic Island must NOT shift or resize .mobile-scroll
            var expandedScrollBox = host.Arena.GetBoxModel(scrollContainer).BorderBox;
            Assert.Equal(compactScrollBox.Y, expandedScrollBox.Y, precision: 2);
            Assert.Equal(compactScrollBox.Height, expandedScrollBox.Height, precision: 2);

            // 4. Verify 120Hz compositor spring animation starts on expand and settles to 0% idle frames after 300ms
            Assert.True(host.Pipeline.HasActiveAnimations);
            clock.AdvanceMs(320);
            _ = host.Session.RenderFrame(forceRender: false, deltaMs: 320.0);
            Assert.False(host.Pipeline.HasActiveAnimations);
            Assert.False(host.Session.NeedsContinuousFrames);

            // 5. Verify Collapse / Open / Dismiss buttons have horizontal pill padding (never squished circles!)
            var collapseBtn = FindAncestorTag(host.Arena, FindNodeByText(host.Arena, host.RootNode, "Collapse"), ElementTag.Button);
            var openBtn = FindAncestorTag(host.Arena, FindNodeByText(host.Arena, host.RootNode, "Open"), ElementTag.Button);
            var dismissBtn = FindAncestorTag(host.Arena, FindNodeByText(host.Arena, host.RootNode, "Dismiss"), ElementTag.Button);
            Assert.False(collapseBtn.IsNone);
            Assert.False(openBtn.IsNone);
            Assert.False(dismissBtn.IsNone);

            foreach (var btn in new[] { collapseBtn, openBtn, dismissBtn })
            {
                var box = host.Arena.GetBoxModel(btn).BorderBox;
                Assert.True(box.Height >= 32f, $"Expected button height >= 32px, got {box.Height}");
                Assert.True(box.Width > box.Height * 2.0f, $"Expected horizontal pill button width > 2x height, got {box.Width}x{box.Height}");
            }

            // Also verify trailing ETA badge ("8 min" / "5 min" / etc.) is a horizontal pill, not a squished circle
            var expTrailing = FindVisibleNodeWithClass(host.Arena, host.RootNode, "adm-island-trailing");
            Assert.False(expTrailing.IsNone);
            var trailBox = host.Arena.GetBoxModel(expTrailing).BorderBox;
            Assert.True(trailBox.Width > trailBox.Height * 1.4f, $"Expected horizontal ETA pill badge, got {trailBox.Width}x{trailBox.Height}");

            // Tap Collapse button via touch hit-test -> collapses with 0 destroyed nodes!
            TapCenter(host, pointerId: 11, host.Arena.GetBoxModel(collapseBtn).BorderBox, startMs: 500.0);
            _ = host.Session.RenderFrame(forceRender: true, deltaMs: 16.0);
            Assert.False(host.App.LiveIslandExpanded.Value);
            Assert.Equal(0, destroyedCount);
        }
        finally
        {
            host.Arena.NodeDestroyed -= OnDestroyed;
        }

        // 6. Enable .wowui subtree mount mode in expanded card: verify builtin duplicate header is hidden,
        // compact/minimal data-island-region nodes are hidden, and DeliveryLiveIsland scoped CSS is applied!
        host.App.ToggleLiveIslandExpanded();
        host.App.SetIslandMountWowUiSubtree(true);
        clock.AdvanceMs(300);
        _ = host.Session.RenderFrame(forceRender: true, deltaMs: 300.0);

        var builtinBody = FindNodeWithClass(host.Arena, host.RootNode, "adm-island-builtin-body");
        Assert.False(builtinBody.IsNone);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(host.Arena, builtinBody).Display);

        var compactRow = FindNodeWithClass(host.Arena, host.RootNode, "island-compact-row");
        Assert.False(compactRow.IsNone);
        Assert.Equal(LayoutDisplayMode.None, LayoutStyleTable.GetStyle(host.Arena, compactRow).Display);

        var regionExpanded = FindNodeWithClass(host.Arena, host.RootNode, "region-expanded");
        Assert.False(regionExpanded.IsNone);
        Assert.Equal(LayoutDisplayMode.Flex, LayoutStyleTable.GetStyle(host.Arena, regionExpanded).Display);
        Assert.NotEqual(0u, host.Arena.GetVisualStyle(regionExpanded).BackgroundRgba);
    }

    [Fact]
    public void MobileSensors_HighFrequencyBurst_ThrottlesUiReadouts_AndStopButtonRemainsImmediatelyClickable()
    {
        using var host = new MobileShowcaseHost(
            TargetPlatformKind.Android,
            new SafeAreaInsets(Top: 32f, Right: 0f, Bottom: 24f, Left: 0f),
            useGpuRenderer: true);

        host.PlatformHost.OnAppLifecycleChanged(MobileAppLifecycleState.Resumed);
        host.PlatformHost.OnSurfaceCreated(0xD152, physicalWidth: 1179, physicalHeight: 2556, scaleFactor: 3f);
        _ = host.RenderFrame(forceRender: true);

        Assert.True(host.Session.HandleDeepLink("wowui://lab"));
        host.App.LabSectionKey.Value = "sensors";
        _ = host.RenderFrame(forceRender: true);

        // Scroll the sensors card bottom action row into the visible mobile viewport
        var scrollNode = FindNodeWithClass(host.Arena, host.RootNode, "mobile-scroll");
        Assert.False(scrollNode.IsNone);
        var maxScrollY = LayoutStyleTable.GetScrollState(host.Arena, scrollNode).MaxScrollY;
        if (maxScrollY > 0f)
        {
            _ = LayoutStyleTable.SetScrollOffset(host.Arena, scrollNode, 0f, maxScrollY);
            _ = host.RenderFrame(forceRender: true);
        }
        var scrollOffsetY = LayoutStyleTable.GetScrollState(host.Arena, scrollNode).ScrollOffsetY;

        // 1. Tap "Start IMU & Barometer" via real touch hit-testing
        var startBtn = FindAncestorTag(host.Arena, FindNodeByText(host.Arena, host.RootNode, "Start IMU & Barometer"), ElementTag.Button);
        Assert.False(startBtn.IsNone);
        var startBox = host.Arena.GetBoxModel(startBtn).BorderBox;
        TapCenter(host, pointerId: 21, new LayoutRect(startBox.X, startBox.Y - scrollOffsetY, startBox.Width, startBox.Height), startMs: 100.0);
        _ = host.RenderFrame(forceRender: true);
        Assert.True(host.App.SensorsActive.Value);

        // 2. Flood 500 hardware sensor samples across 4 channels (simulating 120Hz multi-sensor burst)
        var headlessSensors = Assert.IsType<HeadlessMobileSensorService>(host.Session.Platform.Sensors);
        for (var i = 1; i <= 125; i++)
        {
            var t = 1000L + (i * 8L);
            _ = headlessSensors.PushGyroscope(0.1f * (i & 7), -0.2f, 0.4f, t);
            _ = headlessSensors.PushAccelerometer(0.2f, 0.3f, 9.81f, t);
            _ = headlessSensors.PushMagnetometer(22f, -8f, 41f, t);
            _ = headlessSensors.PushAttitudeQuaternion(0.05f, -0.04f, 0.1f, 0.99f, compassHeadingDegrees: (i * 3) % 360, timestampMillis: t);
        }

        _ = host.Session.RenderFrame(forceRender: false, deltaMs: 16.0);
        Assert.Contains("rad/s", host.App.GyroReadoutText.Value, StringComparison.Ordinal);

        // 3. Tap "Stop All Sensors" via real touch hit-testing -> must respond immediately on the first tap!
        scrollOffsetY = LayoutStyleTable.GetScrollState(host.Arena, scrollNode).ScrollOffsetY;
        var stopBtn = FindAncestorTag(host.Arena, FindNodeByText(host.Arena, host.RootNode, "Stop All Sensors"), ElementTag.Button);
        Assert.False(stopBtn.IsNone);
        var stopBox = host.Arena.GetBoxModel(stopBtn).BorderBox;
        TapCenter(host, pointerId: 22, new LayoutRect(stopBox.X, stopBox.Y - scrollOffsetY, stopBox.Width, stopBox.Height), startMs: 800.0);
        _ = host.RenderFrame(forceRender: true);

        Assert.False(host.App.SensorsActive.Value);
        Assert.Equal(MobileSensorMask.None, host.Session.Platform.Sensors.ActiveSensors);
    }

    private static void TapCenter(MobileShowcaseHost host, int pointerId, LayoutRect box, double startMs)
    {
        var cx = box.X + (box.Width * 0.5f);
        var cy = box.Y + (box.Height * 0.5f);
        host.DispatchTouch(new TouchPoint(pointerId, cx, cy, 1f, TouchPhase.Began), timestampMs: startMs);
        host.DispatchTouch(new TouchPoint(pointerId, cx, cy, 1f, TouchPhase.Ended), timestampMs: startMs + 24.0);
    }

    private static bool ContainsSubtreeText(NodeArena arena, NodeId node, string needle)
    {
        if (node.IsNone || !arena.IsAlive(node)) return false;
        var text = arena.GetText(node);
        if (!string.IsNullOrEmpty(text) && text.Contains(needle, StringComparison.Ordinal))
        {
            return true;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            if (ContainsSubtreeText(arena, child, needle)) return true;
            child = arena.GetTopology(child).NextSibling;
        }
        return false;
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId node, string exactText)
    {
        if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
        if (string.Equals(arena.GetText(node), exactText, StringComparison.Ordinal))
        {
            return node;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeByText(arena, child, exactText);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static NodeId FindNodeWithClass(NodeArena arena, NodeId node, string className)
    {
        if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
        if (CssAtomRegistry.TryGetId(className, out var atom) && arena.HasClassAtom(node, atom))
        {
            return node;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNodeWithClass(arena, child, className);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static NodeId FindVisibleNodeWithClass(NodeArena arena, NodeId node, string className)
    {
        if (node.IsNone || !arena.IsAlive(node)) return NodeId.None;
        if (LayoutStyleTable.GetStyle(arena, node).Display == LayoutDisplayMode.None)
        {
            return NodeId.None;
        }
        if (CssAtomRegistry.TryGetId(className, out var atom) && arena.HasClassAtom(node, atom))
        {
            return node;
        }

        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindVisibleNodeWithClass(arena, child, className);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static NodeId FindAncestorTag(NodeArena arena, NodeId node, ElementTag tag)
    {
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (arena.GetTag(cur) == tag) return cur;
            cur = arena.GetTopology(cur).Parent;
        }
        return NodeId.None;
    }

    private sealed class ManualIslandTimeProvider : TimeProvider
    {
        private long _ticks = 1_000_000L;

        public override long TimestampFrequency => 1_000L;

        public override long GetTimestamp() => _ticks;

        public void AdvanceMs(long ms) => _ticks += ms;
    }

    private sealed class FakeIosLiveActivityDriver(string appGroupPath) : IIosLiveActivityNativeDriver
    {
        public int UpsertCallCount { get; private set; }
        public int EndCallCount { get; private set; }
        public string? LastActivityId { get; private set; }
        public string LastJson { get; private set; } = string.Empty;

        public bool IsNativeBridgeAvailable => true;

        public string? ResolveAppGroupContainerPath(string? appGroupId)
            => !string.IsNullOrWhiteSpace(appGroupId) ? appGroupPath : null;

        public int UpsertNativeActivity(string activityType, string activityId, ReadOnlySpan<byte> utf8Json, string? deepLinkUri, string? appGroupId)
        {
            UpsertCallCount++;
            LastActivityId = activityId;
            LastJson = System.Text.Encoding.UTF8.GetString(utf8Json);
            return 1;
        }

        public int EndNativeActivity(string activityId, bool dismissImmediately)
        {
            EndCallCount++;
            return 1;
        }
    }
}

/// <summary>
/// Steady-state zero-allocation regression test verifying that 200 live camera frames streamed through
/// <see cref="VideoFrameBuffer"/> into <see cref="RenderFramePipeline"/> and <see cref="GpuRenderBackend"/>
/// allocate strictly <c>0</c> managed bytes and trigger <c>0</c> GC collections.
/// </summary>
[Collection(nameof(AllocationTestGroup))]
public sealed class Mob11VideoStreamZeroAllocTests
{
    [Fact]
    public void LiveCameraVideoFrameStream_200FramesThroughGpuBackend_AllocatesZeroBytes()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var backend = new GpuRenderBackend(RenderExecutionMode.SingleThreaded);
        backend.OnSurfaceChanged(400, 300, 1f);
        var layout = new FlexLayoutEngine(backend.TextMeasurer);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var videoNode = arena.CreateNode(ElementTag.Image, "CameraFeed");
        arena.AppendChild(root, videoNode);
        arena.ToggleClass(root, CssAtomRegistry.Intern("cam-root"), true);
        arena.ToggleClass(videoNode, CssAtomRegistry.Intern("cam-feed"), true);
        var styleBuilder = new WowUI.Style.StyleSheetBuilder(scopeId: 0);
        styleBuilder.Rule(".cam-root").Width(400f).Height(300f);
        styleBuilder.Rule(".cam-feed").Width(320f).Height(240f);
        WowUI.Style.StyleResolver.AddGlobalStyleSheet(arena, styleBuilder.Build());
        WowUI.Style.StyleResolver.ResolveTree(arena, root);

        var videoBuffer = new VideoFrameBuffer();
        const int frameW = 64;
        const int frameH = 48;

        void PushAndRenderOneFrame(int frameIdx)
        {
            var span = videoBuffer.AcquireWriteSpan(frameW, frameH);
            span[0] = (byte)(frameIdx & 0xFF);
            span[1] = (byte)((frameIdx >> 1) & 0xFF);
            span[2] = 180;
            span[3] = 255;
            _ = videoBuffer.CommitWrite();
            _ = videoBuffer.SyncToRegistry(pipeline.Images);
            arena.MarkDirty(videoNode, DirtyFlags.Paint);
            _ = pipeline.TickFrame(root, 400f, 300f, 1f);
        }

        // Prime all 3 ring-buffer slots and bind the stable ImageKey
        for (var i = 0; i < 6; i++)
        {
            var span = videoBuffer.AcquireWriteSpan(frameW, frameH);
            span.Fill(255);
            _ = videoBuffer.CommitWrite();
            _ = videoBuffer.SyncToRegistry(pipeline.Images);
            if (i == 0)
            {
                pipeline.SetNodeImage(videoNode, videoBuffer.Key, ImageFit.Cover);
            }
            arena.MarkDirty(videoNode, DirtyFlags.Paint);
            _ = pipeline.TickFrame(root, 400f, 300f, 1f);
        }

        for (var w = 0; w < 64; w++)
        {
            PushAndRenderOneFrame(w);
        }

        var snap = SteadyAllocationMeasure.Sample(() =>
        {
            for (var f = 0; f < 200; f++)
            {
                PushAndRenderOneFrame(f);
            }
        });

        Assert.Equal(0L, snap.Bytes);
        Assert.Equal(0, snap.Gen0);
        Assert.Equal(0, snap.Gen1);
        Assert.Equal(0, snap.Gen2);
    }
}
