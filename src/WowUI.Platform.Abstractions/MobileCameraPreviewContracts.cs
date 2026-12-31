using System.Globalization;
using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Abstractions;

/// <summary>Physical camera lens direction for live viewfinder streaming.</summary>
public enum CameraLensFacing : byte
{
    /// <summary>Environment-facing rear camera lens.</summary>
    Back = 0,

    /// <summary>User-facing front selfie camera lens.</summary>
    Front = 1
}

/// <summary>Continuous camera illumination / torch mode during live preview.</summary>
public enum CameraTorchMode : byte
{
    /// <summary>Torch illumination disabled.</summary>
    Off = 0,

    /// <summary>Continuous LED torch illumination enabled (rear lens with flash hardware).</summary>
    On = 1
}

/// <summary>Configuration parameters for starting a live in-app camera preview stream.</summary>
public sealed record MobileCameraPreviewOptions
{
    /// <summary>Initial camera lens direction (defaults to <see cref="CameraLensFacing.Back"/>).</summary>
    public CameraLensFacing Facing { get; init; } = CameraLensFacing.Back;

    /// <summary>Preferred capture frame width in pixels (defaults to <c>640</c>).</summary>
    public int PreferredWidth { get; init; } = 640;

    /// <summary>Preferred capture frame height in pixels (defaults to <c>480</c>).</summary>
    public int PreferredHeight { get; init; } = 480;

    /// <summary>Target preview frame rate in frames per second (defaults to <c>30</c>).</summary>
    public int TargetFps { get; init; } = 30;

    /// <summary>When <see langword="true"/> (default), horizontally mirrors frames from <see cref="CameraLensFacing.Front"/>.</summary>
    public bool MirrorFrontCamera { get; init; } = true;

    /// <summary>Initial torch illumination state.</summary>
    public CameraTorchMode TorchMode { get; init; } = CameraTorchMode.Off;

    /// <summary>Initial digital/optical zoom ratio (<c>&gt;= 1.0</c>).</summary>
    public float ZoomRatio { get; init; } = 1f;
}

/// <summary>
/// Zero-allocation read-only view over a newly decoded camera preview frame, suitable for barcode/QR scanning
/// or real-time computer vision inspection without copying pixel arrays.
/// </summary>
public readonly ref struct MobileCameraFrameView(
    int width,
    int height,
    long frameSequence,
    long timestampMillis,
    CameraLensFacing facing,
    ReadOnlySpan<byte> premultipliedRgba8888)
{
    /// <summary>Upright frame width in pixels.</summary>
    public int Width { get; } = width;

    /// <summary>Upright frame height in pixels.</summary>
    public int Height { get; } = height;

    /// <summary>1-based monotonic sequence number of this frame.</summary>
    public long FrameSequence { get; } = frameSequence;

    /// <summary>Capture timestamp in milliseconds.</summary>
    public long TimestampMillis { get; } = timestampMillis;

    /// <summary>Lens that produced this frame.</summary>
    public CameraLensFacing Facing { get; } = facing;

    /// <summary>Tightly packed premultiplied RGBA8888 pixels (<c>Width * Height * 4</c> bytes).</summary>
    public ReadOnlySpan<byte> PremultipliedRgba8888 { get; } = premultipliedRgba8888;
}

/// <summary>Callback invoked synchronously with a zero-copy <see cref="MobileCameraFrameView"/> as each preview frame arrives.</summary>
public delegate void MobileCameraFrameCallback(MobileCameraFrameView frame);

/// <summary>
/// Cross-platform live in-app camera viewfinder streaming service backed by Android <c>Camera2</c> (<c>ImageReader</c> <c>YUV_420_888</c>)
/// and iOS <c>AVCaptureSession</c> (<c>AVCaptureVideoDataOutput</c> <c>32BGRA</c>), feeding a zero-allocation <see cref="VideoFrameBuffer"/>
/// for compositing directly inside WowUI's GPU layer tree (first phase: live preview, lens/torch/zoom control, frame tap, and still snapshot; no video file encoding).
/// </summary>
public interface IMobileCameraPreviewService : IDisposable
{
    /// <summary>True when backed by live OS camera capture hardware rather than headless simulation.</summary>
    bool IsNativeRuntime { get; }

    /// <summary>True while the camera preview session is actively running.</summary>
    bool IsRunning { get; }

    /// <summary>True while the active preview session is temporarily paused due to app backgrounding.</summary>
    bool IsSuspended { get; }

    /// <summary>Currently active camera lens direction.</summary>
    CameraLensFacing ActiveFacing { get; }

    /// <summary>Current LED torch mode.</summary>
    CameraTorchMode TorchMode { get; }

    /// <summary>Current zoom multiplier (<c>1.0 .. MaxZoomRatio</c>).</summary>
    float ZoomRatio { get; }

    /// <summary>Maximum supported zoom multiplier for the active lens.</summary>
    float MaxZoomRatio { get; }

    /// <summary>Triple-buffered GPU texture stream receiving live upright RGBA8888 camera frames.</summary>
    VideoFrameBuffer FrameBuffer { get; }

