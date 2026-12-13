using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    private static bool CanonicalOutputHasField(CanonicalMessage message, string field) =>
        message.WireFields is null || message.WireFields.Contains(field);

    private static bool CanonicalOutputHasField(CanonicalToolCall call, string field) =>
        call.WireFields is null || call.WireFields.Contains(field);

    private static string? CanonicalOutputRole(CanonicalMessage message) =>
        CanonicalOutputHasField(message, "role") ? CanonicalHistoryRole(message) : null;

    private static string? CanonicalOutputNativeType(CanonicalMessage message) =>
        CanonicalOutputHasField(message, "native_type") ? message.NativeType : null;

    private static object? CanonicalOutputResultId(CanonicalMessage message) =>
        !CanonicalOutputHasField(message, "tool_call_id") ? null
            : NormalizeJsonValue(message.WireToolCallId is { } id ? id.Value : message.ToolCallId);

    /// <summary>
    /// 按旧顺序投影内容与验证调用；原始内容延迟到索引检查后读取，不构造消息图。
    /// </summary>
    private static (object? Content, IReadOnlyList<CanonicalRequestInvocation> Calls) ReadCanonicalRequestOutputMessage(
        CanonicalMessage message)
    {
        var content = CanonicalModelMapper.WriteContent(message.Content);
        var calls = message.ToolCalls?.Select(ReadCanonicalRequestInvocation).ToArray() ?? [];
        return (CanonicalOutputHasField(message, "content")
            ? message.WireContent is { } rawContent ? rawContent.Value : content : null, calls);
    }

    /// <summary>
    /// 在最终写入边界读取调用字段；先复用参数校验，再遵循 wire 字段存在性与旧 function 形态。
    /// </summary>
    private static CanonicalRequestInvocation ReadCanonicalRequestInvocation(CanonicalToolCall call)
    {
        var arguments = CanonicalModelMapper.ReadRequestToolCallArguments(call);
        object? name = call.WireName is { } rawName ? rawName.Value : call.Name;
        if (call.WireFunction is { } rawFunction)
        {
            if (TryAsObject(rawFunction.Value, out var function))
            {
                // 原生字典共享该对象；其他原始容器的局部投影不改变其后续读取形态。
                if (rawFunction.Value is Dictionary<string, object?> && call.WireFunctionFields is { } fields)
                    RemoveAbsentFields(function, fields);
                name = GetValue(function, "name");
                arguments = GetValue(function, "arguments");
            }
            else
            {
                name = arguments = null;
            }
        }
        else
        {
            if (call.WireFunctionFields?.Contains("name") == false) name = null;
            if (call.WireFunctionFields?.Contains("arguments") == false) arguments = null;
        }
        if (!CanonicalOutputHasField(call, "function")) name = arguments = null;

        object? server = call.ServerName;
        if (server is null)
        {
            if (call.ExtensionData?.TryGetValue("server_name", out var extension) == true)
                server = ProtocolJson.ToObject(extension);
            else if (call.WireRequestExtensionData?.TryGetValue("server_name", out var rawServer) == true)
                server = rawServer;
        }
        object? flatName = null;
        object? flatArguments = null;
        call.WireRequestExtensionData?.TryGetValue("name", out flatName);
        call.WireRequestExtensionData?.TryGetValue("arguments", out flatArguments);
        return new(
            CanonicalOutputHasField(call, "id") ? NormalizeJsonValue(call.WireId is { } id ? id.Value : call.Id) : null,
            NormalizeJsonValue(name), NormalizeJsonValue(arguments),
            CanonicalOutputHasField(call, "native_type")
                ? NormalizeJsonValue(call.WireNativeType is { } native ? native.Value : call.NativeType) as string : null,
            CanonicalOutputHasField(call, "server_name") ? NormalizeJsonValue(server) : null,
            CanonicalOutputHasField(call, "name") ? flatName : null,
            CanonicalOutputHasField(call, "arguments") ? flatArguments : null);
    }
}

internal readonly record struct CanonicalRequestInvocation(
    object? Id, object? Name, object? Arguments, string? NativeType, object? ServerName,
    object? FlatName, object? FlatArguments);
