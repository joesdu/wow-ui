using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Native AOT-safe macOS clipboard implementing <see cref="IClipboard"/> via AppKit <c>NSPasteboard</c>
/// (<c>public.utf8-plain-text</c>) through <see cref="ObjCRuntime"/>.
/// </summary>
public sealed class MacOsClipboard : IClipboard
{
    /// <summary>Uniform Type Identifier for plain UTF-8 text on <c>NSPasteboard</c> (<c>NSPasteboardTypeString</c>).</summary>
    public const string PasteboardTypeUtf8String = "public.utf8-plain-text";

    public bool TryGetText(out string text)
    {
        text = string.Empty;
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return false;

            var typeStr = ObjCRuntime.CreateNSString(PasteboardTypeUtf8String);
            var nsText = ObjCRuntime.SendIntPtr(pb, ObjCRuntime.Sel("stringForType:"), typeStr);
            if (nsText == 0) return false;

            var decoded = ObjCRuntime.ReadNSString(nsText);
            if (decoded is null) return false;

            text = decoded;
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return false;

            _ = ObjCRuntime.SendNInt(pb, ObjCRuntime.Sel("clearContents"));
            var nsText = ObjCRuntime.CreateNSString(text);
            var typeStr = ObjCRuntime.CreateNSString(PasteboardTypeUtf8String);
            return ObjCRuntime.SendBool(pb, ObjCRuntime.Sel("setString:forType:"), nsText, typeStr) != 0;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    public bool Clear()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var pb = GetGeneralPasteboard();
            if (pb == 0) return false;

            _ = ObjCRuntime.SendNInt(pb, ObjCRuntime.Sel("clearContents"));
            return true;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    private static nint GetGeneralPasteboard()
    {
        var pbClass = ObjCRuntime.GetClass("NSPasteboard");
        return pbClass == 0 ? 0 : ObjCRuntime.SendIntPtr(pbClass, ObjCRuntime.Sel("generalPasteboard"));
    }
}
