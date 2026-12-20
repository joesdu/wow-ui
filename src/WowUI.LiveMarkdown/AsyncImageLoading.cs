using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>Caching strategy for <see cref="MarkdownAsyncImageLoader"/>, aligned with <c>LiveMarkdown.Avalonia</c>.</summary>
public enum AsyncImageCacheMode : byte
{
    /// <summary>Disable caching and always re-fetch through registered handlers.</summary>
    None = 0,
    /// <summary>Keep encoded bytes in the in-memory LRU cache (<see cref="RamBasedAsyncImageLoaderCache"/>).</summary>
    Ram = 1,
    /// <summary>Persist encoded bytes on disk (<see cref="FileBasedAsyncImageLoaderCache"/>).</summary>
    File = 2
}

/// <summary>Decoded Markdown image payload supporting both SIMD raster bitmaps and native GPU SVG vector geometry.</summary>
public sealed record MarkdownImageData(
    ImageKey Key,
    DecodedImage? Bitmap,
    NodeVectorPathSpec? VectorSpec,
    float IntrinsicWidth,
    float IntrinsicHeight)
{
    /// <summary>True when this image was parsed as scalable SVG vector geometry.</summary>
    public bool IsSvg => VectorSpec is not null;
}

/// <summary>Pluggable URI scheme handler for fetching raw image bytes (HTTP, File, Data URI, embedded assets).</summary>
public interface IAsyncImageLoaderHandler
{
    /// <summary>Higher-priority handlers are consulted first.</summary>
    int Priority => 0;

    /// <summary>Returns <see langword="true"/> if this handler can load <paramref name="uri"/>.</summary>
    bool CanHandle(Uri uri);

    /// <summary>Asynchronously fetches raw encoded image bytes for <paramref name="uri"/>, or <see langword="null"/> if not found.</summary>
    ValueTask<ReadOnlyMemory<byte>?> FetchBytesAsync(Uri uri, CancellationToken cancellationToken = default);
}

/// <summary>Pluggable cache storing encoded image bytes keyed by resolved <see cref="Uri"/>.</summary>
public interface IAsyncImageLoaderCache
{
    /// <summary>Attempts to retrieve cached encoded image bytes for <paramref name="uri"/>.</summary>
    ValueTask<ReadOnlyMemory<byte>?> TryGetAsync(Uri uri, CancellationToken cancellationToken = default);

    /// <summary>Stores encoded image bytes for <paramref name="uri"/>.</summary>
    ValueTask SetAsync(Uri uri, ReadOnlyMemory<byte> encodedBytes, CancellationToken cancellationToken = default);

    /// <summary>Clears all cached entries.</summary>
    ValueTask ClearAsync(CancellationToken cancellationToken = default);
}

/// <summary>Bounded thread-safe in-memory LRU cache for encoded Markdown images.</summary>
public sealed class RamBasedAsyncImageLoaderCache : IAsyncImageLoaderCache
{
    private readonly record struct CacheNode(string Key, byte[] Data);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, LinkedListNode<CacheNode>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheNode> _lru = new();
    private readonly long _maxBytes;
    private long _currentBytes;

    /// <summary>Shared process-wide in-memory cache (64 MiB default budget).</summary>
    public static RamBasedAsyncImageLoaderCache Shared { get; } = new(64L * 1024L * 1024L);

