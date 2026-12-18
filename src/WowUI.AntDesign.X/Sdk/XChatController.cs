using System.Globalization;
using System.Text;
using WowUI.Reactive;

namespace WowUI.AntDesign.X;

/// <summary>
/// Reactive chat session state controller (C# equivalent of Ant Design X's <c>useXChat</c>) coordinating
/// optimistic user messages, token-by-token streaming assistant updates, abort handling, error capture,
/// and regeneration over an <see cref="XAgent"/>.
/// </summary>
public sealed class XChatController : IDisposable
{
    private readonly XAgent _agent;
    private readonly TimeProvider _timeProvider;
    private readonly ReactiveScheduler _scheduler;
    private int _nextMessageSeq;
    private CancellationTokenSource? _activeCts;
    private bool _disposed;

    /// <summary>Reactive immutable snapshot of all messages in the conversation.</summary>
    public Signal<IReadOnlyList<XChatMessage>> Messages { get; }

    /// <summary>Reactive signal indicating whether a response is currently streaming.</summary>
    public Signal<bool> IsRequesting { get; }

    /// <summary>Most recent error message encountered during a chat request, or <see langword="null"/> when clear.</summary>
    public Signal<string?> LastError { get; }

    /// <summary>Creates a new <see cref="XChatController"/> driving <paramref name="agent"/>.</summary>
    public XChatController(
        XAgent agent,
        IReadOnlyList<XChatMessage>? initialMessages = null,
        TimeProvider? timeProvider = null,
        ReactiveScheduler? scheduler = null)
    {
        _agent = agent ?? throw new ArgumentNullException(nameof(agent));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _scheduler = scheduler ?? ReactiveScheduler.Current;
        var seed = initialMessages is { Count: > 0 } ? CopyList(initialMessages) : Array.Empty<XChatMessage>();
        Messages = new Signal<IReadOnlyList<XChatMessage>>(seed, _scheduler);
        IsRequesting = new Signal<bool>(false, _scheduler);
        LastError = new Signal<string?>(null, _scheduler);
    }

    /// <summary>Appends a pre-built <see cref="XChatMessage"/> directly to <see cref="Messages"/>.</summary>
    public void AddMessage(XChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var current = Messages.Peek();
        var next = new XChatMessage[current.Count + 1];
        for (var i = 0; i < current.Count; i++)
        {
            next[i] = current[i];
        }
        next[current.Count] = message;
        Messages.Value = next;
    }

    /// <summary>Replaces the entire message history with <paramref name="messages"/>.</summary>
    public void SetMessages(IReadOnlyList<XChatMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        Messages.Value = CopyList(messages);
    }

    /// <summary>
    /// Optimistically appends a user message and a loading assistant placeholder, then streams tokens
    /// from the backing <see cref="XAgent"/> into the assistant message until completion, abort, or error.
    /// </summary>
    public async Task SendAsync(
        string content,
        IReadOnlyList<XAttachmentItem>? attachments = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(content) && (attachments is null || attachments.Count == 0))
        {
            return;
        }

        var priorHistory = Messages.Peek();
        var userId = NextId("user");
        var assistantId = NextId("assistant");
        var now = _timeProvider.GetUtcNow();

        var userMessage = new XChatMessage(
            Id: userId,
            Role: XMessageRole.User,
            Content: content ?? string.Empty,
            Status: XMessageStatus.Success,
            Timestamp: now,
            Attachments: attachments);

        var assistantPlaceholder = new XChatMessage(
            Id: assistantId,
            Role: XMessageRole.Assistant,
            Content: string.Empty,
            Status: XMessageStatus.Loading,
            Timestamp: now);

        var withOptimistic = new XChatMessage[priorHistory.Count + 2];
        for (var i = 0; i < priorHistory.Count; i++)
        {
            withOptimistic[i] = priorHistory[i];
        }
        withOptimistic[priorHistory.Count] = userMessage;
        withOptimistic[priorHistory.Count + 1] = assistantPlaceholder;

        LastError.Value = null;
        Messages.Value = withOptimistic;

