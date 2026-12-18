using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace WowUI.AntDesign.X;

/// <summary>Single decoded Server-Sent Events (SSE) event frame produced by <see cref="XStream.ParseSseAsync"/>.</summary>
public readonly record struct XStreamChunk(
    string? Event,
    string Data,
    string? Id = null)
{
    /// <summary>True when <see cref="Data"/> equals the standard OpenAI/SSE <c>[DONE]</c> termination sentinel.</summary>
    public bool IsDone => string.Equals(Data.Trim(), "[DONE]", StringComparison.Ordinal);
}

/// <summary>
/// Zero-reflection, Native AOT-safe streaming decoders for Server-Sent Events (WHATWG SSE) and
/// newline-delimited JSON (NDJSON), plus OpenAI delta extraction over arbitrary chunked UTF-8 streams.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "XStream matches the official Ant Design X streaming SDK API name.")]
public static class XStream
{
    private const int DefaultReadBufferSize = 4096;

    /// <summary>
    /// Decodes a WHATWG Server-Sent Events (<c>text/event-stream</c>) byte stream into <see cref="XStreamChunk"/> records.
    /// Supports multi-line <c>data:</c> fields, <c>event:</c>, <c>id:</c>, comment lines (<c>:</c>),
    /// <c>[DONE]</c> termination sentinel, and multi-byte UTF-8 sequences split across arbitrary TCP frame boundaries.
    /// </summary>
    public static async IAsyncEnumerable<XStreamChunk> ParseSseAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        string? currentEvent = null;
        string? lastEventId = null;
        var dataBuilder = new StringBuilder(128);
        var hasData = false;

        await foreach (var line in ReadLinesUtf8Async(stream, cancellationToken).ConfigureAwait(false))
        {
            if (line.Length == 0)
            {
                if (!hasData)
                {
                    currentEvent = null;
                    continue;
                }

                var data = dataBuilder.ToString();
                dataBuilder.Clear();
                hasData = false;
                var evt = currentEvent;
                currentEvent = null;

                if (string.Equals(data.Trim(), "[DONE]", StringComparison.Ordinal))
                {
                    yield break;
                }

                yield return new XStreamChunk(evt, data, lastEventId);
                continue;
            }

            if (line[0] == ':')
            {
                continue;
            }

            ProcessSseField(line, ref currentEvent, ref lastEventId, dataBuilder, ref hasData);
        }