    /// <summary>Creates a RAM cache bounded to <paramref name="maxBytes"/> bytes.</summary>
    public RamBasedAsyncImageLoaderCache(long maxBytes = 64L * 1024L * 1024L)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _maxBytes = maxBytes;
    }

    /// <summary>Current number of cached image payloads.</summary>
    public int Count
    {
        get { lock (_lock) { return _map.Count; } }
    }

    /// <summary>Current total bytes occupied by cached payloads.</summary>
    public long CurrentBytes
    {
        get { lock (_lock) { return _currentBytes; } }
    }

    /// <inheritdoc />
    public ValueTask<ReadOnlyMemory<byte>?> TryGetAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();
        var key = uri.AbsoluteUri;

        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                if (!ReferenceEquals(_lru.First, node))
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                }
                return ValueTask.FromResult<ReadOnlyMemory<byte>?>(node.Value.Data);
            }
        }

        return ValueTask.FromResult<ReadOnlyMemory<byte>?>(null);
    }

    /// <inheritdoc />
    public ValueTask SetAsync(Uri uri, ReadOnlyMemory<byte> encodedBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();
        if (encodedBytes.IsEmpty || encodedBytes.Length > _maxBytes)
        {
            return ValueTask.CompletedTask;
        }

        var key = uri.AbsoluteUri;
        var copy = encodedBytes.ToArray();

        lock (_lock)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _currentBytes -= existing.Value.Data.Length;
                _lru.Remove(existing);
                _map.Remove(key);
            }

            while (_currentBytes + copy.Length > _maxBytes && _lru.Last is { } oldest)
            {
                _currentBytes -= oldest.Value.Data.Length;
                _lru.RemoveLast();
                _map.Remove(oldest.Value.Key);
            }

            var node = new LinkedListNode<CacheNode>(new CacheNode(key, copy));
            _lru.AddFirst(node);
            _map[key] = node;
            _currentBytes += copy.Length;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _map.Clear();
            _lru.Clear();
            _currentBytes = 0;
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>Persistent SHA-256 disk cache for remote Markdown images.</summary>
public sealed class FileBasedAsyncImageLoaderCache : IAsyncImageLoaderCache
{
    /// <summary>Shared file-based cache storing images in the OS temporary directory.</summary>
    public static FileBasedAsyncImageLoaderCache Shared { get; } = new(
        Path.Combine(Path.GetTempPath(), "WowUI.LiveMarkdown.ImageCache"));

    /// <summary>Directory where cached image blobs are stored.</summary>
    public string CacheDirectory { get; }

    /// <summary>Creates a disk cache rooted at <paramref name="cacheDirectory"/>.</summary>
    public FileBasedAsyncImageLoaderCache(string cacheDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        CacheDirectory = cacheDirectory;
    }

    /// <inheritdoc />
    public async ValueTask<ReadOnlyMemory<byte>?> TryGetAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var path = GetCacheFilePath(uri);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    /// <inheritdoc />
    public async ValueTask SetAsync(Uri uri, ReadOnlyMemory<byte> encodedBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (encodedBytes.IsEmpty)
        {
            return;
        }

        Directory.CreateDirectory(CacheDirectory);
        var path = GetCacheFilePath(uri);
        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, encodedBytes.ToArray(), cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Directory.Exists(CacheDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(CacheDirectory, "*.cache"))
            {
                try { File.Delete(file); } catch { /* ignore in-use files */ }
            }
        }
        return ValueTask.CompletedTask;
    }

    private string GetCacheFilePath(Uri uri)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri));
        var hex = Convert.ToHexStringLower(hash);
        return Path.Combine(CacheDirectory, hex + ".cache");
    }
}

/// <summary>Loads local images referenced by <c>file://</c> URIs.</summary>
public sealed class FileAsyncImageLoaderHandler : IAsyncImageLoaderHandler
{
    /// <inheritdoc />
    public int Priority => 10;

    /// <inheritdoc />
    public bool CanHandle(Uri uri) => uri is not null && uri.IsFile;

    /// <inheritdoc />
    public async ValueTask<ReadOnlyMemory<byte>?> FetchBytesAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var localPath = uri.LocalPath;
        if (!File.Exists(localPath))
        {
            return null;
        }
        var bytes = await File.ReadAllBytesAsync(localPath, cancellationToken).ConfigureAwait(false);
        return bytes;
    }
}

/// <summary>Loads inline images encoded as RFC 2397 <c>data:</c> URIs (base64 raster or UTF-8 SVG).</summary>
public sealed class DataUriAsyncImageLoaderHandler : IAsyncImageLoaderHandler
{
    /// <inheritdoc />
    public int Priority => 20;

