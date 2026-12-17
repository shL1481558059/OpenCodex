using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接读取 Canonical 请求生成最终 Chat 消息，调用 wire 形态共享已有字段边界。
    /// </summary>
    internal static Dictionary<string, object?> RenderCanonicalChatRequest(
        CanonicalRequest request, ToolWireNamePlan? plan, bool preserveExtensions)
    {
        var result = Obj(("model", request.WireModel is { } model ? model.Value : request.Model),
            ("messages", new List<object?>()));
        MergeInto(result, ProjectCanonicalRequestParameters(request));
        if (TryAsObject(GetValue(result, "reasoning"), out var reasoning)
            && HasNonNullValue(reasoning, "effort") && !HasNonNullValue(result, "reasoning_effort"))
            result["reasoning_effort"] = GetValue(reasoning, "effort");
        if (TryAsObject(GetValue(result, "text"), out var text)
            && TryAsObject(GetValue(text, "format"), out var format) && !HasNonNullValue(result, "response_format"))
            result["response_format"] = ResponsesFormatToChatResponseFormat(format);
        if (TryAsObject(GetValue(result, "output_config"), out var output)
            && TryAsObject(GetValue(output, "format"), out var outputFormat) && !HasNonNullValue(result, "response_format"))
            result["response_format"] = ResponsesFormatToChatResponseFormat(outputFormat);
        var messages = ListValue(result, "messages");
        var preserveThinking = IsTruthy(GetValue(result, "_ocxp_preserve_thinking_history"));
        result.Remove("_ocxp_preserve_thinking_history");
        var mapDeveloperToSystem = IsTruthy(GetValue(result, "_ocxp_map_developer_to_system"));
        result.Remove("_ocxp_map_developer_to_system");
        foreach (var typed in request.Messages)
        {
            var content = CanonicalModelMapper.WriteContent(typed.Content);
            var calls = typed.ToolCalls?.Select(CanonicalModelMapper.WriteRequestToolCall).Cast<object?>().ToList();
            var converted = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["role"] = typed.WireRole is { } rawRole ? rawRole.Value : typed.Role,
                ["content"] = typed.WireContent is { } rawContent ? rawContent.Value : content,
                ["tool_calls"] = calls,
                ["tool_call_id"] = typed.WireToolCallId is { } rawId ? rawId.Value : typed.ToolCallId,
                ["name"] = typed.WireName is { } rawName ? rawName.Value : typed.Name
            };
            if (preserveThinking)
            {
                converted["reasoning_content"] = typed.WireReasoningContent is { } reasoningValue
                    ? reasoningValue.Value : typed.ReasoningContent;
                converted["anthropic_thinking_encrypted"] = typed.WireThinkingEncrypted is { } thinkingValue
                    ? thinkingValue.Value : typed.AnthropicThinkingEncrypted;
            }
            if (typed.WireFields is { } fields) RemoveAbsentFields(converted, fields);
            if (calls is not null && converted.ContainsKey("tool_calls"))
                for (var index = 0; index < calls.Count; index++)
                    ApplyCanonicalRequestToolCallFields(typed.ToolCalls![index], AsObject(calls[index]));
            var role = GetString(converted, "role") ?? "user";
            if (typed.ToolCalls?.Any(call => call.NativeType == "mcp") == true
                || role == "tool" && typed.NativeType == "mcp")
                throw new BadRequestException("native MCP history cannot be represented by Chat Completions; use Responses or Messages protocol");
            if (mapDeveloperToSystem && GetString(converted, "role") == "developer")
                converted["role"] = "system";
            messages.Add(converted);
        }
        var tools = CanonicalToolsToChat(request.Tools, plan);
        if (tools.Count > 0) result["tools"] = tools;
        var choice = request.WireToolChoice is { } wireChoice
            ? wireChoice.Value : ProtocolJson.ToObject(request.ToolChoice);
        if (choice is not null) result["tool_choice"] = ToolChoiceToChat(choice, plan);
        if (result.ContainsKey("max_output_tokens") && !result.ContainsKey("max_tokens"))
        {
            result["max_tokens"] = result["max_output_tokens"];
            result.Remove("max_output_tokens");
        }
        if (result.TryGetValue("stop_sequences", out var stop) && !result.ContainsKey("stop")) result["stop"] = stop;
        if (!preserveExtensions) FilterRequestParameters(result, Chat);
        return result;
    }
}
