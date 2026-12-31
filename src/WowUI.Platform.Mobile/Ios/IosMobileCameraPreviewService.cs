#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using System.Globalization;
using System.Runtime.InteropServices;
using AVFoundation;
using CoreFoundation;
using CoreMedia;
using CoreVideo;
using Foundation;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileCameraPreviewService"/> backed by <see cref="AVCaptureSession"/> and
/// <see cref="AVCaptureVideoDataOutput"/> (<see cref="CVPixelFormatType.CV32BGRA"/>), reading locked
/// <see cref="CVPixelBuffer"/> memory directly into <see cref="VideoFrameBuffer"/> with zero per-frame managed heap allocations.
/// </summary>
public sealed unsafe class IosMobileCameraPreviewService : IMobileCameraPreviewService
{
    private readonly IMobilePermissionService? _permissions;
    private readonly DispatchQueue _captureQueue = new("dev.wowui.camera.capture");
    private readonly Action _deliverFrameOnMainAction;
    private readonly Lock _sessionLock = new();

    private AVCaptureSession? _session;
    private AVCaptureDevice? _activeDevice;
    private AVCaptureDeviceInput? _activeInput;
    private AVCaptureVideoDataOutput? _videoOutput;
    private SampleBufferDelegate? _sampleDelegate;
    private MobileCameraPreviewOptions _options = new();
    private int _mainDeliveryPending;
    private bool _wasRunningBeforeSuspend;
    private bool _disposed;

