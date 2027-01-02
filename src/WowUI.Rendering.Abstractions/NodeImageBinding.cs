using System.Runtime.CompilerServices;
using WowUI.Core;

namespace WowUI.Rendering.Abstractions;

/// <summary>
/// Arena-scoped ambient image binding and asynchronous source loading service used by both declarative
/// <c>&lt;img src="..." fit="..." /&gt;</c> templates and UI controls (such as <c>AntImage</c>).
/// Automatically resolves the active <see cref="RenderFramePipeline"/> and <see cref="AsyncImageLoader"/>,
/// handles synchronous cache hits, off-thread decode, fallback cascading, rapid source replacement cancellation,
/// and UI-thread marshalling with zero reflection.
/// </summary>
public static class NodeImageBinding
{
    private static readonly ConditionalWeakTable<NodeArena, ArenaImageState> ArenaStates = [];

    /// <summary>Associates <paramref name="pipeline"/> with <paramref name="arena"/> and starts any pending image loads.</summary>
    public static void AttachPipeline(NodeArena arena, RenderFramePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(pipeline);

        var state = ArenaStates.GetValue(arena, static a => new ArenaImageState(a));
        state.AttachPipeline(pipeline);
    }

    /// <summary>Returns the active <see cref="RenderFramePipeline"/> attached to <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static RenderFramePipeline? TryGetPipeline(NodeArena? arena)
        => arena is not null && ArenaStates.TryGetValue(arena, out var state) ? state.TryGetPipeline() : null;

    /// <summary>Removes entries for destroyed nodes from <paramref name="arena"/> and cancels any in-flight loads.</summary>
    public static void PruneDeadEntries(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (ArenaStates.TryGetValue(arena, out var state))
        {
            state.PruneDeadEntries();
        }
    }

