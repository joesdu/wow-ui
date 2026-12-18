namespace WowUI.Demo.Shared.Interop.Services;

/// <summary>
/// Per-instance asynchronous persistence service for saving plugin description drafts.
/// </summary>
public interface IDraftSaver
{
    /// <summary>Persists <paramref name="text"/> asynchronously while honoring <paramref name="cancellationToken"/>.</summary>
    Task SaveAsync(string text, CancellationToken cancellationToken);
}

/// <summary>
/// Deterministic, race-free draft persistence helper used by the interop samples.
/// Defaults to immediate completion unless a per-instance delegate or <see cref="IDraftSaver"/> is provided.
/// </summary>
public static class Drafts
{
    /// <summary>Default <see cref="IDraftSaver"/> that completes immediately unless canceled.</summary>
    public static IDraftSaver Default { get; } = new CompletedDraftSaver();

    /// <summary>Persists <paramref name="text"/> using the default immediate completion path.</summary>
    public static Task SaveAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled(cancellationToken)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Persists <paramref name="text"/> via <paramref name="saveHandler"/> when provided,
    /// otherwise via <paramref name="saver"/> or <see cref="SaveAsync(string, CancellationToken)"/>.
    /// </summary>
    public static Task SaveAsync(
        string text,
        Func<string, CancellationToken, Task>? saveHandler,
        IDraftSaver? saver,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (saveHandler is not null)
        {
            return saveHandler(text, cancellationToken);
        }

        return saver is not null
            ? saver.SaveAsync(text, cancellationToken)
            : Task.CompletedTask;
    }

    private sealed class CompletedDraftSaver : IDraftSaver
    {
        public Task SaveAsync(string text, CancellationToken cancellationToken)
            => Drafts.SaveAsync(text, cancellationToken);
    }
}
