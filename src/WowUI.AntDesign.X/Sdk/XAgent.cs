using System.Text;
using WowUI.Reactive;

namespace WowUI.AntDesign.X;

/// <summary>Request descriptor passed into an <see cref="XAgent"/> execution.</summary>
public sealed record XAgentRequest(
    string Message,
    IReadOnlyList<XChatMessage>? History = null,
    IReadOnlyList<XAttachmentItem>? Attachments = null,
    string? Model = null);

/// <summary>
/// Reactive AI agent orchestrator (C# equivalent of Ant Design X's <c>useXAgent</c>) managing
/// <see cref="IsRequesting"/>, streaming chunk accumulation, cancellation via <see cref="Abort"/>,
/// and custom async handlers or <see cref="XRequest"/> backends.
/// </summary>
public sealed class XAgent : IDisposable
{
    private readonly Func<XAgentRequest, Action<string>, CancellationToken, Task<string>> _handler;
    private readonly XRequest? _boundRequest;
    private readonly ReactiveScheduler _scheduler;
    private CancellationTokenSource? _activeCts;
    private bool _disposed;

    /// <summary>Reactive signal indicating whether this agent is currently processing a request.</summary>
    public Signal<bool> IsRequesting { get; }

    /// <summary>Creates an <see cref="XAgent"/> backed by a custom streaming async <paramref name="handler"/>.</summary>
    public XAgent(
        Func<XAgentRequest, Action<string>, CancellationToken, Task<string>> handler,
        ReactiveScheduler? scheduler = null)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        IsRequesting = new Signal<bool>(false, _scheduler);
    }

    /// <summary>Creates an <see cref="XAgent"/> backed by an <see cref="XRequest"/> streaming client.</summary>
    public XAgent(XRequest request, ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        _boundRequest = request;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        IsRequesting = new Signal<bool>(false, _scheduler);
        _handler = (agentRequest, onUpdate, ct) => ExecuteViaXRequestAsync(request, agentRequest, onUpdate, ct);
    }

    /// <summary>Cancels the active in-flight agent request, if any.</summary>
    public void Abort()
    {
        _boundRequest?.Abort();
        var cts = Interlocked.Exchange(ref _activeCts, null);
        if (cts is null)
        {
            return;
        }
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Dispatches <paramref name="request"/> to the configured handler, accumulating streamed deltas and
    /// driving <see cref="IsRequesting"/>, <paramref name="onUpdate"/>, <paramref name="onSuccess"/>, and <paramref name="onError"/>.
    /// </summary>
    public async Task<string> RequestAsync(
        XAgentRequest request,
        Action<string>? onUpdate = null,
        Action<string>? onSuccess = null,
        Action<Exception>? onError = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = Interlocked.Exchange(ref _activeCts, linkedCts);
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        var accumulated = new StringBuilder(256);
        MarshalToScheduler(() => IsRequesting.Value = true);
        try
        {
            void HandleDelta(string delta)
            {
                if (!string.IsNullOrEmpty(delta))
                {
                    accumulated.Append(delta);
                }
                onUpdate?.Invoke(delta);
            }

            var returned = await _handler(request, HandleDelta, linkedCts.Token);
            var finalText = accumulated.Length == 0
                ? (returned ?? string.Empty)
                : (!string.IsNullOrEmpty(returned) && returned.Length >= accumulated.Length
                    ? returned
                    : accumulated.ToString());

            onSuccess?.Invoke(finalText);
            return finalText;
        }
        catch (Exception ex) when (onError is not null)
        {
            onError(ex);
            return accumulated.ToString();
        }
        finally
        {
            _ = Interlocked.CompareExchange(ref _activeCts, null, linkedCts);
            linkedCts.Dispose();
            MarshalToScheduler(() => IsRequesting.Value = false);
        }
    }

    private void MarshalToScheduler(Action action)
    {
        if (_scheduler.CheckAccess())
        {
            action();
        }
        else
        {
            _scheduler.PostToFrame(action);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Abort();
    }

    private static async Task<string> ExecuteViaXRequestAsync(
        XRequest request,
        XAgentRequest agentRequest,
        Action<string> onUpdate,
        CancellationToken ct)
    {
        var messages = new List<XRequestMessage>((agentRequest.History?.Count ?? 0) + 1);
        if (agentRequest.History is not null)
        {
            for (var i = 0; i < agentRequest.History.Count; i++)
            {
                var item = agentRequest.History[i];
                var role = item.Role switch
                {
                    XMessageRole.System => "system",
                    XMessageRole.Assistant => "assistant",
                    XMessageRole.Tool => "tool",
                    _ => "user"
                };
                messages.Add(new XRequestMessage(role, item.Content));
            }
        }
        messages.Add(new XRequestMessage("user", agentRequest.Message));

        var payload = new XRequestPayload(
            Messages: messages,
            Model: agentRequest.Model ?? request.Model,
            Stream: true);

        var finalText = string.Empty;
        Exception? capturedError = null;

        await request.RunAsync(
            payload,
            onUpdate: chunk =>
            {
                var delta = XStream.ExtractOpenAiDeltaContent(chunk.Data);
                if (delta is not null)
                {
                    onUpdate(delta);
                }
                else if (!string.IsNullOrEmpty(chunk.Data) && !chunk.Data.TrimStart().StartsWith('{'))
                {
                    onUpdate(chunk.Data);
                }
            },
            onSuccess: full => finalText = full,
            onError: ex => capturedError = ex,
            cancellationToken: ct).ConfigureAwait(false);

        if (capturedError is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(capturedError).Throw();
        }

        return finalText;
    }
}
