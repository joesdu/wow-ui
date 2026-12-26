using System.Buffers;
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

    private static RamBasedAsyncImageLoaderCache? s_shared;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, LinkedListNode<CacheNode>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheNode> _lru = new();
    private readonly long _maxBytes;
    private long _currentBytes;

    /// <summary>Shared process-wide in-memory cache (64 MiB default budget, lazily allocated).</summary>
    public static RamBasedAsyncImageLoaderCache Shared
        => s_shared ?? Interlocked.CompareExchange(ref s_shared, new RamBasedAsyncImageLoaderCache(64L * 1024L * 1024L), null) ?? s_shared!;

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
        var key = MarkdownAsyncImageLoader.GetNormalizedUriKey(uri);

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

        var key = MarkdownAsyncImageLoader.GetNormalizedUriKey(uri);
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
    private static FileBasedAsyncImageLoaderCache? s_shared;

    /// <summary>Shared file-based cache storing images in the OS temporary directory.</summary>
    public static FileBasedAsyncImageLoaderCache Shared
        => s_shared ?? Interlocked.CompareExchange(
            ref s_shared,
            new FileBasedAsyncImageLoaderCache(Path.Combine(Path.GetTempPath(), "WowUI.LiveMarkdown.ImageCache")),
            null) ?? s_shared!;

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

        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return bytes;
        }
        catch (IOException)
        {
            return null;
        }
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
        var key = MarkdownAsyncImageLoader.GetNormalizedUriKey(uri);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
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
        string localPath;
        try
        {
            localPath = uri.LocalPath;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        if (string.IsNullOrEmpty(localPath) || !File.Exists(localPath))
        {
            return null;
        }
        var bytes = await File.ReadAllBytesAsync(localPath, cancellationToken).ConfigureAwait(false);
        return bytes;
    }
}

