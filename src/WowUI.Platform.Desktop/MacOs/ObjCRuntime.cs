using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>Blittable CoreGraphics <c>CGPoint</c> structure (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CGPoint(double x, double y)
{
    public double X = x;
    public double Y = y;
}

/// <summary>Blittable CoreGraphics <c>CGSize</c> structure (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CGSize(double width, double height)
{
    public double Width = width;
    public double Height = height;
}

/// <summary>Blittable CoreGraphics <c>CGRect</c> structure (32 bytes on 64-bit macOS: <see cref="Origin"/> + <see cref="Size"/>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct CGRect(double x, double y, double width, double height)
{
    public CGPoint Origin = new(x, y);
    public CGSize Size = new(width, height);

    public readonly double X => Origin.X;
    public readonly double Y => Origin.Y;
    public readonly double Width => Size.Width;
    public readonly double Height => Size.Height;
}

/// <summary>Blittable Foundation <c>NSRange</c> structure (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct NSRange(nuint location, nuint length)
{
    public nuint Location = location;
    public nuint Length = length;
}

/// <summary>Blittable Metal <c>MTLOrigin</c> structure (24 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MtlOrigin(nuint x, nuint y, nuint z)
{
    public nuint X = x;
    public nuint Y = y;
    public nuint Z = z;
}

/// <summary>Blittable Metal <c>MTLSize</c> structure (24 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MtlSize(nuint width, nuint height, nuint depth)
{
    public nuint Width = width;
    public nuint Height = height;
    public nuint Depth = depth;
}

/// <summary>
/// Pure native, zero-external-dependency Objective-C runtime and Metal/AppKit/QuartzCore P/Invoke bindings
/// using <see cref="LibraryImportAttribute"/> against <c>/usr/lib/libobjc.A.dylib</c> (Native AOT safe).
/// </summary>
public static unsafe partial class ObjCRuntime
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";
    private const string AppKitFramework = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string QuartzCoreFramework = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";
    private const string FoundationFramework = "/System/Library/Frameworks/Foundation.framework/Foundation";
    private const string UserNotificationsFramework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";

    private static readonly ConcurrentDictionary<string, nint> s_selectorCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, nint> s_classCache = new(StringComparer.Ordinal);
    private static int s_frameworksLoaded;

    /// <summary>
    /// Returns true when the target macOS CPU architecture requires <c>objc_msgSend_stret</c>
    /// for returning a struct of <paramref name="structByteSize"/> bytes.
    /// On x86-64 System V ABI, structs larger than 16 bytes (such as 32-byte <see cref="CGRect"/>) are returned
    /// via a hidden pointer parameter through <c>objc_msgSend_stret</c>. On ARM64 (Apple Silicon),
    /// <c>objc_msgSend_stret</c> does not exist and all struct returns use <c>objc_msgSend</c>.
    /// </summary>
    public static bool UsesStructReturnTrampoline(Architecture architecture, int structByteSize)
        => architecture == Architecture.X64 && structByteSize > 16;

    /// <summary>Preloads Foundation, AppKit, QuartzCore, and Metal frameworks on macOS so Objective-C classes resolve.</summary>
    public static void EnsureFrameworksLoaded()
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (Interlocked.Exchange(ref s_frameworksLoaded, 1) != 0) return;

        _ = NativeLibrary.TryLoad(FoundationFramework, out _);
        _ = NativeLibrary.TryLoad(AppKitFramework, out _);
        _ = NativeLibrary.TryLoad(QuartzCoreFramework, out _);
        _ = NativeLibrary.TryLoad(MetalFramework, out _);
        _ = NativeLibrary.TryLoad(UserNotificationsFramework, out _);
    }

    /// <summary>Looks up and caches an Objective-C class pointer via <c>objc_getClass</c>.</summary>
    public static nint GetClass(string className)
    {
        ArgumentException.ThrowIfNullOrEmpty(className);
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }

        EnsureFrameworksLoaded();
        return s_classCache.GetOrAdd(className, static name =>
        {
            var maxBytes = Encoding.UTF8.GetByteCount(name) + 1;
            Span<byte> buf = maxBytes <= 128 ? stackalloc byte[maxBytes] : new byte[maxBytes];
            var written = Encoding.UTF8.GetBytes(name.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                return objc_getClass(p);
            }
        });
    }

    /// <summary>Registers and caches an Objective-C selector via <c>sel_registerName</c>.</summary>
    public static nint Sel(string selectorName)
    {
        ArgumentException.ThrowIfNullOrEmpty(selectorName);
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }

        return s_selectorCache.GetOrAdd(selectorName, static name =>
        {
            var maxBytes = Encoding.UTF8.GetByteCount(name) + 1;
            Span<byte> buf = maxBytes <= 128 ? stackalloc byte[maxBytes] : new byte[maxBytes];
            var written = Encoding.UTF8.GetBytes(name.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                return sel_registerName(p);
            }
        });
    }

    /// <summary>Allocates an autoreleased <c>NSString*</c> from a managed UTF-8 string.</summary>
    public static nint CreateNSString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var nsStringClass = GetClass("NSString");
        var selUtf8 = Sel("stringWithUTF8String:");
        var maxBytes = Encoding.UTF8.GetByteCount(text) + 1;
        if (maxBytes <= 512)
        {
            Span<byte> buf = stackalloc byte[maxBytes];
            var written = Encoding.UTF8.GetBytes(text.AsSpan(), buf);
            buf[written] = 0;
            fixed (byte* p = buf)
            {
                return SendIntPtr(nsStringClass, selUtf8, (nint)p);
            }
        }

        var heap = new byte[maxBytes];
        var len = Encoding.UTF8.GetBytes(text, 0, text.Length, heap, 0);
        heap[len] = 0;
        fixed (byte* p = heap)
        {
            return SendIntPtr(nsStringClass, selUtf8, (nint)p);
        }
    }

    /// <summary>Reads a managed <see cref="string"/> from an <c>NSString*</c> via <c>[str UTF8String]</c>.</summary>
    public static string? ReadNSString(nint nsString)
    {
        if (nsString == 0 || !OperatingSystem.IsMacOS()) return null;
        var utf8Ptr = SendIntPtr(nsString, Sel("UTF8String"));
        return utf8Ptr == 0 ? null : Marshal.PtrToStringUTF8(utf8Ptr);
    }

    /// <summary>Retains an Objective-C object (<c>[obj retain]</c>).</summary>
    public static nint Retain(nint obj)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }
        return obj != 0 ? SendIntPtr(obj, Sel("retain")) : 0;
    }

    /// <summary>Releases an Objective-C object (<c>[obj release]</c>).</summary>
    public static void Release(nint obj)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }
        if (obj != 0)
        {
            SendVoid(obj, Sel("release"));
        }
    }

    /// <summary>
    /// Invokes an Objective-C method returning <see cref="CGRect"/> (32 bytes), dispatching to
    /// <c>objc_msgSend_stret</c> on x64 and <c>objc_msgSend</c> on ARM64 (Apple Silicon).
    /// </summary>
    public static CGRect SendCGRect(nint receiver, nint selector)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }
        if (UsesStructReturnTrampoline(RuntimeInformation.ProcessArchitecture, sizeof(CGRect)))
        {
            objc_msgSend_stret_CGRect(out var rect, receiver, selector);
            return rect;
        }

        return objc_msgSend_CGRect(receiver, selector);
    }

    /// <summary>Pushes an Objective-C autorelease pool frame.</summary>
    public static nint PushAutoreleasePool()
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }
        return objc_autoreleasePoolPush();
    }

    /// <summary>Pops an Objective-C autorelease pool frame.</summary>
    public static void PopAutoreleasePool(nint pool)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Objective-C runtime calls require macOS.");
        }
        if (pool != 0)
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    /// <summary>Returns the default system <c>MTLDevice</c> via <c>MTLCreateSystemDefaultDevice()</c>.</summary>
    public static nint CreateSystemDefaultMetalDevice()
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Metal device creation requires macOS.");
        }

        EnsureFrameworksLoaded();
        return MTLCreateSystemDefaultDevice();
    }

    [LibraryImport(LibObjC)]
    private static partial nint objc_getClass(byte* name);

    [LibraryImport(LibObjC)]
    private static partial nint sel_registerName(byte* name);

    [LibraryImport(LibObjC)]
    internal static partial nint objc_allocateClassPair(nint superclass, byte* name, nuint extraBytes);

    [LibraryImport(LibObjC)]
    internal static partial void objc_registerClassPair(nint cls);

    [LibraryImport(LibObjC)]
    internal static partial byte class_addMethod(nint cls, nint name, nint imp, byte* types);

    [LibraryImport(LibObjC)]
    internal static partial nint object_getClass(nint obj);

    [LibraryImport(LibObjC)]
    private static partial nint objc_autoreleasePoolPush();

    [LibraryImport(LibObjC)]
    private static partial void objc_autoreleasePoolPop(nint pool);

    [LibraryImport(MetalFramework)]
    private static partial nint MTLCreateSystemDefaultDevice();

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nint arg1, byte arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nint arg1, nint arg2, nint arg3);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, CGSize arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtrBitmapRep(
        nint receiver,
        nint selector,
        nint planes,
        nint pixelsWide,
        nint pixelsHigh,
        nint bitsPerSample,
        nint samplesPerPixel,
        byte hasAlpha,
        byte isPlanar,
        nint colorSpaceName,
        nint bytesPerRow,
        nint bitsPerPixel);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nuint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nuint arg1, nuint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nuint arg1, nint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nint arg1, nuint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoidMetalBlitCopy(
        nint receiver,
        nint selector,
        nint sourceTexture,
        nuint sourceSlice,
        nuint sourceLevel,
        MtlOrigin sourceOrigin,
        MtlSize sourceSize,
        nint destinationBuffer,
        nuint destinationOffset,
        nuint destinationBytesPerRow,
        nuint destinationBytesPerImage);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, double arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, CGRect arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, CGRect arg1, nuint arg2, nuint arg3, byte arg4);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(nint receiver, nint selector, nuint arg1, nint arg2, nint arg3, byte arg4);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendIntPtr(
        nint receiver,
        nint selector,
        nuint eventType,
        CGPoint location,
        nuint modifierFlags,
        double timestamp,
        nint windowNumber,
        nint graphicsContext,
        short subtype,
        nint data1,
        nint data2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nuint arg1, nint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nint arg1, byte arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, byte arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, nuint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, double arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, CGSize arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint receiver, nint selector, CGRect arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial byte SendBool(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial byte SendBool(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial byte SendBool(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nint SendNInt(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial nuint SendNUInt(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial ushort SendUShort(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial double SendDouble(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial CGPoint SendCGPoint(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    internal static partial CGSize SendCGSize(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static partial CGRect objc_msgSend_CGRect(nint receiver, nint selector);

    [LibraryImport(LibObjC, EntryPoint = "objc_msgSend_stret")]
    private static partial void objc_msgSend_stret_CGRect(out CGRect result, nint receiver, nint selector);
}
