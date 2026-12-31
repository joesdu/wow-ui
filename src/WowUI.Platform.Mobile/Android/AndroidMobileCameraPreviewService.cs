#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using AndroidRect = Android.Graphics.Rect;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileCameraPreviewService"/> backed by <c>Camera2</c> (<see cref="CameraDevice"/>,
/// <see cref="CameraCaptureSession"/>, and <see cref="ImageReader"/> <see cref="ImageFormatType.Yuv420888"/>),
/// converting sensor frames into upright premultiplied RGBA8888 inside <see cref="VideoFrameBuffer"/> with
/// pooled plane scratch buffers and coalesced UI-thread frame notifications.
/// </summary>
public sealed class AndroidMobileCameraPreviewService : IMobileCameraPreviewService
{
    private const string LogTag = "WowUI.CameraPreview";

    private readonly Context _context;
    private readonly CameraManager? _cameraManager;
    private readonly IMobilePermissionService? _permissions;
    private readonly Handler _mainHandler = new(Looper.MainLooper!);
    private readonly Action _deliverFrameOnMainAction;
    private readonly Lock _sessionLock = new();

    private HandlerThread? _cameraThread;
    private Handler? _cameraHandler;
    private ImageReader? _imageReader;
    private FrameAvailableListener? _frameListener;
    private CameraDevice? _cameraDevice;
    private CameraCaptureSession? _captureSession;
    private CaptureRequest.Builder? _previewBuilder;
    private AndroidRect? _activeSensorArraySize;

    private byte[] _yScratch = [];
    private byte[] _uScratch = [];
    private byte[] _vScratch = [];

    private MobileCameraPreviewOptions _options = new();
    private int _sensorOrientationDegrees = 90;
    private bool _hasFlashUnit;
    private int _mainDeliveryPending;
    private bool _wasRunningBeforeSuspend;
    private bool _disposed;