    /// <summary>Creates a live iOS AVCaptureSession viewfinder service.</summary>
    public IosMobileCameraPreviewService(IMobilePermissionService? permissions = null)
    {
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
    public float MaxZoomRatio { get; private set; } = 6f;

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

                    _captureQueue.DispatchAsync(() => permTcs.TrySetResult(StartSessionOnQueue(opts)));
                });
                return new ValueTask<bool>(permTcs.Task);
            }

            if (status is not (MobilePermissionStatus.Granted or MobilePermissionStatus.Limited))
            {
                ReportError($"Camera permission {status}");
                return ValueTask.FromResult(false);
            }
        }

        var startTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _captureQueue.DispatchAsync(() => startTcs.TrySetResult(StartSessionOnQueue(opts)));
        return new ValueTask<bool>(startTcs.Task);
    }

    /// <inheritdoc />
    public void Stop()
    {
        _wasRunningBeforeSuspend = false;
        StopSessionInternal();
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

        StopSessionInternal();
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
        return ApplyDeviceTorchAndZoom();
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
        return ApplyDeviceTorchAndZoom();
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
                outputPath = Path.Combine(
                    Path.GetTempPath(),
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
            StopSessionInternal();
        }
        else if (_wasRunningBeforeSuspend)
        {
            _wasRunningBeforeSuspend = false;
            _ = StartAsync(_options).AsTask();
        }
    }

    private bool StartSessionOnQueue(MobileCameraPreviewOptions opts)
    {
        if (_disposed || IsSuspended)
        {
            return false;
        }

        StopSessionInternal();

        try
        {
            var targetPos = opts.Facing == CameraLensFacing.Front
                ? AVCaptureDevicePosition.Front
                : AVCaptureDevicePosition.Back;

            var device = AVCaptureDevice.GetDefaultDevice(
                AVCaptureDeviceType.BuiltInWideAngleCamera,
                AVMediaTypes.Video,
                targetPos) ?? AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video);

            if (device is null)
            {
                ReportError($"No iOS {opts.Facing} camera hardware available.");
                return false;
            }

            var input = AVCaptureDeviceInput.FromDevice(device, out var inputErr);
            if (input is null)
            {
                ReportError(inputErr?.LocalizedDescription ?? "Failed creating AVCaptureDeviceInput.");
                return false;
            }

            var session = new AVCaptureSession();
            session.BeginConfiguration();

            var preset = (opts.PreferredWidth * opts.PreferredHeight) > (640 * 480)
                ? AVCaptureSession.Preset1280x720
                : AVCaptureSession.Preset640x480;
            if (session.CanSetSessionPreset(preset))
            {
                session.SessionPreset = preset;
            }

            if (session.CanAddInput(input))
            {
                session.AddInput(input);
            }

            var output = new AVCaptureVideoDataOutput
            {
                AlwaysDiscardsLateVideoFrames = true,
                WeakVideoSettings = new NSDictionary(
                    CVPixelBuffer.PixelFormatTypeKey,
                    NSNumber.FromInt32((int)CVPixelFormatType.CV32BGRA))
            };

            var sampleDel = new SampleBufferDelegate(this);
            output.SetSampleBufferDelegate(sampleDel, _captureQueue);
            if (session.CanAddOutput(output))
            {
                session.AddOutput(output);
            }

            var connection = output.ConnectionFromMediaType(AVMediaTypes.Video.GetConstant()!);
            if (connection is not null && connection.SupportsVideoOrientation)
            {
                connection.VideoOrientation = AVCaptureVideoOrientation.Portrait;
            }

            session.CommitConfiguration();

            lock (_sessionLock)
            {
                _session = session;
                _activeDevice = device;
                _activeInput = input;
                _videoOutput = output;
                _sampleDelegate = sampleDel;
                MaxZoomRatio = Math.Clamp((float)device.MaxAvailableVideoZoomFactor, 1f, 16f);
                ZoomRatio = Math.Clamp(opts.ZoomRatio, 1f, MaxZoomRatio);
            }

            _ = ApplyDeviceTorchAndZoom();
            session.StartRunning();
            IsRunning = true;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StopSessionInternal();
            ReportError($"iOS camera session failed: {ex.Message}");
            return false;
        }
    }

    private bool ApplyDeviceTorchAndZoom()
    {
        lock (_sessionLock)
        {
            if (_activeDevice is not { } dev)
            {
                return false;
            }

            try
            {
                if (!dev.LockForConfiguration(out _))
                {
                    return false;
                }

                try
                {
                    if (dev.HasTorch && ActiveFacing == CameraLensFacing.Back)
                    {
                        var desiredTorch = TorchMode == CameraTorchMode.On
                            ? AVCaptureTorchMode.On
                            : AVCaptureTorchMode.Off;
                        if (dev.IsTorchModeSupported(desiredTorch))
                        {
                            dev.TorchMode = desiredTorch;
                        }
                    }

                    var clampedZoom = (NFloat)Math.Clamp((double)ZoomRatio, 1.0, (double)dev.MaxAvailableVideoZoomFactor);
                    dev.VideoZoomFactor = clampedZoom;
                }
                finally
                {
                    dev.UnlockForConfiguration();
                }

                return true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return false;
            }
        }
    }

    private void ProcessSampleBuffer(CMSampleBuffer sampleBuffer)
    {
        if (_disposed || IsSuspended)
        {
            return;
        }

        using var imageBuffer = sampleBuffer.GetImageBuffer();
        if (imageBuffer is not CVPixelBuffer pixelBuffer)
        {
            return;
        }

        if (pixelBuffer.Lock(CVPixelBufferLock.ReadOnly) != CVReturn.Success)
        {
            return;
        }

        try
        {
            var basePtr = pixelBuffer.BaseAddress;
            var w = (int)pixelBuffer.Width;
            var h = (int)pixelBuffer.Height;
            var stride = (int)pixelBuffer.BytesPerRow;
            if (basePtr == 0 || w <= 0 || h <= 0 || stride < w * 4)
            {
                return;
            }

            var totalBytes = checked(h * stride);
            var bgraSpan = new ReadOnlySpan<byte>((void*)basePtr, totalBytes);
            var mirror = ActiveFacing == CameraLensFacing.Front && _options.MirrorFrontCamera;
            var seq = FrameBuffer.PublishBgra8888(w, h, bgraSpan, stride, mirrorHorizontal: mirror, isSourcePremultiplied: true);

            if (FrameTap is { } tap)
            {
                var tsMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var facing = ActiveFacing;
                _ = FrameBuffer.TryInspectLatestFrame((tap, seq, tsMs, facing), static (st, fw, fh, span) =>
                {
                    st.tap(new MobileCameraFrameView(fw, fh, st.seq, st.tsMs, st.facing, span));
                });
            }

            if (Interlocked.CompareExchange(ref _mainDeliveryPending, 1, 0) == 0)
            {
                NSRunLoop.Main.BeginInvokeOnMainThread(_deliverFrameOnMainAction);
            }
        }
        finally
        {
            _ = pixelBuffer.Unlock(CVPixelBufferLock.ReadOnly);
        }
    }

    private void DeliverCoalescedFrameOnMain()
    {
        Interlocked.Exchange(ref _mainDeliveryPending, 0);
        if (!_disposed && IsRunning && !IsSuspended)
        {
            FrameArrived?.Invoke();
        }
    }

    private void StopSessionInternal()
    {
        IsRunning = false;
        Interlocked.Exchange(ref _mainDeliveryPending, 0);

        lock (_sessionLock)
        {
            if (_session is not null)
            {
                try
                {
                    if (_session.Running)
                    {
                        _session.StopRunning();
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                }

                if (_activeInput is not null)
                {
                    _session.RemoveInput(_activeInput);
                    _activeInput.Dispose();
                    _activeInput = null;
                }

                if (_videoOutput is not null)
                {
                    _videoOutput.SetSampleBufferDelegate(null, null);
                    _session.RemoveOutput(_videoOutput);
                    _videoOutput.Dispose();
                    _videoOutput = null;
                }

                _session.Dispose();
                _session = null;
            }

            _sampleDelegate?.Dispose();
            _sampleDelegate = null;
            _activeDevice = null;
        }
    }

    private void ReportError(string message)
    {
        if (NSThread.IsMain)
        {
            PreviewError?.Invoke(message);
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(() => PreviewError?.Invoke(message));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopSessionInternal();
        _captureQueue.Dispose();
    }

    private sealed class SampleBufferDelegate(IosMobileCameraPreviewService owner)
        : AVCaptureVideoDataOutputSampleBufferDelegate
    {
        public override void DidOutputSampleBuffer(
            AVCaptureOutput captureOutput,
            CMSampleBuffer sampleBuffer,
            AVCaptureConnection connection)
        {
            owner.ProcessSampleBuffer(sampleBuffer);
        }
    }
}
#pragma warning restore CA1422
#endif
