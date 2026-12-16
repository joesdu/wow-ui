using WowUI.Rendering.Impeller;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Native <c>CAMetalLayer</c> drawable source implementing <see cref="IMetalDrawableSource"/> for macOS (and reusable on iOS).
/// Calls <c>[CAMetalLayer nextDrawable]</c>, <c>setContentsScale:</c>, and <c>setDrawableSize:</c> via <see cref="ObjCRuntime"/>
/// with zero external native libraries.
/// </summary>
public sealed class MacOsMetalDrawableSource : IMetalDrawableSource
{
    private readonly nint _metalLayer;
    private readonly bool _ownsLayerReference;
    private readonly Func<nint>? _acquireDrawableOverride;
    private readonly Action<nint>? _releaseDrawableOverride;
    private readonly Action<int, int, float>? _resizeOverride;
    private int _physicalWidth;
    private int _physicalHeight;
    private float _scaleFactor = 1f;
    private int _acquiredCount;
    private int _releasedCount;
    private int _nullDrawableCount;
    private int _resizeCount;
    private bool _disposed;

    /// <summary>Creates a drawable source bound to a live native <c>CAMetalLayer</c> pointer.</summary>
    public MacOsMetalDrawableSource(
        nint metalLayer,
        int initialPhysicalWidth,
        int initialPhysicalHeight,
        float initialScaleFactor = 1f,
        bool retainLayer = false)
    {
        if (metalLayer == 0) throw new ArgumentException("CAMetalLayer handle cannot be zero.", nameof(metalLayer));

        _metalLayer = retainLayer && OperatingSystem.IsMacOS() ? ObjCRuntime.Retain(metalLayer) : metalLayer;
        _ownsLayerReference = retainLayer;
        _physicalWidth = Math.Max(0, initialPhysicalWidth);
        _physicalHeight = Math.Max(0, initialPhysicalHeight);
        _scaleFactor = MathF.Max(0.5f, initialScaleFactor);
    }

    /// <summary>Creates a testable drawable source with custom acquire/release/resize hooks (for deterministic cross-platform tests).</summary>
    public MacOsMetalDrawableSource(
        Func<nint> acquireDrawable,
        Action<nint>? releaseDrawable = null,
        Action<int, int, float>? onResize = null,
        int initialPhysicalWidth = 960,
        int initialPhysicalHeight = 640,
        float initialScaleFactor = 2f)
    {
        ArgumentNullException.ThrowIfNull(acquireDrawable);
        _acquireDrawableOverride = acquireDrawable;
        _releaseDrawableOverride = releaseDrawable;
        _resizeOverride = onResize;
        _physicalWidth = Math.Max(0, initialPhysicalWidth);
        _physicalHeight = Math.Max(0, initialPhysicalHeight);
        _scaleFactor = MathF.Max(0.5f, initialScaleFactor);
    }

    /// <summary>Underlying native <c>CAMetalLayer</c> handle (<c>0</c> in simulated test mode).</summary>
    public nint MetalLayerHandle => _metalLayer;

    public int PhysicalWidth => Volatile.Read(ref _physicalWidth);
    public int PhysicalHeight => Volatile.Read(ref _physicalHeight);
    public float ScaleFactor => Volatile.Read(ref _scaleFactor);
    public int AcquiredDrawableCount => Volatile.Read(ref _acquiredCount);
    public int ReleasedDrawableCount => Volatile.Read(ref _releasedCount);
    public int NullDrawableCount => Volatile.Read(ref _nullDrawableCount);
    public int ResizeCount => Volatile.Read(ref _resizeCount);
    public bool IsDisposed => _disposed;

    /// <inheritdoc />
    public bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight)
    {
        metalDrawable = 0;
        physicalWidth = Volatile.Read(ref _physicalWidth);
        physicalHeight = Volatile.Read(ref _physicalHeight);

        if (_disposed || physicalWidth <= 0 || physicalHeight <= 0)
        {
            Interlocked.Increment(ref _nullDrawableCount);
            return false;
        }

        if (_acquireDrawableOverride is not null)
        {
            var next = _acquireDrawableOverride();
            if (next == 0)
            {
                Interlocked.Increment(ref _nullDrawableCount);
                return false;
            }

            metalDrawable = next;
            Interlocked.Increment(ref _acquiredCount);
            return true;
        }

        if (!OperatingSystem.IsMacOS() || _metalLayer == 0)
        {
            Interlocked.Increment(ref _nullDrawableCount);
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var drawable = ObjCRuntime.SendIntPtr(_metalLayer, ObjCRuntime.Sel("nextDrawable"));
            if (drawable == 0)
            {
                Interlocked.Increment(ref _nullDrawableCount);
                return false;
            }

            // Retain across the autorelease pool boundary so the drawable stays alive until ReleaseDrawable runs.
            metalDrawable = ObjCRuntime.Retain(drawable);
            Interlocked.Increment(ref _acquiredCount);
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    /// <inheritdoc />
    public void ReleaseDrawable(nint metalDrawable)
    {
        if (metalDrawable == 0) return;

        Interlocked.Increment(ref _releasedCount);
        if (_releaseDrawableOverride is not null)
        {
            _releaseDrawableOverride(metalDrawable);
            return;
        }

        if (_acquireDrawableOverride is null && OperatingSystem.IsMacOS())
        {
            ObjCRuntime.Release(metalDrawable);
        }
    }

    /// <inheritdoc />
    public void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor)
    {
        if (_disposed) return;

        var clampedW = Math.Max(0, physicalWidth);
        var clampedH = Math.Max(0, physicalHeight);
        var clampedScale = MathF.Max(0.5f, scaleFactor);

        Volatile.Write(ref _physicalWidth, clampedW);
        Volatile.Write(ref _physicalHeight, clampedH);
        Volatile.Write(ref _scaleFactor, clampedScale);
        Interlocked.Increment(ref _resizeCount);

        if (_resizeOverride is not null)
        {
            _resizeOverride(clampedW, clampedH, clampedScale);
            return;
        }

        if (!OperatingSystem.IsMacOS() || _metalLayer == 0) return;

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setContentsScale:"), clampedScale);
            if (clampedW > 0 && clampedH > 0)
            {
                ObjCRuntime.SendVoid(_metalLayer, ObjCRuntime.Sel("setDrawableSize:"), new CGSize(clampedW, clampedH));
            }
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsLayerReference && _metalLayer != 0 && OperatingSystem.IsMacOS())
        {
            ObjCRuntime.Release(_metalLayer);
        }
    }
}
