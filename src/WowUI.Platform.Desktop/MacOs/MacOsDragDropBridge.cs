using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Pure C# macOS Cocoa <c>NSDraggingDestination</c> protocol mapping helpers (unit-testable headless on all platforms).
/// </summary>
public static class MacOsDragDropMapper
{
    // NSDragOperation constants (<AppKit/NSDragging.h>)
    public const nuint DragOperationNone = 0u;
    public const nuint DragOperationCopy = 1u;
    public const nuint DragOperationLink = 2u;
    public const nuint DragOperationGeneric = 4u;
    public const nuint DragOperationMove = 16u;

    /// <summary>AppKit <c>NSPasteboardTypeFileURL</c> uniform type identifier.</summary>
    public const string PasteboardTypeFileUrl = "public.file-url";

    /// <summary>AppKit <c>NSPasteboardTypeString</c> uniform type identifier.</summary>
    public const string PasteboardTypeString = "public.utf8-plain-text";

    /// <summary>Converts AppKit <c>NSDragOperation</c> mask to WowUI <see cref="DragDropEffect"/>.</summary>
    public static DragDropEffect ToDragDropEffect(nuint nsOperations)
    {
        var effect = DragDropEffect.None;
        if ((nsOperations & (DragOperationCopy | DragOperationGeneric)) != 0) effect |= DragDropEffect.Copy;
        if ((nsOperations & DragOperationMove) != 0) effect |= DragDropEffect.Move;
        if ((nsOperations & DragOperationLink) != 0) effect |= DragDropEffect.Link;
        return effect;
    }

    /// <summary>Converts WowUI <see cref="DragDropEffect"/> to AppKit <c>NSDragOperation</c>.</summary>
    public static nuint FromDragDropEffect(DragDropEffect effect)
    {
        nuint op = DragOperationNone;
        if ((effect & DragDropEffect.Copy) != 0) op |= DragOperationCopy;
        if ((effect & DragDropEffect.Move) != 0) op |= DragOperationMove;
        if ((effect & DragDropEffect.Link) != 0) op |= DragOperationLink;
        return op;
    }

    /// <summary>
    /// Converts a Cocoa bottom-left <c>NSDraggingInfo.draggingLocation</c> point in window points into
    /// top-left WowUI logical client coordinates.
    /// </summary>
    public static (float LogicalX, float LogicalY) CocoaDraggingLocationToLogical(CGPoint draggingLocation, double contentHeight)
        => MacOsKeyMap.CocoaPointToLogical(draggingLocation, Math.Max(1.0, contentHeight));
}

/// <summary>
/// Pure Native AOT macOS Cocoa <c>NSDraggingDestination</c> bridge registering a lightweight Objective-C
/// <c>NSWindow</c> delegate (<c>WowUIDragDropDelegate : NSObject</c>) and <c>[NSWindow registerForDraggedTypes:]</c>
/// without replacing the window's Metal-hosted <c>contentView</c>.
/// </summary>
public sealed unsafe class MacOsDragDropBridge : IDisposable
{
    private static readonly NativeWindowRegistry<MacOsDragDropBridge> s_delegates = new();
    private static readonly Lock s_classLock = new();
    private static nint s_delegateClass;

    private readonly MacOsNativeWindow _window;
    private nint _nsWindow;
    private nint _delegateObj;
    private DragDataTransfer? _activeData;
    private bool _disposed;

    private MacOsDragDropBridge(MacOsNativeWindow window, nint nsWindow, nint delegateObj)
    {
        _window = window;
        _nsWindow = nsWindow;
        _delegateObj = delegateObj;
    }

