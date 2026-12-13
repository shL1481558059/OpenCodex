using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCodex.ProtocolConversion.Models;

public sealed class CanonicalRequest
{
    internal CanonicalWireValue? WireModel { get; init; }
    // 生产兼容投影保留参数原值，不改变公开 JSON 模型的数值转换约定。
    internal IReadOnlyDictionary<string, object?>? WireParameters { get; init; }
    internal CanonicalWireValue? WireToolChoice { get; init; }
    public ProtocolKind? SourceProtocol { get; init; }
    public required string Model { get; init; }
    public IList<CanonicalMessage> Messages { get; init; } = [];
    public IList<CanonicalToolDefinition> Tools { get; init; } = [];
    public JsonElement? ToolChoice { get; init; }
    public IReadOnlyDictionary<string, JsonElement>? Parameters { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

public sealed class CanonicalMessage
{
    internal IReadOnlyDictionary<string, object?>? WireExtensionData { get; init; }
    internal CanonicalWireValue? WireRole { get; init; }
    internal CanonicalWireValue? WireContent { get; init; }
    internal CanonicalWireValue? WireToolCallId { get; init; }
    internal CanonicalWireValue? WireIsError { get; init; }
    internal CanonicalWireValue? WireName { get; init; }
    internal CanonicalWireValue? WireReasoningContent { get; init; }
    internal CanonicalWireValue? WireThinkingEncrypted { get; init; }
    internal IReadOnlySet<string>? WireFields { get; init; }
    public required string Role { get; init; }
    public IList<CanonicalContentPart> Content { get; init; } = [];
    public IList<CanonicalToolCall>? ToolCalls { get; init; }
    public string? ToolCallId { get; init; }
    public string? Name { get; init; }
    public string? NativeType { get; init; }
    public string? ReasoningContent { get; init; }
    public string? AnthropicThinkingEncrypted { get; init; }
    public bool? IsError { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

public sealed class CanonicalContentPart
{
    internal CanonicalWireValue? WirePart { get; init; }
    public required string Type { get; init; }
    public string? Text { get; init; }
    public string? ImageUrl { get; init; }
    public string? Detail { get; init; }
    public string? FileId { get; init; }
    public string? FileData { get; init; }
    public string? FileName { get; init; }
    public string? FileUrl { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

public sealed class CanonicalToolDefinition
{
    internal CanonicalWireValue? WireName { get; init; }
    internal CanonicalWireValue? WireType { get; init; }
    internal CanonicalWireValue? WireInputSchema { get; init; }
    internal IReadOnlyDictionary<string, object?>? WireExtensionData { get; init; }
    public required string Name { get; init; }
    public string Type { get; init; } = "function";
    public string? Namespace { get; init; }
    public string? NativeType { get; init; }
    public JsonElement? InputSchema { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

public sealed class CanonicalToolCall
{
    internal CanonicalWireValue? WireType { get; init; }
    internal CanonicalWireValue? WireNativeType { get; init; }
    internal CanonicalWireValue? WireNamespace { get; init; }
    internal CanonicalWireValue? WireFunction { get; init; }
    internal IReadOnlySet<string>? WireFunctionFields { get; init; }
    internal IReadOnlyDictionary<string, object?>? WireRequestExtensionData { get; init; }
    internal IReadOnlyDictionary<string, object?>? WireFunctionExtensionData { get; init; }
    internal IReadOnlySet<string>? WireFields { get; init; }
    internal CanonicalWireValue? WireId { get; init; }
    internal CanonicalWireValue? WireName { get; init; }
    internal CanonicalWireValue? WireArguments { get; init; }
    internal CanonicalWireValue? WireServerName { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Namespace { get; init; }
    public JsonElement Arguments { get; init; }
    /// <summary>
    /// 仅内部投影持有不可变参数原文，避免先复制成 JSON DOM；不参与公共模型序列化。
    /// </summary>
    internal string? ArgumentText { get; init; }
    public string? NativeType { get; init; }
    /// <summary>
    /// 原生 MCP 调用所属的服务器名；旧扩展值在未指定该字段时仍可回退。
    /// </summary>
    public string? ServerName { get; init; }
    public Dictionary<string, JsonElement>? FunctionExtensionData { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

internal readonly record struct CanonicalWireValue(object? Value);
