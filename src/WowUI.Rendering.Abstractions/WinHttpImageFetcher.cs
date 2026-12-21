using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WowUI.Rendering.Abstractions;

/// <summary>
/// Zero-reflection, Native AOT-friendly Windows HTTP/HTTPS fetcher backed by OS-native <c>winhttp.dll</c>.
/// Avoids rooting the ~2.9 MB managed <c>SocketsHttpHandler</c>/<c>SslStream</c>/X509 stack in Windows Native AOT
/// executables while supporting HTTP/1.1, HTTP/2, TLS 1.3, redirects, and Windows system proxy automatically.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WinHttpImageFetcher
{
    private const uint WinHttpAccessTypeDefaultProxy = 0u;
    private const uint WinHttpAccessTypeAutomaticProxy = 4u;
    private const uint WinHttpFlagSecure = 0x00800000u;
    private const uint WinHttpQueryStatusCode = 19u;
    private const uint WinHttpQueryFlagNumber = 0x20000000u;
    private const int MaxResponseBytes = 64 * 1024 * 1024;

    public static ValueTask<byte[]> FetchBytesAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<byte[]>(cancellationToken);
        }

        return new ValueTask<byte[]>(Task.Run(() => FetchBytesSync(uri, cancellationToken), cancellationToken));
    }

    private static byte[] FetchBytesSync(Uri uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var host = uri.IdnHost;
        var port = (ushort)(uri.Port > 0 ? uri.Port : (isHttps ? 443 : 80));
        var pathAndQuery = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;

        var session = WinHttpOpen("WowUI/0.1", WinHttpAccessTypeAutomaticProxy, null, null, 0u);
        if (session == 0)
        {
            session = WinHttpOpen("WowUI/0.1", WinHttpAccessTypeDefaultProxy, null, null, 0u);
        }
        if (session == 0)
        {
            throw new IOException($"WinHttpOpen failed (Win32 error {Marshal.GetLastPInvokeError()}).");
        }

        nint connect = 0;
        nint request = 0;
        try
        {
            _ = WinHttpSetTimeouts(session, 15_000, 15_000, 30_000, 30_000);

            connect = WinHttpConnect(session, host, port, 0u);
            if (connect == 0)
            {
                throw new IOException($"WinHttpConnect failed for '{host}:{port}' (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            request = WinHttpOpenRequest(
                connect,
                "GET",
                pathAndQuery,
                null,
                null,
                0,
                isHttps ? WinHttpFlagSecure : 0u);
            if (request == 0)
            {
                throw new IOException($"WinHttpOpenRequest failed for '{uri}' (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!WinHttpSendRequest(request, null, 0u, 0, 0u, 0u, 0))
            {
                throw new IOException($"WinHttpSendRequest failed for '{uri}' (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            if (!WinHttpReceiveResponse(request, 0))
            {
                throw new IOException($"WinHttpReceiveResponse failed for '{uri}' (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            uint statusCode = 0;
            uint statusSize = sizeof(uint);
            uint headerIndex = 0;
            if (!WinHttpQueryHeaders(
                    request,
                    WinHttpQueryStatusCode | WinHttpQueryFlagNumber,
                    null,
                    ref statusCode,
                    ref statusSize,
                    ref headerIndex))
            {
                throw new IOException($"WinHttpQueryHeaders(status) failed for '{uri}' (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            if (statusCode < 200u || statusCode >= 300u)
            {
                throw new IOException($"HTTP {statusCode} while fetching image '{uri}'.");
            }

            using var ms = new MemoryStream(16 * 1024);
            var buffer = new byte[16 * 1024];

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                uint available = 0;
                if (!WinHttpQueryDataAvailable(request, ref available))
                {
                    throw new IOException($"WinHttpQueryDataAvailable failed for '{uri}' (Win32 error {Marshal.GetLastPInvokeError()}).");
                }

                if (available == 0)
                {
                    break;
                }

                var toRead = (uint)Math.Min(available, (uint)buffer.Length);
                uint bytesRead = 0;
                unsafe
                {
                    fixed (byte* pBuf = buffer)
                    {
                        if (!WinHttpReadData(request, (nint)pBuf, toRead, ref bytesRead))
                        {
                            throw new IOException($"WinHttpReadData failed for '{uri}' (Win32 error {Marshal.GetLastPInvokeError()}).");
                        }
                    }
                }

                if (bytesRead == 0)
                {
                    break;
                }

                if (ms.Length + bytesRead > MaxResponseBytes)
                {
                    throw new IOException($"Image response for '{uri}' exceeded {MaxResponseBytes} byte limit.");
                }

                ms.Write(buffer, 0, (int)bytesRead);
            }

            return ms.ToArray();
        }
        finally
        {
            if (request != 0) _ = WinHttpCloseHandle(request);
            if (connect != 0) _ = WinHttpCloseHandle(connect);
            if (session != 0) _ = WinHttpCloseHandle(session);
        }
    }

    [LibraryImport("winhttp.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint WinHttpOpen(
        string? agent,
        uint accessType,
        string? proxyName,
        string? proxyBypass,
        uint flags);

    [LibraryImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpSetTimeouts(
        nint handle,
        int resolveTimeout,
        int connectTimeout,
        int sendTimeout,
        int receiveTimeout);

    [LibraryImport("winhttp.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint WinHttpConnect(
        nint hSession,
        string serverName,
        ushort serverPort,
        uint reserved);

    [LibraryImport("winhttp.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint WinHttpOpenRequest(
        nint hConnect,
        string verb,
        string objectName,
        string? version,
        string? referrer,
        nint acceptTypes,
        uint flags);

    [LibraryImport("winhttp.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpSendRequest(
        nint hRequest,
        string? headers,
        uint headersLength,
        nint optional,
        uint optionalLength,
        uint totalLength,
        nuint context);

    [LibraryImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpReceiveResponse(
        nint hRequest,
        nint reserved);

    [LibraryImport("winhttp.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpQueryHeaders(
        nint hRequest,
        uint infoLevel,
        string? name,
        ref uint buffer,
        ref uint bufferLength,
        ref uint index);

    [LibraryImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpQueryDataAvailable(
        nint hRequest,
        ref uint numberOfBytesAvailable);

    [LibraryImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpReadData(
        nint hRequest,
        nint buffer,
        uint numberOfBytesToRead,
        ref uint numberOfBytesRead);

    [LibraryImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpCloseHandle(nint hInternet);
}
