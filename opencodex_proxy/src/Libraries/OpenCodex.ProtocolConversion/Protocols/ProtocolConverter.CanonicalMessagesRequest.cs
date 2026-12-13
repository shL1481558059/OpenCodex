using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 类型请求写入 Messages；参数优先级与局部内容/工具转换沿用既有协议边界。
    /// </summary>
    internal static Dictionary<string, object?> RenderCanonicalMessagesRequest(
        CanonicalRequest request, ToolWireNamePlan? plan, bool preserveExtensions)
    {
        var result = Obj(("model", request.WireModel is { } model ? model.Value : request.Model),
            ("messages", new List<object?>()));
        MergeInto(result, ProjectCanonicalRequestParameters(request));
        if (TryAsObject(GetValue(result, "text"), out var text)
            && TryAsObject(GetValue(text, "format"), out var format) && !HasNonNullValue(result, "output_config"))
            result["output_config"] = Obj(("format", DeepCopy(format)));
        if (TryAsObject(GetValue(result, "response_format"), out var responseFormat) && !HasNonNullValue(result, "output_config"))
            result["output_config"] = Obj(("format", ChatResponseFormatToResponsesFormat(responseFormat)));
        DropResponsesOnlyParamsForMessages(result);

        var preserveThinking = IsTruthy(GetValue(result, "_ocxp_preserve_thinking_history"));
        result.Remove("_ocxp_preserve_thinking_history");
        var alreadyHasThinking = TryAsObject(GetValue(result, "thinking"), out _);
        var (system, messages, injectedThinking) = BuildCanonicalMessagesRequestHistory(request.Messages, preserveThinking);
        ListValue(result, "messages").AddRange(messages);
        if (!string.IsNullOrEmpty(system)) result["system"] = system;

        var toolFields = request.Tools.Select(CanonicalModelMapper.ReadToolOutputFields).ToList();
        var tools = CanonicalToolsToAnthropic(toolFields, plan);
        if (tools.Count > 0) result["tools"] = tools;
        var servers = BuildAnthropicMcpServers(toolFields);
        if (servers.Count > 0) result["mcp_servers"] = servers;
        var choice = request.WireToolChoice is { } wireChoice
            ? wireChoice.Value : ProtocolJson.ToObject(request.ToolChoice);
        if (choice is not null) result["tool_choice"] = ToolChoiceToMessages(choice, plan);
        if (result.ContainsKey("max_output_tokens") && !result.ContainsKey("max_tokens"))
        {
            result["max_tokens"] = result["max_output_tokens"];
            result.Remove("max_output_tokens");
        }
        if (result.TryGetValue("stop", out var stop) && !result.ContainsKey("stop_sequences"))
            result["stop_sequences"] = stop is string stopText ? new List<object?> { stopText } : DeepCopy(stop);
        if (preserveThinking && !alreadyHasThinking && injectedThinking)
        {
            var budget = ToInt(GetValue(result, "_ocxp_thinking_budget_tokens"));
            result.Remove("_ocxp_thinking_budget_tokens");
            result["thinking"] = Obj(("type", "enabled"), ("budget_tokens", budget <= 0 ? 10000 : budget));
        }
        if (!preserveExtensions) FilterRequestParameters(result, Messages);
        if (!HasNonNullValue(result, "max_tokens")) result["max_tokens"] = 4096;
        return result;
    }

    /// <summary>
    /// 系统消息先聚合，工具结果保留原始关联；只有可解码签名块触发原生 thinking 配置。
    /// </summary>
    private static (string System, List<object?> Messages, bool InjectedThinking) BuildCanonicalMessagesRequestHistory(
        IEnumerable<CanonicalMessage> messages, bool preserveThinking)
    {
        var systemParts = new List<string>();
        var output = new List<object?>();
        var injectedThinking = false;
        foreach (var typed in messages)
        {
            var fields = ReadCanonicalRequestOutputMessage(typed);
            var role = CanonicalOutputRole(typed) ?? "user";
            if (role is "system" or "developer")
            {
                var text = StringifyContent(fields.Content);
                if (!string.IsNullOrEmpty(text)) systemParts.Add(text);
                continue;
            }
            if (role == "tool")
            {
                var mcp = CanonicalOutputNativeType(typed) == "mcp";
                var error = mcp && CanonicalOutputHasField(typed, "is_error")
                    ? NormalizeJsonValue(typed.WireIsError is { } rawError ? rawError.Value : typed.IsError) : null;
                output.Add(Obj(("role", "user"), ("content", new List<object?>
                {
                    Obj(
                        ("type", mcp ? "mcp_tool_result" : "tool_result"),
                        ("tool_use_id", CanonicalOutputResultId(typed)),
                        ("is_error", mcp ? error ?? false : null),
                        ("content", StringifyContent(fields.Content ?? string.Empty)))
                })));
                continue;
            }

            var content = ChatContentToAnthropicContent(fields.Content ?? string.Empty);
            if (CanonicalOutputHasField(typed, "tool_calls"))
            {
                foreach (var invocation in fields.Calls)
                {
                    var mcp = invocation.NativeType == "mcp";
                    content.Add(Obj(
                        ("type", mcp ? "mcp_tool_use" : "tool_use"),
                        ("id", invocation.Id),
                        ("name", invocation.Name ?? NormalizeJsonValue(invocation.FlatName)),
                        ("server_name", mcp ? invocation.ServerName ?? string.Empty : null),
                        ("input", ParseJsonObject(invocation.Arguments ?? NormalizeJsonValue(invocation.FlatArguments) ?? "{}"))));
                }
            }
            if (role == "assistant" && preserveThinking)
            {
                var encrypted = CanonicalOutputHasField(typed, "anthropic_thinking_encrypted")
                    ? CanonicalHistoryThinking(typed) ?? string.Empty : string.Empty;
                if (!string.IsNullOrEmpty(encrypted) && TryDecodeAnthropicThinkingBlocks(encrypted, out var blocks)
                    && blocks.Count > 0)
                {
                    content.InsertRange(0, blocks);
                    injectedThinking = true;
                }
                else
                {
                    var reasoning = StringifyContent(
                        (CanonicalOutputHasField(typed, "reasoning_content") ? CanonicalHistoryReasoning(typed) : null) ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(reasoning))
                        content.Insert(0, Obj(("type", "text"),
                            ("text", $"{ReasoningTextOpenTag}\n{reasoning}\n{ReasoningTextCloseTag}")));
                }
            }
            output.Add(Obj(("role", role), ("content", content)));
        }
        return (string.Join("\n\n", systemParts), output, injectedThinking);
    }
}
