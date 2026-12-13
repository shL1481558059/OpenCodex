using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

/// <summary>
/// 每条 Responses 出站流独占的序号与输出索引；不持有来源协议状态或正文缓冲。
/// </summary>
internal sealed class ResponsesOutboundEmitter(int initialSequenceNumber, int initialOutputIndex)
{
    private int _nextOutputIndex = initialOutputIndex;

    internal int SequenceNumber { get; private set; } = initialSequenceNumber;
    internal int? MessageOutputIndex { get; private set; }
    internal int? ReasoningOutputIndex { get; private set; }

    internal int AllocateOutputIndex() => _nextOutputIndex++;

    /// <summary>
    /// 消息索引是启动状态的唯一事实；首次启动按既有顺序生成 item 与 content part。
    /// </summary>
    internal List<SseFrame> EnsureMessageStarted(string itemId, bool includeAnnotations)
    {
        if (MessageOutputIndex is not null) return [];
        MessageOutputIndex = AllocateOutputIndex();
        var part = new Dictionary<string, object?> { ["type"] = "output_text", ["text"] = string.Empty };
        if (includeAnnotations) part["annotations"] = new List<object?>();
        return
        [
            Emit("response.output_item.added", new Dictionary<string, object?>
            {
                ["output_index"] = MessageOutputIndex,
                ["item"] = new Dictionary<string, object?>
                {
                    ["id"] = itemId, ["type"] = "message", ["status"] = "in_progress",
                    ["role"] = "assistant", ["content"] = new List<object?>()
                }
            }),
            Emit("response.content_part.added", new Dictionary<string, object?>
            {
                ["item_id"] = itemId, ["output_index"] = MessageOutputIndex, ["content_index"] = 0,
                ["part"] = part
            })
        ];
    }

    /// <summary>
    /// 思考和正文共享输出索引序列，但分别记录启动事实，不承担来源协议判断。
    /// </summary>
    internal List<SseFrame> EnsureReasoningStarted(string itemId)
    {
        if (ReasoningOutputIndex is not null) return [];
        ReasoningOutputIndex = AllocateOutputIndex();
        return
        [
            Emit("response.output_item.added", new Dictionary<string, object?>
            {
                ["output_index"] = ReasoningOutputIndex,
                ["item"] = new Dictionary<string, object?>
                {
                    ["id"] = itemId, ["type"] = "reasoning", ["status"] = "in_progress", ["summary"] = new List<object?>()
                }
            }),
            Emit("response.reasoning_summary_part.added", new Dictionary<string, object?>
            {
                ["item_id"] = itemId, ["output_index"] = ReasoningOutputIndex, ["summary_index"] = 0,
                ["part"] = new Dictionary<string, object?> { ["type"] = "summary_text", ["text"] = string.Empty }
            })
        ];
    }

    /// <summary>
    /// 为新帧分配序号；新建 delta 图转移所有权，其他事件保持原有快照语义。
    /// </summary>
    internal SseFrame Emit(string eventName, Dictionary<string, object?> payload)
    {
        payload["type"] = eventName;
        payload["sequence_number"] = SequenceNumber++;
        return eventName is "response.output_text.delta" or "response.reasoning_summary_text.delta"
            or "response.function_call_arguments.delta" or "response.custom_tool_call_input.delta"
            ? SseFrame.FromOwnedJson(payload, eventName)
            : SseFrame.FromJson(payload, eventName);
    }
}
