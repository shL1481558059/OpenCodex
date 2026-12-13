using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// Canonical 历史依次折叠思考、合并调用/正文、移除孤儿结果、补齐缺失输出，顺序保持旧约定。
    /// </summary>
    internal static List<CanonicalMessage> NormalizeCanonicalToolHistory(IEnumerable<CanonicalMessage> messages)
    {
        var normalized = FoldCanonicalReasoning(messages);
        normalized = MergeCanonicalAssistantCalls(normalized);
        normalized = MergeCanonicalTextAndCalls(normalized);
        RemoveCanonicalOrphanResults(normalized);
        EnsureCanonicalToolOutputs(normalized);
        return normalized;
    }

    private static List<CanonicalMessage> FoldCanonicalReasoning(IEnumerable<CanonicalMessage> messages)
    {
        var folded = new List<CanonicalMessage>();
        CanonicalMessage? pending = null;
        foreach (var message in messages)
        {
            if (CanonicalHistoryRole(message) == "assistant" && IsTruthy(CanonicalHistoryReasoning(message))
                && IsEmptyChatContent(CanonicalHistoryContent(message)) && message.ToolCalls?.Count is not > 0)
            {
                if (folded.Count > 0 && CanonicalHistoryRole(folded[^1]) == "assistant")
                    folded[^1] = MergeCanonicalHistoryReasoning(folded[^1], message);
                else
                    pending = pending is null ? message : MergeCanonicalHistoryReasoning(pending, message);
                continue;
            }
            var next = message;
            if (CanonicalHistoryRole(message) == "assistant" && pending is not null)
                next = MergeCanonicalHistoryReasoning(message, pending);
            pending = null;
            folded.Add(next);
        }
        return folded;
    }

    private static List<CanonicalMessage> MergeCanonicalAssistantCalls(IEnumerable<CanonicalMessage> messages)
    {
        var merged = new List<CanonicalMessage>();
        CanonicalMessage? pending = null;
        foreach (var message in messages)
        {
            if (IsCanonicalAssistantCallOnly(message))
            {
                if (pending is null) pending = message;
                else
                {
                    var calls = new List<CanonicalToolCall>(pending.ToolCalls!);
                    calls.AddRange(message.ToolCalls!);
                    pending = CopyCanonicalHistoryMessage(pending, calls);
                }
                continue;
            }
            if (pending is not null) merged.Add(pending);
            pending = null;
            merged.Add(message);
        }
        if (pending is not null) merged.Add(pending);
        return merged;
    }

    private static List<CanonicalMessage> MergeCanonicalTextAndCalls(IEnumerable<CanonicalMessage> messages)
    {
        var merged = new List<CanonicalMessage>();
        foreach (var message in messages)
        {
            if (IsCanonicalAssistantCallOnly(message) && merged.Count > 0
                && CanonicalHistoryRole(merged[^1]) == "assistant"
                && !IsEmptyChatContent(CanonicalHistoryContent(merged[^1])) && merged[^1].ToolCalls?.Count is not > 0)
                merged[^1] = MergeCanonicalHistoryReasoning(merged[^1], message, new List<CanonicalToolCall>(message.ToolCalls!));
            else merged.Add(message);
        }
        return merged;
    }

    private static void RemoveCanonicalOrphanResults(List<CanonicalMessage> messages)
    {
        HashSet<string>? validIds = null;
        var index = 0;
        while (index < messages.Count)
        {
            var message = messages[index];
            var role = CanonicalHistoryRole(message);
            if (role == "assistant")
            {
                validIds = message.ToolCalls?.Count is > 0
                    ? message.ToolCalls.Where(call => CanonicalHistoryCallId(call) is not null)
                        .Select(call => Convert.ToString(CanonicalHistoryCallId(call)) ?? string.Empty)
                        .Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal)
                    : null;
            }
            else if (role == "tool")
            {
                if (validIds is null || !validIds.Contains(CanonicalHistoryResultId(message)))
                {
                    messages.RemoveAt(index);
                    continue;
                }
            }
            else validIds = null;
            index++;
        }
    }

    private static void EnsureCanonicalToolOutputs(List<CanonicalMessage> messages)
    {
        var index = 0;
        while (index < messages.Count)
        {
            var message = messages[index];
            if (CanonicalHistoryRole(message) != "assistant" || message.ToolCalls?.Count is not > 0)
            {
                index++;
                continue;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var insertAt = index + 1;
            while (insertAt < messages.Count && CanonicalHistoryRole(messages[insertAt]) == "tool")
            {
                var id = CanonicalHistoryResultId(messages[insertAt]);
                if (!string.IsNullOrEmpty(id)) seen.Add(id);
                insertAt++;
            }
            var missing = message.ToolCalls.Where(call => CanonicalHistoryCallId(call) is not null)
                .Select(call => Convert.ToString(CanonicalHistoryCallId(call)) ?? string.Empty)
                .Where(id => !string.IsNullOrEmpty(id) && !seen.Contains(id)).ToList();
            if (missing.Count > 0)
            {
                messages.InsertRange(insertAt, missing.Select(CanonicalMissingToolOutput));
                index = insertAt + missing.Count;
            }
            else index++;
        }
    }

    private static bool IsCanonicalAssistantCallOnly(CanonicalMessage message) =>
        CanonicalHistoryRole(message) == "assistant" && IsEmptyChatContent(CanonicalHistoryContent(message))
        && message.ToolCalls?.Count is > 0;
}
