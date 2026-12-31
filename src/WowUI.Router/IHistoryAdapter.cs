namespace WowUI.Router;

/// <summary>
/// Platform-agnostic navigation history stack contract allowing <see cref="WowRouter"/> to drive in-memory stacks
/// on desktop/tests, Browser History API (<c>window.history</c>/<c>popstate</c>) on WebAssembly, and native
/// back-stacks on Android/iOS without coupling <c>WowUI.Router</c> to platform assemblies.
/// </summary>
public interface IHistoryAdapter : IDisposable
{
    /// <summary>Initial full URL path present when the adapter starts (e.g. <c>"/"</c> or current browser URL).</summary>
    string InitialLocation { get; }

    /// <summary>Zero-based index of the current entry in the history stack.</summary>
    int Index { get; }

    /// <summary>Total number of entries currently recorded in the history stack.</summary>
    int Length { get; }

    /// <summary>True when navigating backward (<c>delta = -1</c>) is possible.</summary>
    bool CanGoBack { get; }

    /// <summary>True when navigating forward (<c>delta = +1</c>) is possible.</summary>
    bool CanGoForward { get; }

    /// <summary>Appends <paramref name="fullPath"/> after <see cref="Index"/>, truncating any forward entries.</summary>
    void Push(string fullPath);

    /// <summary>Replaces the entry at <see cref="Index"/> with <paramref name="fullPath"/>.</summary>
    void Replace(string fullPath);

    /// <summary>
    /// Inspects the target URL at <c>Index + delta</c> without mutating <see cref="Index"/> so navigation guards can
    /// validate or cancel traversal before history moves.
    /// </summary>
    bool TryPeekGo(int delta, out string targetFullPath);

    /// <summary>Commits a history traversal by <paramref name="delta"/> steps after guards succeed.</summary>
    bool TryGo(int delta, out string targetFullPath);

    /// <summary>
    /// Raised when an external platform event (Browser <c>popstate</c>, deep link, or OS back button) requests
    /// navigating to a new full URL path.
    /// </summary>
    event Action<string>? ExternalNavigationRequested;
}

/// <summary>
/// Platform contract for mobile hardware back-button (Android) and edge-swipe back (iOS) navigation.
/// Implemented by <see cref="WowRouter"/> so mobile hosts can delegate back gestures cleanly.
/// </summary>
public interface IMobileBackNavigationHandler
{
    /// <summary>
    /// Handles a system back gesture. Returns <see langword="true"/> if navigation was consumed (navigated back or
    /// cancelled by a deactivation guard), or <see langword="false"/> when already at the root entry so the OS may exit.
    /// </summary>
    ValueTask<bool> HandleBackPressedAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Deterministic in-memory <see cref="IHistoryAdapter"/> with bounded stack capacity for desktop apps, mobile back
/// stacks, and unit tests.
/// </summary>
public sealed class InMemoryHistoryAdapter : IHistoryAdapter
{
    private readonly List<string> _entries;
    private readonly int _maxEntries;
    private bool _disposed;

    /// <summary>Creates a new in-memory history stack seeded with <paramref name="initialPath"/>.</summary>
    public InMemoryHistoryAdapter(string initialPath = "/", int maxEntries = 256)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _maxEntries = maxEntries;
        var normalized = RouteLocation.Parse(initialPath).FullPath;
        _entries = [with(Math.Min(16, maxEntries)), normalized];
        Index = 0;
    }

    /// <inheritdoc />
    public string InitialLocation => _entries[0];

    /// <inheritdoc />
    public int Index { get; private set; }

    /// <inheritdoc />
    public int Length => _entries.Count;

    /// <inheritdoc />
    public bool CanGoBack => Index > 0;

    /// <inheritdoc />
    public bool CanGoForward => Index >= 0 && Index < _entries.Count - 1;

    /// <summary>Snapshot of all entries currently in the history stack.</summary>
    public IReadOnlyList<string> Entries => _entries;

    /// <inheritdoc />
    public event Action<string>? ExternalNavigationRequested;

    /// <inheritdoc />
    public void Push(string fullPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = RouteLocation.Parse(fullPath).FullPath;
        if (Index < _entries.Count - 1)
        {
            _entries.RemoveRange(Index + 1, _entries.Count - (Index + 1));
        }

        _entries.Add(normalized);
        if (_entries.Count > _maxEntries)
        {
            var overflow = _entries.Count - _maxEntries;
            _entries.RemoveRange(0, overflow);
        }
        Index = _entries.Count - 1;
    }

    /// <inheritdoc />
    public void Replace(string fullPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = RouteLocation.Parse(fullPath).FullPath;
        if (_entries.Count == 0)
        {
            _entries.Add(normalized);
            Index = 0;
        }
        else
        {
            _entries[Index] = normalized;
        }
    }

    /// <inheritdoc />
    public bool TryPeekGo(int delta, out string targetFullPath)
    {
        var next = Index + delta;
        if (delta == 0 || next < 0 || next >= _entries.Count)
        {
            targetFullPath = string.Empty;
            return false;
        }

        targetFullPath = _entries[next];
        return true;
    }

    /// <inheritdoc />
    public bool TryGo(int delta, out string targetFullPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!TryPeekGo(delta, out targetFullPath))
        {
            return false;
        }

