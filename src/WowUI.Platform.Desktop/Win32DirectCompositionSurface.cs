using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native AOT Windows DirectComposition (<c>dcomp.dll</c>) + DXGI (<c>d3d11.dll</c>/<c>dxgi</c>)
/// interop presentation host managing a quantized oversized child Vulkan surface HWND.
/// Allows 120–240 Hz zero-rebuild window resizing while host dimensions remain within the current
/// backing bucket, eliminating Vulkan swapchain teardown/recreation stalls and white/black edge flashes.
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

    private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;

    private const int BucketStepPx = 256;
    private const int BucketHeadroomPx = 256;
    private const int BucketShrinkSlackPx = 512;
    private const int MaxBucketDimPx = 4096;

    // Official Windows SDK COM Interface IIDs (dxgi.h / dcomp.h)
    private static readonly Guid IidIDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IidIDCompositionDevice = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");

    private static readonly Lock s_classLock = new();
    private static ushort s_childClassAtom;
    private const string ChildClassName = "WowUI_Win32_DCompSurface";

    private readonly nint _hostHwnd;
    private nint _surfaceHwnd;
    private nint _d3d11Device;
    private nint _d3d11Context;
    private nint _dxgiDevice;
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
        nint d3d11Device,
        nint d3d11Context,
        nint dxgiDevice,
        nint dcompDevice,
        nint dcompTarget,
        nint dcompVisual)
    {
        _hostHwnd = hostHwnd;
        _surfaceHwnd = surfaceHwnd;
        _backingWidth = backingWidth;
        _backingHeight = backingHeight;
        _d3d11Device = d3d11Device;
        _d3d11Context = d3d11Context;
        _dxgiDevice = dxgiDevice;
        _dcompDevice = dcompDevice;
        _dcompTarget = dcompTarget;
        _dcompVisual = dcompVisual;
    }

    /// <summary>Child Win32 HWND bound to Vulkan <c>VkSurfaceKHR</c> at quantized oversized bucket dimensions.</summary>
    public nint SurfaceHwnd => _surfaceHwnd;

    /// <summary>Current physical width of the oversized Vulkan presentation surface.</summary>
    public int BackingPhysicalWidth => _backingWidth;

    /// <summary>Current physical height of the oversized Vulkan presentation surface.</summary>
    public int BackingPhysicalHeight => _backingHeight;

    /// <summary>True when the Windows DirectComposition (<c>IDCompositionDevice</c>) + DXGI interop layer is active.</summary>
    public bool IsDirectCompositionActive => _dcompDevice != 0 && _dcompTarget != 0 && _dcompVisual != 0;

    /// <summary>
    /// Computes quantized oversized backing bucket dimensions for zero-rebuild resizing.
    /// Grows immediately when <paramref name="hostPhysicalWidth"/> or <paramref name="hostPhysicalHeight"/>
    /// exceeds the current bucket, and shrinks only when <paramref name="allowShrink"/> is true and
    /// excess slack exceeds <c>512 px</c>.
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

        if (allowShrink)
        {
            var excessW = currentBucketWidth - hostPhysicalWidth;
            var excessH = currentBucketHeight - hostPhysicalHeight;
            if (excessW > BucketShrinkSlackPx || excessH > BucketShrinkSlackPx)
            {
                var nextW = excessW > BucketShrinkSlackPx ? AlignBucket(hostPhysicalWidth + BucketHeadroomPx, hostPhysicalWidth) : currentBucketWidth;
                var nextH = excessH > BucketShrinkSlackPx ? AlignBucket(hostPhysicalHeight + BucketHeadroomPx, hostPhysicalHeight) : currentBucketHeight;
                return (nextW, nextH, nextW != currentBucketWidth || nextH != currentBucketHeight);
            }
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
    /// Attempts to initialize the DirectComposition + DXGI interop layer and quantized child presentation surface
    /// for <paramref name="hostHwnd"/>. Returns <see langword="null"/> gracefully if unavailable so callers fall back
    /// to direct host HWND Vulkan presentation.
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
            allowShrink: false);

        nint d3d11Device = 0;
        nint d3d11Context = 0;
        nint dxgiDevice = 0;
        nint dcompDevice = 0;
        nint dcompTarget = 0;
        nint dcompVisual = 0;
        nint surfaceHwnd = 0;

        try
        {
            // 1. Initialize hardware D3D11 + DXGI device for DirectComposition
            var hr = D3D11CreateDevice(
                0,
                D3D_DRIVER_TYPE_HARDWARE,
                0,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                null,
                0,
                D3D11_SDK_VERSION,
                &d3d11Device,
                null,
                &d3d11Context);
            if (hr < 0 || d3d11Device == 0)
            {
                return null;
            }

            var iidDxgi = IidIDXGIDevice;
            hr = ComQueryInterface(d3d11Device, &iidDxgi, &dxgiDevice);
            if (hr < 0 || dxgiDevice == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
                return null;
            }

            // 2. Create IDCompositionDevice + IDCompositionTarget(hostHwnd) + root IDCompositionVisual
            var iidDcomp = IidIDCompositionDevice;
            hr = DCompositionCreateDevice(dxgiDevice, &iidDcomp, &dcompDevice);
            if (hr < 0 || dcompDevice == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
                return null;
            }

            hr = DCompCreateTargetForHwnd(dcompDevice, hostHwnd, topmost: 0, &dcompTarget);
            if (hr < 0 || dcompTarget == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
                return null;
            }

            hr = DCompCreateVisual(dcompDevice, &dcompVisual);
            if (hr < 0 || dcompVisual == 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
                return null;
            }

            hr = DCompTargetSetRoot(dcompTarget, dcompVisual);
            if (hr < 0)
            {
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
                return null;
            }

            // 3. Create input-transparent quantized oversized child HWND for Vulkan VkSurfaceKHR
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
                CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
                return null;
            }

            var instance = new Win32DirectCompositionSurface(
                hostHwnd,
                surfaceHwnd,
                bucketW,
                bucketH,
                d3d11Device,
                d3d11Context,
                dxgiDevice,
                dcompDevice,
                dcompTarget,
                dcompVisual);
            instance.CommitViewportClip(Math.Max(1, initialHostPhysicalWidth), Math.Max(1, initialHostPhysicalHeight));
            return instance;
        }
        catch
        {
            CleanupPartial(ref surfaceHwnd, ref dcompVisual, ref dcompTarget, ref dcompDevice, ref dxgiDevice, ref d3d11Context, ref d3d11Device);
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
            ref _dcompDevice,
            ref _dxgiDevice,
            ref _d3d11Context,
            ref _d3d11Device);
        _backingWidth = 0;
        _backingHeight = 0;
        _ = _hostHwnd;
    }

    private static void CleanupPartial(
        ref nint surfaceHwnd,
        ref nint dcompVisual,
        ref nint dcompTarget,
        ref nint dcompDevice,
        ref nint dxgiDevice,
        ref nint d3d11Context,
        ref nint d3d11Device)
    {
        if (dcompTarget != 0)
        {
            _ = DCompTargetSetRoot(dcompTarget, 0);
            if (dcompDevice != 0) _ = DCompCommit(dcompDevice);
        }
        ComRelease(ref dcompVisual);
        ComRelease(ref dcompTarget);
        ComRelease(ref dcompDevice);
        ComRelease(ref dxgiDevice);
        ComRelease(ref d3d11Context);
        ComRelease(ref d3d11Device);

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

    // ---- Manual zero-reflection COM VTable helpers (verified against Windows SDK 10.0.26100.0 dcomp.h) ----

    private static int ComQueryInterface(nint obj, Guid* riid, nint* ppv)
    {
        var vtbl = *(nint**)obj;
        var fn = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];
        return fn(obj, riid, ppv);
    }

    private static void ComRelease(ref nint obj)
    {
        if (obj == 0) return;
        var ptr = obj;
        obj = 0;
        var vtbl = *(nint**)ptr;
        var fn = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        _ = fn(ptr);
    }

    // IDCompositionDevice::Commit (slot 3)
    private static int DCompCommit(nint device)
    {
        var vtbl = *(nint**)device;
        var fn = (delegate* unmanaged[Stdcall]<nint, int>)vtbl[3];
        return fn(device);
    }

    // IDCompositionDevice::CreateTargetForHwnd (slot 6)
    private static int DCompCreateTargetForHwnd(nint device, nint hwnd, int topmost, nint* target)
    {
        var vtbl = *(nint**)device;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)vtbl[6];
        return fn(device, hwnd, topmost, target);
    }

    // IDCompositionDevice::CreateVisual (slot 7)
    private static int DCompCreateVisual(nint device, nint* visual)
    {
        var vtbl = *(nint**)device;
        var fn = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[7];
        return fn(device, visual);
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

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        nint pAdapter,
        uint driverType,
        nint software,
        uint flags,
        uint* pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        nint* ppDevice,
        uint* pFeatureLevel,
        nint* ppImmediateContext);

    [LibraryImport("dcomp.dll")]
    private static partial int DCompositionCreateDevice(
        nint dxgiDevice,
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
