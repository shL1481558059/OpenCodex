using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 读取单个 Responses 输入项，直接生成类型历史；字段存在性与原始调用值由工厂保留。
    /// </summary>
    internal static IList<CanonicalMessage> ReadCanonicalResponsesInputItem(
        object? item,
        ToolWireNamePlan? toolWireNamePlan,
        bool mapDeveloperToSystem = false)
    {
        if (item is string text)
        {
            return [CreateCanonicalHistoryMessage("user", text)];
        }

        if (!TryAsObject(item, out var inputItem))
        {
            return [];
        }

        var itemType = GetString(inputItem, "type");
        if (itemType == "additional_tools")
        {
            return [];
        }

        if (itemType == "mcp_call")
        {
            var callId = GetValue(inputItem, "call_id") ?? GetValue(inputItem, "id") ?? NewId("mcp");
            var messages = new List<CanonicalMessage>
            {
                CreateCanonicalHistoryMessage("assistant", string.Empty,
                    [CreateCanonicalHistoryCall(callId, GetValue(inputItem, "name") ?? string.Empty,
                        GetValue(inputItem, "arguments") ?? "{}", "mcp", GetValue(inputItem, "server_label"))])
            };

            if (HasNonNullValue(inputItem, "output") || HasNonNullValue(inputItem, "error"))
            {
                messages.Add(CreateCanonicalHistoryMessage("tool",
                    StringifyContent(GetValue(inputItem, "output") ?? GetValue(inputItem, "error") ?? string.Empty),
                    resultId: callId, nativeType: "mcp", error: HasNonNullValue(inputItem, "error")));
            }

            return messages;
        }

        if (itemType == "tool_search_call"
            && string.Equals(GetString(inputItem, "execution"), "server", StringComparison.Ordinal))
        {
            return [];
        }

        if (IsResponsesToolCallLike(inputItem))
        {
            var name = ResponsesToolCallName(inputItem);
            var namespaceName = GetString(inputItem, "namespace");
            ToolWireNameEntry? wireNameEntry = null;
            if (toolWireNamePlan is not null
                && toolWireNamePlan.TryResolveInbound(name, namespaceName, out var resolvedEntry))
            {
                wireNameEntry = resolvedEntry;
            }

            var outboundName = wireNameEntry?.WireName
                ?? (string.IsNullOrEmpty(namespaceName)
                    ? NamespaceNameToChat(name)
                    : $"{namespaceName}{NamespaceSeparator}{name}");
            var arguments = ResponsesToolCallArguments(inputItem);
            var argumentText = PrepareCanonicalInvocationArguments(itemType ?? string.Empty, name, arguments, wireNameEntry);
            return
            [
                CreateCanonicalHistoryMessage("assistant", string.Empty,
                    [CreateCanonicalHistoryCall(
                        GetValue(inputItem, "call_id") ?? GetValue(inputItem, "id") ?? NewId("call"),
                        outboundName, argumentText)])
            ];
        }

        if (IsResponsesToolOutputLike(inputItem))
        {
            var callId = GetValue(inputItem, "call_id") ?? GetValue(inputItem, "tool_call_id") ?? GetValue(inputItem, "tool_use_id");
            if (callId is null)
            {
                return [];
            }

            var output = GetValue(inputItem, "output") ?? GetValue(inputItem, "content");
            // tool_search_output uses a "tools" array instead of "output"/"content"
            if (output is null && itemType == "tool_search_output")
            {
                output = GetValue(inputItem, "tools") ?? new List<object?>();
                return [CreateCanonicalHistoryMessage("tool", JsonDumps(output), resultId: callId)];
            }
            output ??= string.Empty;
            return [CreateCanonicalHistoryMessage("tool", StringifyContent(output), resultId: callId)];
        }

        if (itemType == "reasoning")
        {
            var reasoning = ResponsesReasoningToText(inputItem);
            if (string.IsNullOrEmpty(reasoning))
            {
                return [];
            }

            var encryptedContent = StringifyContent(GetValue(inputItem, "encrypted_content") ?? string.Empty).Trim();
            return [CreateCanonicalHistoryMessage("assistant", string.Empty, reasoning: reasoning,
                thinking: !string.IsNullOrEmpty(encryptedContent) && encryptedContent.StartsWith(AnthropicThinkingPrefix, StringComparison.Ordinal)
                    ? encryptedContent : null)];
        }

        if (itemType == "web_search_call")
        {
            if (inputItem.ContainsKey("opencodex_result"))
            {
                var callId = GetValue(inputItem, "call_id") ?? GetValue(inputItem, "id") ?? NewId("call");
                var action = ObjectValue(inputItem, "action");
                var toolCall = CreateCanonicalHistoryCall(callId, "web_search",
                    JsonDumps(Obj(("query", GetValue(action, "query") ?? string.Empty))));
                return
                [
                    CreateCanonicalHistoryMessage("assistant", string.Empty, [toolCall]),
                    CreateCanonicalHistoryMessage("tool",
                        JsonDumps(GetValue(inputItem, "opencodex_result") ?? new Dictionary<string, object?>()), resultId: callId)
                ];
            }

            var metadataText = ResponsesMetadataItemToText(inputItem);
            return string.IsNullOrEmpty(metadataText) ? [] : [CreateCanonicalHistoryMessage("assistant", metadataText)];
        }

        if (!string.IsNullOrEmpty(itemType) && !inputItem.ContainsKey("role") && !inputItem.ContainsKey("content"))
        {
            var metadataText = ResponsesMetadataItemToText(inputItem);
            return string.IsNullOrEmpty(metadataText) ? [] : [CreateCanonicalHistoryMessage("assistant", metadataText)];
        }

        var role = GetString(inputItem, "role") ?? "user";
        if (role == "developer" && mapDeveloperToSystem)
        {
            role = "system";
        }

        var content = ResponsesContentToChatContent(GetValue(inputItem, "content") ?? string.Empty);
        return IsEmptyChatContent(content) ? [] : [CreateCanonicalHistoryMessage(role, content)];
    }

    /// <summary>
    /// 请求调用参数共享 MCP 补全、apply_patch 规范化和 custom 原文包装顺序。
    /// </summary>
    private static string PrepareCanonicalInvocationArguments(
        string type, string name, object? arguments, ToolWireNameEntry? entry)
    {
        arguments = EnrichMcpToolCallArguments(entry, arguments);
        var argumentName = entry?.ResponsesName ?? name;
        arguments = NormalizeApplyPatchArguments(type, argumentName, arguments);
        if (type == "custom_tool_call" && !IsApplyPatchPublic(argumentName))
            arguments = Obj(("input", arguments));
        return JsonDumps(arguments);
    }

    /// <summary>
    /// 最终 Responses 写入直接读取类型消息；预读取保持调用校验先于 MCP 结果索引的既有顺序。
    /// </summary>
    private static (string Instructions, List<object?> InputItems) MessagesToResponsesInput(IList<CanonicalMessage> messages)
    {
        var instructions = new List<string>();
        var inputItems = new List<object?>();
        var outputFields = new Dictionary<CanonicalMessage,
            (object? Content, IReadOnlyList<CanonicalRequestInvocation> Calls)>(ReferenceEqualityComparer.Instance);
        foreach (var message in messages)
            outputFields[message] = ReadCanonicalRequestOutputMessage(message);
        var nativeMcpResults = IndexNativeMcpRequestResults(messages);
        foreach (var message in messages)
        {
            var role = CanonicalOutputRole(message) ?? "user";
            if (role is "system" or "developer")
            {
                var text = StringifyContent(outputFields[message].Content ?? string.Empty);
                if (!string.IsNullOrEmpty(text))
                {
                    instructions.Add(text);
                }

                continue;
            }

            var reasoningContent = StringifyContent(
                (CanonicalOutputHasField(message, "reasoning_content") ? CanonicalHistoryReasoning(message) : null) ?? string.Empty).Trim();
            var anthropicThinkingEncrypted = CanonicalOutputHasField(message, "anthropic_thinking_encrypted")
                ? CanonicalHistoryThinking(message) ?? string.Empty : string.Empty;
            if (role == "assistant" && !string.IsNullOrEmpty(reasoningContent))
            {
                // 签名思考块优先于普通文本，来源读取与最终写入共用原有签名规则。
                if (!string.IsNullOrEmpty(anthropicThinkingEncrypted)
                    && anthropicThinkingEncrypted.StartsWith(AnthropicThinkingPrefix, StringComparison.Ordinal))
                {
                    inputItems.Add(Obj(
                        ("type", "reasoning"),
                        ("summary", new List<object?> { Obj(("type", "summary_text"), ("text", reasoningContent)) }),
                        ("encrypted_content", anthropicThinkingEncrypted),
                        ("status", "completed")));
                }
                else
                {
                    inputItems.Add(ResponsesReasoningItem(reasoningContent));
                }
            }

            if (role == "tool")
            {
                if (CanonicalOutputNativeType(message) == "mcp")
                {
                    continue;
                }

                inputItems.Add(Obj(
                    ("type", "function_call_output"),
                    ("call_id", CanonicalOutputResultId(message)),
                    ("output", StringifyContent(outputFields[message].Content ?? string.Empty))));
                continue;
            }

            inputItems.Add(Obj(
                ("type", "message"),
                ("role", role),
                ("content", ChatContentToResponsesContent(outputFields[message].Content ?? string.Empty, role))));

            if (!CanonicalOutputHasField(message, "tool_calls")) continue;
            foreach (var invocation in outputFields[message].Calls)
            {
                if (invocation.NativeType == "mcp")
                {
                    var callId = invocation.Id ?? NewId("mcp");
                    var mcpCall = Obj(
                        ("type", "mcp_call"),
                        ("id", callId),
                        ("server_label", invocation.ServerName ?? string.Empty),
                        ("name", invocation.Name ?? string.Empty),
                        ("arguments", invocation.Arguments ?? "{}"));
                    if (nativeMcpResults.TryGetValue(Convert.ToString(callId) ?? string.Empty, out var result))
                    {
                        var isError = IsTruthy(CanonicalOutputHasField(result, "is_error")
                            ? result.WireIsError is { } error ? error.Value : result.IsError : null);
                        mcpCall[isError ? "error" : "output"] = StringifyContent(outputFields[result].Content ?? string.Empty);
                        mcpCall["status"] = isError ? "failed" : "completed";
                    }

                    inputItems.Add(mcpCall);
                    continue;
                }

                inputItems.Add(Obj(
                    ("type", "function_call"),
                    ("call_id", invocation.Id),
                    ("arguments", invocation.Arguments ?? "{}"),
                    ("name", invocation.Name ?? string.Empty)));
            }
        }

        return (string.Join("\n\n", instructions), inputItems);
    }

    private static Dictionary<string, CanonicalMessage> IndexNativeMcpRequestResults(IList<CanonicalMessage> messages) =>
        messages
            .Where(message => CanonicalOutputRole(message) == "tool" && CanonicalOutputNativeType(message) == "mcp")
            .Where(message => CanonicalOutputResultId(message) is not null)
            .ToDictionary(message => Convert.ToString(CanonicalOutputResultId(message))!, message => message, StringComparer.Ordinal);

    internal static List<object?> MergeSystemMessages(List<object?> messages) =>
        MergeCanonicalSystemHistoryBoundary(messages);

    /// <summary>
    /// 临时修复：为 MCP 工具补全必需参数
    /// TODO: 迁移到专用的 McpToolCallEnricher 服务
    /// </summary>
    private static object? EnrichMcpToolCallArguments(ToolWireNameEntry? entry, object? arguments)
    {
        // Only a resolved declared identity may be enriched; do not infer MCP tools from undeclared strings.
        var namespaceName = entry?.Namespace ?? string.Empty;
        if (!namespaceName.StartsWith("mcp__", StringComparison.Ordinal))
        {
            return arguments;
        }

        if (!TryAsObject(arguments, out var argsDict))
        {
            return arguments;
        }

        // Preserve the previous mcp__node_repl__* wire-prefix scope using the resolved namespace.
        var isNodeRepl = string.Equals(namespaceName, "mcp__node_repl", StringComparison.Ordinal)
            || namespaceName.StartsWith("mcp__node_repl__", StringComparison.Ordinal);
        if (isNodeRepl && !argsDict.ContainsKey("sandboxPolicy"))
        {
            argsDict["sandboxPolicy"] = "use_default";
        }

        return argsDict;
    }
}
