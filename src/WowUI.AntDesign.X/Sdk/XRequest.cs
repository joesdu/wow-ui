using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace WowUI.AntDesign.X;

/// <summary>Single role/content chat turn included inside an <see cref="XRequestPayload"/>.</summary>
public sealed record XRequestMessage(string Role, string Content);

/// <summary>Structured request payload transmitted by <see cref="IXRequestTransport"/>.</summary>
public sealed record XRequestPayload(
    IReadOnlyList<XRequestMessage> Messages,
    string? Model = null,
    bool Stream = true,
    float? Temperature = null,
    int? MaxTokens = null,
    string? Endpoint = null,
    IReadOnlyDictionary<string, string>? ExtraHeaders = null,
    XStreamProtocol Protocol = XStreamProtocol.Sse,
    string? RawJsonBody = null);

/// <summary>
/// Pluggable transport abstraction for <see cref="XRequest"/>, enabling 100% deterministic offline tests
/// and custom enterprise proxy/IPC transports without reflection or real network calls.
/// </summary>
public interface IXRequestTransport
{
    /// <summary>Sends <paramref name="payload"/> and returns the streaming response body.</summary>
    Task<Stream> SendAsync(XRequestPayload payload, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default HTTP transport using <see cref="HttpClient"/> with <see cref="HttpCompletionOption.ResponseHeadersRead"/>
/// and compile-time <see cref="XSdkJsonContext"/> serialization (zero runtime reflection, Native AOT clean).
/// </summary>
public sealed class XHttpRequestTransport : IXRequestTransport, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly string _baseUrl;
    private readonly string? _apiKey;
    private bool _disposed;

    /// <summary>Creates a new HTTP transport targeting <paramref name="baseUrl"/>.</summary>
    public XHttpRequestTransport(string baseUrl, string? apiKey = null, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        _baseUrl = baseUrl.TrimEnd('/');
        _apiKey = apiKey;
        _ownsClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient();
    }

    /// <inheritdoc />
    public async Task<Stream> SendAsync(XRequestPayload payload, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(payload);

        var targetUrl = BuildTargetUrl(_baseUrl, payload.Endpoint);
        var jsonBody = !string.IsNullOrEmpty(payload.RawJsonBody)
            ? payload.RawJsonBody
            : SerializePayload(payload);

        using var request = new HttpRequestMessage(HttpMethod.Post, targetUrl);
        request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(
            payload.Protocol == XStreamProtocol.Ndjson ? "application/x-ndjson" : "text/event-stream"));

        if (!string.IsNullOrEmpty(_apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        }

        if (payload.ExtraHeaders is not null)
        {
            foreach (var kv in payload.ExtraHeaders)
            {
                request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }
        }

        var response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            response.EnsureSuccessStatusCode();
            var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return new ResponseOwnedStream(response, contentStream);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>Serializes <paramref name="payload"/> using source-generated <see cref="XSdkJsonContext"/>.</summary>
    public static string SerializePayload(XRequestPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var messages = new List<XOpenAiMessageDto>(payload.Messages.Count);
        for (var i = 0; i < payload.Messages.Count; i++)
        {
            var m = payload.Messages[i];
            messages.Add(new XOpenAiMessageDto(m.Role, m.Content));
        }

        var dto = new XOpenAiChatRequest(
            Model: payload.Model ?? string.Empty,
            Messages: messages,
            Stream: payload.Stream,
            Temperature: payload.Temperature,
            MaxTokens: payload.MaxTokens);

        return JsonSerializer.Serialize(dto, XSdkJsonContext.Default.XOpenAiChatRequest);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }

    private static string BuildTargetUrl(string baseUrl, string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return baseUrl;
        }
        if (endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return endpoint;
        }
        return endpoint.StartsWith('/') ? baseUrl + endpoint : $"{baseUrl}/{endpoint}";
    }

    private sealed class ResponseOwnedStream(HttpResponseMessage response, Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            response.Dispose();
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// High-level streaming AI request client mirroring Ant Design X's <c>XRequest</c>.
/// Supports SSE and NDJSON streams, deterministic custom <see cref="IXRequestTransport"/> injection, and safe <see cref="Abort"/>.
/// </summary>
public sealed class XRequest : IDisposable
{
    private CancellationTokenSource? _activeCts;
    private XHttpRequestTransport? _ownedTransport;
    private bool _disposed;

    /// <summary>Base API URL used when no custom <see cref="Transport"/> is provided.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Default model identifier applied when <see cref="XRequestPayload.Model"/> is omitted.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Optional bearer API key used by <see cref="XHttpRequestTransport"/>.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Optional custom <see cref="IXRequestTransport"/> (inject an in-memory implementation for deterministic tests).</summary>
    public IXRequestTransport? Transport { get; set; }

    /// <summary>True while a streaming request is currently in flight.</summary>
    public bool IsRunning => Volatile.Read(ref _activeCts) is not null;

    /// <summary>Cancels the currently active request, if any.</summary>
    public void Abort()
    {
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
    /// Executes a streaming request against <see cref="Transport"/> (or <see cref="XHttpRequestTransport"/>),
    /// invoking <paramref name="onUpdate"/> for every decoded chunk, <paramref name="onSuccess"/> with the
    /// accumulated response text, and <paramref name="onError"/> on failure or cancellation.
    /// </summary>
    public async Task RunAsync(
        XRequestPayload payload,
        Action<XStreamChunk>? onUpdate,
        Action<string>? onSuccess = null,
        Action<Exception>? onError = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(payload);

        var effectivePayload = string.IsNullOrEmpty(payload.Model) && !string.IsNullOrEmpty(Model)
            ? payload with { Model = Model }
            : payload;

        var transport = ResolveTransport();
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
        try
        {
            var ct = linkedCts.Token;
            var stream = await transport.SendAsync(effectivePayload, ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                if (effectivePayload.Protocol == XStreamProtocol.Ndjson)
                {
                    await foreach (var line in XStream.ParseNdjsonAsync(stream, ct).ConfigureAwait(false))
                    {
                        var chunk = new XStreamChunk(Event: null, Data: line, Id: null);
                        onUpdate?.Invoke(chunk);
                        var delta = XStream.ExtractOpenAiDeltaContent(line);
                        if (delta is not null)
                        {
                            accumulated.Append(delta);
                        }
                        else if (!line.StartsWith('{'))
                        {
                            accumulated.Append(line);
                        }
                    }
                }
                else
                {
                    await foreach (var chunk in XStream.ParseSseAsync(stream, ct).ConfigureAwait(false))
                    {
                        onUpdate?.Invoke(chunk);
                        var delta = XStream.ExtractOpenAiDeltaContent(chunk.Data);
                        if (delta is not null)
                        {
                            accumulated.Append(delta);
                        }
                        else if (!string.IsNullOrEmpty(chunk.Data) && !chunk.Data.TrimStart().StartsWith('{'))
                        {
                            accumulated.Append(chunk.Data);
                        }
                    }
                }
            }

            onSuccess?.Invoke(accumulated.ToString());
        }
        catch (Exception ex) when (onError is not null)
        {
            onError(ex);
        }
        finally
        {
            _ = Interlocked.CompareExchange(ref _activeCts, null, linkedCts);
            linkedCts.Dispose();
        }
    }

    private IXRequestTransport ResolveTransport()
    {
        if (Transport is not null)
        {
            return Transport;
        }

        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            throw new InvalidOperationException("Either XRequest.Transport or XRequest.BaseUrl must be configured.");
        }

        _ownedTransport ??= new XHttpRequestTransport(BaseUrl, ApiKey);
        return _ownedTransport;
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
        _ownedTransport?.Dispose();
        _ownedTransport = null;
    }
}
