using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接写入强类型 Responses 响应，保留既有内容顺序与 failed/incomplete 出站规则。
    /// </summary>
    internal static Dictionary<string, object?> RenderCanonicalResponsesResponse(CanonicalResponse response)
    {
        var output = new List<object?>();
        if (!string.IsNullOrEmpty(response.Reasoning))
        {
            output.Add(Obj(
                ("id", NewId("rs")),
                ("type", "reasoning"),
                ("status", "completed"),
                ("summary", new List<object?>
                {
                    Obj(("type", "summary_text"), ("text", response.Reasoning))
                }),
                ("encrypted_content", string.IsNullOrEmpty(response.AnthropicThinkingEncrypted)
                    ? response.Reasoning : response.AnthropicThinkingEncrypted)));
        }

        if (!string.IsNullOrEmpty(response.Text))
        {
            var part = Obj(("type", "output_text"), ("text", response.Text));
            var annotations = CanonicalResponseAnnotations(response);
            if (annotations.Count > 0)
            {
                part["annotations"] = response.WireAnnotations is not null ? DeepCopy(annotations) : annotations;
            }
            output.Add(CanonicalResponseMessageItem(part));
        }
        if (!string.IsNullOrEmpty(response.Refusal))
        {
            output.Add(CanonicalResponseMessageItem(
                Obj(("type", "refusal"), ("refusal", response.Refusal))));
        }
        foreach (var call in response.ToolCalls)
        {
            output.Add(RenderCanonicalResponsesToolItem(call, response.ToolResults));
        }

        var finishReason = response.FinishReason ?? "stop";
        var incomplete = finishReason is "length" or "content_filter";
        var wire = Obj(
            ("id", response.WireIdentity?.Id ?? response.Id ?? NewId("resp")),
            ("object", "response"),
            ("created_at", response.WireIdentity?.Created ?? response.Created ?? Now()),
            ("status", response.Status == "failed" ? "failed" : incomplete ? "incomplete" : "completed"),
            ("model", response.WireIdentity is { } identity ? identity.Model : response.Model),
            ("output", output),
            ("usage", CanonicalUsageToResponses(response.Usage)));
        if (incomplete)
        {
            wire["incomplete_details"] = Obj(
                ("reason", finishReason == "content_filter" ? "content_filter" : "max_output_tokens"));
        }
        if (response.Status == "failed")
        {
            wire["error"] = CanonicalResponseError(response);
        }
        return wire;
    }

    /// <summary>
    /// 生成一个 Responses 消息项，文本与拒绝块共享同一身份和外壳规则。
    /// </summary>
    private static Dictionary<string, object?> CanonicalResponseMessageItem(Dictionary<string, object?> part) =>
        Obj(
            ("id", NewId("msg")),
            ("type", "message"),
            ("status", "completed"),
            ("role", "assistant"),
            ("content", new List<object?> { part }));

    /// <summary>
    /// 写入强类型工具项，MCP 按 ID 关联结果，其他工具复用已有名称及 wire 形状契约。
    /// </summary>
    private static Dictionary<string, object?> RenderCanonicalResponsesToolItem(
        CanonicalToolCall call, IList<CanonicalToolResult> results)
    {
        var arguments = CanonicalCallArguments(call) ?? "{}";
        if (call.NativeType == "mcp")
        {
            var callId = CanonicalCallId(call) ?? NewId("mcp");
            var wire = Obj(
                ("id", callId),
                ("type", "mcp_call"),
                ("name", CanonicalCallName(call)),
                ("arguments", arguments),
                ("server_label", CanonicalServerName(call)),
                ("status", "completed"));
            var result = results.FirstOrDefault(item => Equals(CanonicalResultId(item), callId));
            if (result is not null)
            {
                wire[IsTruthy(CanonicalResultError(result)) ? "error" : "output"] = CanonicalResultOutput(result);
            }
            return wire;
        }

        return ResponsesToolCallItemFromToolCall(
            CanonicalCallId(call), CanonicalCallName(call), arguments, call.Namespace,
            mappings: CanonicalToolCallMappings(
                call.NativeType, Convert.ToString(CanonicalCallName(call)) ?? string.Empty, call.Namespace));
    }
}
