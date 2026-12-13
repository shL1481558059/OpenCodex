using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCodex.ProtocolConversion.Models;

public sealed class CanonicalResponse
{
    /// <summary>
    /// 生产入口保留的 wire 身份，不参与公共 Canonical 序列化或覆盖公开调用方的模型字段。
    /// </summary>
    internal CanonicalResponseWireIdentity? WireIdentity { get; init; }
    /// <summary>
    /// 内部出站保留非字符串正文的原值；公开模型及生产读取仍以 Text 为准。
    /// </summary>
    internal CanonicalWireValue? WireText { get; init; }
    internal CanonicalWireValue? WireError { get; init; }
    internal IReadOnlyList<object?>? WireAnnotations { get; init; }
    public ProtocolKind? SourceProtocol { get; init; }
    public required string Id { get; init; }
    public string? Model { get; init; }
    public long? Created { get; init; }
    public string Text { get; init; } = string.Empty;
    public string Reasoning { get; init; } = string.Empty;
    public string Refusal { get; init; } = string.Empty;
    public IList<JsonElement> Annotations { get; init; } = [];
    public IList<CanonicalToolCall> ToolCalls { get; init; } = [];
    public IList<CanonicalToolResult> ToolResults { get; init; } = [];
    public string? Status { get; init; }
    public required string FinishReason { get; init; }
    public CanonicalUsage Usage { get; init; } = new();
    public string? AnthropicThinkingEncrypted { get; init; }
    public JsonElement? Raw { get; init; }
    public JsonElement? Error { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

internal readonly record struct CanonicalResponseWireIdentity(object? Id, object? Model, object? Created);

public sealed class CanonicalToolResult
{
    internal CanonicalWireValue? WireId { get; init; }
    internal CanonicalWireValue? WireOutput { get; init; }
    internal CanonicalWireValue? WireIsError { get; init; }
    public required string Id { get; init; }
    public JsonElement Output { get; init; }
    public bool? IsError { get; init; }
    public string? NativeType { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

public sealed class CanonicalUsage
{
    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }
    public int TotalTokens { get; init; }
    public int CachedTokens { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}