    /// <summary>Total frames delivered into <see cref="FrameBuffer"/> since creation.</summary>
    long DeliveredFrameCount { get; }

    /// <summary>Optional zero-copy frame inspection tap (invoked on the capture/producer thread before UI notification).</summary>
    MobileCameraFrameCallback? FrameTap { get; set; }

    /// <summary>Raised on the UI thread (coalesced) whenever a new frame has been committed into <see cref="FrameBuffer"/>.</summary>
    event Action? FrameArrived;

    /// <summary>Raised on the UI thread when camera permission is denied or hardware streaming fails.</summary>
    event Action<string>? PreviewError;

    /// <summary>Requests camera authorization if needed and starts live frame streaming into <see cref="FrameBuffer"/>.</summary>
    ValueTask<bool> StartAsync(
        MobileCameraPreviewOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>Stops live camera streaming and releases the hardware camera device lock.</summary>
    void Stop();

    /// <summary>Switches between <see cref="CameraLensFacing.Back"/> and <see cref="CameraLensFacing.Front"/> while running (or updates preferred facing).</summary>
    ValueTask<bool> SwitchLensAsync(CancellationToken cancellationToken = default);

    /// <summary>Enables or disables continuous LED torch illumination.</summary>
    bool SetTorchMode(CameraTorchMode mode);

    /// <summary>Updates the active zoom multiplier clamped to <c>[1.0, MaxZoomRatio]</c>.</summary>
    bool SetZoomRatio(float zoomRatio);

    /// <summary>Clones the most recent live preview frame as an independent, immutable <see cref="DecodedImage"/> without stopping the stream.</summary>
    DecodedImage? CaptureDecodedSnapshot();

    /// <summary>Captures the most recent live preview frame and optionally encodes it as a PNG file at <paramref name="savePngPath"/>.</summary>
    MobileCameraCaptureResult CaptureSnapshot(string? savePngPath = null);

    /// <summary>Suspends hardware streaming when the app enters background and resumes automatically when foregrounded.</summary>
    void SetLifecycleSuspended(bool suspended);
}

/// <summary>
/// Deterministic headless <see cref="IMobileCameraPreviewService"/> generating animated zero-allocation procedural viewfinder frames
/// for unit tests, CI visual checks, and desktop previews without camera hardware.
/// </summary>
public sealed class HeadlessMobileCameraPreviewService(
    IMobilePermissionService? permissions = null,
    TimeProvider? timeProvider = null) : IMobileCameraPreviewService
{
    private readonly IMobilePermissionService? _permissions = permissions;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private MobileCameraPreviewOptions _options = new();
    private int _simWidth = 320;
    private int _simHeight = 240;
    private bool _wasRunningBeforeSuspend;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsNativeRuntime => false;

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
    public float MaxZoomRatio => 6f;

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
        ZoomRatio = Math.Clamp(opts.ZoomRatio, 1f, MaxZoomRatio);
        _simWidth = Math.Clamp(opts.PreferredWidth, 32, 1280);
        _simHeight = Math.Clamp(opts.PreferredHeight, 32, 1280);

        if (_permissions is not null)
        {
            var status = _permissions.CheckStatus(MobilePermissionKind.Camera);
            if (status == MobilePermissionStatus.NotRequested)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _permissions.RequestPermission(MobilePermissionKind.Camera, (_, granted) =>
                {
                    if (!_disposed && granted is MobilePermissionStatus.Granted or MobilePermissionStatus.Limited)
                    {
                        IsRunning = true;
                        if (!IsSuspended)
                        {
                            StepSyntheticFrame();
                        }
                        tcs.TrySetResult(true);
                    }
                    else
                    {
                        PreviewError?.Invoke($"Camera permission {granted}");
                        tcs.TrySetResult(false);
                    }
                });
                return new ValueTask<bool>(tcs.Task);
            }

            if (status is not (MobilePermissionStatus.Granted or MobilePermissionStatus.Limited))
            {
                PreviewError?.Invoke($"Camera permission {status}");
                return ValueTask.FromResult(false);
            }
        }

        IsRunning = true;
        if (!IsSuspended)
        {
            StepSyntheticFrame();
        }
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void Stop()
    {
        IsRunning = false;
        _wasRunningBeforeSuspend = false;
        TorchMode = CameraTorchMode.Off;
    }