    /// <summary>Parses a CSS/declarative <c>fit</c> string (<c>fill</c>/<c>contain</c>/<c>cover</c>/<c>none</c>) into <see cref="ImageFit"/>.</summary>
    public static ImageFit ParseFit(string? fit, ImageFit defaultFit = ImageFit.Contain)
    {
        if (string.IsNullOrWhiteSpace(fit))
        {
            return defaultFit;
        }

        var trimmed = fit.Trim();
        if (trimmed.Equals("fill", StringComparison.OrdinalIgnoreCase)) return ImageFit.Fill;
        if (trimmed.Equals("contain", StringComparison.OrdinalIgnoreCase)) return ImageFit.Contain;
        if (trimmed.Equals("scale-down", StringComparison.OrdinalIgnoreCase)) return ImageFit.Contain;
        if (trimmed.Equals("cover", StringComparison.OrdinalIgnoreCase)) return ImageFit.Cover;
        if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase)) return ImageFit.None;
        return defaultFit;
    }

    /// <summary>Identity overload allowing strongly-typed <see cref="ImageFit"/> expressions in <c>&lt;img fit={...} /&gt;</c> bindings without boxing.</summary>
    public static ImageFit ParseFit(ImageFit fit, ImageFit defaultFit = ImageFit.Contain) => fit;

    /// <summary>Updates the <see cref="ImageFit"/> mode for <paramref name="node"/>, re-applying immediately if an image is already bound.</summary>
    public static void SetFit(NodeArena arena, NodeId node, ImageFit fit)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node)) return;

        var state = ArenaStates.GetValue(arena, static a => new ArenaImageState(a));
        state.SetFit(node, fit);
    }

    /// <summary>Parses and updates the <see cref="ImageFit"/> mode for <paramref name="node"/>.</summary>
    public static void SetFit(NodeArena arena, NodeId node, string? fit)
        => SetFit(arena, node, ParseFit(fit));

    /// <summary>
    /// Binds an image source string (local path, <c>file://</c>, <c>http(s)://</c>, or <c>data:</c> URI) to
    /// <paramref name="node"/> with the specified <paramref name="fit"/>, optional <paramref name="fallback"/> source,
    /// and UI-thread completion/error callbacks.
    /// </summary>
    public static void BindSource(
        NodeArena arena,
        NodeId node,
        string? src,
        ImageFit? fit = null,
        string? fallback = null,
        Action<ImageKey, DecodedImage>? onLoaded = null,
        Action? onError = null,
        AsyncImageLoader? loaderOverride = null,
        RenderFramePipeline? pipelineOverride = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone || !arena.IsAlive(node)) return;

        var state = ArenaStates.GetValue(arena, static a => new ArenaImageState(a));
        state.BindSource(node, src, fit, fallback, onLoaded, onError, loaderOverride, pipelineOverride);
    }

    /// <summary>String-fit overload for declarative <c>&lt;img src=... fit=... /&gt;</c> bindings.</summary>
    public static void BindSource(
        NodeArena arena,
        NodeId node,
        string? src,
        string? fit,
        string? fallback = null,
        Action<ImageKey, DecodedImage>? onLoaded = null,
        Action? onError = null,
        AsyncImageLoader? loaderOverride = null,
        RenderFramePipeline? pipelineOverride = null)
        => BindSource(arena, node, src, ParseFit(fit), fallback, onLoaded, onError, loaderOverride, pipelineOverride);

    /// <summary>Cancels any pending image load for <paramref name="node"/> and removes its binding state.</summary>
    public static void Unbind(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (node.IsNone) return;

        if (ArenaStates.TryGetValue(arena, out var state))
        {
            state.Unbind(node);
        }
    }

    private sealed class BindingEntry
    {
        public NodeId Node;
        public string? Source;
        public string? Fallback;
        public ImageFit Fit = ImageFit.Contain;
        public ImageKey LoadedKey = ImageKey.None;
        public bool HasLoadedImage;
        public bool PendingPipeline;
        public int RequestId;
        public Action<ImageKey, DecodedImage>? OnLoaded;
        public Action? OnError;
        public AsyncImageLoader? LoaderOverride;
        public RenderFramePipeline? PipelineOverride;
        public CancellationTokenSource? Cts;

        public void CancelInFlight()
        {
            var cts = Cts;
            Cts = null;
            if (cts is not null)
            {
                try
                {
                    cts.Cancel();
                }
                finally
                {
                    cts.Dispose();
                }
            }
        }

        public void ReleaseCallbacksAndOverrides()
        {
            OnLoaded = null;
            OnError = null;
            LoaderOverride = null;
            PipelineOverride = null;
        }
    }

    /// <summary>Returns the number of active image bindings currently tracked for <paramref name="arena"/>.</summary>
    public static int GetActiveBindingCount(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return ArenaStates.TryGetValue(arena, out var state) ? state.EntryCount : 0;
    }

    private sealed class ArenaImageState
    {
        private readonly NodeArena _arena;
        private Dictionary<uint, BindingEntry>? _entries;
        private List<uint>? _pruneScratch;
        private WeakReference<RenderFramePipeline>? _pipelineRef;
        private Action<ArenaImageState>? _resumePendingLoads;
        private Action<ArenaImageState>? _pruneAction;

        public ArenaImageState(NodeArena arena)
        {
            _arena = arena;
            _arena.NodeDestroyed += OnNodeDestroyed;
        }

        public int EntryCount => _entries?.Count ?? 0;

        private void OnNodeDestroyed(NodeId node)
        {
            if (_entries is not null && _entries.Remove(node.RawValue, out var entry))
            {
                entry.RequestId++;
                entry.CancelInFlight();
                entry.ReleaseCallbacksAndOverrides();
            }
        }

        public RenderFramePipeline? TryGetPipeline()
            => _pipelineRef is not null && _pipelineRef.TryGetTarget(out var pipeline) ? pipeline : null;

        public void AttachPipeline(RenderFramePipeline pipeline)
        {
            _pipelineRef = new WeakReference<RenderFramePipeline>(pipeline);
            var resume = _resumePendingLoads;
            if (resume is not null)
            {
                _resumePendingLoads = null;
                resume(this);
            }
        }

        private static void ResumePendingLoadsCore(ArenaImageState state)
        {
            var entries = state._entries;
            if (entries is null || entries.Count == 0) return;

            List<BindingEntry>? pending = null;
            foreach (var entry in entries.Values)
            {
                if (entry.PendingPipeline && state._arena.IsAlive(entry.Node))
                {
                    pending ??= [with(4)];
                    pending.Add(entry);
                }
            }

            if (pending is not null)
            {
                for (var i = 0; i < pending.Count; i++)
                {
                    var e = pending[i];
                    e.PendingPipeline = false;
                    state.StartLoad(e, e.Source, allowFallback: true);
                }
            }
        }

        public void SetFit(NodeId node, ImageFit fit)
        {
            var entries = _entries ??= [];
            if (!entries.TryGetValue(node.RawValue, out var entry))
            {
                entry = new BindingEntry { Node = node, Fit = fit };
                entries[node.RawValue] = entry;
                _pruneAction = PruneDeadEntriesCore;
            }
            else
            {
                entry.Fit = fit;
            }

            var pipeline = entry.PipelineOverride ?? TryGetPipeline();
            if (pipeline is not null)
            {
                if (entry.HasLoadedImage && !entry.LoadedKey.IsNone)
                {
                    pipeline.SetNodeImage(node, entry.LoadedKey, fit);
                }
                else if (pipeline.GetNodeImage(node) is { Key: var existingKey } existing && !existingKey.IsNone)
                {
                    pipeline.SetNodeImage(node, existingKey, fit, existing.Sampling);
                }
            }
        }

        public void BindSource(
            NodeId node,
            string? src,
            ImageFit? fit,
            string? fallback,
            Action<ImageKey, DecodedImage>? onLoaded,
            Action? onError,
            AsyncImageLoader? loaderOverride,
            RenderFramePipeline? pipelineOverride)
        {
            var entries = _entries ??= [];
            if (!entries.TryGetValue(node.RawValue, out var entry))
            {
                entry = new BindingEntry { Node = node };
                entries[node.RawValue] = entry;
                _pruneAction = PruneDeadEntriesCore;
            }

            var effectiveFit = fit ?? entry.Fit;
            var sameSource = string.Equals(entry.Source, src, StringComparison.Ordinal);
            var sameFallback = string.Equals(entry.Fallback, fallback, StringComparison.Ordinal);
            var sameLoader = ReferenceEquals(entry.LoaderOverride, loaderOverride);
            var samePipeline = ReferenceEquals(entry.PipelineOverride, pipelineOverride);

            entry.Fit = effectiveFit;
            entry.Fallback = fallback;
            entry.OnLoaded = onLoaded;
            entry.OnError = onError;
            entry.LoaderOverride = loaderOverride;
            entry.PipelineOverride = pipelineOverride;

            var pipeline = pipelineOverride ?? TryGetPipeline();

            // Fast path: source unchanged and already loaded -> just sync fit and notify callback.
            if (sameSource && sameFallback && sameLoader && samePipeline && entry.HasLoadedImage && !entry.LoadedKey.IsNone)
            {
                if (pipeline is not null && pipeline.Images.TryGet(entry.LoadedKey, out var cached, out _) && cached is not null)
                {
                    pipeline.SetNodeImage(node, entry.LoadedKey, effectiveFit);
                    onLoaded?.Invoke(entry.LoadedKey, cached);
                    return;
                }
            }

            entry.Source = src;
            entry.CancelInFlight();
            entry.RequestId++;
            entry.HasLoadedImage = false;
            entry.LoadedKey = ImageKey.None;
            entry.PendingPipeline = false;

            if (string.IsNullOrWhiteSpace(src))
            {
                pipeline?.ClearNodeImage(node);
                return;
            }

            StartLoad(entry, src, allowFallback: true);
        }

        public void Unbind(NodeId node)
        {
            if (_entries is not null && _entries.Remove(node.RawValue, out var entry))
            {
                entry.RequestId++;
                entry.CancelInFlight();
                var pipeline = entry.PipelineOverride ?? TryGetPipeline();
                entry.ReleaseCallbacksAndOverrides();
                if (pipeline is not null && _arena.IsAlive(node))
                {
                    pipeline.ClearNodeImage(node);
                }
            }
        }

        public void PruneDeadEntries() => _pruneAction?.Invoke(this);

        private static void PruneDeadEntriesCore(ArenaImageState state)
        {
            var entries = state._entries;
            if (entries is null || entries.Count == 0) return;

            var scratch = state._pruneScratch ??= [with(8)];
            scratch.Clear();
            foreach (var kv in entries)
            {
                if (!state._arena.IsAlive(kv.Value.Node))
                {
                    scratch.Add(kv.Key);
                }
            }

            for (var i = 0; i < scratch.Count; i++)
            {
                if (entries.Remove(scratch[i], out var entry))
                {
                    entry.RequestId++;
                    entry.CancelInFlight();
                    entry.ReleaseCallbacksAndOverrides();
                }
            }
            scratch.Clear();
        }

        private void StartLoad(BindingEntry entry, string? sourceToLoad, bool allowFallback)
        {
            if (string.IsNullOrWhiteSpace(sourceToLoad))
            {
                return;
            }

            var pipeline = entry.PipelineOverride ?? TryGetPipeline();
            var loader = entry.LoaderOverride ?? pipeline?.ImageLoader;
            if (loader is null)
            {
                // Defer until RenderFramePipeline attaches to this arena (keeps headless arena-only unit tests side-effect-free
                // and avoids rooting AsyncImageLoader from RenderFramePipeline..ctor when no images are bound).
                entry.PendingPipeline = true;
                _resumePendingLoads = ResumePendingLoadsCore;
                return;
            }

            var key = ImageKey.FromUri(sourceToLoad.Trim());

            // Fast synchronous cache hit (checks both pipeline.Images and loader.Registry).
            var registry = pipeline?.Images ?? loader.Registry;
            if (registry.TryGet(key, out var cachedImage, out _) && cachedImage is not null)
            {
                ApplyLoadedOnUiThread(entry, entry.RequestId, key, cachedImage, pipeline);
                return;
            }

            if (!ReferenceEquals(loader.Registry, registry)
                && loader.Registry.TryGet(key, out var loaderCached, out _)
                && loaderCached is not null)
            {
                pipeline?.Images.Register(key, loaderCached);
                ApplyLoadedOnUiThread(entry, entry.RequestId, key, loaderCached, pipeline);
                return;
            }

            var requestId = entry.RequestId;
            var cts = new CancellationTokenSource();
            entry.Cts = cts;
            var ct = cts.Token;

            _ = RunAsyncLoad(entry, requestId, key, sourceToLoad, allowFallback, loader, pipeline, ct);
        }

        private async Task RunAsyncLoad(
            BindingEntry entry,
            int requestId,
            ImageKey key,
            string source,
            bool allowFallback,
            AsyncImageLoader loader,
            RenderFramePipeline? pipeline,
            CancellationToken ct)
        {
            try
            {
                var decoded = await loader.LoadFromSourceAsync(key, source, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                DispatchToUi(pipeline, () => ApplyLoadedOnUiThread(entry, requestId, key, decoded, pipeline));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Expected when node unmounts or Src changes mid-flight.
            }
            catch (Exception)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                DispatchToUi(pipeline, () => HandleErrorOnUiThread(entry, requestId, source, allowFallback, pipeline));
            }
        }

        private void ApplyLoadedOnUiThread(
            BindingEntry entry,
            int requestId,
            ImageKey key,
            DecodedImage decoded,
            RenderFramePipeline? pipeline)
        {
            if (entry.RequestId != requestId || !_arena.IsAlive(entry.Node))
            {
                return;
            }

            entry.LoadedKey = key;
            entry.HasLoadedImage = true;
            var effectivePipeline = pipeline ?? entry.PipelineOverride ?? TryGetPipeline();
            if (effectivePipeline is not null)
            {
                effectivePipeline.SetNodeImage(entry.Node, key, decoded, entry.Fit);
            }
            entry.OnLoaded?.Invoke(key, decoded);
        }

        private void HandleErrorOnUiThread(
            BindingEntry entry,
            int requestId,
            string failedSource,
            bool allowFallback,
            RenderFramePipeline? pipeline)
        {
            if (entry.RequestId != requestId || !_arena.IsAlive(entry.Node))
            {
                return;
            }

            entry.LoadedKey = ImageKey.None;
            entry.HasLoadedImage = false;
            var effectivePipeline = pipeline ?? entry.PipelineOverride ?? TryGetPipeline();
            effectivePipeline?.ClearNodeImage(entry.Node);

            if (allowFallback)
            {
                entry.OnError?.Invoke();
                var fallback = entry.Fallback;
                if (!string.IsNullOrWhiteSpace(fallback)
                    && !string.Equals(fallback.Trim(), failedSource.Trim(), StringComparison.Ordinal)
                    && entry.RequestId == requestId
                    && _arena.IsAlive(entry.Node))
                {
                    StartLoad(entry, fallback, allowFallback: false);
                }
            }
        }

        private static void DispatchToUi(RenderFramePipeline? pipeline, Action action)
        {
            if (pipeline is not null)
            {
                pipeline.PostToUiThread(action);
            }
            else
            {
                action();
            }
        }
    }
}
