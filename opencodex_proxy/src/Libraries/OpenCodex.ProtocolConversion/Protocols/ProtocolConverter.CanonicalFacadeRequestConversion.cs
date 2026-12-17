using System.Text.Json;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 门面接收公开 Canonical，局部投影保持字段权威性，不创建整份 Canonical 请求图。
    /// </summary>
    internal static RequestConversionResult ConvertFacadeCanonicalRequest(
        CanonicalRequest request, ProtocolKind target, string upstreamModel, IReadOnlyDictionary<string, object?>? compat)
    {
        // 保留原接口先校验公开字段、再校验协议与语义的顺序。
        var parameters = ProjectCanonicalRequestParameters(request, preserveWireValues: false);
        var messageFields = CanonicalModelMapper.PrepareFacadeRequestMessageFields(request.Messages);
        var declarations = request.Tools.Select(tool =>
            CanonicalModelMapper.PrepareFacadeToolDefinition(tool, preserveWireValues: true)).ToList();
        var choice = ProtocolJson.ToObject(request.ToolChoice);
        var sourceProtocol = request.SourceProtocol?.ToWireValue();
        var targetProtocol = target.ToWireValue();
        if (target == ProtocolKind.Chat
            && compat is not null
            && compat.TryGetValue("map_developer_to_system", out var mapDeveloperToSystem)
            && mapDeveloperToSystem is true)
        {
            parameters["_ocxp_map_developer_to_system"] = true;
        }
        ValidateCanonicalRequestSemanticCompatibility(parameters, sourceProtocol, targetProtocol);
        if (sourceProtocol == Chat && targetProtocol == Chat)
            return ConvertSameFacadeChatRequest(
                messageFields, declarations, choice, parameters, upstreamModel);

        var messages = CanonicalModelMapper.ReadFacadeRequestMessages(messageFields, preserveWireValues: true);
        var canonical = CanonicalModelMapper.FromRequestFields(
            upstreamModel, messages, declarations, choice, parameters, request.SourceProtocol, preserveWireValues: true);
        if (targetProtocol == Responses)
        {
            var responseRequest = RenderCanonicalResponsesRequest(canonical, preserveExtensions: true);
            RestoreFacadeResponsesInvocations(responseRequest, canonical);
            if (choice is Dictionary<string, object?> originalChoice
                && responseRequest.GetValueOrDefault("tool_choice") is Dictionary<string, object?> projectedChoice
                && originalChoice.TryGetValue("namespace", out var choiceNamespace))
                projectedChoice["namespace"] = choiceNamespace;
            SanitizeRequestToolChoiceConsistency(responseRequest);
            return new RequestConversionResult(responseRequest, null);
        }

        var (normalized, plan) = NormalizeFacadeCanonicalRequest(canonical, target, compat);
        var result = targetProtocol == Chat
            ? RenderCanonicalChatRequest(normalized, plan, sourceProtocol == targetProtocol)
            : RenderCanonicalMessagesRequest(normalized, plan, sourceProtocol == targetProtocol);
        SanitizeRequestToolChoiceConsistency(result);
        return new RequestConversionResult(result, plan.Mappings);
    }

    private static RequestConversionResult ConvertSameFacadeChatRequest(
        IReadOnlyList<CanonicalFacadeMessageFields> messageFields, IList<CanonicalToolDefinition> declarations, object? choice,
        Dictionary<string, object?> parameters, string upstreamModel)
    {
        var plan = BuildResponsesToolWireNamePlan(declarations);
        var restoredFields = new List<CanonicalFacadeMessageFields>(messageFields.Count);
        foreach (var fields in messageFields)
        {
            var calls = CanonicalModelMapper.ReadRequestToolCalls(fields.Calls, preserveWireValues: true);
            var restoredCalls = fields.Calls is null ? null : new List<object?>(fields.Calls);
            for (var index = 0; index < (calls?.Count ?? 0); index++)
            {
                var call = calls![index];
                var name = NormalizeJsonValue(call.WireName is { } rawName ? rawName.Value : call.Name) as string;
                var ns = call.WireNamespace is { } rawNamespace ? rawNamespace.Value : call.Namespace;
                if (!plan.TryResolveInbound(name!, NormalizeJsonValue(ns) as string, out var entry)) continue;
                var restored = CopyFacadeRestoredInvocation(call, entry.WireName, ns, null, false, null);
                var wire = CanonicalModelMapper.WriteRequestToolCall(restored);
                ApplyCanonicalRequestToolCallFields(restored, wire);
                restoredCalls![index] = wire;
            }
            restoredFields.Add(new(fields.Source, fields.Content, restoredCalls, fields.Metadata));
        }
        var messages = CanonicalModelMapper.ReadFacadeRequestMessages(restoredFields, preserveWireValues: false);
        var canonical = new CanonicalRequest
        {
            Model = upstreamModel ?? string.Empty, SourceProtocol = ProtocolKind.Chat, Messages = messages,
            Tools = CanonicalModelMapper.ReadTools(declarations, preserveWireValues: false),
            ToolChoice = ProtocolJson.ToElement(choice),
            Parameters = CanonicalModelMapper.ReadParameters(parameters) ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        };
        var result = RenderCanonicalChatRequest(canonical, plan, preserveExtensions: true);
        var projectedMessages = ListValue(result, "messages");
        for (var index = 0; index < restoredFields.Count; index++)
        {
            var projected = (Dictionary<string, object?>)projectedMessages[index]!;
            CanonicalModelMapper.ApplyFacadeChatMessageFields(projected, restoredFields[index]);
        }
        SanitizeRequestToolSchemas(result, Chat);
        SanitizeRequestToolChoiceConsistency(result);
        return new RequestConversionResult(result, plan.Mappings);
    }

    /// <summary>
    /// 最终 Responses 请求保留实际调用身份和 custom 原文，内部 wire 值只还原本次局部投影。
    /// </summary>
    private static void RestoreFacadeResponsesInvocations(Dictionary<string, object?> responseRequest, CanonicalRequest canonical)
    {
        var names = BuildResponsesToolWireNamePlan(canonical.Tools);
        var calls = IndexFacadeRequestCalls(canonical);
        foreach (var item in ListValue(responseRequest, "input").OfType<Dictionary<string, object?>>())
        {
            var type = GetString(item, "type");
            if (type is not ("function_call" or "function_call_output")) continue;
            if (!calls.TryGetValue(Convert.ToString(item["call_id"])!, out var call)) continue;
            if (type == "function_call")
            {
                var nameValue = call.WireName is { } name ? name.Value : call.Name;
                var namespaceValue = call.WireNamespace is { } ns ? ns.Value : call.Namespace;
                item["name"] = nameValue;
                if (namespaceValue is not null) item["namespace"] = namespaceValue;
                if (names.TryResolveInbound((nameValue as string)!, namespaceValue as string, out var entry))
                {
                    item["name"] = entry.ResponsesName;
                    if (!string.IsNullOrEmpty(entry.Namespace)) item["namespace"] = entry.Namespace;
                }
                if (call.NativeType == "custom")
                {
                    item["type"] = "custom_tool_call";
                    item["input"] = call.WireArguments is { } arguments ? arguments.Value
                        : call.Arguments.ValueKind == JsonValueKind.String ? call.Arguments.GetString() : call.Arguments.GetRawText();
                    item.Remove("arguments");
                }
            }
            else if (call.NativeType == "custom") item["type"] = "custom_tool_call_output";
        }
    }

    private static Dictionary<string, CanonicalToolCall> IndexFacadeRequestCalls(CanonicalRequest canonical) =>
        canonical.Messages.SelectMany(message => message.ToolCalls ?? [])
            .ToDictionary(call => Convert.ToString(call.WireId is { } id ? id.Value : call.Id)!, StringComparer.Ordinal);
}
