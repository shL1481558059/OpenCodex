using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    internal static IList<CanonicalMessage> NormalizeCanonicalRequestHistory(
        IEnumerable<CanonicalMessage> messages, bool planMode)
    {
        var normalized = MergeCanonicalSystemMessages(NormalizeCanonicalToolHistory(messages));
        return planMode ? AppendCanonicalSystemInstruction(normalized, PlanModeTagInstruction) : normalized;
    }

    /// <summary>
    /// 系统消息按出现顺序合并，空系统消息丢弃，其他消息保持原顺序。
    /// </summary>
    internal static List<CanonicalMessage> MergeCanonicalSystemMessages(IEnumerable<CanonicalMessage> messages)
    {
        var parts = new List<string>();
        var others = new List<CanonicalMessage>();
        foreach (var message in messages)
        {
            if (CanonicalHistoryRole(message) == "system")
            {
                var text = StringifyContent(CanonicalHistoryContent(message) ?? string.Empty);
                if (!string.IsNullOrEmpty(text)) parts.Add(text);
            }
            else others.Add(message);
        }
        if (parts.Count > 0) others.Insert(0, CanonicalSystemMessage(string.Join("\n\n", parts)));
        return others;
    }

    /// <summary>
    /// 指令不去重；已有首条 system 时复制整个历史，未有 system 时只前置新消息。
    /// </summary>
    internal static IList<CanonicalMessage> AppendCanonicalSystemInstruction(IList<CanonicalMessage> messages, string instruction)
    {
        if (string.IsNullOrEmpty(instruction)) return messages;
        if (messages.Count > 0 && CanonicalHistoryRole(messages[0]) == "system")
        {
            var result = messages.Select(CopyOwnedCanonicalHistoryMessage).ToList();
            var text = StringifyContent(CanonicalHistoryContent(result[0]) ?? string.Empty);
            result[0] = CopyCanonicalHistoryMessage(result[0],
                content: string.IsNullOrEmpty(text) ? instruction : $"{text}\n\n{instruction}", changeContent: true);
            return result;
        }
        return [CanonicalSystemMessage(instruction), .. messages];
    }

    private static CanonicalMessage CanonicalSystemMessage(string text) => new()
    {
        Role = "system", Content = [new() { Type = "text", Text = text }],
        WireRole = new("system"), WireContent = new(text),
        WireFields = new HashSet<string>(["role", "content"], StringComparer.Ordinal)
    };

    private static CanonicalMessage CopyOwnedCanonicalHistoryMessage(CanonicalMessage message)
    {
        var prepared = CanonicalModelMapper.PrepareFacadeRequestMessageFields([message])[0];
        var keys = new HashSet<string>(
            ["role", "content", "tool_calls", "tool_call_id", "name", "native_type",
                "reasoning_content", "anthropic_thinking_encrypted", "is_error"], StringComparer.Ordinal);
        keys.UnionWith(prepared.Metadata.Keys);
        if (message.WireFields is { } fields) keys.IntersectWith(fields);
        if (keys.Contains("tool_calls") && prepared.Calls is { } calls)
            for (var index = 0; index < calls.Count; index++)
                ApplyCanonicalRequestToolCallFields(message.ToolCalls![index], AsObject(calls[index]));

        object? CopyField(string field, object? value) => keys.Contains(field) ? DeepCopy(value) : null;
        var role = CopyField("role", message.WireRole is { } rawRole ? rawRole.Value : message.Role);
        var content = CopyField("content", message.WireContent is { } rawContent ? rawContent.Value : prepared.Content);
        var toolCalls = CopyField("tool_calls", prepared.Calls);
        var id = CopyField("tool_call_id", message.WireToolCallId is { } rawId ? rawId.Value : message.ToolCallId);
        var name = CopyField("name", message.WireName is { } rawName ? rawName.Value : message.Name);
        var nativeType = CopyField("native_type", message.NativeType);
        var reasoning = CopyField("reasoning_content",
            message.WireReasoningContent is { } rawReasoning ? rawReasoning.Value : message.ReasoningContent);
        var thinking = CopyField("anthropic_thinking_encrypted",
            message.WireThinkingEncrypted is { } rawThinking ? rawThinking.Value : message.AnthropicThinkingEncrypted);
        var error = CopyField("is_error", message.WireIsError is { } rawError ? rawError.Value : message.IsError);
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in prepared.Metadata)
            if (keys.Contains(key)) metadata[key] = DeepCopy(value);
        return new()
        {
            Role = role as string ?? "user", Content = ReadWireCanonicalContent(content),
            ToolCalls = CanonicalModelMapper.ReadRequestToolCalls(toolCalls, preserveWireValues: true),
            ToolCallId = id as string, Name = name as string, NativeType = nativeType as string,
            ReasoningContent = reasoning as string, AnthropicThinkingEncrypted = thinking as string, IsError = error as bool?,
            WireRole = new(role), WireContent = new(content), WireToolCallId = new(id), WireName = new(name),
            WireReasoningContent = new(reasoning), WireThinkingEncrypted = new(thinking), WireIsError = new(error),
            WireFields = keys, WireExtensionData = metadata.Count == 0 ? null : metadata
        };
    }
}
