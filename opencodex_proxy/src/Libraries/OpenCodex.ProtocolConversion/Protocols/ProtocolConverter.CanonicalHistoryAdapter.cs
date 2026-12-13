using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 旧局部历史边界只做类型适配，历史修复统一执行 Canonical 算法。
    /// </summary>
    internal static List<object?> NormalizeChatToolHistory(List<object?> messages) =>
        NormalizeCanonicalToolHistory(CanonicalModelMapper.ReadRequestMessages(messages, preserveWireValues: true))
            .Select(ProjectCanonicalRequestMessage).Cast<object?>().ToList();

    internal static List<object?> MergeCanonicalSystemHistoryBoundary(List<object?> messages) =>
        MergeCanonicalSystemMessages(ReadCanonicalSystemHistoryBoundary(messages))
            .Select(ProjectCanonicalRequestMessage).Cast<object?>().ToList();

    internal static List<object?> AppendCanonicalSystemHistoryBoundary(List<object?> messages, string instruction)
    {
        if (string.IsNullOrEmpty(instruction)) return messages;
        if (messages.Count == 0 || !TryAsObject(messages[0], out var first) || GetString(first, "role") != "system")
            return [ProjectCanonicalRequestMessage(CanonicalSystemMessage(instruction)), .. messages];
        var typed = AppendCanonicalSystemInstruction(ReadCanonicalSystemHistoryBoundary(messages), instruction);
        var result = new List<object?>(messages.Count);
        var index = 0;
        foreach (var item in messages)
        {
            if (TryAsObject(item, out _)) result.Add(ProjectCanonicalRequestMessage(typed[index++]));
            else result.Add(DeepCopy(item));
        }
        return result;
    }

    private static List<CanonicalMessage> ReadCanonicalSystemHistoryBoundary(List<object?> messages)
    {
        var rows = new List<object?>();
        foreach (var item in messages)
            if (TryAsObject(item, out var row)) rows.Add(row);
        return CanonicalModelMapper.ReadRequestMessages(rows, preserveWireValues: true);
    }
}
