using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WowUI.Core;
using static WowUI.Platform.Desktop.MacOs.ObjCRuntime;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>NSView hosting the Metal layer and the window's NSTextInputClient.</summary>
internal sealed unsafe partial class MacOsTextInputClient : IDisposable
{
    private static readonly NativeWindowRegistry<MacOsTextInputClient> Clients = new();
    private static nint s_viewClass;
    private readonly MacOsNativeWindow _window;
    private MacOsImeBridge Bridge => _window.ImeBridge;
    private LayoutRect _caret;
    private bool _command;
    private bool _delivered;
    private bool _disposed;
    internal nint View { get; }

    internal MacOsTextInputClient(MacOsNativeWindow window, double width, double height)
    {
        _window = window;
        if (s_viewClass == 0) s_viewClass = RegisterView();
        var view = SendIntPtr(SendIntPtr(s_viewClass, Sel("alloc")), Sel("initWithFrame:"), new CGRect(0, 0, width, height));
        if (view == 0) throw new InvalidOperationException("Could not create the AppKit content view.");
        View = view;
        Clients.RegisterOrReplace(view, this);
        SendVoid(window.NativeWindowHandle, Sel("setContentView:"), view);
        Release(view); // NSWindow now owns the view.
        _ = SendBool(window.NativeWindowHandle, Sel("makeFirstResponder:"), view);
    }

    internal bool HandleKey(nint ev)
    {
        var context = SendIntPtr(View, Sel("inputContext"));
        if (context == 0) return false;
        _command = _delivered = false;
        var handled = SendBool(context, Sel("handleEvent:"), ev) != 0;
        return _delivered || (handled && !_command);
    }

    internal void UpdateCaret(LayoutRect caret)
    {
        _caret = caret;
        if (!_disposed) SendVoid(SendIntPtr(View, Sel("inputContext")), Sel("invalidateCharacterCoordinates"));
    }

    internal void DiscardMarkedText()
    {
        if (_disposed) return;
        Bridge.HandleUnmarkText();
        SendVoid(SendIntPtr(View, Sel("inputContext")), Sel("discardMarkedText"));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clients.TryUnregister(View);
    }

    // All NSView construction and text input callbacks run on the AppKit main thread.
    private static nint RegisterView()
    {
        nint cls;
        fixed (byte* name = "WowUIMetalTextInputView"u8)
        {
            cls = objc_allocateClassPair(GetClass("NSView"), name, 0);
        }
        if (cls == 0) throw new InvalidOperationException("Could not allocate the AppKit text input class.");
        var protocol = objc_getProtocol("NSTextInputClient");
        if (protocol != 0) _ = class_addProtocol(cls, protocol);
        Add("acceptsFirstResponder", "c@:\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&Accepts);
        Add("keyDown:", "v@:@\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&KeyDown);
        Add("doCommandBySelector:", "v@::\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Command);
        Add("hasMarkedText", "c@:\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&HasMarkedText);
        Add("markedRange", "{_NSRange=QQ}@:\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, NSRange>)&MarkedRange);
        Add("selectedRange", "{_NSRange=QQ}@:\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, NSRange>)&SelectedRange);
        Add("setMarkedText:selectedRange:replacementRange:", "v@:@{_NSRange=QQ}{_NSRange=QQ}\0"u8,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, NSRange, NSRange, void>)&Mark);
        Add("insertText:replacementRange:", "v@:@{_NSRange=QQ}\0"u8,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, NSRange, void>)&Insert);
        Add("unmarkText", "v@:\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&Unmark);
        Add("validAttributesForMarkedText", "@@:\0"u8, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&Attributes);
        Add("attributedSubstringForProposedRange:actualRange:", "@@:{_NSRange=QQ}^{_NSRange=QQ}\0"u8,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, NSRange, NSRange*, nint>)&Substring);
        Add("characterIndexForPoint:", "Q@:{CGPoint=dd}\0"u8,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, CGPoint, nuint>)&IndexAtPoint);
        Add("firstRectForCharacterRange:actualRange:", "{CGRect={CGPoint=dd}{CGSize=dd}}@:{_NSRange=QQ}^{_NSRange=QQ}\0"u8,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, NSRange, NSRange*, CGRect>)&CaretRect);
        objc_registerClassPair(cls);
        return cls;

        void Add(string selector, ReadOnlySpan<byte> encoding, nint method)
        {
            fixed (byte* types = encoding)
            {
                if (class_addMethod(cls, Sel(selector), method, types) == 0)
                    throw new InvalidOperationException($"Cannot register {selector}.");
            }
        }
    }

    private static MacOsTextInputClient? Find(nint self) => Clients.TryGet(self, out var client) ? client : null;

    private static string ReadText(nint text)
    {
        if (text == 0) return string.Empty;
        if (SendBool(text, Sel("respondsToSelector:"), Sel("string")) != 0)
            text = SendIntPtr(text, Sel("string"));
        return ReadNSString(text) ?? string.Empty;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte Accepts(nint self, nint cmd) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyDown(nint self, nint cmd, nint ev)
    {
        // The window pump has already passed this key to the input context or the shortcut router.
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Command(nint self, nint cmd, nint selector)
    {
        if (Find(self) is { } client) client._command = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte HasMarkedText(nint self, nint cmd) => Find(self)?.Bridge.HasMarkedText == true ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static NSRange MarkedRange(nint self, nint cmd)
        => Find(self)?.Bridge is { HasMarkedText: true } bridge ? bridge.MarkedRange : new NSRange((nuint)nint.MaxValue, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static NSRange SelectedRange(nint self, nint cmd) => Find(self)?.Bridge.SelectedRange ?? default;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Mark(nint self, nint cmd, nint text, NSRange selection, NSRange replacement)
    {
        try
        {
            if (Find(self) is not { } client || !client.Bridge.IsTextInputActive) return;
            client._delivered = true;
            client.Bridge.HandleSetMarkedText(ReadText(text), (int)Math.Min(selection.Location, int.MaxValue),
                (int)Math.Min(selection.Length, int.MaxValue));
        }
        catch { /* Never unwind a managed event handler through AppKit. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Insert(nint self, nint cmd, nint text, NSRange replacement)
    {
        try
        {
            if (Find(self) is not { } client || !client.Bridge.IsTextInputActive) return;
            client._delivered = true;
            client.Bridge.HandleInsertText(ReadText(text));
        }
        catch { /* Never unwind a managed event handler through AppKit. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Unmark(nint self, nint cmd)
    {
        try { Find(self)?.Bridge.HandleUnmarkText(); }
        catch { /* Never unwind a managed event handler through AppKit. */ }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Attributes(nint self, nint cmd) => SendIntPtr(GetClass("NSArray"), Sel("array"));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Substring(nint self, nint cmd, NSRange range, NSRange* actual) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint IndexAtPoint(nint self, nint cmd, CGPoint point) => (nuint)nint.MaxValue;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static CGRect CaretRect(nint self, nint cmd, NSRange range, NSRange* actual)
    {
        if (Find(self) is not { } client) return default;
        if (actual != null) *actual = range;
        var frame = SendCGRect(client._window.NativeWindowHandle, Sel("frame"));
        return MacOsImeBridge.ComputeFirstRectForCharacterRange(client._caret, frame.X, frame.Y, client._window.LogicalHeight);
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getProtocol(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    private static partial byte class_addProtocol(nint cls, nint protocol);
}