        Index += delta;
        return true;
    }

    /// <summary>Simulates an external browser <c>popstate</c> or deep-link navigation event for testing or platform bridging.</summary>
    public void SimulateExternalNavigation(string fullPath)
    {
        if (_disposed) return;
        var normalized = RouteLocation.Parse(fullPath).FullPath;
        SyncPopState(normalized);
        ExternalNavigationRequested?.Invoke(normalized);
    }

    internal void SyncPopState(string normalizedFullPath, int? explicitIndex = null)
    {
        if (_disposed) return;
        if (_entries.Count == 0)
        {
            _entries.Add(normalizedFullPath);
            Index = 0;
            return;
        }

        if (explicitIndex is int targetIdx
            && (uint)targetIdx < (uint)_entries.Count
            && string.Equals(_entries[targetIdx], normalizedFullPath, StringComparison.Ordinal))
        {
            Index = targetIdx;
            return;
        }

        // Search outward from current Index (preferring backward step -d first for browser Back, then forward +d).
        var maxDistance = Math.Max(Index, (_entries.Count - 1) - Index);
        for (var d = 1; d <= maxDistance; d++)
        {
            var backIdx = Index - d;
            if (backIdx >= 0 && string.Equals(_entries[backIdx], normalizedFullPath, StringComparison.Ordinal))
            {
                Index = backIdx;
                return;
            }

            var fwdIdx = Index + d;
            if (fwdIdx < _entries.Count && string.Equals(_entries[fwdIdx], normalizedFullPath, StringComparison.Ordinal))
            {
                Index = fwdIdx;
                return;
            }
        }

        if (string.Equals(_entries[Index], normalizedFullPath, StringComparison.Ordinal))
        {
            return;
        }

        // External hash-change / URL bar edit to a location not yet in the shadow stack pushes a new entry after Index.
        Push(normalizedFullPath);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        ExternalNavigationRequested = null;
    }
}

/// <summary>
/// Delegate-backed <see cref="IHistoryAdapter"/> bridging <see cref="WowRouter"/> to the Browser History API
/// (<c>window.history.pushState</c>/<c>replaceState</c>/<c>go</c> and <c>popstate</c>) without referencing
/// <c>WowUI.Platform.Browser</c> directly.
/// </summary>
public sealed class BrowserHistoryBridgeAdapter : IHistoryAdapter
{
    private readonly InMemoryHistoryAdapter _shadow;
    private readonly Action<string> _pushState;
    private readonly Action<string> _replaceState;
    private readonly Action<int>? _go;
    private bool _disposed;

    /// <summary>Creates a new browser history bridge backed by JS interop callbacks.</summary>
    public BrowserHistoryBridgeAdapter(
        Func<string> readInitialLocation,
        Action<string> pushState,
        Action<string> replaceState,
        Action<int>? go = null)
    {
        ArgumentNullException.ThrowIfNull(readInitialLocation);
        ArgumentNullException.ThrowIfNull(pushState);
        ArgumentNullException.ThrowIfNull(replaceState);

        _pushState = pushState;
        _replaceState = replaceState;
        _go = go;
        _shadow = new InMemoryHistoryAdapter(readInitialLocation());
    }

    /// <inheritdoc />
    public string InitialLocation => _shadow.InitialLocation;

    /// <inheritdoc />
    public int Index => _shadow.Index;

    /// <inheritdoc />
    public int Length => _shadow.Length;

    /// <inheritdoc />
    public bool CanGoBack => _shadow.CanGoBack;

    /// <inheritdoc />
    public bool CanGoForward => _shadow.CanGoForward;

    /// <summary>Snapshot of all entries currently tracked in the shadow history stack.</summary>
    public IReadOnlyList<string> Entries => _shadow.Entries;

    /// <inheritdoc />
    public event Action<string>? ExternalNavigationRequested;

    /// <inheritdoc />
    public void Push(string fullPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = RouteLocation.Parse(fullPath).FullPath;
        _shadow.Push(normalized);
        _pushState(normalized);
    }

    /// <inheritdoc />
    public void Replace(string fullPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = RouteLocation.Parse(fullPath).FullPath;
        _shadow.Replace(normalized);
        _replaceState(normalized);
    }

    /// <inheritdoc />
    public bool TryPeekGo(int delta, out string targetFullPath) => _shadow.TryPeekGo(delta, out targetFullPath);

    /// <inheritdoc />
    public bool TryGo(int delta, out string targetFullPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_shadow.TryGo(delta, out targetFullPath))
        {
            return false;
        }
        _go?.Invoke(delta);
        return true;
    }

    /// <summary>
    /// Invoked by the browser host when <c>window.onpopstate</c> fires with the updated location path
    /// (and optional 0-based <paramref name="historyIndex"/> persisted in <c>history.state</c>).
    /// </summary>
    public void NotifyPopState(string fullPath, int? historyIndex = null)
    {
        if (_disposed) return;
        var normalized = RouteLocation.Parse(fullPath).FullPath;
        _shadow.SyncPopState(normalized, historyIndex);
        ExternalNavigationRequested?.Invoke(normalized);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ExternalNavigationRequested = null;
        _shadow.Dispose();
    }
}
