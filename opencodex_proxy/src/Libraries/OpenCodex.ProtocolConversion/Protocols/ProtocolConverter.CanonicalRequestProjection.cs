using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 共享请求参数投影；类型参数优先于扩展，生产 wire 参数不重复构造 JSON DOM。
    /// </summary>
    private static Dictionary<string, object?> ProjectCanonicalRequestParameters(
        CanonicalRequest request, bool preserveWireValues = true)
    {
        var parameters = preserveWireValues && request.WireParameters is { } wireParameters
            ? new Dictionary<string, object?>(wireParameters, StringComparer.Ordinal)
            : CanonicalModelMapper.WriteParameters(request.Parameters);
        if (request.ExtensionData is not null)
        {
            foreach (var (key, value) in request.ExtensionData)
                if (key is not ("model" or "messages" or "input" or "instructions" or "system" or "tools" or "tool_choice" or "params")
                    && !parameters.ContainsKey(key))
                    parameters[key] = ProtocolJson.ToObject(value);
        }
        return parameters;
    }

    /// <summary>
    /// 仅在局部协议边界投影消息，保持原始值与缺失/null 字段的区别。
    /// </summary>
    internal static Dictionary<string, object?> ProjectCanonicalRequestMessage(CanonicalMessage typed)
    {
        var message = CanonicalModelMapper.WriteMessage(typed);
        if (typed.WireRole is { } role) message["role"] = role.Value;
        if (typed.WireContent is { } content) message["content"] = content.Value;
        if (typed.WireToolCallId is { } callId) message["tool_call_id"] = callId.Value;
        if (typed.WireIsError is { } error) message["is_error"] = error.Value;
        if (typed.WireName is { } name) message["name"] = name.Value;
        if (typed.WireReasoningContent is { } reasoning) message["reasoning_content"] = reasoning.Value;
        if (typed.WireThinkingEncrypted is { } thinking) message["anthropic_thinking_encrypted"] = thinking.Value;
        if (typed.WireFields is { } fields) RemoveAbsentFields(message, fields);
        if (typed.ToolCalls is { } calls && message.TryGetValue("tool_calls", out var rawCalls)
            && rawCalls is List<object?> callItems)
        {
            for (var index = 0; index < calls.Count; index++)
            {
                var call = AsObject(callItems[index]);
                ApplyCanonicalRequestToolCallFields(calls[index], call);
            }
        }
        return message;
    }

    /// <summary>
    /// 调用的最终 wire 形态与旧局部投影共享字段存在性，保留原始 function 容器的既有语义。
    /// </summary>
    private static void ApplyCanonicalRequestToolCallFields(CanonicalToolCall typed, Dictionary<string, object?> call)
    {
        if (typed.WireFields is { } callFields) RemoveAbsentFields(call, callFields);
        if (typed.WireFunctionFields is { } functionFields && TryAsObject(GetValue(call, "function"), out var function))
            RemoveAbsentFields(function, functionFields);
    }

    private static void RemoveAbsentFields(Dictionary<string, object?> graph, IReadOnlySet<string> fields)
    {
        foreach (var key in graph.Keys.Where(key => !fields.Contains(key)).ToList()) graph.Remove(key);
    }
}