        if (hasData)
        {
            var trailingData = dataBuilder.ToString();
            if (!string.Equals(trailingData.Trim(), "[DONE]", StringComparison.Ordinal))
            {
                yield return new XStreamChunk(currentEvent, trailingData, lastEventId);
            }
        }
    }

    /// <summary>
    /// Decodes a newline-delimited JSON (NDJSON) UTF-8 byte stream across arbitrary chunk boundaries,
    /// yielding each non-empty JSON line cleanly.
    /// </summary>
    public static async IAsyncEnumerable<string> ParseNdjsonAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        await foreach (var line in ReadLinesUtf8Async(stream, cancellationToken).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                yield return line.Trim();
            }
        }
    }

    /// <summary>
    /// Extracts incremental text content from an OpenAI-compatible JSON payload (<c>choices[0].delta.content</c>
    /// or <c>choices[0].message.content</c>) using zero-reflection <see cref="JsonDocument"/> without throwing on
    /// <c>[DONE]</c> or malformed payloads.
    /// </summary>
    public static string? ExtractOpenAiDeltaContent(string? jsonLine)
    {
        if (string.IsNullOrWhiteSpace(jsonLine))
        {
            return null;
        }

        var trimmed = jsonLine.Trim();
        if (string.Equals(trimmed, "[DONE]", StringComparison.Ordinal) || trimmed[0] != '{')
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("choices", out var choices)
                && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.ValueKind == JsonValueKind.Object)
                {
                    if (first.TryGetProperty("delta", out var delta)
                        && delta.ValueKind == JsonValueKind.Object
                        && delta.TryGetProperty("content", out var deltaContent)
                        && deltaContent.ValueKind == JsonValueKind.String)
                    {
                        return deltaContent.GetString();
                    }

                    if (first.TryGetProperty("message", out var message)
                        && message.ValueKind == JsonValueKind.Object
                        && message.TryGetProperty("content", out var messageContent)
                        && messageContent.ValueKind == JsonValueKind.String)
                    {
                        return messageContent.GetString();
                    }
                }
            }

            if (root.TryGetProperty("message", out var rootMsg)
                && rootMsg.ValueKind == JsonValueKind.Object
                && rootMsg.TryGetProperty("content", out var rootMsgContent)
                && rootMsgContent.ValueKind == JsonValueKind.String)
            {
                return rootMsgContent.GetString();
            }

            if (root.TryGetProperty("delta", out var rootDelta)
                && rootDelta.ValueKind == JsonValueKind.Object
                && rootDelta.TryGetProperty("text", out var rootDeltaText)
                && rootDeltaText.ValueKind == JsonValueKind.String)
            {
                return rootDeltaText.GetString();
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void ProcessSseField(
        string line,
        ref string? currentEvent,
        ref string? lastEventId,
        StringBuilder dataBuilder,
        ref bool hasData)
    {
        var colonIndex = line.IndexOf(':');
        ReadOnlySpan<char> fieldName;
        ReadOnlySpan<char> fieldValue;

        if (colonIndex < 0)
        {
            fieldName = line.AsSpan();
            fieldValue = ReadOnlySpan<char>.Empty;
        }
        else
        {
            fieldName = line.AsSpan(0, colonIndex);
            var valueStart = colonIndex + 1;
            if (valueStart < line.Length && line[valueStart] == ' ')
            {
                valueStart++;
            }
            fieldValue = line.AsSpan(valueStart);
        }

        if (fieldName.Equals("data", StringComparison.Ordinal))
        {
            if (hasData)
            {
                dataBuilder.Append('\n');
            }
            dataBuilder.Append(fieldValue);
            hasData = true;
        }
        else if (fieldName.Equals("event", StringComparison.Ordinal))
        {
            currentEvent = fieldValue.ToString();
        }
        else if (fieldName.Equals("id", StringComparison.Ordinal))
        {
            if (fieldValue.IndexOf('\0') < 0)
            {
                lastEventId = fieldValue.ToString();
            }
        }
    }

    private static async IAsyncEnumerable<string> ReadLinesUtf8Async(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var byteBuffer = ArrayPool<byte>.Shared.Rent(DefaultReadBufferSize);
        var charBuffer = ArrayPool<char>.Shared.Rent(Encoding.UTF8.GetMaxCharCount(DefaultReadBufferSize) + 4);
        var decoder = Encoding.UTF8.GetDecoder();
        var lineBuilder = new StringBuilder(128);
        var pendingCr = false;
        var isFirstChar = true;

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytesRead = await stream.ReadAsync(byteBuffer.AsMemory(0, DefaultReadBufferSize), cancellationToken)
                    .ConfigureAwait(false);
                var flush = bytesRead == 0;
                var charsDecoded = decoder.GetChars(byteBuffer, 0, bytesRead, charBuffer, 0, flush);

                for (var i = 0; i < charsDecoded; i++)
                {
                    var ch = charBuffer[i];
                    if (isFirstChar)
                    {
                        isFirstChar = false;
                        if (ch == '\uFEFF')
                        {
                            continue;
                        }
                    }

                    if (pendingCr)
                    {
                        pendingCr = false;
                        if (ch == '\n')
                        {
                            continue;
                        }
                    }

                    if (ch == '\r')
                    {
                        pendingCr = true;
                        var completed = lineBuilder.ToString();
                        lineBuilder.Clear();
                        yield return completed;
                    }
                    else if (ch == '\n')
                    {
                        var completed = lineBuilder.ToString();
                        lineBuilder.Clear();
                        yield return completed;
                    }
                    else
                    {
                        lineBuilder.Append(ch);
                    }
                }

                if (flush)
                {
                    if (lineBuilder.Length > 0)
                    {
                        yield return lineBuilder.ToString();
                        lineBuilder.Clear();
                    }
                    yield break;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(byteBuffer);
            ArrayPool<char>.Shared.Return(charBuffer);
        }
    }
}