    /// <inheritdoc />
    public bool CanHandle(Uri uri) => uri is not null && uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public ValueTask<ReadOnlyMemory<byte>?> FetchBytesAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();

        var raw = uri.OriginalString;
        var comma = raw.IndexOf(',');
        if (comma < 0 || comma + 1 >= raw.Length)
        {
            return ValueTask.FromResult<ReadOnlyMemory<byte>?>(null);
        }

        var meta = raw[5..comma];
        var payload = raw[(comma + 1)..];
        var isBase64 = meta.Contains(";base64", StringComparison.OrdinalIgnoreCase);

        try
        {
            var bytes = isBase64
                ? Convert.FromBase64String(payload)
                : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
            return ValueTask.FromResult<ReadOnlyMemory<byte>?>(bytes);
        }
        catch (FormatException)
        {
            return ValueTask.FromResult<ReadOnlyMemory<byte>?>(null);
        }
    }
}

/// <summary>Loads remote images over HTTP/HTTPS using an injectable or shared <see cref="HttpClient"/>.</summary>
public sealed class HttpAsyncImageLoaderHandler : IAsyncImageLoaderHandler
{
    private static readonly HttpClient SharedClient = CreateDefaultClient();
    private readonly HttpClient _client;

    /// <summary>Creates a handler backed by <paramref name="httpClient"/> (or a shared default client).</summary>
    public HttpAsyncImageLoaderHandler(HttpClient? httpClient = null)
    {
        _client = httpClient ?? SharedClient;
    }

    /// <inheritdoc />
    public int Priority => 0;

    /// <inheritdoc />
    public bool CanHandle(Uri uri)
        => uri is not null
           && (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
               || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public async ValueTask<ReadOnlyMemory<byte>?> FetchBytesAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        using var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    private static HttpClient CreateDefaultClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WowUI.LiveMarkdown/1.0");
        return client;
    }
}

/// <summary>Delegate-backed handler for custom URI schemes (e.g., <c>wowui://</c>, <c>avares://</c>, or embedded resources).</summary>
public sealed class DelegateAsyncImageLoaderHandler : IAsyncImageLoaderHandler
{
    private readonly string _scheme;
    private readonly Func<Uri, CancellationToken, ValueTask<ReadOnlyMemory<byte>?>> _loader;

    /// <summary>Creates a handler matching <paramref name="scheme"/> (without trailing colon).</summary>
    public DelegateAsyncImageLoaderHandler(
        string scheme,
        Func<Uri, CancellationToken, ValueTask<ReadOnlyMemory<byte>?>> loader,
        int priority = 50)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(loader);
        _scheme = scheme.TrimEnd(':');
        _loader = loader;
        Priority = priority;
    }

    /// <inheritdoc />
    public int Priority { get; }

    /// <inheritdoc />
    public bool CanHandle(Uri uri) => uri is not null && uri.Scheme.Equals(_scheme, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public ValueTask<ReadOnlyMemory<byte>?> FetchBytesAsync(Uri uri, CancellationToken cancellationToken = default)
        => _loader(uri, cancellationToken);
}

