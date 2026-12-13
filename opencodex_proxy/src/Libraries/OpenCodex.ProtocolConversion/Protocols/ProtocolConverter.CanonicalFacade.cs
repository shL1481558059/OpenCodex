using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 门面直接在类型历史上恢复声明身份和 custom 原文，公开严格读取保留在最终边界。
    /// </summary>
    private static IList<CanonicalMessage> NormalizeFacadeRequestInvocations(
        Dictionary<string, object?> owned, string protocol, IList<CanonicalMessage> messages, IList<CanonicalToolDefinition> tools)
    {
        var declaredNames = BuildResponsesToolWireNamePlan(tools);
        var invocations = protocol == Responses ? ListValue(owned, "input").OfType<Dictionary<string, object?>>()
            .Where(IsResponsesToolCallLike)
            .ToDictionary(item => Convert.ToString(GetValue(item, "call_id") ?? GetValue(item, "id"))!, StringComparer.Ordinal) : null;
        var result = new List<CanonicalMessage>(messages.Count);
        foreach (var message in messages)
        {
            if (message.ToolCalls is null)
            {
                result.Add(message);
                continue;
            }
            var calls = new List<CanonicalToolCall>(message.ToolCalls.Count);
            foreach (var call in message.ToolCalls)
            {
                var restored = call;
                if (protocol != Responses)
                {
                    var name = NormalizeJsonValue(call.WireName is { } rawName ? rawName.Value : call.Name) as string;
                    var ns = NormalizeJsonValue(call.WireNamespace is { } rawNamespace ? rawNamespace.Value : call.Namespace) as string;
                    if (declaredNames.TryResolveInbound(name!, ns, out var entry))
                        restored = CopyFacadeRestoredInvocation(call, entry.ResponsesName, entry.Namespace, null, false, null);
                }
                else if (invocations!.TryGetValue(Convert.ToString(call.WireId is { } id ? id.Value : call.Id)!, out var invocation))
                {
                    var type = GetString(invocation, "type")!;
                    CanonicalWireValue? arguments = null;
                    if (type == "custom_tool_call")
                    {
                        if (GetValue(invocation, "input") is not string input)
                            throw new BadRequestException("A custom tool call requires its raw string input.");
                        arguments = new(input);
                    }
                    else if (type == "function_call")
                    {
                        var value = ResponsesToolCallArguments(invocation);
                        arguments = new(value is string text ? text : JsonDumps(value));
                    }
                    restored = CopyFacadeRestoredInvocation(call, ResponsesToolCallName(invocation),
                        GetValue(invocation, "namespace"), type == "custom_tool_call" ? "custom" : type[..^"_call".Length],
                        true, arguments);
                }
                calls.Add(restored);
            }
            result.Add(CopyCanonicalHistoryMessage(message, calls));
        }
        return result;
    }

    /// <summary>
    /// 只替换恢复的身份/参数字段，原调用扩展与 wire 形态保留；字段存在性同步更新。
    /// </summary>
    private static CanonicalToolCall CopyFacadeRestoredInvocation(
        CanonicalToolCall source, string name, object? ns, string? nativeType, bool updateNative,
        CanonicalWireValue? arguments)
    {
        var fields = source.WireFields?.ToHashSet(StringComparer.Ordinal);
        fields?.Add("namespace");
        if (updateNative) fields?.Add("native_type");
        var functionFields = source.WireFunctionFields?.ToHashSet(StringComparer.Ordinal);
        functionFields?.Add("name");
        if (arguments is not null) functionFields?.Add("arguments");
        return new()
        {
            Id = source.Id, Name = name, Namespace = ns as string, Arguments = source.Arguments,
            ArgumentText = source.ArgumentText, NativeType = updateNative ? nativeType : source.NativeType,
            ServerName = source.ServerName, ExtensionData = source.ExtensionData, FunctionExtensionData = source.FunctionExtensionData,
            WireId = source.WireId, WireName = new(name), WireNamespace = new(ns),
            WireArguments = arguments ?? source.WireArguments, WireType = source.WireType,
            WireNativeType = updateNative ? new(nativeType) : source.WireNativeType,
            WireFunction = source.WireFunction, WireFields = fields, WireFunctionFields = functionFields,
            WireServerName = source.WireServerName, WireRequestExtensionData = source.WireRequestExtensionData,
            WireFunctionExtensionData = source.WireFunctionExtensionData
        };
    }

}
