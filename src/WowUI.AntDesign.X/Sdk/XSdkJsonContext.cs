using System.Text.Json.Serialization;

namespace WowUI.AntDesign.X;

/// <summary>Zero-reflection OpenAI-compatible chat message payload DTO serialized by <see cref="XSdkJsonContext"/>.</summary>
public sealed record XOpenAiMessageDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

/// <summary>Zero-reflection OpenAI-compatible chat completions request DTO serialized by <see cref="XSdkJsonContext"/>.</summary>
public sealed record XOpenAiChatRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("messages")] IReadOnlyList<XOpenAiMessageDto> Messages,
    [property: JsonPropertyName("stream")] bool Stream = true,
    [property: JsonPropertyName("temperature")] float? Temperature = null,
    [property: JsonPropertyName("max_tokens")] int? MaxTokens = null);

/// <summary>
/// <see cref="System.Text.Json"/> compile-time source generation context for Ant Design X SDK payloads,
/// ensuring 100% Native AOT compatibility with zero runtime reflection and zero trim/AOT warnings.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(XOpenAiChatRequest))]
[JsonSerializable(typeof(XOpenAiMessageDto))]
[JsonSerializable(typeof(List<XOpenAiMessageDto>))]
public sealed partial class XSdkJsonContext : JsonSerializerContext;