    /// <summary>Creates a live Android Camera2 viewfinder service bound to <paramref name="context"/>.</summary>
    public AndroidMobileCameraPreviewService(Context context, IMobilePermissionService? permissions = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _cameraManager = context.GetSystemService(Context.CameraService) as CameraManager;
        _permissions = permissions;
        _deliverFrameOnMainAction = DeliverCoalescedFrameOnMain;
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public bool IsRunning { get; private set; }

    /// <inheritdoc />
    public bool IsSuspended { get; private set; }

    /// <inheritdoc />
    public CameraLensFacing ActiveFacing { get; private set; } = CameraLensFacing.Back;

    /// <inheritdoc />
    public CameraTorchMode TorchMode { get; private set; } = CameraTorchMode.Off;

    /// <inheritdoc />
    public float ZoomRatio { get; private set; } = 1f;

    /// <inheritdoc />
    public float MaxZoomRatio { get; private set; } = 4f;

    /// <inheritdoc />
    public VideoFrameBuffer FrameBuffer { get; } = new();

    /// <inheritdoc />
    public long DeliveredFrameCount => FrameBuffer.FrameSequence;

    /// <inheritdoc />
    public MobileCameraFrameCallback? FrameTap { get; set; }

    /// <inheritdoc />
    public event Action? FrameArrived;

    /// <inheritdoc />
    public event Action<string>? PreviewError;

    /// <inheritdoc />
    public ValueTask<bool> StartAsync(
        MobileCameraPreviewOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        if (_cameraManager is null)
        {
            ReportError("Android CameraManager unavailable.");
            return ValueTask.FromResult(false);
        }

        var opts = options ?? _options;
        _options = opts;
        ActiveFacing = opts.Facing;
        TorchMode = opts.Facing == CameraLensFacing.Back ? opts.TorchMode : CameraTorchMode.Off;
        ZoomRatio = MathF.Max(1f, opts.ZoomRatio);

        if (_permissions is not null)
        {
            var status = _permissions.CheckStatus(MobilePermissionKind.Camera);
            if (status == MobilePermissionStatus.NotRequested)
            {
                var permTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _permissions.RequestPermission(MobilePermissionKind.Camera, (_, granted) =>
                {
                    if (_disposed || granted is not (MobilePermissionStatus.Granted or MobilePermissionStatus.Limited))
                    {
                        ReportError($"Camera permission {granted}");
                        permTcs.TrySetResult(false);
                        return;
                    }

                    OpenCameraPipelineAsync(opts, permTcs);
                });
                return new ValueTask<bool>(permTcs.Task);
            }

            if (status is not (MobilePermissionStatus.Granted or MobilePermissionStatus.Limited))
            {
                ReportError($"Camera permission {status}");
                return ValueTask.FromResult(false);
            }
        }

        var openTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        OpenCameraPipelineAsync(opts, openTcs);
        return new ValueTask<bool>(openTcs.Task);
    }

    /// <inheritdoc />
    public void Stop()
    {
        _wasRunningBeforeSuspend = false;
        CloseCameraPipeline();
    }

    /// <inheritdoc />
    public async ValueTask<bool> SwitchLensAsync(CancellationToken cancellationToken = default)
    {
        var nextFacing = ActiveFacing == CameraLensFacing.Back ? CameraLensFacing.Front : CameraLensFacing.Back;
        var nextTorch = nextFacing == CameraLensFacing.Back ? TorchMode : CameraTorchMode.Off;
        var nextOpts = _options with
        {
            Facing = nextFacing,
            TorchMode = nextTorch,
            ZoomRatio = 1f
        };

        ActiveFacing = nextFacing;
        TorchMode = nextTorch;
        ZoomRatio = 1f;
        _options = nextOpts;

        if (!IsRunning)
        {
            return true;
        }

        CloseCameraPipeline();
        return await StartAsync(nextOpts, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool SetTorchMode(CameraTorchMode mode)
    {
        if (ActiveFacing == CameraLensFacing.Front && mode == CameraTorchMode.On)
        {
            return false;
        }

        TorchMode = mode;
        _options = _options with { TorchMode = mode };
        return ApplyRepeatingRequestParameters();
    }

    /// <inheritdoc />
    public bool SetZoomRatio(float zoomRatio)
    {
        if (!float.IsFinite(zoomRatio))
        {
            return false;
        }

        ZoomRatio = Math.Clamp(zoomRatio, 1f, MathF.Max(1f, MaxZoomRatio));
        _options = _options with { ZoomRatio = ZoomRatio };
        return ApplyRepeatingRequestParameters();
    }

    /// <inheritdoc />
    public DecodedImage? CaptureDecodedSnapshot() => FrameBuffer.CloneLatestSnapshot();

    /// <inheritdoc />
    public MobileCameraCaptureResult CaptureSnapshot(string? savePngPath = null)
    {
        var snapshot = FrameBuffer.CloneLatestSnapshot();
        if (snapshot is null)
        {
            return new MobileCameraCaptureResult(false, null, 0, 0, "No camera preview frame captured yet.");
        }

        try
        {
            var outputPath = savePngPath;
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                var cacheDir = _context.CacheDir?.AbsolutePath ?? global::System.IO.Path.GetTempPath();
                outputPath = global::System.IO.Path.Combine(
                    cacheDir,
                    string.Create(CultureInfo.InvariantCulture, $"wowui_live_snap_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.png"));
            }

            PngImageEncoder.SaveToFile(snapshot, outputPath);
            return new MobileCameraCaptureResult(
                true,
                outputPath,
                snapshot.Width,
                snapshot.Height,
                string.Create(CultureInfo.InvariantCulture, $"Captured {snapshot.Width}x{snapshot.Height} live frame"));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new MobileCameraCaptureResult(false, null, 0, 0, $"Snapshot save failed: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public void SetLifecycleSuspended(bool suspended)
    {
        if (_disposed || IsSuspended == suspended)
        {
            return;
        }

        IsSuspended = suspended;
        if (suspended)
        {
            _wasRunningBeforeSuspend = IsRunning;
            CloseCameraPipeline();
        }
        else if (_wasRunningBeforeSuspend)
        {
            _wasRunningBeforeSuspend = false;
            _ = StartAsync(_options).AsTask();
        }
    }

    private void OpenCameraPipelineAsync(MobileCameraPreviewOptions opts, TaskCompletionSource<bool> tcs)
    {
        if (_disposed || IsSuspended || _cameraManager is null)
        {
            tcs.TrySetResult(false);
            return;
        }

        CloseCameraPipeline();

        try
        {
            var cameraId = SelectCameraId(_cameraManager, opts.Facing, out var chars);
            if (cameraId is null || chars is null)
            {
                ReportError($"No {opts.Facing} camera hardware found.");
                tcs.TrySetResult(false);
                return;
            }

            _sensorOrientationDegrees = chars.Get(CameraCharacteristics.SensorOrientation) is Java.Lang.Integer orientInt
                ? orientInt.IntValue()
                : (opts.Facing == CameraLensFacing.Front ? 270 : 90);

            _hasFlashUnit = chars.Get(CameraCharacteristics.FlashInfoAvailable) is Java.Lang.Boolean flashBool
                && flashBool.BooleanValue();

            _activeSensorArraySize = chars.Get(CameraCharacteristics.SensorInfoActiveArraySize) as AndroidRect;
            MaxZoomRatio = ResolveMaxZoom(chars);
            ZoomRatio = Math.Clamp(opts.ZoomRatio, 1f, MaxZoomRatio);

            var (captureW, captureH) = SelectOptimalPreviewSize(chars, opts.PreferredWidth, opts.PreferredHeight);

            lock (_sessionLock)
            {
                _cameraThread = new HandlerThread("WowUICamera2");
                _cameraThread.Start();
                _cameraHandler = new Handler(_cameraThread.Looper!);

                _imageReader = ImageReader.NewInstance(captureW, captureH, ImageFormatType.Yuv420888, maxImages: 3);
                _frameListener = new FrameAvailableListener(this);
                _imageReader.SetOnImageAvailableListener(_frameListener, _cameraHandler);

                _cameraManager.OpenCamera(
                    cameraId,
                    new DeviceStateCallback(this, _imageReader.Surface!, tcs),
                    _cameraHandler);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"OpenCamera failed: {ex.Message}");
            CloseCameraPipeline();
            ReportError($"Camera open failed: {ex.Message}");
            tcs.TrySetResult(false);
        }
    }

    private void OnCameraOpened(CameraDevice device, Surface targetSurface, TaskCompletionSource<bool> openTcs)
    {
        if (_disposed || IsSuspended)
        {
            device.Close();
            openTcs.TrySetResult(false);
            return;
        }

        try
        {
            lock (_sessionLock)
            {
                _cameraDevice = device;
                var builder = device.CreateCaptureRequest(CameraTemplate.Preview);
                builder.AddTarget(targetSurface);
                if (CaptureRequest.ControlAfMode is { } afKey)
                {
                    builder.Set(afKey, (int)ControlAFMode.ContinuousPicture);
                }
                _previewBuilder = builder;
                ConfigureTorchAndZoomOnBuilder(builder);

                IList<Surface> outputs = [targetSurface];
                device.CreateCaptureSession(
                    outputs,
                    new SessionStateCallback(this, openTcs),
                    _cameraHandler);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CloseCameraPipeline();
            ReportError($"Capture session setup error: {ex.Message}");
            openTcs.TrySetResult(false);
        }
    }

    private void OnSessionConfigured(CameraCaptureSession session, TaskCompletionSource<bool> openTcs)
    {
        if (_disposed || IsSuspended)
        {
            session.Close();
            openTcs.TrySetResult(false);
            return;
        }

        try
        {
            lock (_sessionLock)
            {
                if (_previewBuilder is null)
                {
                    openTcs.TrySetResult(false);
                    return;
                }

                _captureSession = session;
                ConfigureTorchAndZoomOnBuilder(_previewBuilder);
                _ = session.SetRepeatingRequest(_previewBuilder.Build(), listener: null, _cameraHandler);
                IsRunning = true;
            }

            openTcs.TrySetResult(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CloseCameraPipeline();
            ReportError($"Start repeating preview failed: {ex.Message}");
            openTcs.TrySetResult(false);
        }
    }

    private bool ApplyRepeatingRequestParameters()
    {
        lock (_sessionLock)
        {
            if (_disposed || !IsRunning || _captureSession is null || _previewBuilder is null)
            {
                return false;
            }

            try
            {
                ConfigureTorchAndZoomOnBuilder(_previewBuilder);
                _ = _captureSession.SetRepeatingRequest(_previewBuilder.Build(), listener: null, _cameraHandler);
                return true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn(LogTag, $"ApplyRepeatingRequestParameters failed: {ex.Message}");
                return false;
            }
        }
    }

    private void ConfigureTorchAndZoomOnBuilder(CaptureRequest.Builder builder)
    {
        if (_hasFlashUnit && ActiveFacing == CameraLensFacing.Back && CaptureRequest.FlashMode is { } flashKey)
        {
            builder.Set(
                flashKey,
                (int)(TorchMode == CameraTorchMode.On ? FlashMode.Torch : FlashMode.Off));
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30) && CaptureRequest.ControlZoomRatio is { } zoomKey)
        {
            builder.Set(zoomKey, new Java.Lang.Float(ZoomRatio));
        }
        else if (_activeSensorArraySize is { } rect && ZoomRatio > 1.001f && CaptureRequest.ScalerCropRegion is { } cropKey)
        {
            var cropW = Math.Max(16, (int)(rect.Width() / ZoomRatio));
            var cropH = Math.Max(16, (int)(rect.Height() / ZoomRatio));
            var left = rect.CenterX() - (cropW / 2);
            var top = rect.CenterY() - (cropH / 2);
            builder.Set(cropKey, new AndroidRect(left, top, left + cropW, top + cropH));
        }
    }

    private void OnImageAvailable(ImageReader reader)
    {
        if (_disposed || IsSuspended)
        {
            return;
        }

        Image? image = null;
        try
        {
            image = reader.AcquireLatestImage();
            if (image is null)
            {
                return;
            }

            var planes = image.GetPlanes();
            if (planes is null || planes.Length < 3)
            {
                return;
            }

            var w = image.Width;
            var h = image.Height;
            var yLen = CopyPlaneToScratch(planes[0], ref _yScratch, out var yRowStride, out _);
            var uLen = CopyPlaneToScratch(planes[1], ref _uScratch, out var uRowStride, out var uvPixelStride);
            var vLen = CopyPlaneToScratch(planes[2], ref _vScratch, out var vRowStride, out _);

            var mirror = ActiveFacing == CameraLensFacing.Front && _options.MirrorFrontCamera;
            var seq = FrameBuffer.PublishYuv420(
                w,
                h,
                _yScratch.AsSpan(0, yLen),
                yRowStride,
                _uScratch.AsSpan(0, uLen),
                uRowStride,
                Math.Max(1, uvPixelStride),
                _vScratch.AsSpan(0, vLen),
                vRowStride,
                _sensorOrientationDegrees,
                mirror);

            if (FrameTap is { } tap)
            {
                var tsMs = image.Timestamp > 0L ? image.Timestamp / 1_000_000L : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var facing = ActiveFacing;
                _ = FrameBuffer.TryInspectLatestFrame((tap, seq, tsMs, facing), static (st, fw, fh, span) =>
                {
                    st.tap(new MobileCameraFrameView(fw, fh, st.seq, st.tsMs, st.facing, span));
                });
            }

            if (Interlocked.CompareExchange(ref _mainDeliveryPending, 1, 0) == 0)
            {
                _ = _mainHandler.Post(_deliverFrameOnMainAction);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"Frame decode warning: {ex.Message}");
        }
        finally
        {
            image?.Close();
        }
    }

    private static int CopyPlaneToScratch(Image.Plane plane, ref byte[] scratch, out int rowStride, out int pixelStride)
    {
        rowStride = plane.RowStride;
        pixelStride = plane.PixelStride;
        var buf = plane.Buffer;
        if (buf is null)
        {
            return 0;
        }

        var remaining = buf.Remaining();
        if (remaining <= 0)
        {
            return 0;
        }

        if (scratch.Length < remaining)
        {
            scratch = new byte[remaining];
        }

        buf.Get(scratch, 0, remaining);
        buf.Rewind();
        return remaining;
    }

    private void DeliverCoalescedFrameOnMain()
    {
        Interlocked.Exchange(ref _mainDeliveryPending, 0);
        if (!_disposed && IsRunning && !IsSuspended)
        {
            FrameArrived?.Invoke();
        }
    }

    private void CloseCameraPipeline()
    {
        IsRunning = false;
        Interlocked.Exchange(ref _mainDeliveryPending, 0);

        lock (_sessionLock)
        {
            try
            {
                _captureSession?.Close();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
            _captureSession?.Dispose();
            _captureSession = null;

            _previewBuilder?.Dispose();
            _previewBuilder = null;

            try
            {
                _cameraDevice?.Close();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
            _cameraDevice?.Dispose();
            _cameraDevice = null;

            try
            {
                _imageReader?.SetOnImageAvailableListener(null, null);
                _imageReader?.Close();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
            _imageReader?.Dispose();
            _imageReader = null;
            _frameListener?.Dispose();
            _frameListener = null;

            if (_cameraThread is not null)
            {
                try
                {
                    _ = _cameraThread.QuitSafely();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                }
                _cameraThread.Dispose();
                _cameraThread = null;
            }
            _cameraHandler?.Dispose();
            _cameraHandler = null;
        }
    }

    private void ReportError(string message)
    {
        if (Looper.MyLooper() == Looper.MainLooper)
        {
            PreviewError?.Invoke(message);
        }
        else
        {
            _ = _mainHandler.Post(() => PreviewError?.Invoke(message));
        }
    }

    private static string? SelectCameraId(CameraManager cm, CameraLensFacing desiredFacing, out CameraCharacteristics? characteristics)
    {
        characteristics = null;
        var ids = cm.GetCameraIdList();
        if (ids is null || ids.Length == 0)
        {
            return null;
        }

        var targetNative = desiredFacing == CameraLensFacing.Front ? LensFacing.Front : LensFacing.Back;
        string? fallbackId = null;
        CameraCharacteristics? fallbackChars = null;

        foreach (var id in ids)
        {
            var c = cm.GetCameraCharacteristics(id);
            fallbackId ??= id;
            fallbackChars ??= c;

            if (c.Get(CameraCharacteristics.LensFacing) is Java.Lang.Integer facingInt
                && (LensFacing)facingInt.IntValue() == targetNative)
            {
                characteristics = c;
                return id;
            }
        }

        characteristics = fallbackChars;
        return fallbackId;
    }

    private static (int Width, int Height) SelectOptimalPreviewSize(CameraCharacteristics chars, int prefW, int prefH)
    {
        var targetW = Math.Max(160, prefW);
        var targetH = Math.Max(120, prefH);

        if (chars.Get(CameraCharacteristics.ScalerStreamConfigurationMap) is not StreamConfigurationMap map)
        {
            return (640, 480);
        }

        var sizes = map.GetOutputSizes((int)ImageFormatType.Yuv420888);
        if (sizes is null || sizes.Length == 0)
        {
            return (640, 480);
        }

        var best = sizes[0];
        var bestScore = int.MaxValue;
        var targetPixels = targetW * targetH;
        for (var i = 0; i < sizes.Length; i++)
        {
            var s = sizes[i];
            if (s.Width > 1920 || s.Height > 1920)
            {
                continue;
            }

            var diff = Math.Abs((s.Width * s.Height) - targetPixels);
            if (diff < bestScore)
            {
                bestScore = diff;
                best = s;
            }
        }

        return (best.Width, best.Height);
    }

    private static float ResolveMaxZoom(CameraCharacteristics chars)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30)
            && chars.Get(CameraCharacteristics.ControlZoomRatioRange) is global::Android.Util.Range range
            && range.Upper is Java.Lang.Float upperFloat)
        {
            return Math.Clamp(upperFloat.FloatValue(), 1f, 16f);
        }

        if (chars.Get(CameraCharacteristics.ScalerAvailableMaxDigitalZoom) is Java.Lang.Float maxZoom)
        {
            return Math.Clamp(maxZoom.FloatValue(), 1f, 16f);
        }

        return 4f;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseCameraPipeline();
        _mainHandler.Dispose();
    }

    private sealed class DeviceStateCallback(
        AndroidMobileCameraPreviewService owner,
        Surface targetSurface,
        TaskCompletionSource<bool> openTcs) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera)
            => owner.OnCameraOpened(camera, targetSurface, openTcs);

        public override void OnDisconnected(CameraDevice camera)
        {
            camera.Close();
            owner.CloseCameraPipeline();
            openTcs.TrySetResult(false);
        }

        public override void OnError(CameraDevice camera, [GeneratedEnum] CameraError error)
        {
            camera.Close();
            owner.CloseCameraPipeline();
            owner.ReportError($"CameraDevice error: {error}");
            openTcs.TrySetResult(false);
        }
    }

    private sealed class SessionStateCallback(
        AndroidMobileCameraPreviewService owner,
        TaskCompletionSource<bool> openTcs) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session)
            => owner.OnSessionConfigured(session, openTcs);

        public override void OnConfigureFailed(CameraCaptureSession session)
        {
            session.Close();
            owner.CloseCameraPipeline();
            owner.ReportError("CameraCaptureSession configuration failed.");
            openTcs.TrySetResult(false);
        }
    }

    private sealed class FrameAvailableListener(AndroidMobileCameraPreviewService owner)
        : global::Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader)
        {
            if (reader is not null)
            {
                owner.OnImageAvailable(reader);
            }
        }
    }
}
#pragma warning restore CA1422
#endif
