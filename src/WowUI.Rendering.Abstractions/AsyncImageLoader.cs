using System.Collections.Concurrent;
using System.Net;
using WowUI.Core;

namespace WowUI.Rendering.Abstractions;

/// <summary>
/// Async-first, single-flight deduplicated image loader that fetches encoded image payloads asynchronously,
/// decodes them off the UI thread via <see cref="IImageDecoder"/> (default <see cref="SimdCodecsImageDecoder.Default"/>),
/// registers the premultiplied <see cref="DecodedImage"/> into <see cref="ImageSourceRegistry"/>, and wakes the UI loop.
/// </summary>
public sealed class AsyncImageLoader
{
    private readonly ImageSourceRegistry _registry;
    private readonly IImageDecoder _decoder;
    private readonly IUiDispatcher? _dispatcher;
    private readonly Action? _onImageReady;
    private readonly Func<Uri, CancellationToken, ValueTask<byte[]>>? _httpFetcher;
    private readonly ConcurrentDictionary<ImageKey, Task<DecodedImage>> _inFlight = new();
    private long _cacheHits;
    private long _totalLoads;
    private long _deduplicatedJoins;

    public AsyncImageLoader(
        ImageSourceRegistry registry,
        IImageDecoder? decoder = null,
        IUiDispatcher? dispatcher = null,
        Action? onImageReady = null,
        Func<Uri, CancellationToken, ValueTask<byte[]>>? httpFetcher = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _decoder = decoder ?? SimdCodecsImageDecoder.Default;
        _dispatcher = dispatcher;
        _onImageReady = onImageReady;
        _httpFetcher = httpFetcher;
    }

    /// <summary>Backing <see cref="ImageSourceRegistry"/> receiving decoded bitmaps.</summary>
    public ImageSourceRegistry Registry => _registry;

    /// <summary>Number of currently active background image fetch/decode operations.</summary>
    public int InFlightCount => _inFlight.Count;

    /// <summary>Number of requests satisfied immediately from <see cref="ImageSourceRegistry"/> without decoding.</summary>
    public long CacheHits => Volatile.Read(ref _cacheHits);

    /// <summary>Total number of background decode operations completed.</summary>
    public long TotalLoads => Volatile.Read(ref _totalLoads);

    /// <summary>Number of concurrent callers coalesced onto an existing in-flight load for the same <see cref="ImageKey"/>.</summary>
    public long DeduplicatedJoins => Volatile.Read(ref _deduplicatedJoins);