    /// <inheritdoc />
    public ValueTask<bool> SwitchLensAsync(CancellationToken cancellationToken = default)
    {
        var next = ActiveFacing == CameraLensFacing.Back ? CameraLensFacing.Front : CameraLensFacing.Back;
        ActiveFacing = next;
        if (next == CameraLensFacing.Front)
        {
            TorchMode = CameraTorchMode.Off;
        }

        _options = _options with { Facing = next, TorchMode = TorchMode, ZoomRatio = ZoomRatio };
        if (IsRunning && !IsSuspended)
        {
            StepSyntheticFrame();
        }
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public bool SetTorchMode(CameraTorchMode mode)
    {
        if (ActiveFacing == CameraLensFacing.Front && mode == CameraTorchMode.On)
        {
            return false;
        }

        TorchMode = mode;
        if (IsRunning && !IsSuspended)
        {
            StepSyntheticFrame();
        }
        return true;
    }

    /// <inheritdoc />
    public bool SetZoomRatio(float zoomRatio)
    {
        if (!float.IsFinite(zoomRatio))
        {
            return false;
        }

        ZoomRatio = Math.Clamp(zoomRatio, 1f, MaxZoomRatio);
        if (IsRunning && !IsSuspended)
        {
            StepSyntheticFrame();
        }
        return true;
    }

    /// <inheritdoc />
    public DecodedImage? CaptureDecodedSnapshot() => FrameBuffer.CloneLatestSnapshot();

    /// <inheritdoc />
    public MobileCameraCaptureResult CaptureSnapshot(string? savePngPath = null)
    {
        var img = FrameBuffer.CloneLatestSnapshot();
        if (img is null)
        {
            return new MobileCameraCaptureResult(false, null, 0, 0, "No active viewfinder frame available.");
        }

        if (!string.IsNullOrWhiteSpace(savePngPath))
        {
            PngImageEncoder.SaveToFile(img, savePngPath);
        }

        return new MobileCameraCaptureResult(
            true,
            savePngPath,
            img.Width,
            img.Height,
            string.Create(CultureInfo.InvariantCulture, $"Captured {img.Width}x{img.Height} frame #{FrameBuffer.FrameSequence}"));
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
            IsRunning = false;
        }
        else if (_wasRunningBeforeSuspend)
        {
            _wasRunningBeforeSuspend = false;
            IsRunning = true;
            StepSyntheticFrame();
        }
    }

    /// <summary>
    /// Generates and publishes one deterministic, zero-allocation procedural viewfinder frame into <see cref="FrameBuffer"/>.
    /// Useful for headless tests, zero-allocation benchmarks, and desktop live viewfinder simulation.
    /// </summary>
    public long StepSyntheticFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var w = _simWidth;
        var h = _simHeight;
        var phase = (int)(FrameBuffer.FrameSequence * 7L);
        var isFront = ActiveFacing == CameraLensFacing.Front;
        var torchBoost = TorchMode == CameraTorchMode.On ? 42 : 0;
        var reticleHalf = Math.Max(6, (int)(Math.Min(w, h) * 0.16f / Math.Max(1f, ZoomRatio)));
        var cx = w / 2;
        var cy = h / 2;

        var dst = FrameBuffer.AcquireWriteSpan(w, h);
        long seq;
        try
        {
            var idx = 0;
            for (var y = 0; y < h; y++)
            {
                var vByte = (byte)(((y * 180) / Math.Max(1, h)) + 24);
                for (var x = 0; x < w; x++)
                {
                    var uByte = (byte)((((x + phase) & 255) * 160) >> 8);
                    var r = isFront ? (byte)Math.Min(255, 48 + (uByte >> 1) + torchBoost) : (byte)Math.Min(255, 22 + uByte + torchBoost);
                    var g = isFront ? (byte)Math.Min(255, 76 + vByte + torchBoost) : (byte)Math.Min(255, 58 + ((vByte * 3) >> 2) + torchBoost);
                    var b = isFront ? (byte)Math.Min(255, 148 + (uByte >> 1) + torchBoost) : (byte)Math.Min(255, 112 + (vByte >> 1) + torchBoost);

                    // Moving scanline & center focus reticle
                    var onReticleBorder = (Math.Abs(x - cx) == reticleHalf && Math.Abs(y - cy) <= reticleHalf)
                        || (Math.Abs(y - cy) == reticleHalf && Math.Abs(x - cx) <= reticleHalf);
                    if (onReticleBorder)
                    {
                        r = 56;
                        g = 239;
                        b = 125;
                    }

                    dst[idx] = r;
                    dst[idx + 1] = g;
                    dst[idx + 2] = b;
                    dst[idx + 3] = 255;
                    idx += 4;
                }
            }

            seq = FrameBuffer.CommitWrite();
        }
        catch
        {
            FrameBuffer.CancelWrite();
            throw;
        }

        if (FrameTap is { } tap)
        {
            var ts = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            var facing = ActiveFacing;
            _ = FrameBuffer.TryInspectLatestFrame((tap, seq, ts, facing), static (st, fw, fh, span) =>
            {
                st.tap(new MobileCameraFrameView(fw, fh, st.seq, st.ts, st.facing, span));
            });
        }

        FrameArrived?.Invoke();
        return seq;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        IsRunning = false;
    }
}

/// <summary>Arena-scoped ambient live camera viewfinder service registry.</summary>
public static class MobileCameraPreviewAmbient
{
    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IMobileCameraPreviewService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.CameraPreview = service;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.CameraPreview, service))
            {
                slot.CameraPreview = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IMobileCameraPreviewService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IMobileCameraPreviewService? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.CameraPreview;
}
