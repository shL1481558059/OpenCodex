using System.Text.Json;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接展开 Canonical 历史，保持思考/正文/调用/结果顺序，再复用历史修复和系统消息合并。
    /// </summary>
    private static IList<CanonicalMessage> NormalizeFacadeCanonicalHistory(
        CanonicalRequest source, IReadOnlyDictionary<string, CanonicalMessage> nativeResults,
        ToolWireNamePlan originalNames, ToolWireNamePlan plan, bool mapDeveloperToSystem)
    {
        var systemParts = new List<string>();
        var history = new List<CanonicalMessage>();
        foreach (var message in source.Messages)
        {
            var role = CanonicalHistoryRole(message) ?? "user";
            if (role == "system" || role == "developer" && mapDeveloperToSystem)
            {
                var text = StringifyContent(CanonicalHistoryContent(message) ?? string.Empty);
                if (!string.IsNullOrEmpty(text)) systemParts.Add(text);
                continue;
            }
            if (role == "developer")
            {
                var developerContent = NormalizeCanonicalHistoryContent(message.Content);
                if (!IsEmptyChatContent(developerContent))
                    history.Add(CreateCanonicalHistoryMessage("developer", developerContent));
                continue;
            }
            if (role == "tool")
            {
                var id = message.WireToolCallId is { } rawId ? NormalizeJsonValue(rawId.Value) : message.ToolCallId;
                if (message.NativeType != "mcp" && id is not null)
                    history.Add(CreateCanonicalHistoryMessage("tool",
                        StringifyContent(CanonicalHistoryContent(message) ?? string.Empty), resultId: id));
                continue;
            }

            if (role == "assistant")
            {
                var reasoning = StringifyContent(CanonicalHistoryReasoning(message) ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(reasoning))
                {
                    var encrypted = CanonicalHistoryThinking(message) ?? string.Empty;
                    history.Add(CreateCanonicalHistoryMessage("assistant", string.Empty, reasoning: reasoning,
                        thinking: encrypted.StartsWith(AnthropicThinkingPrefix, StringComparison.Ordinal) ? encrypted.Trim() : null));
                }
            }
            var content = NormalizeCanonicalHistoryContent(message.Content);
            if (!IsEmptyChatContent(content)) history.Add(CreateCanonicalHistoryMessage(role, content));
            foreach (var call in message.ToolCalls ?? [])
            {
                if (call.NativeType == "mcp")
                {
                    AppendFacadeMcpHistory(history, call, nativeResults);
                }
                else
                {
                    history.Add(NormalizeFacadeInvocation(call, originalNames, plan));
                }
            }
        }

        var system = string.Join("\n\n", systemParts);
        if (!string.IsNullOrEmpty(system)) history.Insert(0, CanonicalSystemMessage(system));
        return NormalizeCanonicalRequestHistory(history, system.Contains("<proposed_plan>", StringComparison.Ordinal));
    }

    private static CanonicalMessage NormalizeFacadeInvocation(
        CanonicalToolCall call, ToolWireNamePlan originalNames, ToolWireNamePlan plan)
    {
        var name = (call.WireName is { } rawName ? rawName.Value : call.Name) as string ?? string.Empty;
        var ns = (call.WireNamespace is { } rawNamespace ? rawNamespace.Value : call.Namespace) as string;
        if (originalNames.TryResolveInbound(name, ns, out var original))
        {
            name = original.ResponsesName;
            if (!string.IsNullOrEmpty(original.Namespace)) ns = original.Namespace;
        }
        ToolWireNameEntry? entry = plan.TryResolveInbound(name, ns, out var resolved) ? resolved : null;
        var outbound = entry?.WireName ?? (string.IsNullOrEmpty(ns) ? NamespaceNameToChat(name) : $"{ns}{NamespaceSeparator}{name}");
        var type = call.NativeType == "custom" ? "custom_tool_call" : "function_call";
        var arguments = FacadeInvocationArguments(call) ?? (type == "function_call" ? (object)"{}" : new Dictionary<string, object?>());
        var id = call.WireId is { } rawId ? rawId.Value : call.Id;
        var normalized = CreateCanonicalHistoryCall(id ?? NewId("call"), outbound,
            PrepareCanonicalInvocationArguments(type, name, arguments, entry));
        return CreateCanonicalHistoryMessage("assistant", string.Empty, [normalized]);
    }

    private static void AppendFacadeMcpHistory(
        List<CanonicalMessage> history, CanonicalToolCall call,
        IReadOnlyDictionary<string, CanonicalMessage> results)
    {
        var id = (call.WireId is { } rawId ? rawId.Value : call.Id) ?? NewId("mcp");
        object? server = call.ServerName;
        if (server is null && call.WireRequestExtensionData?.TryGetValue("server_name", out var rawServer) == true)
            server = rawServer;
        if (server is null && call.ExtensionData?.TryGetValue("server_name", out var extension) == true)
            server = ProtocolJson.ToObject(extension);
        var name = (call.WireName is { } rawName ? rawName.Value : call.Name) ?? string.Empty;
        var invocation = CreateCanonicalHistoryCall(id, name, FacadeInvocationArguments(call) ?? "{}", "mcp", server ?? string.Empty);
        history.Add(CreateCanonicalHistoryMessage("assistant", string.Empty, [invocation]));
        if (results.TryGetValue(Convert.ToString(id)!, out var result))
            history.Add(CreateCanonicalHistoryMessage("tool",
                StringifyContent(CanonicalHistoryContent(result) ?? string.Empty), resultId: id, nativeType: "mcp",
                error: IsTruthy(result.WireIsError is { } rawError ? rawError.Value : result.IsError)));
    }

    private static object? FacadeInvocationArguments(CanonicalToolCall call) =>
        call.WireArguments is { } raw ? raw.Value
            : call.Arguments.ValueKind == JsonValueKind.String ? call.Arguments.GetString() : call.Arguments.GetRawText();
}
