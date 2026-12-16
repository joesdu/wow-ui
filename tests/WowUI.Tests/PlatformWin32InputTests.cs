using System.Runtime.CompilerServices;
using System.Text;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using Xunit;

namespace WowUI.Tests;

public sealed class PlatformWin32InputTests
{
    [Fact]
    public void NativeWindowRegistry_IsThreadSafeUnderConcurrentRegisterLookupAndUnregister()
    {
        var registry = new NativeWindowRegistry<object>();
        const int threadCount = 8;
        const int perThread = 1000;
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        var threads = new Thread[threadCount];
        for (var t = 0; t < threadCount; t++)
        {
            var workerId = t;
            threads[t] = new Thread(() =>
            {
                try
                {
                    var baseHandle = (workerId + 1) * 100_000;
                    for (var i = 0; i < perThread; i++)
                    {
                        var hwnd = (nint)(baseHandle + i);
                        var obj = new object();
                        Assert.True(registry.TryRegister(hwnd, obj));
                        Assert.True(registry.TryGet(hwnd, out var fetched));
                        Assert.Same(obj, fetched);
                        Assert.True(registry.TryUnregister(hwnd));
                        Assert.False(registry.TryGet(hwnd, out _));
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            });
            threads[t].Start();
        }

        foreach (var thread in threads) thread.Join();

        Assert.Empty(errors);
        Assert.Equal(0, registry.Count);
        Assert.False(registry.TryRegister(0, new object()));
    }

    [Theory]
    [InlineData(120, 1.0f)]
    [InlineData(-120, -1.0f)]
    [InlineData(240, 2.0f)]
    [InlineData(-240, -2.0f)]
    [InlineData(60, 0.5f)]
    [InlineData(-30, -0.25f)]
    public void DecodeWheelDelta_ExtractsSignedNotchesAccurately(short rawDelta, float expectedNotches)
    {
        var wParam = ((nuint)unchecked((ushort)rawDelta) << 16) | 0x0008u; // include MK_CONTROL in low word
        var (decodedRaw, notches) = Win32InputDecoder.DecodeWheelDelta(wParam);

        Assert.Equal(rawDelta, decodedRaw);
        Assert.Equal(expectedNotches, notches, precision: 4);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(640, 480)]
    [InlineData(-320, -180)]
    [InlineData(-1, 1024)]
    [InlineData(1920, -45)]
    public void DecodeSignedPoint_PreservesNegativeMultiMonitorCoordinates(short x, short y)
    {
        var lParam = (nint)(((uint)unchecked((ushort)y) << 16) | unchecked((ushort)x));
        var (dx, dy) = Win32InputDecoder.DecodeSignedPoint(lParam);

        Assert.Equal(x, dx);
        Assert.Equal(y, dy);
    }

    [Theory]
    [InlineData(1, true)]   // HTCLIENT
    [InlineData(2, false)]  // HTCAPTION
    [InlineData(10, false)] // HTLEFT
    [InlineData(11, false)] // HTRIGHT
    [InlineData(17, false)] // HTBOTTOMRIGHT
    public void IsClientAreaHitTest_ReturnsTrueOnlyForHtClient(short hitTest, bool expected)
    {
        var lParam = (nint)((0x0200u << 16) | unchecked((ushort)hitTest));
        Assert.Equal(expected, Win32InputDecoder.IsClientAreaHitTest(lParam));
    }

    [Fact]
    public void MapCursorResourceId_CoversAllCursorKinds()
    {
        Assert.Equal(Win32InputDecoder.IdcArrow, Win32InputDecoder.MapCursorResourceId(CursorKind.Default));
        Assert.Equal(Win32InputDecoder.IdcHand, Win32InputDecoder.MapCursorResourceId(CursorKind.Hand));
        Assert.Equal(Win32InputDecoder.IdcIBeam, Win32InputDecoder.MapCursorResourceId(CursorKind.Text));
        Assert.Equal(Win32InputDecoder.IdcCross, Win32InputDecoder.MapCursorResourceId(CursorKind.Crosshair));
        Assert.Equal(Win32InputDecoder.IdcWait, Win32InputDecoder.MapCursorResourceId(CursorKind.Wait));
        Assert.Equal(Win32InputDecoder.IdcNo, Win32InputDecoder.MapCursorResourceId(CursorKind.NotAllowed));
        Assert.Equal(Win32InputDecoder.IdcSizeNs, Win32InputDecoder.MapCursorResourceId(CursorKind.ResizeNS));
        Assert.Equal(Win32InputDecoder.IdcSizeWe, Win32InputDecoder.MapCursorResourceId(CursorKind.ResizeEW));
        Assert.Equal(Win32InputDecoder.IdcSizeNeSw, Win32InputDecoder.MapCursorResourceId(CursorKind.ResizeNESW));
        Assert.Equal(Win32InputDecoder.IdcSizeNwSe, Win32InputDecoder.MapCursorResourceId(CursorKind.ResizeNWSE));
        Assert.Equal(Win32InputDecoder.IdcSizeAll, Win32InputDecoder.MapCursorResourceId(CursorKind.Move));
    }

    [Fact]
    public void TryDecodeWmChar_HandlesAsciiCjkSurrogatePairsAndControlChars()
    {
        var pending = '\0';

        // Printable ASCII
        Assert.True(Win32InputDecoder.TryDecodeWmChar('A', ref pending, out var text));
        Assert.Equal("A", text);
        Assert.Equal('\0', pending);

        // Printable CJK BMP character
        Assert.True(Win32InputDecoder.TryDecodeWmChar('汉', ref pending, out text));
        Assert.Equal("汉", text);

        // UTF-16 surrogate pair: U+1F600 GRINNING FACE (0xD83D 0xDE00)
        Assert.False(Win32InputDecoder.TryDecodeWmChar(0xD83Du, ref pending, out text));
        Assert.Null(text);
        Assert.Equal('\uD83D', pending);

        Assert.True(Win32InputDecoder.TryDecodeWmChar(0xDE00u, ref pending, out text));
        Assert.Equal("😀", text);
        Assert.Equal('\0', pending);

        // Orphan low surrogate is ignored safely
        Assert.False(Win32InputDecoder.TryDecodeWmChar(0xDE00u, ref pending, out text));
        Assert.Null(text);

        // Interrupted high surrogate followed by normal char clears stale surrogate
        Assert.False(Win32InputDecoder.TryDecodeWmChar(0xD83Du, ref pending, out _));
        Assert.True(Win32InputDecoder.TryDecodeWmChar('z', ref pending, out text));
        Assert.Equal("z", text);
        Assert.Equal('\0', pending);

        // Control characters are filtered from TextInput
        foreach (var ctrl in new nuint[] { 0x08, 0x09, 0x0A, 0x0D, 0x1B, 0x7F })
        {
            Assert.False(Win32InputDecoder.TryDecodeWmChar(ctrl, ref pending, out text));
            Assert.Null(text);
        }
    }

    [Fact]
    public void DefaultWindowClassStyle_IncludesCsDblClksForWin32DoubleClickDelivery()
    {
        const uint expected = Win32InputDecoder.CsHRedraw
            | Win32InputDecoder.CsVRedraw
            | Win32InputDecoder.CsDblClks
            | Win32InputDecoder.CsOwnDc;

        Assert.Equal(expected, Win32InputDecoder.DefaultWindowClassStyle);
        Assert.NotEqual(0u, Win32InputDecoder.DefaultWindowClassStyle & Win32InputDecoder.CsDblClks);
        Assert.Equal(0x0008u, Win32InputDecoder.CsDblClks);
        Assert.Equal(0x0203u, Win32InputDecoder.WmLeftButtonDoubleClick);
    }

    [Theory]
    [InlineData(Win32InputDecoder.WmMouseMove, Win32PointerMessageKind.Move, 300, 150, 1.5f, 200f, 100f)]
    [InlineData(Win32InputDecoder.WmLeftButtonDown, Win32PointerMessageKind.LeftDown, 240, 120, 2.0f, 120f, 60f)]
    [InlineData(Win32InputDecoder.WmLeftButtonUp, Win32PointerMessageKind.LeftUp, 100, 50, 1.0f, 100f, 50f)]
    [InlineData(Win32InputDecoder.WmLeftButtonDoubleClick, Win32PointerMessageKind.LeftDoubleClick, 450, 300, 1.5f, 300f, 200f)]
    [InlineData(Win32InputDecoder.WmLeftButtonDoubleClick, Win32PointerMessageKind.LeftDoubleClick, -40, 80, 2.0f, -20f, 40f)]
    public void TryDecodePointerMessage_DecodesDoubleClickAndDpiScaledCoordinates(
        uint msg,
        Win32PointerMessageKind expectedKind,
        short px,
        short py,
        float scaleFactor,
        float expectedX,
        float expectedY)
    {
        var lParam = (nint)(((uint)unchecked((ushort)py) << 16) | unchecked((ushort)px));

        Assert.True(Win32InputDecoder.TryDecodePointerMessage(msg, lParam, scaleFactor, out var kind, out var lx, out var ly));
        Assert.Equal(expectedKind, kind);
        Assert.Equal(expectedX, lx, precision: 3);
        Assert.Equal(expectedY, ly, precision: 3);
    }

    [Fact]
    public void TryDecodePointerMessage_ReturnsFalseForNonPointerMessages()
    {
        Assert.False(Win32InputDecoder.TryDecodePointerMessage(0x0100u, 0, 1.0f, out var kind, out var lx, out var ly));
        Assert.Equal(Win32PointerMessageKind.None, kind);
        Assert.Equal(0f, lx);
        Assert.Equal(0f, ly);
    }

    [Fact]
    public void Win32ClipboardCodec_RoundTripsAsciiCjkEmojiAndHandlesEdgeCases()
    {
        Assert.Equal(13u, Win32ClipboardCodec.CfUnicodeText);
        Assert.Equal(0x0002u, Win32ClipboardCodec.GmemMoveable);

        const string sample = "WowUI 剪贴板 😀👨‍👩‍👧‍👦\r\nLine2";
        var byteCount = Win32ClipboardCodec.GetRequiredByteCount(sample.Length);
        Assert.Equal((nuint)((sample.Length + 1) * sizeof(char)), byteCount);

        var buffer = new char[sample.Length + 4];
        Array.Fill(buffer, 'X');
        var written = Win32ClipboardCodec.EncodeUtf16NullTerminated(sample.AsSpan(), buffer);
        Assert.Equal(sample.Length + 1, written);
        Assert.Equal('\0', buffer[sample.Length]);

        // Trailing garbage after NUL terminator must be ignored.
        Assert.Equal(sample, Win32ClipboardCodec.DecodeUtf16NullTerminated(buffer));

        // Empty string encodes single NUL and decodes to empty.
        var emptyBuf = new char[2];
        Assert.Equal(1, Win32ClipboardCodec.EncodeUtf16NullTerminated(ReadOnlySpan<char>.Empty, emptyBuf));
        Assert.Equal(string.Empty, Win32ClipboardCodec.DecodeUtf16NullTerminated(emptyBuf));

        // Unterminated bounded buffer decodes safely without reading past span bounds.
        Assert.Equal("ABC", Win32ClipboardCodec.DecodeUtf16NullTerminated(['A', 'B', 'C']));
        Assert.Equal(string.Empty, Win32ClipboardCodec.DecodeUtf16NullTerminated(ReadOnlySpan<char>.Empty));

        // Headless DesktopPlatformHost exposes deterministic InMemoryClipboard.
        using var host = new DesktopPlatformHost();
        Assert.False(host.Clipboard.TryGetText(out _));
        Assert.True(host.Clipboard.SetText(sample));
        Assert.True(host.Clipboard.TryGetText(out var roundTripped));
        Assert.Equal(sample, roundTripped);
        Assert.True(host.Clipboard.Clear());
        Assert.False(host.Clipboard.TryGetText(out _));
    }

    [Fact]
    public void Win32ImeStructs_MatchExactNativeImm32AbiSizes()
    {
        Assert.Equal(8, Unsafe.SizeOf<Win32ImePoint>());
        Assert.Equal(16, Unsafe.SizeOf<Win32ImeRect>());
        Assert.Equal(28, Unsafe.SizeOf<Win32CompositionForm>());
        Assert.Equal(32, Unsafe.SizeOf<Win32CandidateForm>());

        Assert.Equal(0x010Du, Win32ImeDecoder.WmImeStartComposition);
        Assert.Equal(0x010Eu, Win32ImeDecoder.WmImeEndComposition);
        Assert.Equal(0x010Fu, Win32ImeDecoder.WmImeComposition);
        Assert.Equal(0x0008u, Win32ImeDecoder.GcsCompStr);
        Assert.Equal(0x0080u, Win32ImeDecoder.GcsCursorPos);
        Assert.Equal(0x0800u, Win32ImeDecoder.GcsResultStr);
        Assert.Equal(0x0002u, Win32ImeDecoder.CfsPoint);
        Assert.Equal(0x0040u, Win32ImeDecoder.CfsCandidatePos);
        Assert.Equal(0x0080u, Win32ImeDecoder.CfsExclude);
    }

    [Fact]
    public void Win32ImeDecoder_DecodesFlagsUtf16BytesCursorAndDpiScaledCandidateForms()
    {
        // Flag classification: combined result + preedit + cursor, and zero cancel/clear.
        var combined = Win32ImeDecoder.ClassifyCompositionFlags(
            (nint)(Win32ImeDecoder.GcsResultStr | Win32ImeDecoder.GcsCompStr | Win32ImeDecoder.GcsCursorPos));
        Assert.True(combined.HasResultString);
        Assert.True(combined.HasCompositionString);
        Assert.True(combined.HasCursorPosition);
        Assert.False(combined.IsCancelOrClear);

        var cleared = Win32ImeDecoder.ClassifyCompositionFlags(0);
        Assert.True(cleared.IsCancelOrClear);
        Assert.False(cleared.HasResultString);
        Assert.False(cleared.HasCompositionString);

        // UTF-16LE byte decoding (CJK, surrogate-pair emoji, trailing NUL, odd trailing byte, empty).
        const string sample = "中文输入😀";
        var utf16Bytes = Encoding.Unicode.GetBytes(sample);
        Assert.Equal(sample, Win32ImeDecoder.DecodeCompositionString(utf16Bytes));

        var withTrailingNul = Encoding.Unicode.GetBytes(sample + "\0junk");
        Assert.Equal(sample, Win32ImeDecoder.DecodeCompositionString(withTrailingNul));

        var oddBytes = new byte[utf16Bytes.Length + 1];
        Array.Copy(utf16Bytes, oddBytes, utf16Bytes.Length);
        oddBytes[^1] = 0xAB;
        Assert.Equal(sample, Win32ImeDecoder.DecodeCompositionString(oddBytes));
        Assert.Equal(string.Empty, Win32ImeDecoder.DecodeCompositionString(ReadOnlySpan<byte>.Empty));

        // Cursor decoding: normal, upper-word flags masked, clamping, and negative IMM error fallback.
        Assert.Equal(2, Win32ImeDecoder.DecodeCompositionCursor(2, 5));
        Assert.Equal(3, Win32ImeDecoder.DecodeCompositionCursor(0x2000_0003, 5));
        Assert.Equal(5, Win32ImeDecoder.DecodeCompositionCursor(99, 5));
        Assert.Equal(5, Win32ImeDecoder.DecodeCompositionCursor(Win32ImeDecoder.ImmErrorNoData, 5));
        Assert.Equal(5, Win32ImeDecoder.DecodeCompositionCursor(Win32ImeDecoder.ImmErrorGeneral, 5));

        // DPI-scaled COMPOSITIONFORM (CFS_POINT) and CANDIDATEFORM (CFS_EXCLUDE).
        var caretRect = new LayoutRect(X: 100f, Y: 50f, Width: 2f, Height: 20f);
        Win32ImeDecoder.CreateImeForms(caretRect, scaleFactor: 1.5f, out var comp, out var cand);

        Assert.Equal(Win32ImeDecoder.CfsPoint, comp.Style);
        Assert.Equal(150, comp.CurrentPos.X);
        Assert.Equal(75, comp.CurrentPos.Y);
        Assert.Equal(150, comp.Area.Left);
        Assert.Equal(75, comp.Area.Top);
        Assert.Equal(153, comp.Area.Right);
        Assert.Equal(105, comp.Area.Bottom);

        Assert.Equal(0u, cand.Index);
        Assert.Equal(Win32ImeDecoder.CfsExclude, cand.Style);
        Assert.Equal(150, cand.CurrentPos.X);
        Assert.Equal(75, cand.CurrentPos.Y);
        Assert.Equal(150, cand.Area.Left);
        Assert.Equal(75, cand.Area.Top);
        Assert.Equal(153, cand.Area.Right);
        Assert.Equal(105, cand.Area.Bottom);

        // Headless DesktopPlatformHost exposes deterministic InMemoryImeBridge.
        using var host = new DesktopPlatformHost();
        Assert.IsType<InMemoryImeBridge>(host.ImeBridge);
        host.ImeBridge.BeginTextInput(caretRect);
        Assert.True(host.ImeBridge.IsTextInputActive);
        Assert.Equal(caretRect, host.ImeBridge.CaretRect);
        host.ImeBridge.EndTextInput();
        Assert.False(host.ImeBridge.IsTextInputActive);
    }

    [Fact]
    public void Win32ImeDecoder_FiltersSetContextAndComputesDefWindowProcForwardingSafely()
    {
        // 1. WM_IME_SETCONTEXT: clears bit 31 (ISC_SHOWUICOMPOSITIONWINDOW) cleanly without x64 sign-extension when inline renderer active.
        var allBits = unchecked((nint)0x0000_0000_8000_000Fu);
        Assert.Equal(allBits, Win32ImeDecoder.FilterSetContextLParam(allBits, hasInlinePreeditRenderer: false));
        Assert.Equal((nint)0x0000_0000_0000_000Fu, Win32ImeDecoder.FilterSetContextLParam(allBits, hasInlinePreeditRenderer: true));
        Assert.Equal(0x0281u, Win32ImeDecoder.WmImeSetContext);

        // 2. GCS_CURSORPOS-only flag is recognized distinctly from cancel (lParam == 0).
        var cursorOnly = Win32ImeDecoder.ClassifyCompositionFlags((nint)Win32ImeDecoder.GcsCursorPos);
        Assert.True(cursorOnly.HasCursorPosition);
        Assert.False(cursorOnly.HasCompositionString);
        Assert.False(cursorOnly.HasResultString);
        Assert.False(cursorOnly.IsCancelOrClear);

        // 3. Inline preedit active + GCS_COMPSTR|GCS_COMPATTR|GCS_COMPCLAUSE|GCS_CURSORPOS delivered -> must NOT leak attr/clause to DefWindowProcW.
        var compWithAttrs = (nint)(Win32ImeDecoder.GcsCompStr | Win32ImeDecoder.GcsCompAttr | Win32ImeDecoder.GcsCompClause | Win32ImeDecoder.GcsCursorPos);
        Win32ImeDecoder.ComputeCompositionForwardFlags(
            compWithAttrs,
            hasInlinePreeditRenderer: true,
            deliveredResult: false,
            deliveredComposition: true,
            deliveredCancel: false,
            out var forward,
            out var fwdLParam);
        Assert.False(forward);
        Assert.Equal(0, fwdLParam);

        // 4. Inline preedit active + GCS_RESULTSTR present but NOT delivered (e.g. failed IMM read or no commit handler) -> forward ONLY GCS_RESULTSTR.
        var resultAndComp = (nint)(Win32ImeDecoder.GcsResultStr | Win32ImeDecoder.GcsCompStr | Win32ImeDecoder.GcsCompAttr);
        Win32ImeDecoder.ComputeCompositionForwardFlags(
            resultAndComp,
            hasInlinePreeditRenderer: true,
            deliveredResult: false,
            deliveredComposition: true,
            deliveredCancel: false,
            out forward,
            out fwdLParam);
        Assert.True(forward);
        Assert.Equal((nint)Win32ImeDecoder.GcsResultStr, fwdLParam);

        // 5. Inline preedit active + GCS_RESULTSTR delivered -> must NOT forward (even if handler unsubscribed during callback).
        Win32ImeDecoder.ComputeCompositionForwardFlags(
            resultAndComp,
            hasInlinePreeditRenderer: true,
            deliveredResult: true,
            deliveredComposition: true,
            deliveredCancel: false,
            out forward,
            out fwdLParam);
        Assert.False(forward);

        // 6. Non-inline (e.g. BeginTextInput only, no CompositionUpdated) + no commit delivery -> forwards unmodified lParam so OS composition UI & WM_CHAR work.
        Win32ImeDecoder.ComputeCompositionForwardFlags(
            compWithAttrs,
            hasInlinePreeditRenderer: false,
            deliveredResult: false,
            deliveredComposition: false,
            deliveredCancel: false,
            out forward,
            out fwdLParam);
        Assert.True(forward);
        Assert.Equal(compWithAttrs, fwdLParam);

        // 7. Non-inline + commit-only listener delivered GCS_RESULTSTR -> strips GCS_RESULTSTR while keeping remaining bits for OS UI.
        Win32ImeDecoder.ComputeCompositionForwardFlags(
            resultAndComp,
            hasInlinePreeditRenderer: false,
            deliveredResult: true,
            deliveredComposition: false,
            deliveredCancel: false,
            out forward,
            out fwdLParam);
        Assert.True(forward);
        Assert.Equal((nint)(Win32ImeDecoder.GcsCompStr | Win32ImeDecoder.GcsCompAttr), fwdLParam);
    }

    [Fact]
    public void Win32CallbackExceptionTrap_CapturesFirstExceptionAndRethrowsWithStackTrace()
    {
        var trap = new Win32CallbackExceptionTrap();
        Assert.False(trap.HasPending);
        trap.ThrowIfCaptured(); // no-op when empty

        static void ThrowFirst() => throw new InvalidOperationException("first-callback-error");
        static void ThrowSecond() => throw new ArgumentException("second-callback-error");

        try { ThrowFirst(); } catch (Exception ex) { trap.Capture(ex); }
        try { ThrowSecond(); } catch (Exception ex) { trap.Capture(ex); }

        Assert.True(trap.HasPending);
        var rethrown = Assert.Throws<InvalidOperationException>(() => trap.ThrowIfCaptured());
        Assert.Equal("first-callback-error", rethrown.Message);
        Assert.Contains(nameof(ThrowFirst), rethrown.StackTrace ?? string.Empty, StringComparison.Ordinal);

        // Cleared after rethrow.
        Assert.False(trap.HasPending);
        trap.ThrowIfCaptured();
    }
}
