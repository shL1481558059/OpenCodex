using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接展开 Messages 正文、调用和结果为类型历史，保留块顺序、参数原文和签名思考。
    /// </summary>
    internal static IList<CanonicalMessage> ReadCanonicalMessagesRequestItem(Dictionary<string, object?> message)
    {
        var role = GetString(message, "role") ?? "user";
        var rawContent = GetValue(message, "content") ?? string.Empty;
        if (!TryAsList(rawContent, out var blocks))
        {
            return [CreateCanonicalHistoryMessage(role, AnthropicContentToChatContent(rawContent))];
        }

        if (role == "assistant")
        {
            var normalBlocks = new List<object?>();
            var toolCalls = new List<CanonicalToolCall>();
            var reasoningParts = new List<string>();
            var thinkingBlocks = new List<object?>();
            foreach (var blockItem in blocks)
            {
                if (!TryAsObject(blockItem, out var block))
                {
                    continue;
                }

                var type = GetString(block, "type") ?? string.Empty;
                if (type is "tool_use" or "mcp_tool_use")
                {
                    toolCalls.Add(CreateCanonicalHistoryCall(
                        GetValue(block, "id") ?? NewId("call"), GetValue(block, "name") ?? string.Empty,
                        JsonDumps(GetValue(block, "input") ?? new Dictionary<string, object?>()),
                        type == "mcp_tool_use" ? "mcp" : null, GetValue(block, "server_name")));
                    continue;
                }

                if (type == "thinking")
                {
                    reasoningParts.Add(StringifyContent(GetValue(block, "thinking") ?? string.Empty));
                    thinkingBlocks.Add(DeepCopy(block));
                    continue;
                }

                if (type == "redacted_thinking")
                {
                    thinkingBlocks.Add(DeepCopy(block));
                    continue;
                }

                normalBlocks.Add(DeepCopy(block));
            }

            var reasoning = string.Concat(reasoningParts);
            var thinking = thinkingBlocks.Any(item => TryAsObject(item, out var block) && HasNonNullValue(block, "signature"))
                ? EncodeAnthropicThinkingBlocks(thinkingBlocks) : null;
            return [CreateCanonicalHistoryMessage("assistant", AnthropicContentToChatContent(normalBlocks),
                toolCalls.Count > 0 ? toolCalls : null, reasoning: string.IsNullOrEmpty(reasoning) ? null : reasoning,
                thinking: thinking)];
        }

        var result = new List<CanonicalMessage>();
        var pendingBlocks = new List<object?>();
        void FlushPending()
        {
            if (pendingBlocks.Count == 0)
            {
                return;
            }

            var content = AnthropicContentToChatContent(pendingBlocks);
            if (!IsEmptyChatContent(content))
            {
                result.Add(CreateCanonicalHistoryMessage(role, content));
            }

            pendingBlocks.Clear();
        }

        foreach (var blockItem in blocks)
        {
            if (!TryAsObject(blockItem, out var block))
            {
                continue;
            }

            var type = GetString(block, "type") ?? string.Empty;
            if (type is not ("tool_result" or "mcp_tool_result"))
            {
                pendingBlocks.Add(DeepCopy(block));
                continue;
            }

            FlushPending();
            result.Add(CreateCanonicalHistoryMessage("tool",
                AnthropicContentToChatContent(GetValue(block, "content") ?? string.Empty),
                resultId: GetValue(block, "tool_use_id"), nativeType: type == "mcp_tool_result" ? "mcp" : null,
                error: HasNonNullValue(block, "is_error") ? GetValue(block, "is_error") : null));
        }

        FlushPending();
        return result;
    }


    private static void DropResponsesOnlyParamsForMessages(Dictionary<string, object?> payload)
    {
        foreach (var key in new[]
                 {
                     "include",
                     "reasoning",
                     "text",
                     "previous_response_id",
                     "client_metadata",
                     "parallel_tool_calls",
                     "prompt_cache_key",
                     "store"
                 })
        {
            payload.Remove(key);
        }
    }

    private static Dictionary<string, object?> CopyCommonRequestParams(Dictionary<string, object?> payload, string protocol)
    {
        var ignored = new HashSet<string>(StringComparer.Ordinal)
        {
            "model",
            "messages",
            "input",
            "instructions",
            "system",
            "tools",
            "tool_choice"
        };
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in payload)
        {
            if (!ignored.Contains(key))
            {
                result[key] = value;
            }
        }

        if (protocol == Responses && result.ContainsKey("max_output_tokens"))
        {
            result["max_tokens"] = result["max_output_tokens"];
            result.Remove("max_output_tokens");
        }

        if (protocol == Chat
            && result.ContainsKey("max_completion_tokens")
            && !result.ContainsKey("max_tokens"))
        {
            result["max_tokens"] = result["max_completion_tokens"];
            result.Remove("max_completion_tokens");
        }

        return result;
    }

    private static void FilterRequestParameters(Dictionary<string, object?> payload, string protocol)
    {
        var allowed = protocol switch
        {
            Responses => ResponsesRequestParameterNames,
            Chat => ChatRequestParameterNames,
            Messages => MessagesRequestParameterNames,
            _ => throw new BadRequestException($"unsupported target protocol: {protocol}")
        };

        foreach (var key in payload.Keys.Where(key => !allowed.Contains(key)).ToList())
        {
            payload.Remove(key);
        }
    }

    private static readonly HashSet<string> ResponsesRequestParameterNames = new(StringComparer.Ordinal)
    {
        "background", "context_management", "conversation", "include", "input", "instructions",
        "max_output_tokens", "max_tool_calls", "metadata", "model", "moderation", "parallel_tool_calls",
        "previous_response_id", "prompt", "prompt_cache_key", "prompt_cache_options", "prompt_cache_retention",
        "reasoning", "safety_identifier", "service_tier", "store", "stream", "stream_options", "temperature",
        "text", "tool_choice", "tools", "top_logprobs", "top_p", "truncation", "user"
    };

    private static readonly HashSet<string> ChatRequestParameterNames = new(StringComparer.Ordinal)
    {
        "messages", "model", "audio", "frequency_penalty", "function_call", "functions", "logit_bias",
        "logprobs", "max_completion_tokens", "max_tokens", "metadata", "modalities", "moderation", "n",
        "parallel_tool_calls", "prediction", "presence_penalty", "prompt_cache_key", "prompt_cache_options",
        "prompt_cache_retention", "reasoning_effort", "response_format", "safety_identifier", "seed",
        "service_tier", "stop", "store", "stream", "stream_options", "temperature", "thinking", "tool_choice",
        "tools", "top_logprobs", "top_p", "user", "verbosity", "web_search_options"
    };

    private static readonly HashSet<string> MessagesRequestParameterNames = new(StringComparer.Ordinal)
    {
        "model", "messages", "max_tokens", "cache_control", "container", "inference_geo", "metadata",
        "output_config", "service_tier", "stop_sequences", "stream", "system", "temperature", "thinking",
        "tool_choice", "tools", "top_k", "top_p", "mcp_servers"
    };

    private static Dictionary<string, object?> ResponsesFormatToChatResponseFormat(Dictionary<string, object?> format)
    {
        var type = GetString(format, "type") ?? "text";
        if (type != "json_schema")
        {
            return Obj(("type", type == "json_object" ? "json_object" : "text"));
        }

        return Obj(
            ("type", "json_schema"),
            ("json_schema", Obj(
                ("name", GetValue(format, "name") ?? "response"),
                ("schema", GetValue(format, "schema") ?? new Dictionary<string, object?>()),
                ("strict", GetValue(format, "strict") ?? true))));
    }

    private static Dictionary<string, object?> ChatResponseFormatToResponsesFormat(Dictionary<string, object?> format)
    {
        var type = GetString(format, "type") ?? "text";
        if (type != "json_schema")
        {
            return Obj(("type", type));
        }

        var jsonSchema = ObjectValue(format, "json_schema");
        return Obj(
            ("type", "json_schema"),
            ("name", GetValue(jsonSchema, "name") ?? "response"),
            ("schema", GetValue(jsonSchema, "schema") ?? new Dictionary<string, object?>()),
            ("strict", GetValue(jsonSchema, "strict") ?? true));
    }

    internal static List<object?> AppendSystemInstruction(List<object?> messages, string instruction) =>
        AppendCanonicalSystemHistoryBoundary(messages, instruction);

    private static bool ResponsesPayloadHasPlanModeTag(Dictionary<string, object?> payload)
    {
        var developerInputs = ListValue(payload, "input")
            .Where(item => TryAsObject(item, out var inputItem) && GetString(inputItem, "role") == "developer")
            .Select(DeepCopy)
            .ToList();
        var planModeSource = Obj(
            ("instructions", GetValue(payload, "instructions") ?? string.Empty),
            ("input", developerInputs));
        return StringifyContent(planModeSource).Contains("<proposed_plan>", StringComparison.Ordinal);
    }

}
