using System.Runtime.InteropServices;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>Optional test/native adapter over iOS <c>UIPasteboard.generalPasteboard</c>.</summary>
public interface IIosClipboardAdapter
{
    bool TryGetString(out string text);
    bool SetString(string text);
    bool Clear();
}

/// <summary>
/// iOS <c>UIPasteboard</c> implementation of <see cref="IClipboard"/> using pure-native Objective-C runtime
/// messaging via <see cref="IosObjcRuntime"/> when running on iOS, and a deterministic in-memory fallback off-iOS.
/// </summary>
public sealed class IosClipboard : IClipboard
{
    private readonly IIosClipboardAdapter? _adapter;
    private readonly InMemoryClipboard _fallback = new();

    public IosClipboard(IIosClipboardAdapter? adapter = null)
    {
        _adapter = adapter;
    }

    /// <summary>True when executing live Objective-C <c>UIPasteboard.generalPasteboard</c> calls on iOS.</summary>
    public bool UsesNativePasteboard => _adapter is null && OperatingSystem.IsIOS();

    /// <inheritdoc />
    public bool TryGetText(out string text)
    {
        if (_adapter is not null)
        {
            return _adapter.TryGetString(out text);
        }

        if (OperatingSystem.IsIOS())
        {
            return TryGetNativePasteboardString(out text);
        }

        return _fallback.TryGetText(out text);
    }

    /// <inheritdoc />
    public bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_adapter is not null)
        {
            return _adapter.SetString(text);
        }

        if (OperatingSystem.IsIOS())
        {
            return SetNativePasteboardString(text);
        }

        return _fallback.SetText(text);
    }

    /// <inheritdoc />
    public bool Clear()
    {
        if (_adapter is not null)
        {
            return _adapter.Clear();
        }

        if (OperatingSystem.IsIOS())
        {
            return ClearNativePasteboard();
        }

        return _fallback.Clear();
    }

    private static bool TryGetNativePasteboardString(out string text)
    {
        text = string.Empty;
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var pasteboard = GetGeneralPasteboard();
            if (pasteboard == 0)
            {
                return false;
            }

            var nsString = IosObjcRuntime.MsgSendNint(pasteboard, IosObjcRuntime.RegisterSelector("string"));
            if (nsString == 0)
            {
                return false;
            }

            var utf8Ptr = IosObjcRuntime.MsgSendUtf8Pointer(nsString, IosObjcRuntime.RegisterSelector("UTF8String"));
            if (utf8Ptr == 0)
            {
                return false;
            }

            text = Marshal.PtrToStringUTF8(utf8Ptr) ?? string.Empty;
            return true;
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static bool SetNativePasteboardString(string text)
    {
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var pasteboard = GetGeneralPasteboard();
            var nsStringClass = IosObjcRuntime.GetClass("NSString");
            if (pasteboard == 0 || nsStringClass == 0)
            {
                return false;
            }

            var nsString = IosObjcRuntime.MsgSendNintUtf8(
                nsStringClass,
                IosObjcRuntime.RegisterSelector("stringWithUTF8String:"),
                text);
            if (nsString == 0)
            {
                return false;
            }

            IosObjcRuntime.MsgSendVoidNint(pasteboard, IosObjcRuntime.RegisterSelector("setString:"), nsString);
            return true;
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static bool ClearNativePasteboard()
    {
        var pool = IosObjcRuntime.AutoreleasePoolPush();
        try
        {
            var pasteboard = GetGeneralPasteboard();
            if (pasteboard == 0)
            {
                return false;
            }

            // UIPasteboard.setString: rejects nil with NSInvalidArgumentException; clear via setItems:@[].
            var arrayCls = IosObjcRuntime.GetClass("NSArray");
            var emptyArray = arrayCls != 0 ? IosObjcRuntime.MsgSendNint(arrayCls, IosObjcRuntime.RegisterSelector("array")) : 0;
            if (emptyArray == 0)
            {
                return false;
            }

            IosObjcRuntime.MsgSendVoidNint(pasteboard, IosObjcRuntime.RegisterSelector("setItems:"), emptyArray);
            return true;
        }
        finally
        {
            IosObjcRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static nint GetGeneralPasteboard()
    {
        var cls = IosObjcRuntime.GetClass("UIPasteboard");
        return cls != 0
            ? IosObjcRuntime.MsgSendNint(cls, IosObjcRuntime.RegisterSelector("generalPasteboard"))
            : 0;
    }
}
