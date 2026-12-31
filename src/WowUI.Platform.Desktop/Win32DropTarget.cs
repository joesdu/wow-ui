using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>Blittable Win32 <c>POINTL</c> structure (8 bytes) matching <c>windef.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32PointL
{
    public int X;
    public int Y;
}

/// <summary>Blittable Win32 COM <c>FORMATETC</c> structure matching <c>objidl.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32FormatEtc
{
    public ushort CfFormat;
    public nint Ptd;
    public uint DwAspect;
    public int Lindex;
    public uint Tymed;
}

/// <summary>Blittable Win32 COM <c>STGMEDIUM</c> structure matching <c>objidl.h</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32StgMedium
{
    public uint Tymed;
    public nint UnionMember;
    public nint PUnkForRelease;
}

/// <summary>
/// Pure C# Win32 OLE Drag &amp; Drop mapping and decoding helpers (unit-testable headless on all platforms).
/// </summary>
public static class Win32DropTargetDecoder
{
    public const uint DropEffectNone = 0u;
    public const uint DropEffectCopy = 1u;
    public const uint DropEffectMove = 2u;
    public const uint DropEffectLink = 4u;

    public const uint MkShift = 0x0004u;
    public const uint MkControl = 0x0008u;
    public const uint MkAlt = 0x0020u;

    public const ushort CfUnicodeText = 13;
    public const ushort CfHDrop = 15;
    public const uint DvAspectContent = 1u;
    public const uint TymedHGlobal = 1u;

    public const uint WmDropFiles = 0x0233u;

    public static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");
    public static readonly Guid IidIDropTarget = new("00000122-0000-0000-C000-000000000046");

    /// <summary>Converts Win32 <c>DROPEFFECT_*</c> flags to WowUI <see cref="DragDropEffect"/>.</summary>
    public static DragDropEffect ToDragDropEffect(uint win32Effect)
    {
        var result = DragDropEffect.None;
        if ((win32Effect & DropEffectCopy) != 0) result |= DragDropEffect.Copy;
        if ((win32Effect & DropEffectMove) != 0) result |= DragDropEffect.Move;
        if ((win32Effect & DropEffectLink) != 0) result |= DragDropEffect.Link;
        return result;
    }

    /// <summary>Converts a WowUI <see cref="DragDropEffect"/> to Win32 <c>DROPEFFECT_*</c> flags.</summary>
    public static uint FromDragDropEffect(DragDropEffect effect)
    {
        uint result = DropEffectNone;
        if ((effect & DragDropEffect.Copy) != 0) result |= DropEffectCopy;
        if ((effect & DragDropEffect.Move) != 0) result |= DropEffectMove;
        if ((effect & DragDropEffect.Link) != 0) result |= DropEffectLink;
        return result;
    }

    /// <summary>Converts Win32 <c>grfKeyState</c> flags (<c>MK_SHIFT</c>/<c>MK_CONTROL</c>/<c>MK_ALT</c>) to <see cref="KeyModifiers"/>.</summary>
    public static KeyModifiers DecodeModifiers(uint grfKeyState)
    {
        var mods = KeyModifiers.None;
        if ((grfKeyState & MkShift) != 0) mods |= KeyModifiers.Shift;
        if ((grfKeyState & MkControl) != 0) mods |= KeyModifiers.Control;
        if ((grfKeyState & MkAlt) != 0) mods |= KeyModifiers.Alt;
        return mods;
    }

    /// <summary>Converts physical client pixel coordinates into logical window coordinates.</summary>
    public static (float LogicalX, float LogicalY) ClientPixelsToLogical(int clientX, int clientY, float scaleFactor)
    {
        var invScale = 1f / MathF.Max(0.5f, scaleFactor);
        return (clientX * invScale, clientY * invScale);
    }
}

/// <summary>
/// Pure Native AOT Windows OLE <c>IDropTarget</c> bridge built on <c>[LibraryImport]</c>, manual unmanaged COM
/// vtable allocation, and <c>[UnmanagedCallersOnly]</c> callbacks (zero reflection, zero <c>[ComImport]</c>,
/// 0 IL2xxx/IL3xxx warnings). Falls back cleanly to <c>DragAcceptFiles</c> / <c>WM_DROPFILES</c> when the UI
/// thread was pre-initialized as MTA.
/// </summary>
public sealed unsafe partial class Win32DropTarget : IDisposable
{
    private const int SOk = 0;
    private const int SFalse = 1;
    private const int ENoInterface = unchecked((int)0x80004002);
    private const int EPointer = unchecked((int)0x80004003);

    private static readonly nint* s_vtable = AllocateVtable();

