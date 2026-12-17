using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    internal static CanonicalRequest ReadCanonicalRequest(
        Dictionary<string, object?> payload, string protocol, IReadOnlyDictionary<string, object?>? compat,
        ToolWireNamePlan? plan, IList<CanonicalToolDefinition>? canonicalTools, bool preserveWireValues = true) =>
        ReadCanonicalRequest(payload, protocol, Messages, compat, plan, canonicalTools, preserveWireValues);

    /// <summary>
    /// 生产请求从协议局部字段直接生成 Canonical，不创建整份请求中间图。
    /// </summary>
    internal static CanonicalRequest ReadCanonicalRequest(
        Dictionary<string, object?> payload, string protocol, string targetProtocol,
        IReadOnlyDictionary<string, object?>? compat,
        ToolWireNamePlan? plan, IList<CanonicalToolDefinition>? canonicalTools, bool preserveWireValues = true)
    {
        var source = ReadRequestProtocolKind(protocol);
        var mapDeveloperToSystem = targetProtocol == Messages
            || targetProtocol == Chat
                && (compat is not null
                    && compat.TryGetValue("map_developer_to_system", out var configuredMapDeveloperToSystem)
                    && configuredMapDeveloperToSystem is true
                    || IsTruthy(GetValue(payload, "_ocxp_map_developer_to_system")));
        object messages = source switch
        {
            ProtocolKind.Responses => ReadCanonicalResponsesRequestHistory(payload, plan, mapDeveloperToSystem),
            ProtocolKind.Messages => ReadCanonicalMessagesRequestHistory(payload),
            _ => ReadChatRequestHistory(payload)
        };
        object tools = source switch
        {
            ProtocolKind.Chat => ReadCanonicalChatRequestTools(GetValue(payload, "tools"), compat),
            ProtocolKind.Messages => ReadCanonicalMessagesRequestTools(GetValue(payload, "tools"), GetValue(payload, "mcp_servers")),
            _ => canonicalTools ?? ReadCanonicalResponsesRequestTools(payload, compat)
        };
        var parameters = CopyCommonRequestParams(payload, protocol);
        if (targetProtocol == Chat && mapDeveloperToSystem)
        {
            parameters["_ocxp_map_developer_to_system"] = true;
        }

        return CanonicalModelMapper.FromRequestFields(
            GetValue(payload, "model"), messages, tools, GetValue(payload, "tool_choice"),
            parameters, source, preserveWireValues);
    }

    /// <summary>
    /// 门面先隔离调用方输入并恢复语义身份，再生成可序列化的公开 Canonical 字段。
    /// </summary>
    internal static CanonicalRequest ReadFacadeCanonicalRequest(
        Dictionary<string, object?> payload, string protocol, IReadOnlyDictionary<string, object?>? compat)
    {
        var owned = AsObject(DeepCopy(payload));
        var source = ReadRequestProtocolKind(protocol);
        var rawChat = source == ProtocolKind.Chat ? ReadChatRequestHistory(owned) : null;
        IList<CanonicalMessage> messages = source switch
        {
            ProtocolKind.Chat => CanonicalModelMapper.ReadRequestMessages(rawChat!, preserveWireValues: true),
            ProtocolKind.Messages => ReadCanonicalMessagesRequestHistory(owned),
            _ => ReadCanonicalResponsesRequestHistory(owned, null, mapDeveloperToSystem: false)
        };
        IList<CanonicalToolDefinition> tools = source switch
        {
            ProtocolKind.Chat => ReadCanonicalChatRequestTools(GetValue(owned, "tools"), compat),
            ProtocolKind.Messages => ReadCanonicalMessagesRequestTools(GetValue(owned, "tools"), GetValue(owned, "mcp_servers")),
            _ => ReadCanonicalResponsesRequestTools(owned, compat)
        };
        messages = NormalizeFacadeRequestInvocations(owned, protocol, messages, tools);
        object publicHistory = source == ProtocolKind.Chat ? ProjectFacadeChatHistory(messages, rawChat!) : messages;
        return CanonicalModelMapper.FromRequestFields(
            GetValue(owned, "model"), publicHistory, tools, GetValue(owned, "tool_choice"),
            CopyCommonRequestParams(owned, protocol), source, preserveWireValues: false);
    }

    private static ProtocolKind ReadRequestProtocolKind(string protocol) => protocol switch
    {
        Chat => ProtocolKind.Chat,
        Messages => ProtocolKind.Messages,
        Responses => ProtocolKind.Responses,
        _ => throw new BadRequestException($"unsupported source protocol: {protocol}")
    };

    /// <summary>
    /// Chat 的原始无效调用形状仅在公开严格边界保留，不让 wire 的宽松读取将错误改为空调用成功。
    /// </summary>
    private static List<object?> ProjectFacadeChatHistory(IList<CanonicalMessage> messages, List<object?> rawMessages)
    {
        var result = messages.Select(ProjectCanonicalRequestMessage).Cast<object?>().ToList();
        for (var index = 0; index < rawMessages.Count; index++)
        {
            var raw = (Dictionary<string, object?>)rawMessages[index]!;
            var value = GetValue(raw, "tool_calls");
            if (value is null) continue;
            var projected = (Dictionary<string, object?>)result[index]!;
            if (value is not IEnumerable<object?> items)
            {
                projected["tool_calls"] = value;
                continue;
            }
            var original = items.ToList();
            if (original.All(item => item is Dictionary<string, object?>)) continue;
            var calls = ListValue(projected, "tool_calls");
            var callIndex = 0;
            projected["tool_calls"] = original.Select(item => item is Dictionary<string, object?>
                ? calls[callIndex++] : item).ToList();
        }
        return result;
    }

    private static List<object?> ReadChatRequestHistory(Dictionary<string, object?> payload)
    {
        var messages = new List<object?>();
        foreach (var item in ListValue(payload, "messages"))
            if (TryAsObject(item, out var message)) messages.Add(message);
        return messages;
    }

    /// <summary>
    /// 系统字段与消息块只展开一次类型历史；旧图消费者在外部兼容边界自行投影。
    /// </summary>
    private static IList<CanonicalMessage> ReadCanonicalMessagesRequestHistory(Dictionary<string, object?> payload)
    {
        var messages = new List<CanonicalMessage>();
        var system = GetValue(payload, "system");
        if (IsTruthy(system)) messages.Add(CreateCanonicalHistoryMessage("system", StringifyContent(system)));
        foreach (var item in ListValue(payload, "messages"))
            if (TryAsObject(item, out var message)) messages.AddRange(ReadCanonicalMessagesRequestItem(message));
        return messages;
    }

    /// <summary>
    /// Responses 历史只生成一次类型消息，依次修复工具关联、合并系统消息和追加 plan-mode 指令。
    /// </summary>
    private static IList<CanonicalMessage> ReadCanonicalResponsesRequestHistory(
        Dictionary<string, object?> payload, ToolWireNamePlan? plan, bool mapDeveloperToSystem)
    {
        var messages = new List<CanonicalMessage>();
        var instructions = GetValue(payload, "instructions");
        var hasPlanModeTag = ResponsesPayloadHasPlanModeTag(payload);
        if (IsTruthy(instructions)) messages.Add(CreateCanonicalHistoryMessage("system", StringifyContent(instructions)));
        var rawInput = GetValue(payload, "input") ?? new List<object?>();
        if (rawInput is string text)
        {
            messages.Add(CreateCanonicalHistoryMessage("user", text));
        }
        else if (TryAsList(rawInput, out var items))
        {
            foreach (var item in items)
                messages.AddRange(ReadCanonicalResponsesInputItem(item, plan, mapDeveloperToSystem));
        }
        else
        {
            throw new BadRequestException("responses input must be a string or list");
        }
        return NormalizeCanonicalRequestHistory(messages, hasPlanModeTag);
    }
}
