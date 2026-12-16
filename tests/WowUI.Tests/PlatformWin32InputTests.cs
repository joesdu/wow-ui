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
}