    private readonly Win32NativeWindow _window;
    private readonly nint _hwnd;
    private readonly bool _oleInitialized;
    private NativeDropTargetObject* _nativeObj;
    private DragDataTransfer? _activeData;
    private bool _revoked;
    private bool _disposed;
    private bool _nativeFreed;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeDropTargetObject
    {
        public nint* Vtable;
        public nint ManagedHandle;
        public int RefCount;
    }

    private Win32DropTarget(
        Win32NativeWindow window,
        nint hwnd,
        bool oleInitialized,
        NativeDropTargetObject* nativeObj,
        bool usesWmDropFilesFallback)
    {
        _window = window;
        _hwnd = hwnd;
        _oleInitialized = oleInitialized;
        _nativeObj = nativeObj;
        UsesWmDropFilesFallback = usesWmDropFilesFallback;
    }

    /// <summary>True when COM <c>IDropTarget</c> was successfully registered via <c>ole32!RegisterDragDrop</c>.</summary>
    public bool IsOleDropTargetActive => _nativeObj != null && !_revoked;

    /// <summary>True when the window fell back to <c>shell32!DragAcceptFiles</c> (<c>WM_DROPFILES</c>).</summary>
    public bool UsesWmDropFilesFallback { get; }

    /// <summary>Raw unmanaged <c>IDropTarget*</c> pointer (for diagnostics and Windows COM verification tests).</summary>
    public nint NativeComPointer => (nint)_nativeObj;

    /// <summary>True once <see cref="Dispose"/> has executed.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>HRESULT returned by <c>ole32!RevokeDragDrop</c> during teardown, or <see langword="null"/> when fallback/unrevoked.</summary>
    public int? LastRevokeHResult { get; private set; }

    /// <summary>True once the unmanaged COM object's reference count reached zero and its <see cref="GCHandle"/> and memory were freed.</summary>
    public bool IsNativeObjectFreed => Volatile.Read(ref _nativeFreed);

    /// <summary>Attaches OLE <c>IDropTarget</c> (or <c>WM_DROPFILES</c> fallback) to <paramref name="window"/>.</summary>
    [SupportedOSPlatform("windows")]
    public static Win32DropTarget? TryAttach(Win32NativeWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindows() || window.Hwnd == 0)
        {
            return null;
        }

        var hwnd = window.Hwnd;
        var oleHr = OleInitialize(0);
        var oleOwned = oleHr is SOk or SFalse;

        if (oleOwned)
        {
            var nativeObj = (NativeDropTargetObject*)NativeMemory.AllocZeroed(1, (nuint)sizeof(NativeDropTargetObject));
            var instance = new Win32DropTarget(window, hwnd, oleOwned, nativeObj, usesWmDropFilesFallback: false);
            var gcHandle = GCHandle.Alloc(instance);
            nativeObj->Vtable = s_vtable;
            nativeObj->ManagedHandle = GCHandle.ToIntPtr(gcHandle);
            nativeObj->RefCount = 1;

            var regHr = RegisterDragDrop(hwnd, (nint)nativeObj);
            if (regHr == SOk)
            {
                return instance;
            }

            // Registration failed: release initial ref and fall back to DragAcceptFiles.
            instance._revoked = true;
            instance._nativeObj = null;
            ReleaseCore(nativeObj);
            OleUninitialize();
        }

