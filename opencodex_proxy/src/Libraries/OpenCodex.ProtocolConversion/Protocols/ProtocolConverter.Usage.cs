using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 将过渡期图调用点接入强类型 Responses usage 写入，不维护第二套字段规则。
    /// </summary>
    private static Dictionary<string, object?> CanonicalUsageToResponses(Dictionary<string, object?> usage) =>
        CanonicalUsageToResponses(ReadCanonicalUsage(usage));

    /// <summary>
    /// 按 Responses 协议写入强类型 usage，仅在缓存 token 为正时生成明细。
    /// </summary>
    internal static Dictionary<string, object?> CanonicalUsageToResponses(CanonicalUsage usage)
    {
        var result = Obj(
            ("input_tokens", usage.InputTokens),
            ("output_tokens", usage.OutputTokens),
            ("total_tokens", usage.TotalTokens == 0 ? usage.InputTokens + usage.OutputTokens : usage.TotalTokens));

        if (usage.CachedTokens > 0)
        {
            result["input_tokens_details"] = Obj(("cached_tokens", usage.CachedTokens));
        }

        return result;
    }

    /// <summary>
    /// 将过渡期图调用点接入强类型 Chat usage 写入，不改变原有数字解析。
    /// </summary>
    private static Dictionary<string, object?> CanonicalUsageToChat(Dictionary<string, object?> usage) =>
        CanonicalUsageToChat(ReadCanonicalUsage(usage));

    /// <summary>
    /// 按 Chat 协议写入强类型 usage，保留总 token 为零时的原有回退。
    /// </summary>
    internal static Dictionary<string, object?> CanonicalUsageToChat(CanonicalUsage usage)
    {
        var result = Obj(
            ("prompt_tokens", usage.InputTokens),
            ("completion_tokens", usage.OutputTokens),
            ("total_tokens", usage.TotalTokens == 0 ? usage.InputTokens + usage.OutputTokens : usage.TotalTokens));

        if (usage.CachedTokens > 0)
        {
            result["prompt_tokens_details"] = Obj(("cached_tokens", usage.CachedTokens));
        }

        return result;
    }

    /// <summary>
    /// 将过渡期图调用点接入强类型 Messages usage 写入，不额外生成总 token 字段。
    /// </summary>
    private static Dictionary<string, object?> CanonicalUsageToMessages(Dictionary<string, object?> usage) =>
        CanonicalUsageToMessages(ReadCanonicalUsage(usage));

    /// <summary>
    /// 按 Messages 协议写入强类型 usage，维持聚合缓存数写入 read 字段的现有契约。
    /// </summary>
    internal static Dictionary<string, object?> CanonicalUsageToMessages(CanonicalUsage usage)
    {
        var result = Obj(
            ("input_tokens", usage.InputTokens),
            ("output_tokens", usage.OutputTokens));

        if (usage.CachedTokens > 0)
        {
            result["cache_read_input_tokens"] = usage.CachedTokens;
        }

        return result;
    }

    /// <summary>
    /// 只读取旧图出站实际使用的四个计数，不复制无关扩展或改变容错规则。
    /// </summary>
    private static CanonicalUsage ReadCanonicalUsage(Dictionary<string, object?> usage) => new()
    {
        InputTokens = ToInt(GetValue(usage, "input_tokens")),
        OutputTokens = ToInt(GetValue(usage, "output_tokens")),
        TotalTokens = ToInt(GetValue(usage, "total_tokens")),
        CachedTokens = ToInt(GetValue(usage, "cached_tokens"))
    };

    private static int NestedCachedTokens(Dictionary<string, object?> usage, params string[] detailKeys)
    {
        foreach (var key in detailKeys)
        {
            if (TryAsObject(GetValue(usage, key), out var details))
            {
                return ToInt(GetValue(details, "cached_tokens"));
            }
        }

        return 0;
    }
}
