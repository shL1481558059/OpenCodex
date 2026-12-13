using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接将强类型响应写为 Chat 出站对象；同协议原始快照投影由门面处理。
    /// </summary>
    internal static Dictionary<string, object?> RenderCanonicalChatResponse(CanonicalResponse response)
    {
        if (response.Status == "failed")
        {
            return Obj(("error", CanonicalResponseError(response)));
        }

        var text = response.WireText is { } wireText ? wireText.Value : response.Text;
        var message = Obj(
            ("role", "assistant"),
            ("content", IsTruthy(text) ? text : null));
        if (!string.IsNullOrEmpty(response.Reasoning))
        {
            message["reasoning_content"] = response.Reasoning;
        }
        if (!string.IsNullOrEmpty(response.AnthropicThinkingEncrypted))
        {
            message["anthropic_thinking_encrypted"] = response.AnthropicThinkingEncrypted;
        }

        if (response.ToolCalls.Count > 0)
        {
            if (response.ToolCalls.Any(call => call.NativeType == "mcp"))
            {
                throw new BadRequestException(
                    "native MCP responses cannot be represented by Chat Completions; use Responses or Messages protocol");
            }

            message["tool_calls"] = response.ToolCalls.Select(call =>
            {
                var name = Convert.ToString(CanonicalCallName(call)) ?? string.Empty;
                if (!string.IsNullOrEmpty(call.Namespace))
                {
                    name = $"{call.Namespace}{NamespaceSeparator}{name}";
                }
                return (object?)Obj(
                    ("id", CanonicalCallId(call)),
                    ("type", "function"),
                    ("function", Obj(
                        ("name", NamespaceNameToChat(name)),
                        ("arguments", CanonicalCallArguments(call) ?? "{}"))));
            }).ToList();
        }

        var annotations = CanonicalAnnotationsToChat(CanonicalResponseAnnotations(response));
        if (annotations.Count > 0)
        {
            message["annotations"] = annotations;
        }
        if (!string.IsNullOrEmpty(response.Refusal))
        {
            message["refusal"] = response.Refusal;
        }

        return Obj(
            ("id", response.WireIdentity?.Id ?? response.Id ?? NewId("chatcmpl")),
            ("object", "chat.completion"),
            ("created", response.WireIdentity?.Created ?? response.Created ?? Now()),
            ("model", response.WireIdentity is { } identity ? identity.Model : response.Model),
            ("choices", new List<object?>
            {
                Obj(
                    ("index", 0),
                    ("message", message),
                    ("finish_reason", response.FinishReason ?? "stop"))
            }),
            ("usage", CanonicalUsageToChat(response.Usage)));
    }

    /// <summary>
    /// 生产 wire 身份以原始值为准，公开 Canonical 调用仍使用类型字段。
    /// </summary>
    private static object? CanonicalCallId(CanonicalToolCall call) =>
        call.WireId is { } wire ? wire.Value : call.Id;

    /// <summary>
    /// 保留旧 wire 名称值，命名空间及目标协议规范化由写入核心处理。
    /// </summary>
    private static object? CanonicalCallName(CanonicalToolCall call) =>
        call.WireName is { } wire ? wire.Value : call.Name;

    /// <summary>
    /// 复用生产参数原值或不可变原文，公开模型继续从 Arguments 读取。
    /// </summary>
    private static object? CanonicalCallArguments(CanonicalToolCall call) =>
        call.WireArguments is { } wire ? wire.Value
            : (object?)call.ArgumentText ?? ProtocolJson.ToObject(call.Arguments);

    /// <summary>
    /// 生产错误值按旧契约复制，公开模型从不可变 JSON 值还原。
    /// </summary>
    private static object? CanonicalResponseError(CanonicalResponse response) =>
        response.WireError is { } wire ? DeepCopy(wire.Value) : ProtocolJson.ToObject(response.Error);

    /// <summary>
    /// 读取 wire 引用或公开模型引用，不为生产数据提前创建 JSON DOM。
    /// </summary>
    private static List<object?> CanonicalResponseAnnotations(CanonicalResponse response) =>
        response.WireAnnotations?.ToList()
        ?? response.Annotations.Select(annotation => ProtocolJson.ToObject(annotation)).ToList();
}