        // Graceful fallback (e.g. thread pre-initialized MTA in a test runner): accept WM_DROPFILES.
        DragAcceptFiles(hwnd, 1);
        return new Win32DropTarget(window, hwnd, oleInitialized: false, nativeObj: null, usesWmDropFilesFallback: true);
    }

    /// <summary>
    /// Handles a <c>WM_DROPFILES</c> fallback message by reading all dropped file paths from <paramref name="hDrop"/>
    /// and forwarding a <see cref="ExternalDragPhase.Drop"/> event to the window.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal void HandleWmDropFiles(nint hDrop)
    {
        if (_disposed || hDrop == 0) return;

        try
        {
            var pt = default(Win32PointL);
            _ = DragQueryPoint(hDrop, &pt);
            var (lx, ly) = Win32DropTargetDecoder.ClientPixelsToLogical(pt.X, pt.Y, _window.ScaleFactor);
            var files = ReadHDropFiles(hDrop);
            if (files.Count > 0)
            {
                var data = DragDataTransfer.CreateExternalFiles(files, DragDropEffect.Copy);
                var args = new ExternalDragEventArgs(ExternalDragPhase.Drop, lx, ly, data);
                _window.RaiseExternalDragDrop(args);
            }
        }
        finally
        {
            DragFinish(hDrop);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _activeData = null;

        if (!OperatingSystem.IsWindows()) return;

        if (UsesWmDropFilesFallback)
        {
            if (_hwnd != 0)
            {
                DragAcceptFiles(_hwnd, 0);
            }
            return;
        }

        if (!_revoked && _hwnd != 0)
        {
            _revoked = true;
            var hr = RevokeDragDrop(_hwnd);
            LastRevokeHResult = hr;
            if (hr < 0)
            {
                Trace.WriteLine($"[WowUI.Platform.Desktop] RevokeDragDrop(0x{_hwnd:X}) failed with HRESULT 0x{hr:X8}.");
            }
        }

        if (_nativeObj != null)
        {
            var ptr = _nativeObj;
            _nativeObj = null;
            ReleaseCore(ptr);
        }

        if (_oleInitialized)
        {
            OleUninitialize();
        }
    }

    private int OnComDragEnter(nint pDataObj, uint grfKeyState, Win32PointL screenPt, uint* pdwEffect)
    {
        if (pdwEffect == null) return EPointer;
        if (_disposed || _revoked)
        {
            *pdwEffect = Win32DropTargetDecoder.DropEffectNone;
            return SOk;
        }

        var allowed = Win32DropTargetDecoder.ToDragDropEffect(*pdwEffect);
        if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

        var data = ExtractDataTransfer(pDataObj, allowed);
        _activeData = data;

        var (lx, ly) = ScreenToLogical(screenPt);
        var mods = Win32DropTargetDecoder.DecodeModifiers(grfKeyState);
        var args = new ExternalDragEventArgs(ExternalDragPhase.Enter, lx, ly, data, mods);
        _window.RaiseExternalDragDrop(args);

        var applied = args.ResultEffect & allowed;
        *pdwEffect = Win32DropTargetDecoder.FromDragDropEffect(applied);
        return SOk;
    }

    private int OnComDragOver(uint grfKeyState, Win32PointL screenPt, uint* pdwEffect)
    {
        if (pdwEffect == null) return EPointer;
        if (_disposed || _revoked || _activeData is null)
        {
            *pdwEffect = Win32DropTargetDecoder.DropEffectNone;
            return SOk;
        }

        var allowed = Win32DropTargetDecoder.ToDragDropEffect(*pdwEffect);
        if (allowed == DragDropEffect.None) allowed = _activeData.AllowedEffects;
        _activeData.AllowedEffects = allowed;

        var (lx, ly) = ScreenToLogical(screenPt);
        var mods = Win32DropTargetDecoder.DecodeModifiers(grfKeyState);
        var args = new ExternalDragEventArgs(ExternalDragPhase.Over, lx, ly, _activeData, mods);
        _window.RaiseExternalDragDrop(args);

        var applied = args.ResultEffect & allowed;
        *pdwEffect = Win32DropTargetDecoder.FromDragDropEffect(applied);
        return SOk;
    }

    private int OnComDragLeave()
    {
        if (_disposed) return SOk;

        var data = _activeData ?? new DragDataTransfer(DragDropOrigin.ExternalOs);
        _activeData = null;
        var args = new ExternalDragEventArgs(ExternalDragPhase.Leave, 0f, 0f, data);
        _window.RaiseExternalDragDrop(args);
        return SOk;
    }

    private int OnComDrop(nint pDataObj, uint grfKeyState, Win32PointL screenPt, uint* pdwEffect)
    {
        if (pdwEffect == null) return EPointer;
        if (_disposed || _revoked)
        {
            _activeData = null;
            *pdwEffect = Win32DropTargetDecoder.DropEffectNone;
            return SOk;
        }

        var allowed = Win32DropTargetDecoder.ToDragDropEffect(*pdwEffect);
        if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

        var data = ExtractDataTransfer(pDataObj, allowed);
        _activeData = null;

        var (lx, ly) = ScreenToLogical(screenPt);
        var mods = Win32DropTargetDecoder.DecodeModifiers(grfKeyState);
        var args = new ExternalDragEventArgs(ExternalDragPhase.Drop, lx, ly, data, mods);
        _window.RaiseExternalDragDrop(args);

        var applied = args.ResultEffect & allowed;
        *pdwEffect = Win32DropTargetDecoder.FromDragDropEffect(applied);
        return SOk;
    }

    private (float LogicalX, float LogicalY) ScreenToLogical(Win32PointL screenPt)
    {
        var pt = screenPt;
        if (_hwnd != 0 && OperatingSystem.IsWindows())
        {
            _ = ScreenToClient(_hwnd, &pt);
        }
        return Win32DropTargetDecoder.ClientPixelsToLogical(pt.X, pt.Y, _window.ScaleFactor);
    }

    private static DragDataTransfer ExtractDataTransfer(nint pDataObj, DragDropEffect allowed)
    {
        if (pDataObj == 0 || !OperatingSystem.IsWindows())
        {
            return new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowed);
        }

        IReadOnlyList<DroppedFile> files = [];
        string? unicodeText = null;

        var vtable = *(nint**)pDataObj;
        // IDataObject::GetData is vtable index 3 (after QI, AddRef, Release).
        var getData = (delegate* unmanaged[Stdcall]<nint, Win32FormatEtc*, Win32StgMedium*, int>)vtable[3];

        var fileFmt = new Win32FormatEtc
        {
            CfFormat = Win32DropTargetDecoder.CfHDrop,
            Ptd = 0,
            DwAspect = Win32DropTargetDecoder.DvAspectContent,
            Lindex = -1,
            Tymed = Win32DropTargetDecoder.TymedHGlobal
        };
        Win32StgMedium fileMedium = default;
        if (getData(pDataObj, &fileFmt, &fileMedium) == SOk)
        {
            try
            {
                if (fileMedium.Tymed == Win32DropTargetDecoder.TymedHGlobal && fileMedium.UnionMember != 0)
                {
                    files = ReadHDropFiles(fileMedium.UnionMember);
                }
            }
            finally
            {
                ReleaseStgMedium(&fileMedium);
            }
        }

        var textFmt = new Win32FormatEtc
        {
            CfFormat = Win32DropTargetDecoder.CfUnicodeText,
            Ptd = 0,
            DwAspect = Win32DropTargetDecoder.DvAspectContent,
            Lindex = -1,
            Tymed = Win32DropTargetDecoder.TymedHGlobal
        };
        Win32StgMedium textMedium = default;
        if (getData(pDataObj, &textFmt, &textMedium) == SOk)
        {
            try
            {
                if (textMedium.Tymed == Win32DropTargetDecoder.TymedHGlobal && textMedium.UnionMember != 0)
                {
                    var locked = GlobalLock(textMedium.UnionMember);
                    if (locked != 0)
                    {
                        try
                        {
                            unicodeText = Marshal.PtrToStringUni(locked);
                        }
                        finally
                        {
                            _ = GlobalUnlock(textMedium.UnionMember);
                        }
                    }
                }
            }
            finally
            {
                ReleaseStgMedium(&textMedium);
            }
        }

        var dt = new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowed, files);
        if (!string.IsNullOrEmpty(unicodeText))
        {
            dt.SetData(DragDataTransfer.TextPlainFormat, unicodeText);
        }
        return dt;
    }

    private static List<DroppedFile> ReadHDropFiles(nint hDrop)
    {
        if (hDrop == 0 || !OperatingSystem.IsWindows())
        {
            return [];
        }

        var count = DragQueryFileW(hDrop, 0xFFFF_FFFFu, null, 0);
        if (count == 0)
        {
            return [];
        }

        var files = new List<DroppedFile>((int)Math.Min(count, 256u));
        for (uint i = 0; i < count; i++)
        {
            var charLen = DragQueryFileW(hDrop, i, null, 0);
            if (charLen == 0) continue;

            var rented = ArrayPool<char>.Shared.Rent((int)charLen + 1);
            try
            {
                fixed (char* pBuf = rented)
                {
                    var copied = DragQueryFileW(hDrop, i, pBuf, charLen + 1);
                    if (copied > 0)
                    {
                        var path = new string(pBuf, 0, (int)copied);
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            files.Add(DroppedFile.FromLocalPath(path));
                        }
                    }
                }
            }
            finally
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }

        return files;
    }

    private static nint* AllocateVtable()
    {
        var tbl = (nint*)NativeMemory.Alloc(7, (nuint)sizeof(nint));
        tbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&ComQueryInterface;
        tbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ComAddRef;
        tbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ComRelease;
        tbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, uint, Win32PointL, uint*, int>)&ComDragEnter;
        tbl[4] = (nint)(delegate* unmanaged[Stdcall]<nint, uint, Win32PointL, uint*, int>)&ComDragOver;
        tbl[5] = (nint)(delegate* unmanaged[Stdcall]<nint, int>)&ComDragLeave;
        tbl[6] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, uint, Win32PointL, uint*, int>)&ComDrop;
        return tbl;
    }

    private static uint ReleaseCore(NativeDropTargetObject* obj)
    {
        if (obj == null) return 0u;
        var next = Interlocked.Decrement(ref obj->RefCount);
        if (next <= 0)
        {
            var handlePtr = Interlocked.Exchange(ref obj->ManagedHandle, 0);
            if (handlePtr != 0)
            {
                var gcHandle = GCHandle.FromIntPtr(handlePtr);
                if (gcHandle.IsAllocated)
                {
                    if (gcHandle.Target is Win32DropTarget target)
                    {
                        Volatile.Write(ref target._nativeFreed, true);
                    }
                    gcHandle.Free();
                }
            }
            NativeMemory.Free(obj);
            return 0u;
        }
        return (uint)next;
    }

    private static Win32DropTarget? TryGetManaged(nint thisPtr)
    {
        if (thisPtr == 0) return null;
        var obj = (NativeDropTargetObject*)thisPtr;
        var handlePtr = Volatile.Read(ref obj->ManagedHandle);
        if (handlePtr == 0) return null;
        var handle = GCHandle.FromIntPtr(handlePtr);
        return handle.IsAllocated ? handle.Target as Win32DropTarget : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComQueryInterface(nint thisPtr, Guid* riid, nint* ppvObject)
    {
        if (ppvObject == null) return EPointer;
        *ppvObject = 0;
        if (thisPtr == 0 || riid == null) return ENoInterface;

        var id = *riid;
        if (id == Win32DropTargetDecoder.IidIUnknown || id == Win32DropTargetDecoder.IidIDropTarget)
        {
            var obj = (NativeDropTargetObject*)thisPtr;
            _ = Interlocked.Increment(ref obj->RefCount);
            *ppvObject = thisPtr;
            return SOk;
        }

        return ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ComAddRef(nint thisPtr)
    {
        if (thisPtr == 0) return 0u;
        var obj = (NativeDropTargetObject*)thisPtr;
        return (uint)Interlocked.Increment(ref obj->RefCount);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ComRelease(nint thisPtr)
        => ReleaseCore((NativeDropTargetObject*)thisPtr);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComDragEnter(nint thisPtr, nint pDataObj, uint grfKeyState, Win32PointL pt, uint* pdwEffect)
    {
        try
        {
            var target = TryGetManaged(thisPtr);
            return target is not null ? target.OnComDragEnter(pDataObj, grfKeyState, pt, pdwEffect) : SOk;
        }
        catch
        {
            if (pdwEffect != null) *pdwEffect = Win32DropTargetDecoder.DropEffectNone;
            return SOk;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComDragOver(nint thisPtr, uint grfKeyState, Win32PointL pt, uint* pdwEffect)
    {
        try
        {
            var target = TryGetManaged(thisPtr);
            return target is not null ? target.OnComDragOver(grfKeyState, pt, pdwEffect) : SOk;
        }
        catch
        {
            if (pdwEffect != null) *pdwEffect = Win32DropTargetDecoder.DropEffectNone;
            return SOk;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComDragLeave(nint thisPtr)
    {
        try
        {
            var target = TryGetManaged(thisPtr);
            return target is not null ? target.OnComDragLeave() : SOk;
        }
        catch
        {
            return SOk;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ComDrop(nint thisPtr, nint pDataObj, uint grfKeyState, Win32PointL pt, uint* pdwEffect)
    {
        try
        {
            var target = TryGetManaged(thisPtr);
            return target is not null ? target.OnComDrop(pDataObj, grfKeyState, pt, pdwEffect) : SOk;
        }
        catch
        {
            if (pdwEffect != null) *pdwEffect = Win32DropTargetDecoder.DropEffectNone;
            return SOk;
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int OleInitialize(nint pvReserved);

    [LibraryImport("ole32.dll")]
    private static partial void OleUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int RegisterDragDrop(nint hwnd, nint pDropTarget);

    [LibraryImport("ole32.dll")]
    private static partial int RevokeDragDrop(nint hwnd);

    [LibraryImport("ole32.dll")]
    private static partial void ReleaseStgMedium(Win32StgMedium* pmedium);

    [LibraryImport("shell32.dll")]
    private static partial void DragAcceptFiles(nint hWnd, int fAccept);

    [LibraryImport("shell32.dll")]
    private static partial uint DragQueryFileW(nint hDrop, uint iFile, char* lpszFile, uint cch);

    [LibraryImport("shell32.dll")]
    private static partial int DragQueryPoint(nint hDrop, Win32PointL* ppt);

    [LibraryImport("shell32.dll")]
    private static partial void DragFinish(nint hDrop);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll")]
    private static partial int GlobalUnlock(nint hMem);

    [LibraryImport("user32.dll")]
    private static partial int ScreenToClient(nint hWnd, Win32PointL* lpPoint);
}
