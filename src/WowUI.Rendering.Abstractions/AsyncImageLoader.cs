using System.Collections.Concurrent;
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
    private readonly ConcurrentDictionary<ImageKey, Task<DecodedImage>> _inFlight = new();
    private long _cacheHits;
    private long _totalLoads;
    private long _deduplicatedJoins;

    public AsyncImageLoader(
        ImageSourceRegistry registry,
        IImageDecoder? decoder = null,
        IUiDispatcher? dispatcher = null,
        Action? onImageReady = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _decoder = decoder ?? SimdCodecsImageDecoder.Default;
        _dispatcher = dispatcher;
        _onImageReady = onImageReady;
    }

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
}
