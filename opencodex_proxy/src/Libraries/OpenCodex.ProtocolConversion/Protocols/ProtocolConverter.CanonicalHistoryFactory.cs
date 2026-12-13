using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 按原始调用 ID 索引 MCP 结果；重复 ID 沿用既有拒绝语义，不覆盖前项。
    /// </summary>
    private static Dictionary<string, CanonicalMessage> IndexCanonicalMcpHistoryResults(CanonicalRequest request) =>
        request.Messages.Where(message => CanonicalHistoryRole(message) == "tool" && message.NativeType == "mcp")
            .Where(message => (message.WireToolCallId is { } id ? NormalizeJsonValue(id.Value) : message.ToolCallId) is not null)
            .ToDictionary(CanonicalHistoryResultId, message => message, StringComparer.Ordinal);

    /// <summary>
    /// 直接生成历史消息，并记录实际生成的字段，保持缺失与显式 null 的协议区别。
    /// </summary>
    private static CanonicalMessage CreateCanonicalHistoryMessage(
        string role, object? content, IList<CanonicalToolCall>? calls = null, object? resultId = null,
        string? nativeType = null, object? error = null, string? reasoning = null, string? thinking = null)
    {
        var fields = new HashSet<string>(["role", "content"], StringComparer.Ordinal);
        if (calls is not null) fields.Add("tool_calls");
        // 工具结果即使没有 ID 也显式携带该字段，保留 Messages 允许的 null 形态。
        if (resultId is not null || role == "tool") fields.Add("tool_call_id");
        if (nativeType is not null) fields.Add("native_type");
        if (error is not null) fields.Add("is_error");
        if (reasoning is not null) fields.Add("reasoning_content");
        if (thinking is not null) fields.Add("anthropic_thinking_encrypted");
        return new()
        {
            Role = role, Content = ReadWireCanonicalContent(content), ToolCalls = calls,
            ToolCallId = resultId as string, NativeType = nativeType, IsError = error as bool?,
            ReasoningContent = reasoning, AnthropicThinkingEncrypted = thinking,
            WireRole = new(role), WireContent = new(content), WireFields = fields,
            WireToolCallId = new(resultId), WireIsError = new(error),
            WireReasoningContent = new(reasoning), WireThinkingEncrypted = new(thinking)
        };
    }

    /// <summary>
    /// 生成类型调用但不强制转换原始 ID、名称或参数，MCP 服务器扩展保留原值。
    /// </summary>
    private static CanonicalToolCall CreateCanonicalHistoryCall(
        object? id, object? name, object? arguments, string? nativeType = null, object? server = null)
    {
        var fields = new HashSet<string>(["id", "type", "function"], StringComparer.Ordinal);
        if (nativeType is not null) fields.Add("native_type");
        if (nativeType == "mcp") fields.Add("server_name");
        return new()
        {
            Id = id as string ?? string.Empty, Name = name as string ?? string.Empty,
            NativeType = nativeType, ServerName = server as string,
            WireId = new(id), WireName = new(name), WireArguments = new(arguments), WireType = new("function"),
            WireFields = fields, WireFunctionFields = new HashSet<string>(["name", "arguments"], StringComparer.Ordinal),
            WireRequestExtensionData = nativeType == "mcp"
                ? new Dictionary<string, object?>(StringComparer.Ordinal) { ["server_name"] = server } : null
        };
    }
}
