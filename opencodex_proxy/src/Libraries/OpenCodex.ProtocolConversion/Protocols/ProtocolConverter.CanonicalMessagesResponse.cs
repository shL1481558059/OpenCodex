using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接将强类型响应写为非流式 Messages 对象，保持已有文本与工具块顺序。
    /// </summary>
    internal static Dictionary<string, object?> RenderCanonicalMessagesResponse(CanonicalResponse response)
    {
        if (response.Status == "failed")
        {
            return Obj(("type", "error"), ("error", CanonicalResponseError(response)));
        }

        var content = new List<object?>();
        if (!string.IsNullOrEmpty(response.Text))
        {
            content.Add(Obj(("type", "text"), ("text", response.Text)));
        }

        foreach (var call in response.ToolCalls)
        {
            var arguments = CanonicalCallArguments(call) ?? "{}";
            var callId = CanonicalCallId(call);
            if (call.NativeType == "mcp")
            {
                content.Add(Obj(
                    ("type", "mcp_tool_use"),
                    ("id", callId),
                    ("name", CanonicalCallName(call)),
                    ("server_name", CanonicalServerName(call)),
                    ("input", ParseJsonObject(arguments))));
                var result = response.ToolResults.FirstOrDefault(item => Equals(CanonicalResultId(item), callId));
                if (result is not null)
                {
                    content.Add(Obj(
                        ("type", "mcp_tool_result"),
                        ("tool_use_id", callId),
                        ("is_error", CanonicalResultError(result) ?? false),
                        ("content", new List<object?>
                        {
                            Obj(("type", "text"),
                                ("text", StringifyContent(CanonicalResultOutput(result) ?? string.Empty)))
                        })));
                }
                continue;
            }

            var name = Convert.ToString(CanonicalCallName(call)) ?? string.Empty;
            if (!string.IsNullOrEmpty(call.Namespace))
            {
                name = $"{call.Namespace}{NamespaceSeparator}{name}";
            }
            content.Add(Obj(
                ("type", "tool_use"),
                ("id", callId),
                ("name", name),
                ("input", ParseJsonObject(arguments))));
        }

        return Obj(
            ("id", response.WireIdentity?.Id ?? response.Id ?? NewId("msg")),
            ("type", "message"),
            ("role", "assistant"),
            ("model", response.WireIdentity is { } identity ? identity.Model : response.Model),
            ("content", content),
            ("stop_reason", CanonicalFinishReasonToMessages(response.FinishReason ?? "stop")),
            ("stop_sequence", null),
            ("usage", CanonicalUsageToMessages(response.Usage)));
    }

    /// <summary>
    /// 服务器名以强类型字段为准，仅在未指定时兼容旧扩展，包括已有非字符串值。
    /// </summary>
    private static object CanonicalServerName(CanonicalToolCall call)
    {
        if (call.WireServerName is { } wire) return wire.Value ?? string.Empty;
        if (call.ServerName is not null) return call.ServerName;
        return call.ExtensionData is not null && call.ExtensionData.TryGetValue("server_name", out var server)
            ? ProtocolJson.ToObject(server) ?? string.Empty
            : string.Empty;
    }

    /// <summary>
    /// MCP 结果按生产原始 ID 或公开模型 ID 匹配，不把不同标量类型合并。
    /// </summary>
    private static object? CanonicalResultId(CanonicalToolResult result) =>
        result.WireId is { } wire ? wire.Value : result.Id;

    /// <summary>
    /// 保留生产结果值，公开模型继续从不可变 JSON 输出读取。
    /// </summary>
    private static object? CanonicalResultOutput(CanonicalToolResult result) =>
        result.WireOutput is { } wire ? wire.Value : ProtocolJson.ToObject(result.Output);

    /// <summary>
    /// 保留旧 wire 错误值，具体目标协议按已有规则决定字面输出或 truthiness。
    /// </summary>
    private static object? CanonicalResultError(CanonicalToolResult result) =>
        result.WireIsError is { } wire ? wire.Value : result.IsError;
}