/// <summary>Contract for asynchronously resolving and decoding Markdown images.</summary>
public interface IAsyncImageLoader
{
    /// <summary>Resolves <paramref name="destination"/> relative to <paramref name="basePath"/> and loads decoded raster or SVG data.</summary>
    ValueTask<MarkdownImageData?> LoadImageAsync(
        string destination,
        string? basePath = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Single-flight deduplicated asynchronous image loader aligned with <c>LiveMarkdown.Avalonia.AsyncImageLoader</c>.
/// Supports pluggable <see cref="IAsyncImageLoaderHandler"/> scheme providers, RAM/File caching, relative
/// <see cref="MarkdownRenderer.ImageBasePath"/> resolution, pure-managed SIMD raster decoding, and native SVG parsing.
/// </summary>
public sealed class MarkdownAsyncImageLoader : IAsyncImageLoader
{
    private readonly Lock _handlerLock = new();
    private readonly List<IAsyncImageLoaderHandler> _handlers = new();
    private readonly ConcurrentDictionary<string, Task<MarkdownImageData?>> _inFlight = new(StringComparer.Ordinal);
    private readonly IImageDecoder _decoder;

    /// <summary>Shared default image loader configured with Data URI, File, and HTTP handlers plus shared RAM cache.</summary>
    public static MarkdownAsyncImageLoader Default { get; } = new();

    /// <summary>Creates a new <see cref="MarkdownAsyncImageLoader"/> with default handlers and optional custom decoder/cache.</summary>
    public MarkdownAsyncImageLoader(
        IImageDecoder? decoder = null,
        IAsyncImageLoaderCache? cache = null,
        bool registerDefaultHandlers = true)
    {
        _decoder = decoder ?? SimdCodecsImageDecoder.Default;
        Cache = cache ?? RamBasedAsyncImageLoaderCache.Shared;
        CacheMode = Cache is FileBasedAsyncImageLoaderCache ? AsyncImageCacheMode.File : AsyncImageCacheMode.Ram;

        if (registerDefaultHandlers)
        {
            RegisterHandler(new DataUriAsyncImageLoaderHandler());
            RegisterHandler(new FileAsyncImageLoaderHandler());
            RegisterHandler(new HttpAsyncImageLoaderHandler());
        }
    }

    /// <summary>Explicit cache instance (overrides <see cref="CacheMode"/> when non-null).</summary>
    public IAsyncImageLoaderCache? Cache { get; set; }

    /// <summary>Selects the built-in cache strategy when <see cref="Cache"/> is not explicitly overridden.</summary>
    public AsyncImageCacheMode CacheMode { get; set; } = AsyncImageCacheMode.Ram;

    /// <summary>Registers a URI scheme handler (sorted by descending <see cref="IAsyncImageLoaderHandler.Priority"/>).</summary>
    public void RegisterHandler(IAsyncImageLoaderHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_handlerLock)
        {
            _handlers.Add(handler);
            _handlers.Sort(static (a, b) => b.Priority.CompareTo(a.Priority));
        }
    }

    /// <summary>Unregisters a previously added URI scheme handler.</summary>
    public bool UnregisterHandler(IAsyncImageLoaderHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_handlerLock)
        {
            return _handlers.Remove(handler);
        }
    }