    /// <summary>Attaches <c>NSDraggingDestination</c> support to <paramref name="window"/> on macOS.</summary>
    [SupportedOSPlatform("macos")]
    public static MacOsDragDropBridge? TryAttach(MacOsNativeWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsMacOS() || window.NativeWindowHandle == 0)
        {
            return null;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var cls = EnsureDelegateClassRegistered();
            if (cls == 0) return null;

            var allocated = ObjCRuntime.SendIntPtr(cls, ObjCRuntime.Sel("alloc"));
            var delegateObj = allocated != 0 ? ObjCRuntime.SendIntPtr(allocated, ObjCRuntime.Sel("init")) : 0;
            if (delegateObj == 0) return null;

            var bridge = new MacOsDragDropBridge(window, window.NativeWindowHandle, delegateObj);
            s_delegates.RegisterOrReplace(delegateObj, bridge);

            ObjCRuntime.SendVoid(window.NativeWindowHandle, ObjCRuntime.Sel("setDelegate:"), delegateObj);

            var types = stackalloc nint[2];
            types[0] = ObjCRuntime.CreateNSString(MacOsDragDropMapper.PasteboardTypeFileUrl);
            types[1] = ObjCRuntime.CreateNSString(MacOsDragDropMapper.PasteboardTypeString);
            var nsArrayClass = ObjCRuntime.GetClass("NSArray");
            var typesArray = ObjCRuntime.SendIntPtr(nsArrayClass, ObjCRuntime.Sel("arrayWithObjects:count:"), (nint)types, (nint)2);
            if (typesArray != 0)
            {
                ObjCRuntime.SendVoid(window.NativeWindowHandle, ObjCRuntime.Sel("registerForDraggedTypes:"), typesArray);
            }

            return bridge;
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
        _activeData = null;

        if (_delegateObj != 0)
        {
            _ = s_delegates.TryUnregister(_delegateObj);
        }

        if (OperatingSystem.IsMacOS())
        {
            var pool = ObjCRuntime.PushAutoreleasePool();
            try
            {
                if (_nsWindow != 0)
                {
                    ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("unregisterDraggedTypes"));
                    ObjCRuntime.SendVoid(_nsWindow, ObjCRuntime.Sel("setDelegate:"), (nint)0);
                    _nsWindow = 0;
                }
                if (_delegateObj != 0)
                {
                    ObjCRuntime.Release(_delegateObj);
                    _delegateObj = 0;
                }
            }
            finally
            {
                ObjCRuntime.PopAutoreleasePool(pool);
            }
        }
    }

    [SupportedOSPlatform("macos")]
    private nuint HandleDraggingEnteredOrUpdated(nint sender, ExternalDragPhase phase)
    {
        if (_disposed || sender == 0) return MacOsDragDropMapper.DragOperationNone;

        var srcOps = ObjCRuntime.SendNUInt(sender, ObjCRuntime.Sel("draggingSourceOperationMask"));
        var allowed = MacOsDragDropMapper.ToDragDropEffect(srcOps);
        if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

        var data = phase == ExternalDragPhase.Enter || _activeData is null
            ? ExtractPasteboardData(sender, allowed)
            : _activeData;
        data.AllowedEffects = allowed;
        _activeData = data;

        var loc = ObjCRuntime.SendCGPoint(sender, ObjCRuntime.Sel("draggingLocation"));
        var (lx, ly) = MacOsDragDropMapper.CocoaDraggingLocationToLogical(loc, _window.LogicalHeight);
        var args = new ExternalDragEventArgs(phase, lx, ly, data);
        _window.RaiseExternalDragDrop(args);

        var applied = args.ResultEffect & allowed;
        return MacOsDragDropMapper.FromDragDropEffect(applied);
    }

    [SupportedOSPlatform("macos")]
    private void HandleDraggingExited()
    {
        if (_disposed) return;
        var data = _activeData ?? new DragDataTransfer(DragDropOrigin.ExternalOs);
        _activeData = null;
        _window.RaiseExternalDragDrop(new ExternalDragEventArgs(ExternalDragPhase.Leave, 0f, 0f, data));
    }

    [SupportedOSPlatform("macos")]
    private byte HandlePerformDragOperation(nint sender)
    {
        if (_disposed || sender == 0) return 0;

        var srcOps = ObjCRuntime.SendNUInt(sender, ObjCRuntime.Sel("draggingSourceOperationMask"));
        var allowed = MacOsDragDropMapper.ToDragDropEffect(srcOps);
        if (allowed == DragDropEffect.None) allowed = DragDropEffect.Copy;

        var data = ExtractPasteboardData(sender, allowed);
        _activeData = null;

        var loc = ObjCRuntime.SendCGPoint(sender, ObjCRuntime.Sel("draggingLocation"));
        var (lx, ly) = MacOsDragDropMapper.CocoaDraggingLocationToLogical(loc, _window.LogicalHeight);
        var args = new ExternalDragEventArgs(ExternalDragPhase.Drop, lx, ly, data);
        _window.RaiseExternalDragDrop(args);

        return args.ResultEffect != DragDropEffect.None ? (byte)1 : (byte)0;
    }

    [SupportedOSPlatform("macos")]
    private static DragDataTransfer ExtractPasteboardData(nint draggingInfo, DragDropEffect allowed)
    {
        var pasteboard = ObjCRuntime.SendIntPtr(draggingInfo, ObjCRuntime.Sel("draggingPasteboard"));
        if (pasteboard == 0)
        {
            return new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowed);
        }

        var files = new List<DroppedFile>(4);
        var items = ObjCRuntime.SendIntPtr(pasteboard, ObjCRuntime.Sel("pasteboardItems"));
        if (items != 0)
        {
            var count = ObjCRuntime.SendNUInt(items, ObjCRuntime.Sel("count"));
            var fileUrlType = ObjCRuntime.CreateNSString(MacOsDragDropMapper.PasteboardTypeFileUrl);
            var selObjAtIdx = ObjCRuntime.Sel("objectAtIndex:");
            var selStringForType = ObjCRuntime.Sel("stringForType:");
            var selUrlWithStr = ObjCRuntime.Sel("URLWithString:");
            var selPath = ObjCRuntime.Sel("path");
            var nsUrlClass = ObjCRuntime.GetClass("NSURL");

            for (nuint i = 0; i < count; i++)
            {
                var item = ObjCRuntime.SendIntPtr(items, selObjAtIdx, i);
                if (item == 0) continue;

                var urlStrObj = ObjCRuntime.SendIntPtr(item, selStringForType, fileUrlType);
                if (urlStrObj == 0) continue;

                var nsUrl = ObjCRuntime.SendIntPtr(nsUrlClass, selUrlWithStr, urlStrObj);
                var pathObj = nsUrl != 0 ? ObjCRuntime.SendIntPtr(nsUrl, selPath) : 0;
                var localPath = ObjCRuntime.ReadNSString(pathObj);
                if (!string.IsNullOrWhiteSpace(localPath))
                {
                    files.Add(DroppedFile.FromLocalPath(localPath));
                }
            }
        }

        var strType = ObjCRuntime.CreateNSString(MacOsDragDropMapper.PasteboardTypeString);
        var plainTextObj = ObjCRuntime.SendIntPtr(pasteboard, ObjCRuntime.Sel("stringForType:"), strType);
        var plainText = ObjCRuntime.ReadNSString(plainTextObj);

        var dt = new DragDataTransfer(DragDropOrigin.ExternalOs, NodeId.None, allowed, files);
        if (!string.IsNullOrEmpty(plainText))
        {
            dt.SetData(DragDataTransfer.TextPlainFormat, plainText);
        }
        return dt;
    }

    [SupportedOSPlatform("macos")]
    private static nint EnsureDelegateClassRegistered()
    {
        lock (s_classLock)
        {
            if (s_delegateClass != 0) return s_delegateClass;

            var nsObject = ObjCRuntime.GetClass("NSObject");
            if (nsObject == 0) return 0;

            var classNameBytes = Encoding.UTF8.GetBytes("WowUIDragDropDelegate\0");
            fixed (byte* pName = classNameBytes)
            {
                var cls = ObjCRuntime.objc_allocateClassPair(nsObject, pName, 0);
                if (cls == 0)
                {
                    s_delegateClass = ObjCRuntime.GetClass("WowUIDragDropDelegate");
                    return s_delegateClass;
                }

                AddMethod(cls, "draggingEntered:", "Q@:@", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nuint>)&OnDraggingEntered);
                AddMethod(cls, "draggingUpdated:", "Q@:@", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nuint>)&OnDraggingUpdated);
                AddMethod(cls, "draggingExited:", "v@:@", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnDraggingExited);
                AddMethod(cls, "performDragOperation:", "B@:@", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)&OnPerformDragOperation);

                ObjCRuntime.objc_registerClassPair(cls);
                s_delegateClass = cls;
                return cls;
            }
        }
    }

    [SupportedOSPlatform("macos")]
    private static void AddMethod(nint cls, string selectorName, string typeEncoding, nint imp)
    {
        var encBytes = Encoding.UTF8.GetBytes(typeEncoding + "\0");
        fixed (byte* pEnc = encBytes)
        {
            _ = ObjCRuntime.class_addMethod(cls, ObjCRuntime.Sel(selectorName), imp, pEnc);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint OnDraggingEntered(nint self, nint _cmd, nint sender)
    {
        try
        {
            if (OperatingSystem.IsMacOS() && s_delegates.TryGet(self, out var bridge) && bridge is not null)
            {
                return bridge.HandleDraggingEnteredOrUpdated(sender, ExternalDragPhase.Enter);
            }
        }
        catch { /* Never propagate managed exceptions across Objective-C ABI boundaries. */ }
        return MacOsDragDropMapper.DragOperationNone;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint OnDraggingUpdated(nint self, nint _cmd, nint sender)
    {
        try
        {
            if (OperatingSystem.IsMacOS() && s_delegates.TryGet(self, out var bridge) && bridge is not null)
            {
                return bridge.HandleDraggingEnteredOrUpdated(sender, ExternalDragPhase.Over);
            }
        }
        catch { /* Never propagate managed exceptions across Objective-C ABI boundaries. */ }
        return MacOsDragDropMapper.DragOperationNone;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDraggingExited(nint self, nint _cmd, nint sender)
    {
        try
        {
            if (OperatingSystem.IsMacOS() && s_delegates.TryGet(self, out var bridge) && bridge is not null)
            {
                bridge.HandleDraggingExited();
            }
        }
        catch { /* Never propagate managed exceptions across Objective-C ABI boundaries. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnPerformDragOperation(nint self, nint _cmd, nint sender)
    {
        try
        {
            if (OperatingSystem.IsMacOS() && s_delegates.TryGet(self, out var bridge) && bridge is not null)
            {
                return bridge.HandlePerformDragOperation(sender);
            }
        }
        catch { /* Never propagate managed exceptions across Objective-C ABI boundaries. */ }
        return 0;
    }
}
