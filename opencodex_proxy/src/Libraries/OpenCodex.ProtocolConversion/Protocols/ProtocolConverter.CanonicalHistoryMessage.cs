using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    private static string? CanonicalHistoryRole(CanonicalMessage message) =>
        (message.WireRole is { } role ? NormalizeJsonValue(role.Value) : message.Role) as string;

    private static object? CanonicalHistoryContent(CanonicalMessage message) =>
        message.WireContent is { } content ? content.Value
            : message.Content.Select(CanonicalModelMapper.WriteContentPart).Cast<object?>().ToList();

    private static object? CanonicalHistoryReasoning(CanonicalMessage message) =>
        message.WireReasoningContent is { } reasoning ? reasoning.Value : message.ReasoningContent;

    private static string? CanonicalHistoryThinking(CanonicalMessage message) =>
        (message.WireThinkingEncrypted is { } thinking ? NormalizeJsonValue(thinking.Value) : message.AnthropicThinkingEncrypted) as string;

    private static object? CanonicalHistoryCallId(CanonicalToolCall call) =>
        call.WireId is { } id ? NormalizeJsonValue(id.Value) : call.Id;

    private static string CanonicalHistoryResultId(CanonicalMessage message) =>
        Convert.ToString(message.WireToolCallId is { } id ? NormalizeJsonValue(id.Value) : message.ToolCallId) ?? string.Empty;

    /// <summary>
    /// 只复制需要变更的消息外壳；原始字段存在性随新字段更新，公开内容与扩展不原地修改。
    /// </summary>
    private static CanonicalMessage CopyCanonicalHistoryMessage(
        CanonicalMessage source, IList<CanonicalToolCall>? calls = null,
        string? reasoning = null, bool changeReasoning = false, string? thinking = null, bool changeThinking = false,
        object? content = null, bool changeContent = false)
    {
        var fields = source.WireFields?.ToHashSet(StringComparer.Ordinal);
        if (calls is not null) fields?.Add("tool_calls");
        if (changeReasoning) fields?.Add("reasoning_content");
        if (changeThinking) fields?.Add("anthropic_thinking_encrypted");
        if (changeContent) fields?.Add("content");
        return new()
        {
            Role = source.Role,
            Content = changeContent ? ReadWireCanonicalContent(content) : source.Content,
            ToolCalls = calls ?? source.ToolCalls,
            ToolCallId = source.ToolCallId, Name = source.Name, NativeType = source.NativeType, IsError = source.IsError,
            ReasoningContent = changeReasoning ? reasoning : source.ReasoningContent,
            AnthropicThinkingEncrypted = changeThinking ? thinking : source.AnthropicThinkingEncrypted,
            ExtensionData = source.ExtensionData, WireExtensionData = source.WireExtensionData,
            WireRole = source.WireRole,
            WireContent = changeContent ? new(content) : source.WireContent,
            WireToolCallId = source.WireToolCallId,
            WireName = source.WireName, WireIsError = source.WireIsError, WireFields = fields,
            WireReasoningContent = changeReasoning ? new(reasoning) : source.WireReasoningContent,
            WireThinkingEncrypted = changeThinking ? new(thinking) : source.WireThinkingEncrypted
        };
    }

    private static CanonicalMessage MergeCanonicalHistoryReasoning(
        CanonicalMessage target, CanonicalMessage source, IList<CanonicalToolCall>? calls = null)
    {
        var text = StringifyContent(CanonicalHistoryReasoning(source));
        var changeReasoning = !string.IsNullOrEmpty(text);
        var existing = StringifyContent(CanonicalHistoryReasoning(target) ?? string.Empty);
        var reasoning = string.IsNullOrEmpty(existing) ? text : existing + text;
        var sourceThinking = CanonicalHistoryThinking(source) ?? string.Empty;
        var targetThinking = CanonicalHistoryThinking(target) ?? string.Empty;
        var thinking = targetThinking;
        var changeThinking = false;
        if (!string.IsNullOrEmpty(sourceThinking))
        {
            if (string.IsNullOrEmpty(targetThinking))
            {
                thinking = sourceThinking;
                changeThinking = true;
            }
            else if (TryDecodeAnthropicThinkingBlocks(targetThinking, out var targetBlocks)
                && TryDecodeAnthropicThinkingBlocks(sourceThinking, out var sourceBlocks))
            {
                var blocks = new List<object?>(targetBlocks);
                blocks.AddRange(sourceBlocks);
                thinking = EncodeAnthropicThinkingBlocks(blocks);
                changeThinking = true;
            }
        }
        return CopyCanonicalHistoryMessage(target, calls, reasoning, changeReasoning, thinking, changeThinking);
    }

    private static CanonicalMessage CanonicalMissingToolOutput(string id) => new()
    {
        Role = "tool", ToolCallId = id,
        Content = [new() { Type = "text", Text = MissingToolOutputMessage }],
        WireRole = new("tool"), WireToolCallId = new(id), WireContent = new(MissingToolOutputMessage),
        WireFields = new HashSet<string>(["role", "tool_call_id", "content"], StringComparer.Ordinal)
    };
}