        await ExecuteAssistantTurnAsync(
            assistantId,
            content ?? string.Empty,
            priorHistory,
            attachments,
            ct);
    }

    /// <summary>Cancels the active streaming response, marking the assistant placeholder as <see cref="XMessageStatus.Aborted"/>.</summary>
    public void Abort()
    {
        _agent.Abort();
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
    /// Re-runs the last user turn in the conversation, replacing any trailing assistant response with a
    /// freshly streamed reply.
    /// </summary>
    public async Task RegenerateLastAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var current = Messages.Peek();
        var lastUserIndex = -1;
        for (var i = current.Count - 1; i >= 0; i--)
        {
            if (current[i].Role == XMessageRole.User)
            {
                lastUserIndex = i;
                break;
            }
        }

        if (lastUserIndex < 0)
        {
            return;
        }

        var lastUser = current[lastUserIndex];
        var priorHistory = new XChatMessage[lastUserIndex];
        for (var i = 0; i < lastUserIndex; i++)
        {
            priorHistory[i] = current[i];
        }

        var assistantId = NextId("assistant");
        var now = _timeProvider.GetUtcNow();
        var placeholder = new XChatMessage(
            Id: assistantId,
            Role: XMessageRole.Assistant,
            Content: string.Empty,
            Status: XMessageStatus.Loading,
            Timestamp: now);

        var nextList = new XChatMessage[lastUserIndex + 2];
        for (var i = 0; i <= lastUserIndex; i++)
        {
            nextList[i] = current[i];
        }
        nextList[lastUserIndex + 1] = placeholder;

        LastError.Value = null;
        Messages.Value = nextList;

        await ExecuteAssistantTurnAsync(
            assistantId,
            lastUser.Content,
            priorHistory,
            lastUser.Attachments,
            ct);
    }

    /// <summary>Aborts any in-flight request and clears all messages and error state.</summary>
    public void Clear()
    {
        Abort();
        LastError.Value = null;
        Messages.Value = Array.Empty<XChatMessage>();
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

    private async Task ExecuteAssistantTurnAsync(
        string assistantId,
        string prompt,
        IReadOnlyList<XChatMessage> history,
        IReadOnlyList<XAttachmentItem>? attachments,
        CancellationToken ct)
    {
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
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
        Exception? failure = null;
        MarshalToScheduler(() => IsRequesting.Value = true);
        try
        {
            var agentRequest = new XAgentRequest(
                Message: prompt,
                History: history,
                Attachments: attachments);

            var finalContent = await _agent.RequestAsync(
                agentRequest,
                onUpdate: delta =>
                {
                    string snapshot;
                    lock (accumulated)
                    {
                        if (!string.IsNullOrEmpty(delta))
                        {
                            accumulated.Append(delta);
                        }
                        snapshot = accumulated.ToString();
                    }
                    MarshalToScheduler(() => UpdateAssistantMessage(assistantId, snapshot, XMessageStatus.Streaming));
                },
                onSuccess: null,
                onError: ex => failure = ex,
                cancellationToken: linkedCts.Token);

            string currentAccumulated;
            lock (accumulated)
            {
                currentAccumulated = accumulated.ToString();
            }

            if (failure is OperationCanceledException)
            {
                MarshalToScheduler(() => UpdateAssistantMessage(assistantId, currentAccumulated, XMessageStatus.Aborted));
            }
            else if (failure is not null)
            {
                var errorMessage = failure.Message;
                var errorContent = currentAccumulated.Length > 0 ? currentAccumulated : errorMessage;
                MarshalToScheduler(() =>
                {
                    LastError.Value = errorMessage;
                    UpdateAssistantMessage(assistantId, errorContent, XMessageStatus.Error);
                });
            }
            else
            {
                var resolved = currentAccumulated.Length == 0
                    ? finalContent
                    : (!string.IsNullOrEmpty(finalContent) && finalContent.Length >= currentAccumulated.Length
                        ? finalContent
                        : currentAccumulated);
                MarshalToScheduler(() => UpdateAssistantMessage(assistantId, resolved, XMessageStatus.Success));
            }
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

    private void UpdateAssistantMessage(string assistantId, string content, XMessageStatus status)
    {
        var current = Messages.Peek();
        var targetIndex = -1;
        for (var i = current.Count - 1; i >= 0; i--)
        {
            if (string.Equals(current[i].Id, assistantId, StringComparison.Ordinal))
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            return;
        }

        var next = new XChatMessage[current.Count];
        for (var i = 0; i < current.Count; i++)
        {
            next[i] = i == targetIndex
                ? current[i] with { Content = content, Status = status }
                : current[i];
        }
        Messages.Value = next;
    }

    private string NextId(string prefix)
    {
        var seq = Interlocked.Increment(ref _nextMessageSeq);
        return string.Create(CultureInfo.InvariantCulture, $"{prefix}-{seq}");
    }

    private static XChatMessage[] CopyList(IReadOnlyList<XChatMessage> source)
    {
        var copy = new XChatMessage[source.Count];
        for (var i = 0; i < source.Count; i++)
        {
            copy[i] = source[i];
        }
        return copy;
    }
}
