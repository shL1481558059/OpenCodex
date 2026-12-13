using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 生产响应按目标协议交给共享类型写入，不引入门面的额外状态校验。
    /// </summary>
    internal static Dictionary<string, object?> FromCanonicalResponse(CanonicalResponse canonical, string protocol) =>
        protocol switch
        {
            Responses => RenderCanonicalResponsesResponse(canonical),
            Chat => RenderCanonicalChatResponse(canonical),
            Messages => RenderCanonicalMessagesResponse(canonical),
            _ => throw new BadRequestException($"unsupported response protocol: {protocol}")
        };

    /// <summary>
    /// 为已恢复的调用名称生成原生工具契约，不再次推断或重写命名空间。
    /// </summary>
    private static IReadOnlyDictionary<string, ResponsesToolCallMapping>? CanonicalToolCallMappings(
        string? nativeType, string responsesName, string? namespaceName)
    {
        if (string.IsNullOrEmpty(nativeType) || string.IsNullOrEmpty(responsesName))
        {
            return null;
        }

        // 名称已在来源读取时恢复；再次规范化会把声明的分隔符误判为命名空间。
        var chatName = responsesName;
        return new Dictionary<string, ResponsesToolCallMapping>(StringComparer.Ordinal)
        {
            [chatName] = new ResponsesToolCallMapping
            {
                ChatName = chatName,
                NativeType = nativeType,
                ResponsesName = responsesName,
                Namespace = namespaceName
            }
        };
    }

    private static bool IsServerExecutedToolSearchResponseItem(Dictionary<string, object?> item)
    {
        return string.Equals(GetString(item, "type"), "tool_search_call", StringComparison.Ordinal)
            && string.Equals(GetString(item, "execution"), "server", StringComparison.Ordinal);
    }
}
