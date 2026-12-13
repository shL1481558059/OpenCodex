using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public sealed class ConvertedStreamResult
{
    internal StreamResponseCapture? SharedCapture { get; set; }
    internal ConverterFragments CreateFragments()=>SharedCapture?.CreateFragments() ?? new(new StreamCaptureBudget(int.MaxValue,int.MaxValue));
    internal ConverterArguments CreateArguments()=>SharedCapture?.CreateArguments() ?? new(new StreamCaptureBudget(int.MaxValue,int.MaxValue));
    internal ConverterText CreateTextParts()=>SharedCapture?.CreateConverterText() ?? new(new StreamCaptureBudget(int.MaxValue,int.MaxValue));
    public Dictionary<string, object?>? UpstreamResponse { get; set; }

    /// <summary>
    /// 向 Responses 的转换器用此标记检查完整来源；其他孤立方向保留原未填充语义。
    /// 生产请求另由 StreamResponseCapture 的终帧证据校验，不机械统一为成功。
    /// </summary>
    internal bool UpstreamCompleted { get; set; }

    internal IReadOnlyDictionary<string, ResponsesToolCallMapping>? ToolCallMappings { get; set; }

    /// <summary>
    /// 原始 Responses API 请求中的 text.format 配置（用于 json_schema 结构化输出兼容）。
    /// 当上游 channel 不支持 Responses API 的 text.format 时，
    /// 转换器可据此将纯文本输出包装为符合 schema 的 JSON。
    /// </summary>
    public TextFormatInfo? TextFormat { get; set; }
}

/// <summary>
/// 表示 Responses API 请求中 text.format 的结构化输出约束信息。
/// </summary>
public sealed class TextFormatInfo
{
    public string Type { get; init; } = string.Empty;
    public string? SchemaName { get; init; }
    public Dictionary<string, object?>? Schema { get; init; }
}

public static partial class SseStreamConverter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 递归复制反向流工具参数的字典和列表；标量及其他对象保持原值，不扩大转换范围。
    /// </summary>
    private static object? NormalizeJsonValue(object? value)
    {
        if (value is Dictionary<string, object?> dict)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, val) in dict)
            {
                result[key] = NormalizeJsonValue(val);
            }
            return result;
        }

        if (value is List<object?> list)
        {
            return list.Select(NormalizeJsonValue).ToList();
        }

        return value;
    }

    /// <summary>
    /// 当 text.format.type == "json_schema" 且上游返回纯文本时，
    /// 尝试将纯文本包装为 schema 所需的 JSON 对象。
    /// 如果文本已经是合法 JSON 对象，则原样返回；
    /// 否则根据 schema 的第一个 required 字段构建 JSON。
    /// </summary>
    internal static string WrapTextForJsonSchema(string text, TextFormatInfo textFormat)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        // Already valid JSON object? Return as-is
        var trimmed = text.Trim();
        if (trimmed.StartsWith("{", StringComparison.Ordinal) || trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    return text;
                }
            }
            catch (JsonException)
            {
                // Not valid JSON, fall through to wrapping
            }
        }

        var wrapperKey = ExtractFirstSchemaField(textFormat);

        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            [wrapperKey] = text
        }, JsonOptions);
    }

    internal static string ExtractFirstSchemaField(TextFormatInfo textFormat)
    {
        var wrapperKey = "title";
        if (textFormat.Schema is not null
            && textFormat.Schema.TryGetValue("properties", out var propertiesObj)
            && propertiesObj is Dictionary<string, object?> properties)
        {
            if (textFormat.Schema.TryGetValue("required", out var requiredObj)
                && requiredObj is List<object?> required
                && required.Count > 0
                && required[0] is string firstName)
            {
                wrapperKey = firstName;
            }
            else if (properties.Count > 0)
            {
                wrapperKey = properties.Keys.First();
            }
        }
        else if (!string.IsNullOrEmpty(textFormat.SchemaName))
        {
            wrapperKey = textFormat.SchemaName;
        }

        return wrapperKey;
    }
}

internal sealed class ToolCallAggregate(ConvertedStreamResult? result=null)
{
    // Responses 输出状态与同一工具的参数聚合共享所有权，跳过工具时不创建。
    internal ToolStreamState? ResponsesState { get; set; }
    internal ConverterFragments? BufferedArgumentDeltas { get; set; }
    private readonly ConverterArguments _arguments=result?.SharedCapture?.CreateArguments() ?? new(new StreamCaptureBudget(int.MaxValue,int.MaxValue));
    public int ArgumentsLength=>_arguments.Length;
    public void AppendArguments(string value,CapturedTextSlice? slice=null)=>_arguments.Append(value,slice);
    public string ArgumentsSuffix(int offset)=>_arguments.Suffix(offset);
    public string? Id { get; set; }
    public string Type { get; set; } = "function";
    public string? Name { get; set; }
    public string Arguments { get=>_arguments.ToString();set=>_arguments.Set(value); }
}

internal sealed class ToolStreamState
{
    public int? OutputIndex { get; set; }
    public string? ItemId { get; set; }
    public bool ItemAdded { get; set; }
    public int StreamedArgumentsLength { get; set; }
    public ResponsesToolCallKind CallKind { get; set; } = ResponsesToolCallKind.Function;
    public string ArgumentField { get; set; } = "arguments";
    public ApplyPatchJsonDeltaDecoder? ApplyPatchDecoder { get; set; }
    public ConverterArguments? DecodedInputBuilder { get; set; }
}

/// <summary>
/// 同一来源 block 的元数据、参数缓冲和输出状态只有一个所有者；重复 start 不重置缓冲/索引。
/// </summary>
internal sealed class CanonicalStreamBlockState(Dictionary<string, object?> block)
{
    internal Dictionary<string, object?> Block { get; set; } = block;
    internal ConverterText? InputJsonParts { get; set; }
    internal ToolStreamState? ResponsesState { get; set; }
    internal int? ChatToolIndex { get; set; }
}

/// <summary>
/// Responses 来源工具的共同事实；目标索引归各转换器分配，生命周期不在此统一。
/// </summary>
internal sealed class CanonicalResponsesToolState
{
    internal int TargetIndex { get; set; }
    internal string CallId { get; set; } = string.Empty;
    internal string Name { get; set; } = string.Empty;
    internal ResponsesToolCallKind CallKind { get; set; } = ResponsesToolCallKind.Function;
    internal bool ArgumentsDeltaEmitted { get; set; }
    internal bool IsMcp { get; set; }
}
