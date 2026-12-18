using System.Collections.Concurrent;
using WowUI.Rendering.Web;

namespace WowUI.PreviewHost;

/// <summary>
/// Owns a single dedicated worker thread (ensuring <see cref="WowUI.Reactive.ReactiveScheduler"/> thread
/// affinity and single-threaded <see cref="SkiaWasmRenderBackend"/> safety) and manages all active
/// <see cref="PreviewSession"/> instances plus a shared <see cref="SkiaFontManager"/>.
/// </summary>
public sealed class PreviewSessionManager : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _workerThread;
    private readonly Dictionary<string, PreviewSession> _sessions = new(StringComparer.Ordinal);
    private readonly OverlayExternalFileResolver _sharedResolver = new();
    private SkiaFontManager? _sharedFontManager;
    private bool _disposed;

    public event Action<PreviewFrameNotification>? FrameProduced;
    public event Action<PreviewStatusNotification>? StatusChanged;
    public event Action<PreviewRevealSourceNotification>? SourceRevealed;

    public PreviewSessionManager()
    {
        _workerThread = new Thread(RunPump)
        {
            IsBackground = true,
            Name = "WowUI.PreviewHost.Dispatcher"
        };
        _workerThread.Start();
    }

    private void RunPump()
    {
        _sharedFontManager = new SkiaFontManager();
        try
        {
            foreach (var work in _queue.GetConsumingEnumerable())
            {
                try
                {
                    work();
                }
                catch
                {
                    // Individual TaskCompletionSources capture exceptions; keep the pump alive.
                }
            }
        }
        finally
        {
            foreach (var session in _sessions.Values)
            {
                try { session.Dispose(); } catch { }
            }
            _sessions.Clear();
            _sharedFontManager?.Dispose();
            _sharedFontManager = null;
        }
    }

    public Task<T> InvokeAsync<T>(Func<T> action)
    {
        if (_disposed)
        {
            return Task.FromException<T>(new ObjectDisposedException(nameof(PreviewSessionManager)));
        }

        if (Thread.CurrentThread == _workerThread)
        {
            return Task.FromResult(action());
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add(() =>
            {
                try
                {
                    tcs.TrySetResult(action());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
        }
        catch (InvalidOperationException)
        {
            tcs.TrySetException(new ObjectDisposedException(nameof(PreviewSessionManager)));
        }

        return tcs.Task;
    }

    private void Post(Action action)
    {
        if (_disposed) return;
        try
        {
            _queue.Add(action);
        }
        catch (InvalidOperationException)
        {
            // Shutting down.
        }
    }

    public Task<PreviewFrameNotification> OpenAsync(PreviewOpenParams p, bool allowBackgroundBuild = true)
    {
        return InvokeAsync(() =>
        {
            if (!_sessions.TryGetValue(p.SessionId, out var session))
            {
                session = new PreviewSession(
                    p.SessionId,
                    _sharedFontManager!,
                    _sharedResolver,
                    frame => FrameProduced?.Invoke(frame),
                    status => StatusChanged?.Invoke(status),
                    reveal => SourceRevealed?.Invoke(reveal),
                    Post);
                _sessions[p.SessionId] = session;
            }

            return session.Open(p.FilePath, p.Source, p.WorkspaceRoot, p.Options, allowBackgroundBuild);
        });
    }

    public Task<PreviewFrameNotification?> UpdateDocumentAsync(PreviewUpdateDocumentParams p)
    {
        return InvokeAsync<PreviewFrameNotification?>(() =>
        {
            _sharedResolver.SetBuffer(p.FilePath, p.Source);
            if (_sessions.TryGetValue(p.SessionId, out var session))
            {
                return session.UpdateDocument(p.FilePath, p.Source, p.TriggerRebuild);
            }

            // If sessionId is "*" or omitted, update every open session that might import this file.
            PreviewFrameNotification? last = null;
            foreach (var s in _sessions.Values)
            {
                last = s.UpdateDocument(p.FilePath, p.Source, p.TriggerRebuild);
            }
            return last;
        });
    }

    public Task<PreviewFrameNotification?> SetOptionsAsync(PreviewSetOptionsParams p)
    {
        return InvokeAsync<PreviewFrameNotification?>(() =>
            _sessions.TryGetValue(p.SessionId, out var s) ? s.SetOptions(p.Options) : null);
    }

    public Task<PreviewFrameNotification?> PointerEventAsync(PreviewPointerEventParams p)
    {
        return InvokeAsync<PreviewFrameNotification?>(() =>
            _sessions.TryGetValue(p.SessionId, out var s) ? s.HandlePointerEvent(p) : null);
    }

    public Task<PreviewFrameNotification?> KeyEventAsync(PreviewKeyEventParams p)
    {
        return InvokeAsync<PreviewFrameNotification?>(() =>
            _sessions.TryGetValue(p.SessionId, out var s) ? s.HandleKeyEvent(p) : null);
    }

    public Task<PreviewInspectResult> InspectAtAsync(PreviewInspectAtParams p)
    {
        return InvokeAsync(() =>
            _sessions.TryGetValue(p.SessionId, out var s)
                ? s.InspectAt(p.X, p.Y, p.Reveal)
                : new PreviewInspectResult(Hit: false));
    }

    public Task<PreviewFrameNotification?> HighlightSourceAsync(PreviewHighlightSourceParams p)
    {
        return InvokeAsync<PreviewFrameNotification?>(() =>
            _sessions.TryGetValue(p.SessionId, out var s) ? s.HighlightSourceLine(p.FilePath, p.Line) : null);
    }

    public async Task<PreviewFrameNotification?> RebuildAsync(PreviewRebuildParams p, CancellationToken ct = default)
    {
        var session = await InvokeAsync(() => _sessions.TryGetValue(p.SessionId, out var s) ? s : null).ConfigureAwait(false);
        if (session is null) return null;
        return await session.RebuildAndRenderAsync(ct).ConfigureAwait(false);
    }

    public Task<bool> CloseAsync(string sessionId)
    {
        return InvokeAsync(() =>
        {
            if (_sessions.Remove(sessionId, out var session))
            {
                session.Dispose();
                return true;
            }
            return false;
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        if (Thread.CurrentThread != _workerThread && _workerThread.IsAlive)
        {
            _workerThread.Join(TimeSpan.FromSeconds(3));
        }
        _queue.Dispose();
    }
}