    /// <summary>Resolves a raw Markdown image destination against an optional <paramref name="basePath"/>.</summary>
    public static Uri? ResolveUri(string? destination, string? basePath = null)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return null;
        }

        var trimmed = destination.Trim();

        // Data URIs and explicit URI schemes (http, https, file, wowui, avares, ...)
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absolute) && !string.IsNullOrEmpty(absolute.Scheme))
        {
            // Distinguish Windows drive path (e.g. C:\foo\bar.png) from URI schemes: Uri.TryCreate already creates file:///C:/...
            return absolute;
        }

        if (Path.IsPathRooted(trimmed))
        {
            return new Uri(Path.GetFullPath(trimmed));
        }

        if (!string.IsNullOrWhiteSpace(basePath))
        {
            var baseTrimmed = basePath.Trim();
            if (Uri.TryCreate(baseTrimmed, UriKind.Absolute, out var baseUri) && !baseUri.IsFile)
            {
                var normalizedBase = baseTrimmed.EndsWith('/') ? baseUri : new Uri(baseTrimmed + "/");
                if (Uri.TryCreate(normalizedBase, trimmed, out var combined))
                {
                    return combined;
                }
            }
            else
            {
                var baseDir = baseUri is { IsFile: true } ? baseUri.LocalPath : baseTrimmed;
                var fullLocal = Path.GetFullPath(Path.Combine(baseDir, trimmed));
                return new Uri(fullLocal);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public ValueTask<MarkdownImageData?> LoadImageAsync(
        string destination,
        string? basePath = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = ResolveUri(destination, basePath);
        if (uri is null)
        {
            return ValueTask.FromResult<MarkdownImageData?>(null);
        }

        return LoadUriAsync(uri, cancellationToken);
    }

    /// <summary>Loads and decodes an already-resolved <see cref="Uri"/> with single-flight deduplication.</summary>
    public ValueTask<MarkdownImageData?> LoadUriAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();

        var key = uri.OriginalString;
        if (_inFlight.TryGetValue(key, out var existing))
        {
            return new ValueTask<MarkdownImageData?>(existing.WaitAsync(cancellationToken));
        }

        var task = LoadCoreAsync(uri);
        var winner = _inFlight.GetOrAdd(key, task);
        return new ValueTask<MarkdownImageData?>(winner.WaitAsync(cancellationToken));
    }

    private async Task<MarkdownImageData?> LoadCoreAsync(Uri uri)
    {
        try
        {
            var activeCache = ResolveActiveCache();
            ReadOnlyMemory<byte>? encoded = null;

            if (activeCache is not null && !uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
            {
                encoded = await activeCache.TryGetAsync(uri, CancellationToken.None).ConfigureAwait(false);
            }

            if (encoded is null || encoded.Value.IsEmpty)
            {
                var handler = FindHandler(uri);
                if (handler is null)
                {
                    return null;
                }

                encoded = await handler.FetchBytesAsync(uri, CancellationToken.None).ConfigureAwait(false);
                if (encoded is null || encoded.Value.IsEmpty)
                {
                    return null;
                }

                if (activeCache is not null && !uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
                {
                    await activeCache.SetAsync(uri, encoded.Value, CancellationToken.None).ConfigureAwait(false);
                }
            }

            return await Task.Run(() => DecodePayload(uri, encoded.Value)).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
        finally
        {
            _ = _inFlight.TryRemove(uri.OriginalString, out _);
        }
    }

    private IAsyncImageLoaderCache? ResolveActiveCache()
    {
        if (Cache is not null)
        {
            return CacheMode == AsyncImageCacheMode.None ? null : Cache;
        }

        return CacheMode switch
        {
            AsyncImageCacheMode.Ram => RamBasedAsyncImageLoaderCache.Shared,
            AsyncImageCacheMode.File => FileBasedAsyncImageLoaderCache.Shared,
            _ => null
        };
    }

    private IAsyncImageLoaderHandler? FindHandler(Uri uri)
    {
        lock (_handlerLock)
        {
            for (var i = 0; i < _handlers.Count; i++)
            {
                if (_handlers[i].CanHandle(uri))
                {
                    return _handlers[i];
                }
            }
        }
        return null;
    }

    private MarkdownImageData? DecodePayload(Uri uri, ReadOnlyMemory<byte> encoded)
    {
        var span = encoded.Span;
        var imageKey = ImageKey.FromUri(uri.OriginalString);

        if (LooksLikeSvg(span))
        {
            var xml = Encoding.UTF8.GetString(span);
            var parsed = SvgDocumentParser.Parse(xml);
            if (parsed.Succeeded && parsed.Spec is not null)
            {
                var w = parsed.ViewBoxWidth > 0f ? parsed.ViewBoxWidth : 24f;
                var h = parsed.ViewBoxHeight > 0f ? parsed.ViewBoxHeight : 24f;
                return new MarkdownImageData(imageKey, null, parsed.Spec, w, h);
            }
        }

        try
        {
            var bitmap = _decoder.Decode(span, premultiplyAlpha: true);
            return new MarkdownImageData(imageKey, bitmap, null, bitmap.Width, bitmap.Height);
        }
        catch
        {
            return null;
        }
    }

    private static bool LooksLikeSvg(ReadOnlySpan<byte> bytes)
    {
        var i = 0;
        // Skip optional UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            i = 3;
        }
        while (i < bytes.Length && (bytes[i] == (byte)' ' || bytes[i] == (byte)'\t' || bytes[i] == (byte)'\r' || bytes[i] == (byte)'\n'))
        {
            i++;
        }
        if (i >= bytes.Length || bytes[i] != (byte)'<')
        {
            return false;
        }

        var probeLen = Math.Min(bytes.Length - i, 256);
        var head = Encoding.UTF8.GetString(bytes.Slice(i, probeLen));
        return head.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }
}