    /// <summary>Asynchronously reads an image file from disk, decodes it on a background worker, and registers it under <paramref name="key"/>.</summary>
    public ValueTask<DecodedImage> LoadFromFileAsync(
        ImageKey key,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return LoadAsync(
            key,
            async ct => await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false),
            cancellationToken);
    }

    /// <summary>
    /// Asynchronously loads and decodes an image from a local file path, <c>file://</c> URI,
    /// <c>http://</c>/<c>https://</c> URL, or <c>data:</c> URI, registering the result under <paramref name="key"/>.
    /// Returns synchronously when <paramref name="key"/> is already cached in <see cref="Registry"/>.
    /// </summary>
    public ValueTask<DecodedImage> LoadFromSourceAsync(
        ImageKey key,
        string source,
        CancellationToken cancellationToken = default)
    {
        if (key.IsNone) throw new ArgumentException("ImageKey cannot be None.", nameof(key));
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DecodedImage>(cancellationToken);
        }

        if (_registry.TryGet(key, out var cached, out _) && cached is not null)
        {
            Interlocked.Increment(ref _cacheHits);
            return ValueTask.FromResult(cached);
        }

        var trimmed = source.Trim();
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return LoadAsync(key, _ => ValueTask.FromResult(DecodeDataUriBytes(trimmed)), cancellationToken);
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return LoadFromUriAsync(key, uri, cancellationToken);
        }

        return LoadFromFileAsync(key, trimmed, cancellationToken);
    }

    /// <summary>
    /// Asynchronously loads and decodes an image from an absolute <see cref="Uri"/> (<c>http</c>, <c>https</c>,
    /// <c>file</c>, or <c>data</c>), registering the result under <paramref name="key"/>.
    /// </summary>
    public ValueTask<DecodedImage> LoadFromUriAsync(
        ImageKey key,
        Uri uri,
        CancellationToken cancellationToken = default)
    {
        if (key.IsNone) throw new ArgumentException("ImageKey cannot be None.", nameof(key));
        ArgumentNullException.ThrowIfNull(uri);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DecodedImage>(cancellationToken);
        }

        if (_registry.TryGet(key, out var cached, out _) && cached is not null)
        {
            Interlocked.Increment(ref _cacheHits);
            return ValueTask.FromResult(cached);
        }

        if (uri.IsFile)
        {
            return LoadFromFileAsync(key, uri.LocalPath, cancellationToken);
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return LoadAsync(key, ct => FetchHttpBytesAsync(uri, ct), cancellationToken);
        }

        if (string.Equals(uri.Scheme, "data", StringComparison.OrdinalIgnoreCase))
        {
            var raw = uri.OriginalString;
            return LoadAsync(key, _ => ValueTask.FromResult(DecodeDataUriBytes(raw)), cancellationToken);
        }

        return ValueTask.FromException<DecodedImage>(
            new NotSupportedException($"Unsupported image URI scheme '{uri.Scheme}'."));
    }

    /// <summary>Decodes encoded image bytes off the UI thread and registers the result under <paramref name="key"/>.</summary>
    public ValueTask<DecodedImage> LoadFromBytesAsync(
        ImageKey key,
        ReadOnlyMemory<byte> encodedBytes,
        CancellationToken cancellationToken = default)
    {
        if (key.IsNone) throw new ArgumentException("ImageKey cannot be None.", nameof(key));
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DecodedImage>(cancellationToken);
        }

        if (_registry.TryGet(key, out var cached, out _) && cached is not null)
        {
            Interlocked.Increment(ref _cacheHits);
            return ValueTask.FromResult(cached);
        }

        return LoadAsync(key, _ => ValueTask.FromResult(encodedBytes.ToArray()), cancellationToken);
    }

    /// <summary>
    /// Single-flight async image load: returns cached <see cref="DecodedImage"/> synchronously if present,
    /// joins an existing in-flight load if another caller is already fetching <paramref name="key"/>,
    /// or invokes <paramref name="byteFetcher"/> and decodes pixels on a background thread.
    /// </summary>
    public ValueTask<DecodedImage> LoadAsync(
        ImageKey key,
        Func<CancellationToken, ValueTask<byte[]>> byteFetcher,
        CancellationToken cancellationToken = default)
    {
        if (key.IsNone) throw new ArgumentException("ImageKey cannot be None.", nameof(key));
        ArgumentNullException.ThrowIfNull(byteFetcher);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DecodedImage>(cancellationToken);
        }

        if (_registry.TryGet(key, out var cached, out _) && cached is not null)
        {
            Interlocked.Increment(ref _cacheHits);
            return ValueTask.FromResult(cached);
        }

        if (_inFlight.TryGetValue(key, out var existing))
        {
            Interlocked.Increment(ref _deduplicatedJoins);
            return new ValueTask<DecodedImage>(existing.WaitAsync(cancellationToken));
        }

        var sharedTask = LoadAndRegisterCoreAsync(key, byteFetcher);
        var winner = _inFlight.GetOrAdd(key, sharedTask);
        if (!ReferenceEquals(winner, sharedTask))
        {
            Interlocked.Increment(ref _deduplicatedJoins);
        }

        return new ValueTask<DecodedImage>(winner.WaitAsync(cancellationToken));
    }

    private async Task<DecodedImage> LoadAndRegisterCoreAsync(
        ImageKey key,
        Func<CancellationToken, ValueTask<byte[]>> byteFetcher)
    {
        try
        {
            var rawBytes = await byteFetcher(CancellationToken.None).ConfigureAwait(false);
            var decoded = await Task.Run(
                () => _decoder.Decode(rawBytes, premultiplyAlpha: true)).ConfigureAwait(false);

            _ = _registry.Register(key, decoded);
            Interlocked.Increment(ref _totalLoads);

            if (_onImageReady is not null)
            {
                if (_dispatcher is not null && !_dispatcher.CheckAccess())
                {
                    _dispatcher.Post(_onImageReady);
                }
                else
                {
                    _onImageReady();
                }
            }

            return decoded;
        }
        finally
        {
            _ = _inFlight.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Fetches raw bytes over HTTP/HTTPS using the platform's default Native-AOT-friendly transport
    /// (OS-native <c>winhttp.dll</c> on Windows to avoid rooting <c>SocketsHttpHandler</c>, and a shared
    /// pooled <see cref="HttpClient"/> on other platforms).
    /// </summary>
    public static ValueTask<byte[]> FetchDefaultHttpBytesAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (OperatingSystem.IsWindows())
        {
            return WinHttpImageFetcher.FetchBytesAsync(uri, cancellationToken);
        }
        return new ValueTask<byte[]>(NonWindowsHttpClientHolder.Shared.GetByteArrayAsync(uri, cancellationToken));
    }

    private ValueTask<byte[]> FetchHttpBytesAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (_httpFetcher is not null)
        {
            return _httpFetcher(uri, cancellationToken);
        }
        return FetchDefaultHttpBytesAsync(uri, cancellationToken);
    }

    private static byte[] DecodeDataUriBytes(string dataUri)
    {
        var commaIndex = dataUri.IndexOf(',');
        if (commaIndex < 0)
        {
            throw new FormatException("Invalid data URI: missing ',' separator.");
        }

        var header = dataUri.AsSpan(5, commaIndex - 5);
        var payload = dataUri.Substring(commaIndex + 1);
        if (header.Contains(";base64", StringComparison.OrdinalIgnoreCase))
        {
            return Convert.FromBase64String(payload);
        }

        return System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
    }

    private static class NonWindowsHttpClientHolder
    {
        public static readonly HttpClient Shared = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };
            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }
    }
}
