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
    private static ImageDiskCache? s_defaultDiskCache;

    private readonly IImageDecoder _decoder;
    private readonly IUiDispatcher? _dispatcher;
    private readonly Action? _onImageReady;
    private readonly Func<Uri, CancellationToken, ValueTask<byte[]>>? _httpFetcher;
    private readonly ConcurrentDictionary<ImageKey, InFlightLoad> _inFlight = new();
    private ImageDiskCache? _diskCache;
    private bool _hasExplicitDiskCache;
    private long _cacheHits;
    private long _diskCacheHits;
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
        Registry = registry;
        _decoder = decoder ?? SimdCodecsImageDecoder.Default;
        _dispatcher = dispatcher;
        _onImageReady = onImageReady;
        _httpFetcher = httpFetcher;
    }

    public AsyncImageLoader(
        ImageSourceRegistry registry,
        IImageDecoder? decoder,
        IUiDispatcher? dispatcher,
        Action? onImageReady,
        Func<Uri, CancellationToken, ValueTask<byte[]>>? httpFetcher,
        ImageDiskCache? diskCache)
        : this(registry, decoder, dispatcher, onImageReady, httpFetcher)
    {
        _diskCache = diskCache;
        _hasExplicitDiskCache = true;
    }

    /// <summary>
    /// Process-wide default L2 persistent <see cref="ImageDiskCache"/> automatically used by <see cref="AsyncImageLoader"/>
    /// instances that have not explicitly overridden <see cref="DiskCache"/>.
    /// </summary>
    public static ImageDiskCache? DefaultDiskCache
    {
        get => Volatile.Read(ref s_defaultDiskCache);
        set => Volatile.Write(ref s_defaultDiskCache, value);
    }

    /// <summary>
    /// Configures and publishes <see cref="DefaultDiskCache"/> at <paramref name="directoryPath"/> with the specified
    /// <paramref name="maxBytes"/> LRU capacity budget (default <c>128 MiB</c>).
    /// </summary>
    public static ImageDiskCache ConfigureDefaultDiskCache(
        string directoryPath,
        long maxBytes = ImageDiskCache.DefaultMaxBytes)
    {
        var cache = new ImageDiskCache(directoryPath, maxBytes);
        DefaultDiskCache = cache;
        return cache;
    }

    /// <summary>Backing <see cref="ImageSourceRegistry"/> receiving decoded bitmaps.</summary>
    public ImageSourceRegistry Registry { get; }

    /// <summary>
    /// Optional L2 persistent disk cache consulted on remote HTTP(S) <see cref="ImageSourceRegistry"/> misses
    /// and populated asynchronously after successful remote downloads. Defaults to <see cref="DefaultDiskCache"/>
    /// unless explicitly assigned on this loader instance.
    /// </summary>
    public ImageDiskCache? DiskCache
    {
        get => _hasExplicitDiskCache ? Volatile.Read(ref _diskCache) : DefaultDiskCache;
        set
        {
            Volatile.Write(ref _diskCache, value);
            _hasExplicitDiskCache = true;
        }
    }

    /// <summary>
    /// Internal deterministic test hook executing image decode inline instead of queueing onto <see cref="ThreadPool"/>.
    /// </summary>
    internal bool DecodeSynchronously { get; init; }

    /// <summary>Number of currently active background image fetch/decode operations.</summary>
    public int InFlightCount => _inFlight.Count;

    /// <summary>Number of requests satisfied immediately from <see cref="ImageSourceRegistry"/> without decoding.</summary>
    public long CacheHits => Volatile.Read(ref _cacheHits);

    /// <summary>Number of remote HTTP(S) requests satisfied from L2 <see cref="DiskCache"/> without network I/O.</summary>
    public long DiskCacheHits => Volatile.Read(ref _diskCacheHits);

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

        if (Registry.TryGet(key, out var cached, out _) && cached is not null)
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

        if (Registry.TryGet(key, out var cached, out _) && cached is not null)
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
            return LoadSingleFlightCore(key, uri, ct => FetchHttpBytesAsync(uri, ct), cancellationToken);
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

        if (Registry.TryGet(key, out var cached, out _) && cached is not null)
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
    /// Automatically cancels the underlying <paramref name="byteFetcher"/> once all waiting callers cancel.
    /// </summary>
    public ValueTask<DecodedImage> LoadAsync(
        ImageKey key,
        Func<CancellationToken, ValueTask<byte[]>> byteFetcher,
        CancellationToken cancellationToken = default)
    {
        if (key.IsNone) throw new ArgumentException("ImageKey cannot be None.", nameof(key));
        ArgumentNullException.ThrowIfNull(byteFetcher);

        return LoadSingleFlightCore(key, diskCacheUri: null, byteFetcher, cancellationToken);
    }

    private ValueTask<DecodedImage> LoadSingleFlightCore(
        ImageKey key,
        Uri? diskCacheUri,
        Func<CancellationToken, ValueTask<byte[]>> byteFetcher,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DecodedImage>(cancellationToken);
        }

        if (Registry.TryGet(key, out var cached, out _) && cached is not null)
        {
            Interlocked.Increment(ref _cacheHits);
            return ValueTask.FromResult(cached);
        }

        while (true)
        {
            if (_inFlight.TryGetValue(key, out var existing))
            {
                if (existing.TryJoin())
                {
                    Interlocked.Increment(ref _deduplicatedJoins);
                    return new ValueTask<DecodedImage>(existing.WaitForCallerAsync(_inFlight, key, cancellationToken));
                }

                _ = _inFlight.TryRemove(new KeyValuePair<ImageKey, InFlightLoad>(key, existing));
            }

            if (Registry.TryGet(key, out cached, out _) && cached is not null)
            {
                Interlocked.Increment(ref _cacheHits);
                return ValueTask.FromResult(cached);
            }

            var candidate = new InFlightLoad();
            if (_inFlight.TryAdd(key, candidate))
            {
                _ = ExecuteSharedLoadAsync(key, candidate, diskCacheUri, byteFetcher);
                return new ValueTask<DecodedImage>(candidate.WaitForCallerAsync(_inFlight, key, cancellationToken));
            }

            candidate.Dispose();
        }
    }

    private async Task ExecuteSharedLoadAsync(
        ImageKey key,
        InFlightLoad load,
        Uri? diskCacheUri,
        Func<CancellationToken, ValueTask<byte[]>> byteFetcher)
    {
        var ct = load.Token;
        try
        {
            DecodedImage? decoded = null;
            var diskCache = diskCacheUri is not null ? DiskCache : null;

            if (diskCache is not null && diskCacheUri is not null)
            {
                var cachedBytes = DecodeSynchronously
                    ? (diskCache.TryRead(diskCacheUri, out var inlineBytes) ? inlineBytes : null)
                    : await Task.Run(
                        () => diskCache.TryRead(diskCacheUri, out var bytes) ? bytes : null,
                        ct).ConfigureAwait(false);

                if (cachedBytes is not null)
                {
                    try
                    {
                        decoded = DecodeSynchronously
                            ? _decoder.Decode(cachedBytes, premultiplyAlpha: true)
                            : await Task.Run(
                                () => _decoder.Decode(cachedBytes, premultiplyAlpha: true),
                                ct).ConfigureAwait(false);
                        Interlocked.Increment(ref _diskCacheHits);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _ = diskCache.Remove(diskCacheUri);
                        decoded = null;
                    }
                }
            }

            if (decoded is null)
            {
                var rawBytes = await byteFetcher(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                decoded = DecodeSynchronously
                    ? _decoder.Decode(rawBytes, premultiplyAlpha: true)
                    : await Task.Run(
                        () => _decoder.Decode(rawBytes, premultiplyAlpha: true),
                        ct).ConfigureAwait(false);

                if (diskCache is not null && diskCacheUri is not null)
                {
                    if (DecodeSynchronously)
                    {
                        diskCache.Write(diskCacheUri, rawBytes);
                    }
                    else
                    {
                        await Task.Run(
                            () => diskCache.Write(diskCacheUri, rawBytes),
                            CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }

            _ = Registry.Register(key, decoded);
            Interlocked.Increment(ref _totalLoads);
            _ = _inFlight.TryRemove(new KeyValuePair<ImageKey, InFlightLoad>(key, load));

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

            load.CompleteSuccess(decoded);
        }
        catch (OperationCanceledException oce)
        {
            _ = _inFlight.TryRemove(new KeyValuePair<ImageKey, InFlightLoad>(key, load));
            load.CompleteCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            _ = _inFlight.TryRemove(new KeyValuePair<ImageKey, InFlightLoad>(key, load));
            load.CompleteException(ex);
        }
    }

    private sealed class InFlightLoad : IDisposable
    {
        private readonly Lock _lock = new();
        private readonly CancellationTokenSource _sharedCts = new();
        private readonly TaskCompletionSource<DecodedImage> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _activeWaiters = 1;
        private bool _canceling;
        private bool _completed;

        public CancellationToken Token => _sharedCts.Token;

        public bool TryJoin()
        {
            lock (_lock)
            {
                if (_completed || _canceling || _sharedCts.IsCancellationRequested)
                {
                    return false;
                }

                _activeWaiters++;
                return true;
            }
        }

        public async Task<DecodedImage> WaitForCallerAsync(
            ConcurrentDictionary<ImageKey, InFlightLoad> inFlight,
            ImageKey key,
            CancellationToken callerToken)
        {
            try
            {
                return await _tcs.Task.WaitAsync(callerToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
            {
                var cancelSharedNow = false;
                lock (_lock)
                {
                    _activeWaiters--;
                    if (_activeWaiters <= 0 && !_completed && !_canceling)
                    {
                        _canceling = true;
                        cancelSharedNow = true;
                    }
                }

                if (cancelSharedNow)
                {
                    _ = inFlight.TryRemove(new KeyValuePair<ImageKey, InFlightLoad>(key, this));
                    try
                    {
                        _sharedCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    finally
                    {
                        var disposeNow = false;
                        lock (_lock)
                        {
                            _canceling = false;
                            disposeNow = _completed;
                        }
                        if (disposeNow)
                        {
                            _sharedCts.Dispose();
                        }
                    }
                }

                throw;
            }
        }

        public void CompleteSuccess(DecodedImage image)
        {
            MarkCompletedAndCleanup();
            _ = _tcs.TrySetResult(image);
        }

        public void CompleteCanceled(CancellationToken token)
        {
            MarkCompletedAndCleanup();
            _ = _tcs.TrySetCanceled(token.CanBeCanceled ? token : CancellationToken.None);
        }

        public void CompleteException(Exception ex)
        {
            MarkCompletedAndCleanup();
            _ = _tcs.TrySetException(ex);
        }

        public void Dispose()
        {
            var disposeNow = false;
            lock (_lock)
            {
                if (!_completed)
                {
                    _completed = true;
                    disposeNow = !_canceling;
                }
            }

            if (disposeNow)
            {
                _sharedCts.Dispose();
            }
        }

        private void MarkCompletedAndCleanup()
        {
            var disposeNow = false;
            lock (_lock)
            {
                _completed = true;
                disposeNow = !_canceling;
            }

            if (disposeNow)
            {
                _sharedCts.Dispose();
            }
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
        var payload = dataUri[(commaIndex + 1)..];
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
