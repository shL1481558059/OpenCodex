using System.Text.Json;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class SseStreamConverter
{
    public static async IAsyncEnumerable<SseEvent> ParseEvents(
        IAsyncEnumerable<string> lines,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in SseFrameReader.ReadLines(lines, cancellationToken))
            if (frame.Event is { } decoded) yield return decoded;
    }

    public static bool CountsForTtft(string line)
    {
        return line.Contains("response.output_text.delta", StringComparison.Ordinal)
            || line.Contains("response.reasoning_summary_text.delta", StringComparison.Ordinal)
            || line.Contains("response.function_call_arguments.delta", StringComparison.Ordinal)
            || line.Contains("response.custom_tool_call_input.delta", StringComparison.Ordinal)
            || line.Contains("response.output_item.done", StringComparison.Ordinal);
    }

    // ASCII marker matching over frozen generated values has exactly the old substring
    // behavior (including markers inside content/keys), without encoding a long event.
    // Raw wire, comments and malformed input retain the original byte/text semantics.
    internal static Func<string,bool> FrameCountsForTtft { get; }=SseFramePredicate.Create(CountsForTtft,
        static frame=>frame.IsGenerated
            ?CountsForTtft(frame.Event!.EventName)||ContainsTtftMarker(frame.Event.Data)
            :CountsForTtft(frame.WireText));
    private static bool ContainsTtftMarker(object? value)
    {
        if (value is string text) return CountsForTtft(text);
        if (value is Dictionary<string, object?> dictionary)
        {
            foreach (var pair in dictionary)
                if (CountsForTtft(pair.Key) || ContainsTtftMarker(pair.Value)) return true;
        }
        else if (value is IReadOnlyDictionary<string, object?> map)
        {
            foreach (var pair in map)
                if (CountsForTtft(pair.Key) || ContainsTtftMarker(pair.Value)) return true;
        }
        else if (value is IReadOnlyList<object?> items)
        {
            for (var index = 0; index < items.Count; index++)
                if (ContainsTtftMarker(items[index])) return true;
        }
        return false;
    }

    private static Dictionary<string, object?> ChatUsageToResponsesUsage(
        IReadOnlyDictionary<string, object?> usage)
    {
        var counts = ReadCanonicalStreamTokenCounts(usage, ProtocolKind.Chat);
        var inputTokens = counts.InputTokens;
        var outputTokens = counts.OutputTokens;
        IReadOnlyDictionary<string, object?>? inputDetails = null;
        IReadOnlyDictionary<string, object?>? outputDetails = null;
        var cachedTokens = 0;

        if (TryAsObject(GetValue(usage, "prompt_tokens_details"), out var promptDetails)
            && promptDetails.Count > 0)
        {
            cachedTokens = ToInt(GetValue(promptDetails, "cached_tokens"));
            inputDetails = new Dictionary<string, object?>
            {
                ["cached_tokens"] = cachedTokens
            };
        }
        else if (TryAsObject(GetValue(usage, "input_tokens_details"), out var fallbackDetails)
                 && fallbackDetails.Count > 0)
        {
            inputDetails = fallbackDetails;
            cachedTokens = ToInt(GetValue(fallbackDetails, "cached_tokens"));
        }

        if (TryAsObject(GetValue(usage, "completion_tokens_details"), out var completionDetails)
            && completionDetails.Count > 0)
        {
            var details = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (GetValue(completionDetails, "reasoning_tokens") is not null)
            {
                details["reasoning_tokens"] = ToInt(GetValue(completionDetails, "reasoning_tokens"));
            }

            if (details.Count > 0)
            {
                outputDetails = details;
            }
        }

        return WriteCanonicalStreamUsageToResponses(new CanonicalUsage
        {
            InputTokens = inputTokens, OutputTokens = outputTokens, TotalTokens = inputTokens + outputTokens,
            CachedTokens = cachedTokens
        }, inputDetails, outputDetails);
    }

    private static Dictionary<string, object?> MessagesUsageToResponsesUsage(
        IReadOnlyDictionary<string, object?> usage)
    {
        var counts = ReadCanonicalStreamTokenCounts(usage, ProtocolKind.Messages);
        var inputTokens = counts.InputTokens;
        var outputTokens = counts.OutputTokens;
        var cacheCreation = ToInt(GetValue(usage, "cache_creation_input_tokens"));
        var cacheRead = ToInt(GetValue(usage, "cache_read_input_tokens"));
        var cachedTokens = cacheCreation + cacheRead;
        var totalInput = inputTokens + cachedTokens;
        return WriteCanonicalStreamUsageToResponses(new CanonicalUsage
        {
            InputTokens = totalInput, OutputTokens = outputTokens, TotalTokens = totalInput + outputTokens,
            CachedTokens = cachedTokens
        }, new Dictionary<string, object?> { ["cached_tokens"] = cachedTokens }, null);
    }

    /// <summary>
    /// 计数共用 Canonical 写入；SSE 明细保留零/负值、原始扩展与引用，不套用非流式省略规则。
    /// </summary>
    private static Dictionary<string, object?> WriteCanonicalStreamUsageToResponses(
        CanonicalUsage usage, IReadOnlyDictionary<string, object?>? inputDetails,
        IReadOnlyDictionary<string, object?>? outputDetails)
    {
        var result = ProtocolConverter.CanonicalUsageToResponses(usage);
        if (inputDetails is not null) result["input_tokens_details"] = inputDetails;
        if (outputDetails is not null) result["output_tokens_details"] = outputDetails;
        return result;
    }

    /// <summary>
    /// 来源计数按旧字段和数字规则读取；缓存与明细由对应协议边界单独保留。
    /// </summary>
    private static CanonicalUsage ReadCanonicalStreamTokenCounts(
        IReadOnlyDictionary<string, object?> usage, ProtocolKind source)
    {
        var inputTokens = ToInt(GetValue(usage, source == ProtocolKind.Chat ? "prompt_tokens" : "input_tokens"));
        var outputTokens = ToInt(GetValue(usage, source == ProtocolKind.Chat ? "completion_tokens" : "output_tokens"));
        return new() { InputTokens = inputTokens, OutputTokens = outputTokens, TotalTokens = inputTokens + outputTokens };
    }

    private static Dictionary<string, object?> ParseJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? (Dictionary<string, object?>)FromJsonElement(document.RootElement)!
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static object? FromJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().ToDictionary(
                property => property.Name,
                property => FromJsonElement(property.Value),
                StringComparer.Ordinal),
            JsonValueKind.Array => element.EnumerateArray().Select(FromJsonElement).ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var longValue)
                ? longValue is >= int.MinValue and <= int.MaxValue ? (int)longValue : longValue
                : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static bool TryAsObject(object? value, out Dictionary<string, object?> dictionary)
    {
        if (value is Dictionary<string, object?> typed)
        {
            dictionary = typed;
            return true;
        }

        if (value is IReadOnlyDictionary<string, object?> readOnly)
        {
            dictionary = readOnly.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            return true;
        }

        dictionary = [];
        return false;
    }

    private static bool TryAsList(object? value, out List<object?> list)
    {
        if (value is List<object?> typed)
        {
            list = typed;
            return true;
        }

        if (value is IReadOnlyList<object?> readOnly)
        {
            list = readOnly.ToList();
            return true;
        }

        list = [];
        return false;
    }

    private static object? GetValue(IReadOnlyDictionary<string, object?> dictionary, string key)
    {
        return dictionary.TryGetValue(key, out var value) ? value : null;
    }

    private static string StringValue(IReadOnlyDictionary<string, object?> dictionary, string key, string? fallback)
    {
        var value = GetValue(dictionary, key);
        return value is null ? fallback ?? string.Empty : value.ToString() ?? fallback ?? string.Empty;
    }

    private static int ToInt(object? value)
    {
        return value switch
        {
            int intValue => intValue,
            long longValue when longValue is >= int.MinValue and <= int.MaxValue => (int)longValue,
            double doubleValue => (int)doubleValue,
            string stringValue when int.TryParse(stringValue, out var parsed) => parsed,
            _ => 0
        };
    }
}
