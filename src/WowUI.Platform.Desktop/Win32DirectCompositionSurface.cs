using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native AOT Windows DirectComposition (<c>dcomp.dll</c> via <c>DCompositionCreateDevice2(NULL)</c>,
/// zero D3D11/DXGI device overhead) presentation host managing a child Vulkan surface HWND.
/// Matches exact host dimensions while idle to avoid wasted swapchain/MSAA memory, and expands on demand
/// into quantized 256 px buckets during live modal border dragging so 120–240 Hz resizing avoids repeated
/// Vulkan swapchain teardowns before shrinking back to exact host dimensions on drag exit.
/// </summary>
public sealed unsafe partial class Win32DirectCompositionSurface : IDisposable
{
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_DISABLED = 0x08000000;
    private const uint WS_CLIPSIBLINGS = 0x04000000;
    private const uint WS_EX_NOPARENTNOTIFY = 0x00000004;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOREDRAW = 0x0008;
    private const uint SWP_NOCOPYBITS = 0x0100;

    private const uint WM_ERASEBKGND = 0x0014;
    private const uint WM_NCHITTEST = 0x0084;
    private const nint HTTRANSPARENT = -1;

    private const int BucketStepPx = 256;
    private const int BucketHeadroomPx = 256;
    private const int MaxBucketDimPx = 4096;

    // Official Windows SDK COM Interface IID (Windows 8.1+ dcomp.h): supports DCompositionCreateDevice2(NULL, ...)
    private static readonly Guid IidIDCompositionDesktopDevice = new("5F4633FE-1E08-4CB8-8C75-CE24333F5602");

    private static readonly Lock s_classLock = new();
    private static ushort s_childClassAtom;
    private const string ChildClassName = "WowUI_Win32_DCompSurface";

    private readonly nint _hostHwnd;
    private nint _surfaceHwnd;
    private nint _dcompDevice;
    private nint _dcompTarget;
    private nint _dcompVisual;
    private int _backingWidth;
    private int _backingHeight;
    private int _lastClipWidth;
    private int _lastClipHeight;
    private bool _disposed;

    private Win32DirectCompositionSurface(
        nint hostHwnd,
        nint surfaceHwnd,
        int backingWidth,
        int backingHeight,
        nint dcompDevice,
        nint dcompTarget,
        nint dcompVisual)
    {
        _hostHwnd = hostHwnd;
        _surfaceHwnd = surfaceHwnd;
        _backingWidth = backingWidth;
        _backingHeight = backingHeight;
        _dcompDevice = dcompDevice;
        _dcompTarget = dcompTarget;
        _dcompVisual = dcompVisual;
    }

    /// <summary>Child Win32 HWND bound to Vulkan <c>VkSurfaceKHR</c> (exact host size while idle; quantized bucket during live drag).</summary>
    public nint SurfaceHwnd => _surfaceHwnd;

    /// <summary>Current physical width of the Vulkan presentation backing surface.</summary>
    public int BackingPhysicalWidth => _backingWidth;

    /// <summary>Current physical height of the Vulkan presentation backing surface.</summary>
    public int BackingPhysicalHeight => _backingHeight;

    /// <summary>True when the Windows DirectComposition (<c>IDCompositionDesktopDevice</c>) presentation layer is active.</summary>
    public bool IsDirectCompositionActive => _dcompDevice != 0 && _dcompTarget != 0 && _dcompVisual != 0;

    /// <summary>
    /// Computes backing surface dimensions for zero-waste idle presentation and low-rebuild live resizing.
    /// When <paramref name="allowShrink"/> is <see langword="true"/> (startup, <c>WM_EXITSIZEMOVE</c>, or non-drag
    /// programmatic resize), snaps to exact host physical dimensions. When <paramref name="allowShrink"/> is
    /// <see langword="false"/> (active modal border drag), holds the current backing size while the host fits and
    /// expands overflowing axis(es) in quantized 256 px buckets (+256 px headroom).
    /// </summary>
    public static (int BucketWidth, int BucketHeight, bool Changed) ComputeBucketDimensions(
        int hostPhysicalWidth,
        int hostPhysicalHeight,
        int currentBucketWidth,
        int currentBucketHeight,
        bool allowShrink)
    {
        if (hostPhysicalWidth <= 0 || hostPhysicalHeight <= 0)
        {
            return (0, 0, currentBucketWidth != 0 || currentBucketHeight != 0);
        }

        if (allowShrink)
        {
            var changed = hostPhysicalWidth != currentBucketWidth || hostPhysicalHeight != currentBucketHeight;
            return (hostPhysicalWidth, hostPhysicalHeight, changed);
        }

        if (currentBucketWidth <= 0 || currentBucketHeight <= 0)
        {
            var initW = AlignBucket(hostPhysicalWidth + BucketHeadroomPx, hostPhysicalWidth);
            var initH = AlignBucket(hostPhysicalHeight + BucketHeadroomPx, hostPhysicalHeight);
            return (initW, initH, true);
        }

        var needGrowW = hostPhysicalWidth > currentBucketWidth;
        var needGrowH = hostPhysicalHeight > currentBucketHeight;
        if (needGrowW || needGrowH)
        {
            var nextW = needGrowW ? AlignBucket(hostPhysicalWidth + BucketHeadroomPx, hostPhysicalWidth) : currentBucketWidth;
            var nextH = needGrowH ? AlignBucket(hostPhysicalHeight + BucketHeadroomPx, hostPhysicalHeight) : currentBucketHeight;
            return (nextW, nextH, nextW != currentBucketWidth || nextH != currentBucketHeight);
        }

        return (currentBucketWidth, currentBucketHeight, false);
    }

    private static int AlignBucket(int desired, int minRequired)
    {
        var aligned = ((desired + BucketStepPx - 1) / BucketStepPx) * BucketStepPx;
        var cap = Math.Max(MaxBucketDimPx, minRequired);
        return Math.Clamp(aligned, Math.Max(BucketStepPx, minRequired), cap);
    }

    /// <summary>
    /// Attempts to initialize the device-less DirectComposition (<c>DCompositionCreateDevice2(NULL)</c>) layer and
    /// child presentation surface for <paramref name="hostHwnd"/> at exact initial physical dimensions.
    /// Returns <see langword="null"/> gracefully if unavailable so callers fall back to direct host HWND presentation.
    /// </summary>
    public static Win32DirectCompositionSurface? TryCreate(
        nint hInstance,
        nint hostHwnd,
        int initialHostPhysicalWidth,
        int initialHostPhysicalHeight)
    {
        if (!OperatingSystem.IsWindows() || hostHwnd == 0) return null;

        var (bucketW, bucketH, _) = ComputeBucketDimensions(
            Math.Max(1, initialHostPhysicalWidth),
            Math.Max(1, initialHostPhysicalHeight),
            0,
            0,
            allowShrink: true);

        nint dcompDevice = 0;
        nint dcompTarget = 0;
        nint dcompVisual = 0;
        nint surfaceHwnd = 0;

        try
        {
            // 1. Create IDCompositionDesktopDevice with NULL renderingDevice (no D3D11/DXGI device needed because
            //    we only manage visual-tree HWND clipping and never allocate DComp surfaces).
            var iidDesktop = IidIDCompositionDesktopDevice;
            var hr = DCompositionCreateDevice2(0, &iidDesktop, &dcompDevice);
            if (hr < 0 || dcompDevice == 0)
            {
                return null;
            }

            hr = DCompCreateTargetForHwnd(dcompDevice, hostHwnd, topmost: 0, &dcompTarget);
            if (hr < 0 || dcompTarget == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice);
                return null;
            }

            hr = DCompCreateVisual(dcompDevice, &dcompVisual);
            if (hr < 0 || dcompVisual == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice);
                return null;
            }

            hr = DCompTargetSetRoot(dcompTarget, dcompVisual);
            if (hr < 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice);
                return null;
            }

            // 2. Create input-transparent child HWND for Vulkan VkSurfaceKHR at exact initial host dimensions
            EnsureChildWindowClassRegistered(hInstance);
            fixed (char* pClass = ChildClassName)
            {
                surfaceHwnd = CreateWindowExW(
                    WS_EX_NOPARENTNOTIFY | WS_EX_TRANSPARENT,
                    pClass,
                    null,
                    WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | WS_DISABLED,
                    0,
                    0,
                    bucketW,
                    bucketH,
                    hostHwnd,
                    0,
                    hInstance,
                    0);
            }

            if (surfaceHwnd == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice);
                return null;
            }

            var instance = new Win32DirectCompositionSurface(
                hostHwnd,
                surfaceHwnd,
                bucketW,
                bucketH,
                dcompDevice,
                dcompTarget,
                dcompVisual);
            instance.CommitViewportClip(Math.Max(1, initialHostPhysicalWidth), Math.Max(1, initialHostPhysicalHeight));
            return instance;
        }
        catch
        {
            CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice);
            return null;
        }
    }

    /// <summary>
    /// Synchronizes DirectComposition clip rectangle and quantized child surface bucket with the host window size.
    /// Returns true ONLY when the backing bucket dimensions changed (requiring a Vulkan swapchain recreate);
    /// returns false for zero-rebuild resizes inside the active bucket.
    /// </summary>
    public bool UpdateHostSize(int hostPhysicalWidth, int hostPhysicalHeight, bool allowShrink)
    {
        if (_disposed || _surfaceHwnd == 0) return false;

        if (hostPhysicalWidth <= 0 || hostPhysicalHeight <= 0)
        {
            _lastClipWidth = 0;
            _lastClipHeight = 0;
            return false;
        }

        var (nextW, nextH, bucketChanged) = ComputeBucketDimensions(
            hostPhysicalWidth,
            hostPhysicalHeight,
            _backingWidth,
            _backingHeight,
            allowShrink);

        if (bucketChanged)
        {
            _backingWidth = nextW;
            _backingHeight = nextH;
            _ = SetWindowPos(
                _surfaceHwnd,
                0,
                0,
                0,
                nextW,
                nextH,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOREDRAW | SWP_NOCOPYBITS);
        }

        CommitViewportClip(hostPhysicalWidth, hostPhysicalHeight);
        return bucketChanged;
    }

    private void CommitViewportClip(int width, int height)
    {
        if (_dcompDevice == 0 || _dcompVisual == 0) return;
        if (width == _lastClipWidth && height == _lastClipHeight) return;

        _lastClipWidth = width;
        _lastClipHeight = height;
        var rect = new D2D_RECT_F { Left = 0f, Top = 0f, Right = width, Bottom = height };
        _ = DCompVisualSetClipRect(_dcompVisual, &rect);
        _ = DCompCommit(_dcompDevice);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CleanupPartial(
            ref _surfaceHwnd,
            ref _dcompVisual,
            ref _dcompTarget,
            ref _dcompDevice);
        _backingWidth = 0;
        _backingHeight = 0;
        _ = _hostHwnd;
    }

    private static void CleanupPartial(
        ref nint surfaceHwnd,
        ref nint dcompVisual,
        ref nint dcompTarget,
        ref nint dcompDevice)
    {
        if (dcompTarget != 0)
        {
            _ = DCompTargetSetRoot(dcompTarget, 0);
            if (dcompDevice != 0) _ = DCompCommit(dcompDevice);
        }
        ComRelease(ref dcompVisual);
        ComRelease(ref dcompTarget);
        ComRelease(ref dcompDevice);

        if (surfaceHwnd != 0)
        {
            _ = DestroyWindow(surfaceHwnd);
            surfaceHwnd = 0;
        }
    }

    private static void EnsureChildWindowClassRegistered(nint hInstance)
    {
        if (Volatile.Read(ref s_childClassAtom) != 0) return;
        lock (s_classLock)
        {
            if (Volatile.Read(ref s_childClassAtom) != 0) return;
            fixed (char* pClass = ChildClassName)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    style = 0,
                    lpfnWndProc = &ChildSurfaceWndProc,
                    hInstance = hInstance,
                    lpszClassName = pClass
                };
                var atom = RegisterClassExW(&wc);
                if (atom != 0)
                {
                    Volatile.Write(ref s_childClassAtom, atom);
                }
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint ChildSurfaceWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == WM_NCHITTEST)
        {
            // Forward 100% of mouse hover, click, wheel, and cursor hit-testing cleanly to the parent host HWND.
            return HTTRANSPARENT;
        }
        if (msg == WM_ERASEBKGND)
        {
            return 1;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    // ---- Manual zero-reflection COM VTable helpers (verified against Windows SDK 10.0.28000.0 dcomp.h) ----

    private static void ComRelease(ref nint obj)
    {
        if (obj == 0) return;
        var ptr = obj;
        obj = 0;
        var vtbl = *(nint**)ptr;
        var fn = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        _ = fn(ptr);
    }

    // IDCompositionDevice2::Commit (slot 3)
    private static int DCompCommit(nint device)
    {
        var vtbl = *(nint**)device;
        var fn = (delegate* unmanaged[Stdcall]<nint, int>)vtbl[3];
        return fn(device);
    }

    // IDCompositionDevice2::CreateVisual (slot 6; returns IDCompositionVisual2 inheriting IDCompositionVisual)
    private static int DCompCreateVisual(nint device, nint* visual)
    {
        var vtbl = *(nint**)device;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[6];
        return fn(device, visual);
    }

    // IDCompositionDesktopDevice::CreateTargetForHwnd (slot 24 = IUnknown[3] + IDCompositionDevice2[21])
    private static int DCompCreateTargetForHwnd(nint device, nint hwnd, int topmost, nint* target)
    {
        var vtbl = *(nint**)device;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)vtbl[24];
        return fn(device, hwnd, topmost, target);
    }

    // IDCompositionTarget::SetRoot (slot 3)
    private static int DCompTargetSetRoot(nint target, nint visual)
    {
        var vtbl = *(nint**)target;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[3];
        return fn(target, visual);
    }

    // IDCompositionVisual::SetClip(const D2D_RECT_F&) (slot 14; MSVC emits overloaded methods in reverse declaration order)
    private static int DCompVisualSetClipRect(nint visual, D2D_RECT_F* rect)
    {
        var vtbl = *(nint**)visual;
        var fn = (delegate* unmanaged[Stdcall]<nint, D2D_RECT_F*, int>)vtbl[14];
        return fn(visual, rect);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D_RECT_F
    {
        public float Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("dcomp.dll")]
    private static partial int DCompositionCreateDevice2(
        nint renderingDevice,
        Guid* iid,
        nint* dcompositionDevice);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateWindowExW(
        uint dwExStyle,
        char* lpClassName,
        char* lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial int DestroyWindow(nint hWnd);
}