/// <summary>Loads inline images encoded as RFC 2397 <c>data:</c> URIs (base64, URL-escaped base64, percent-encoded UTF-8, or raw UTF-8 SVG).</summary>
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

        return TryDecodeRawDataUri(uri.OriginalString.AsSpan(), out var bytes, out _)
            ? ValueTask.FromResult<ReadOnlyMemory<byte>?>(bytes)
            : ValueTask.FromResult<ReadOnlyMemory<byte>?>(null);
    }

    internal static bool TryDecodeRawDataUri(ReadOnlySpan<char> raw, out byte[] bytes, out bool declaredSvgMediaType)
    {
        bytes = Array.Empty<byte>();
        declaredSvgMediaType = false;

        raw = raw.Trim();
        if (!raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var comma = raw.IndexOf(',');
        if (comma < 5 || comma + 1 >= raw.Length)
        {
            return false;
        }

        var meta = raw.Slice(5, comma - 5);
        declaredSvgMediaType = meta.Contains("image/svg+xml", StringComparison.OrdinalIgnoreCase);
        var payload = raw.Slice(comma + 1);
        var isBase64 = meta.Contains(";base64", StringComparison.OrdinalIgnoreCase);

        if (isBase64)
        {
            try
            {
                // Support URL-escaped base64 padding/chars (%2B, %2F, %3D) often emitted in Markdown badges
                var base64Text = payload.Contains('%')
                    ? SafeUnescapePercentUtf8(payload)
                    : payload.ToString();
                bytes = Convert.FromBase64String(base64Text);
                return bytes.Length > 0;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // Non-base64 data: URI (e.g. data:image/svg+xml;utf8,<svg width="100%" fill="%231677FF">...</svg>)
        // Unescape valid %HH UTF-8 byte runs while preserving literal '%' signs (such as width="100%") intact.
        var unescaped = payload.Contains('%') ? SafeUnescapePercentUtf8(payload) : payload.ToString();
        if (unescaped.Length == 0)
        {
            return false;
        }

        bytes = Encoding.UTF8.GetBytes(unescaped);
        return bytes.Length > 0;
    }

    private static string SafeUnescapePercentUtf8(ReadOnlySpan<char> input)
    {
        var sb = new StringBuilder(input.Length);
        byte[]? utf8Scratch = null;
        var i = 0;

        while (i < input.Length)
        {
            if (input[i] == '%' && i + 2 < input.Length
                && TryParseHexByte(input[i + 1], input[i + 2], out var firstByte))
            {
                utf8Scratch ??= new byte[Math.Min(input.Length / 3 + 4, 4096)];
                var count = 0;
                utf8Scratch[count++] = firstByte;
                i += 3;

                while (i + 2 < input.Length && input[i] == '%'
                    && TryParseHexByte(input[i + 1], input[i + 2], out var nextByte))
                {
                    if (count == utf8Scratch.Length)
                    {
                        Array.Resize(ref utf8Scratch, utf8Scratch.Length * 2);
                    }
                    utf8Scratch[count++] = nextByte;
                    i += 3;
                }

                sb.Append(Encoding.UTF8.GetString(utf8Scratch.AsSpan(0, count)));
                continue;
            }

            sb.Append(input[i++]);
        }

        return sb.ToString();
    }

    private static bool TryParseHexByte(char hi, char lo, out byte value)
    {
        var h = HexVal(hi);
        var l = HexVal(lo);
        if (h < 0 || l < 0)
        {
            value = 0;
            return false;
        }
        value = (byte)((h << 4) | l);
        return true;
    }

    private static int HexVal(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1
    };
}

/// <summary>
/// Loads remote images over HTTP/HTTPS using either an explicitly supplied <see cref="HttpClient"/> or
/// the platform's Native-AOT-friendly default HTTP transport (OS <c>winhttp.dll</c> on Windows, avoiding
/// ~2.9 MiB <c>SocketsHttpHandler</c> binary bloat).
/// </summary>
public sealed class HttpAsyncImageLoaderHandler : IAsyncImageLoaderHandler
{
    private readonly HttpClient? _client;

    /// <summary>Creates a handler backed by <paramref name="httpClient"/> (or the zero-bloat platform transport when <see langword="null"/>).</summary>
    public HttpAsyncImageLoaderHandler(HttpClient? httpClient = null)
    {
        _client = httpClient;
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
        if (_client is not null)
        {
            using var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var customBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return customBytes;
        }

        try
        {
            var bytes = await AsyncImageLoader.FetchDefaultHttpBytesAsync(uri, cancellationToken).ConfigureAwait(false);
            return bytes;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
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
    private const int MaxDecodedSvgCacheEntries = 64;

    private sealed class InFlightSlot
    {
        public Task<MarkdownImageData?> Task = null!;
    }

    private readonly record struct SvgCacheEntry(string Key, MarkdownImageData Data);

    private static MarkdownAsyncImageLoader? s_default;

    private readonly Lock _handlerLock = new();
    private readonly Lock _inFlightLock = new();
    private readonly Lock _svgCacheLock = new();
    private readonly List<IAsyncImageLoaderHandler> _handlers = new(4);
    private readonly Dictionary<string, InFlightSlot> _inFlight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<SvgCacheEntry>> _decodedSvgMap = new(StringComparer.Ordinal);
    private readonly LinkedList<SvgCacheEntry> _decodedSvgLru = new();
    private readonly IImageDecoder _decoder;

    /// <summary>Shared default image loader configured with Data URI, File, and HTTP handlers plus shared RAM cache.</summary>
    public static MarkdownAsyncImageLoader Default
        => s_default ?? Interlocked.CompareExchange(ref s_default, new MarkdownAsyncImageLoader(), null) ?? s_default!;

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

    /// <summary>Number of currently active asynchronous loads in flight (always returns to <c>0</c> once loads complete).</summary>
    public int InFlightCount
    {
        get { lock (_inFlightLock) { return _inFlight.Count; } }
    }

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

    /// <summary>
    /// Resolves a raw Markdown image destination against an optional <paramref name="basePath"/>.
    /// Normalizes multiline/raw <c>data:</c> URIs and never throws on malformed or mid-stream partial URLs/paths.
    /// </summary>
    public static Uri? ResolveUri(string? destination, string? basePath = null)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return null;
        }

        var trimmed = destination.Trim();

        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedData = NormalizeDataUriForSystemUri(trimmed);
            return Uri.TryCreate(normalizedData, UriKind.Absolute, out var dataUri) ? dataUri : null;
        }

        // Explicit URI schemes (http, https, file, wowui, avares, ...)
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absolute) && !string.IsNullOrEmpty(absolute.Scheme))
        {
            return absolute;
        }

        var localCandidate = StripQueryAndFragment(trimmed);
        if (localCandidate.Length == 0 || HasInvalidPathChars(localCandidate))
        {
            return null;
        }

        try
        {
            if (Path.IsPathRooted(localCandidate))
            {
                var fullRooted = Path.GetFullPath(localCandidate);
                return Uri.TryCreate(fullRooted, UriKind.Absolute, out var rootedUri) ? rootedUri : null;
            }

            if (!string.IsNullOrWhiteSpace(basePath))
            {
                var baseTrimmed = basePath.Trim();
                if (Uri.TryCreate(baseTrimmed, UriKind.Absolute, out var baseUri) && !baseUri.IsFile)
                {
                    var normalizedBase = baseTrimmed.EndsWith('/')
                        ? baseUri
                        : (Uri.TryCreate(baseTrimmed + "/", UriKind.Absolute, out var withSlash) ? withSlash : baseUri);
                    if (Uri.TryCreate(normalizedBase, trimmed, out var combined))
                    {
                        return combined;
                    }
                }
                else
                {
                    var baseDir = baseUri is { IsFile: true } ? baseUri.LocalPath : baseTrimmed;
                    if (HasInvalidPathChars(baseDir))
                    {
                        return null;
                    }
                    var fullLocal = Path.GetFullPath(Path.Combine(baseDir, localCandidate));
                    return Uri.TryCreate(fullLocal, UriKind.Absolute, out var fileUri) ? fileUri : null;
                }
            }
        }
        catch
        {
            return null;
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
        if (string.IsNullOrWhiteSpace(destination))
        {
            return ValueTask.FromResult<MarkdownImageData?>(null);
        }

        var trimmed = destination.Trim();

        // Direct RFC 2397 data: fast path — bypasses System.Uri's ~65,519-char length limit on large inline SVGs/PNGs
        // while honoring custom registered 'data' handlers if the caller added a higher-priority override.
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !HasCustomDataHandler())
        {
            return LoadRawDataUriAsync(trimmed, cancellationToken);
        }

        var uri = ResolveUri(trimmed, basePath);
        if (uri is null)
        {
            return ValueTask.FromResult<MarkdownImageData?>(null);
        }

        return LoadUriAsync(uri, cancellationToken);
    }

    /// <summary>Loads and decodes an already-resolved <see cref="Uri"/> with race-free, leak-free single-flight deduplication.</summary>
    public ValueTask<MarkdownImageData?> LoadUriAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();

        if (uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase) && !HasCustomDataHandler())
        {
            return LoadRawDataUriAsync(uri.OriginalString, cancellationToken);
        }

        var key = GetNormalizedUriKey(uri);
        Task<MarkdownImageData?> sharedTask;
        lock (_inFlightLock)
        {
            if (_inFlight.TryGetValue(key, out var existingSlot))
            {
                sharedTask = existingSlot.Task;
            }
            else
            {
                var slot = new InFlightSlot();
                sharedTask = LoadCoreAsync(uri, key, slot);
                slot.Task = sharedTask;
                // Only register in _inFlight when genuinely asynchronous; synchronous completions already ran finally!
                if (!sharedTask.IsCompleted)
                {
                    _inFlight[key] = slot;
                }
            }
        }

        return cancellationToken.CanBeCanceled
            ? new ValueTask<MarkdownImageData?>(sharedTask.WaitAsync(cancellationToken))
            : new ValueTask<MarkdownImageData?>(sharedTask);
    }

    internal static string GetNormalizedUriKey(Uri uri)
    {
        if (uri.IsAbsoluteUri && !uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsoluteUri;
        }
        return uri.OriginalString;
    }

    private ValueTask<MarkdownImageData?> LoadRawDataUriAsync(string rawDataUri, CancellationToken cancellationToken)
    {
        var cacheKey = ComputeDataUriKey(rawDataUri);
        if (CacheMode != AsyncImageCacheMode.None && TryGetCachedSvg(cacheKey, out var cachedSvg))
        {
            return ValueTask.FromResult<MarkdownImageData?>(cachedSvg);
        }

        if (!DataUriAsyncImageLoaderHandler.TryDecodeRawDataUri(rawDataUri.AsSpan(), out var bytes, out var declaredSvg))
        {
            return ValueTask.FromResult<MarkdownImageData?>(null);
        }

        // Inline SVGs parse into immutable NodeVectorPathSpec layers synchronously without ThreadPool hopping or races
        if (declaredSvg || LooksLikeSvg(bytes))
        {
            var svgData = TryDecodeSvgPayload(cacheKey, bytes);
            if (svgData is not null)
            {
                if (CacheMode != AsyncImageCacheMode.None)
                {
                    StoreCachedSvg(cacheKey, svgData);
                }
                return ValueTask.FromResult<MarkdownImageData?>(svgData);
            }
            if (declaredSvg)
            {
                return ValueTask.FromResult<MarkdownImageData?>(null);
            }
        }

        // Raster data: URI (PNG/JPEG/BMP/WebP/GIF) — deduplicate via _inFlight and decode SIMD pixels off-thread
        Task<MarkdownImageData?> sharedTask;
        lock (_inFlightLock)
        {
            if (_inFlight.TryGetValue(cacheKey, out var existingSlot))
            {
                sharedTask = existingSlot.Task;
            }
            else
            {
                var slot = new InFlightSlot();
                sharedTask = DecodeDataBitmapAsync(cacheKey, bytes, slot);
                slot.Task = sharedTask;
                if (!sharedTask.IsCompleted)
                {
                    _inFlight[cacheKey] = slot;
                }
            }
        }

        return cancellationToken.CanBeCanceled
            ? new ValueTask<MarkdownImageData?>(sharedTask.WaitAsync(cancellationToken))
            : new ValueTask<MarkdownImageData?>(sharedTask);
    }

    private async Task<MarkdownImageData?> DecodeDataBitmapAsync(string cacheKey, byte[] encodedBytes, InFlightSlot slot)
    {
        try
        {
            return await Task.Run(() => DecodeRasterPayload(cacheKey, encodedBytes)).ConfigureAwait(false);
        }
        finally
        {
            RemoveInFlightSlot(cacheKey, slot);
        }
    }

    private bool HasCustomDataHandler()
    {
        lock (_handlerLock)
        {
            for (var i = 0; i < _handlers.Count; i++)
            {
                var h = _handlers[i];
                if (h is not DataUriAsyncImageLoaderHandler
                    && h.Priority > 20
                    && Uri.TryCreate("data:text/plain,a", UriKind.Absolute, out var probe)
                    && h.CanHandle(probe))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string NormalizeDataUriForSystemUri(string trimmed)
    {
        var comma = trimmed.IndexOf(',');
        if (comma < 5)
        {
            return trimmed;
        }

        var meta = trimmed.AsSpan(5, comma - 5);
        if (meta.Contains(";base64", StringComparison.OrdinalIgnoreCase))
        {
            var payload = trimmed.AsSpan(comma + 1);
            if (payload.IndexOfAny(['\r', '\n', '\t', ' ']) < 0)
            {
                return trimmed;
            }
            var sb = new StringBuilder(trimmed.Length);
            sb.Append(trimmed.AsSpan(0, comma + 1));
            for (var i = 0; i < payload.Length; i++)
            {
                var c = payload[i];
                if (c is not ('\r' or '\n' or '\t' or ' '))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            return trimmed;
        }

        // Escape raw control/whitespace/quote/angle chars in non-base64 data: URIs so System.Uri accepts them
        var rawPayload = trimmed.AsSpan(comma + 1);
        var escaped = new StringBuilder(trimmed.Length + 32);
        escaped.Append(trimmed.AsSpan(0, comma + 1));
        for (var i = 0; i < rawPayload.Length; i++)
        {
            var c = rawPayload[i];
            switch (c)
            {
                case '\r': escaped.Append("%0D"); break;
                case '\n': escaped.Append("%0A"); break;
                case '\t': escaped.Append("%09"); break;
                case ' ': escaped.Append("%20"); break;
                case '"': escaped.Append("%22"); break;
                case '<': escaped.Append("%3C"); break;
                case '>': escaped.Append("%3E"); break;
                case '#': escaped.Append("%23"); break;
                default: escaped.Append(c); break;
            }
        }
        return escaped.ToString();
    }

    private static string ComputeDataUriKey(string rawDataUri)
    {
        if (rawDataUri.Length <= 512)
        {
            return rawDataUri;
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawDataUri));
        return "data:sha256:" + Convert.ToHexStringLower(hash);
    }

    private bool TryGetCachedSvg(string key, out MarkdownImageData? data)
    {
        lock (_svgCacheLock)
        {
            if (_decodedSvgMap.TryGetValue(key, out var node))
            {
                if (!ReferenceEquals(_decodedSvgLru.First, node))
                {
                    _decodedSvgLru.Remove(node);
                    _decodedSvgLru.AddFirst(node);
                }
                data = node.Value.Data;
                return true;
            }
        }
        data = null;
        return false;
    }

    private void StoreCachedSvg(string key, MarkdownImageData data)
    {
        lock (_svgCacheLock)
        {
            if (_decodedSvgMap.TryGetValue(key, out var existing))
            {
                _decodedSvgLru.Remove(existing);
                _decodedSvgMap.Remove(key);
            }
            while (_decodedSvgMap.Count >= MaxDecodedSvgCacheEntries && _decodedSvgLru.Last is { } oldest)
            {
                _decodedSvgLru.RemoveLast();
                _decodedSvgMap.Remove(oldest.Value.Key);
            }
            var node = new LinkedListNode<SvgCacheEntry>(new SvgCacheEntry(key, data));
            _decodedSvgLru.AddFirst(node);
            _decodedSvgMap[key] = node;
        }
    }

    private void RemoveInFlightSlot(string key, InFlightSlot slot)
    {
        lock (_inFlightLock)
        {
            if (_inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, slot))
            {
                _ = _inFlight.Remove(key);
            }
        }
    }

    private static string StripQueryAndFragment(string path)
    {
        var cut = path.IndexOfAny(['?', '#']);
        return cut >= 0 ? path[..cut] : path;
    }

    private static readonly SearchValues<char> InvalidPathChars = SearchValues.Create("< >\"|*\0".Replace(" ", string.Empty, StringComparison.Ordinal));

    private static bool HasInvalidPathChars(ReadOnlySpan<char> path)
        => path.IndexOfAny(InvalidPathChars) >= 0;

    private async Task<MarkdownImageData?> LoadCoreAsync(Uri uri, string flightKey, InFlightSlot slot)
    {
        try
        {
            var activeCache = ResolveActiveCache();
            ReadOnlyMemory<byte>? encoded = null;
            var isDataUri = uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase);

            if (activeCache is not null && !isDataUri)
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

                if (activeCache is not null && !isDataUri)
                {
                    await activeCache.SetAsync(uri, encoded.Value, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (LooksLikeSvg(encoded.Value.Span))
            {
                var svg = TryDecodeSvgPayload(flightKey, encoded.Value.Span);
                if (svg is not null)
                {
                    return svg;
                }
            }

            return await Task.Run(() => DecodePayload(flightKey, encoded.Value)).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
        finally
        {
            RemoveInFlightSlot(flightKey, slot);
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

    private MarkdownImageData? DecodePayload(string normalizedKey, ReadOnlyMemory<byte> encoded)
    {
        var span = encoded.Span;
        if (LooksLikeSvg(span))
        {
            var svg = TryDecodeSvgPayload(normalizedKey, span);
            if (svg is not null)
            {
                return svg;
            }
        }

        return DecodeRasterPayload(normalizedKey, span);
    }

    private static MarkdownImageData? TryDecodeSvgPayload(string normalizedKey, ReadOnlySpan<byte> span)
    {
        var xml = Encoding.UTF8.GetString(span);
        if (!TrySanitizeBenignSvgDoctype(xml, out var sanitizedXml))
        {
            return null;
        }

        var parsed = SvgDocumentParser.Parse(sanitizedXml);
        if (parsed.Succeeded && parsed.Spec is not null)
        {
            var imageKey = ImageKey.FromUri(normalizedKey);
            var w = parsed.ViewBoxWidth > 0f ? parsed.ViewBoxWidth : 24f;
            var h = parsed.ViewBoxHeight > 0f ? parsed.ViewBoxHeight : 24f;
            return new MarkdownImageData(imageKey, null, parsed.Spec, w, h);
        }
        return null;
    }

    /// <summary>
    /// Strips harmless external-less W3C <c>&lt;!DOCTYPE svg PUBLIC/SYSTEM "..."&gt;</c> headers emitted by tools
    /// such as Graphviz, PlantUML, Illustrator, and Inkscape, while strictly rejecting any DTD internal subset
    /// (<c>[...]</c>) or <c>&lt;!ENTITY</c> declaration to preserve 100% XXE / Billion-Laughs security.
    /// </summary>
    private static bool TrySanitizeBenignSvgDoctype(string xml, out string sanitized)
    {
        sanitized = xml;
        if (xml.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var doctypeIdx = xml.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
        if (doctypeIdx < 0)
        {
            return true;
        }

        var svgRootIdx = xml.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        if (svgRootIdx >= 0 && doctypeIdx > svgRootIdx)
        {
            return false;
        }

        var closeAngle = xml.IndexOf('>', doctypeIdx + 9);
        if (closeAngle < 0)
        {
            return false;
        }

        var doctypeSlice = xml.AsSpan(doctypeIdx, closeAngle - doctypeIdx + 1);
        // Reject any internal DTD subset `[ ... ]` or nested `<` inside DOCTYPE
        if (doctypeSlice.IndexOf('[') >= 0 || doctypeSlice.Slice(9).IndexOf('<') >= 0)
        {
            return false;
        }

        sanitized = string.Concat(xml.AsSpan(0, doctypeIdx), xml.AsSpan(closeAngle + 1));
        return !sanitized.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
    }

    private MarkdownImageData? DecodeRasterPayload(string normalizedKey, ReadOnlySpan<byte> span)
    {
        try
        {
            var imageKey = ImageKey.FromUri(normalizedKey);
            var bitmap = _decoder.Decode(span, premultiplyAlpha: true);
            return new MarkdownImageData(imageKey, bitmap, null, bitmap.Width, bitmap.Height);
        }
        catch
        {
            return null;
        }
    }

    internal static bool LooksLikeSvg(ReadOnlySpan<byte> bytes)
    {
        var i = 0;
        // Skip optional UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            i = 3;
        }

        // Skip leading whitespace, <?xml ...?> processing instructions, <!-- ... --> comments, and <!DOCTYPE ...>
        var scanLimit = Math.Min(bytes.Length, 16 * 1024);
        while (i < scanLimit)
        {
            while (i < scanLimit && (bytes[i] == (byte)' ' || bytes[i] == (byte)'\t' || bytes[i] == (byte)'\r' || bytes[i] == (byte)'\n'))
            {
                i++;
            }
            if (i >= scanLimit || bytes[i] != (byte)'<')
            {
                return false;
            }

            var rem = bytes.Slice(i);
            if (rem.StartsWith("<!--"u8))
            {
                var closeComment = rem.Slice(4).IndexOf("-->"u8);
                if (closeComment < 0) return false;
                i += 4 + closeComment + 3;
                continue;
            }
            if (rem.StartsWith("<?"u8))
            {
                var closePi = rem.Slice(2).IndexOf("?>"u8);
                if (closePi < 0) return false;
                i += 2 + closePi + 2;
                continue;
            }
            if (rem.Length >= 9 && rem[1] == (byte)'!'
                && (rem[2] is (byte)'D' or (byte)'d')
                && (rem[3] is (byte)'O' or (byte)'o'))
            {
                // Skip <!DOCTYPE ...> including optional internal subset [...]
                var p = 2;
                var bracketDepth = 0;
                while (p < rem.Length)
                {
                    if (rem[p] == (byte)'[') bracketDepth++;
                    else if (rem[p] == (byte)']' && bracketDepth > 0) bracketDepth--;
                    else if (rem[p] == (byte)'>' && bracketDepth == 0)
                    {
                        p++;
                        break;
                    }
                    p++;
                }
                i += p;
                continue;
            }

            // Root element tag reached: check <svg (or <ns:svg)
            if (rem.Length >= 4
                && (rem[1] is (byte)'s' or (byte)'S')
                && (rem[2] is (byte)'v' or (byte)'V')
                && (rem[3] is (byte)'g' or (byte)'G')
                && (rem.Length == 4 || rem[4] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'>' or (byte)'/'))
            {
                return true;
            }

            var probeLen = Math.Min(rem.Length, 256);
            var head = Encoding.UTF8.GetString(rem.Slice(0, probeLen));
            return head.Contains("<svg", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
