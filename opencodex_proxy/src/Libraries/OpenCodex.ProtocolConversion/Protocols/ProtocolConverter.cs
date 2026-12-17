using System.Text.Encodings.Web;
using System.Text.Json;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    public const string Responses = "responses";
    public const string Chat = "chat";
    public const string Messages = "messages";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<string> ResponsesToolCallTypes =
    [
        "function_call",
        "custom_tool_call",
        "local_shell_call",
        "shell_call",
        "apply_patch_call"
    ];

    private static readonly HashSet<string> ResponsesToolOutputTypes =
    [
        "function_call_output",
        "custom_tool_call_output",
        "local_shell_call_output",
        "shell_call_output",
        "apply_patch_call_output",
        "tool_result",
        "tool_search_output"
    ];

    private const string NamespaceSeparator = "__";
    private const string LegacyNamespaceSeparator = ".";
    private const string MissingToolOutputMessage = "[tool output missing - no function_call_output was provided for this call_id]";
    private const string PlanModeTagInstruction = """
                                                  You are currently in Codex Plan Mode.

                                                  If you present an official plan, your entire final answer must be wrapped exactly like this:

                                                  <proposed_plan>
                                                  ...markdown plan...
                                                  </proposed_plan>

                                                  The opening and closing tags must each be on their own line. Do not translate the tags. The client will not recognize the plan without these tags.
                                                  """;

    internal static TextFormatInfo? ExtractTextFormat(Dictionary<string, object?> payload)
    {
        if (!payload.TryGetValue("text", out var textObj) || textObj is not Dictionary<string, object?> text)
        {
            return null;
        }

        if (!text.TryGetValue("format", out var formatObj) || formatObj is not Dictionary<string, object?> format)
        {
            return null;
        }

        var type = format.TryGetValue("type", out var typeVal) ? typeVal?.ToString() : null;
        if (type != "json_schema")
        {
            return null;
        }

        var name = format.TryGetValue("name", out var nameVal) ? nameVal?.ToString() : null;
        Dictionary<string, object?>? schema = null;
        if (format.TryGetValue("schema", out var schemaObj) && schemaObj is Dictionary<string, object?> schemaDict)
        {
            schema = schemaDict;
        }

        return new TextFormatInfo
        {
            Type = type,
            SchemaName = name,
            Schema = schema
        };
    }

    private static bool IsResponsesToolCallLike(Dictionary<string, object?> item)
    {
        var type = GetString(item, "type");
        if (string.IsNullOrEmpty(type) || type == "web_search_call")
        {
            return false;
        }

        if (ResponsesToolCallTypes.Contains(type))
        {
            return true;
        }

        if (!type.EndsWith("_call", StringComparison.Ordinal))
        {
            return false;
        }

        var hasCallIdentity = HasNonNullValue(item, "call_id") || HasNonNullValue(item, "id");
        var hasInvocationShape = HasNonNullValue(item, "name")
            || HasNonNullValue(item, "arguments")
            || HasNonNullValue(item, "input")
            || HasNonNullValue(item, "action");
        return hasCallIdentity && hasInvocationShape;
    }

    private static bool IsResponsesToolOutputLike(Dictionary<string, object?> item)
    {
        var type = GetString(item, "type");
        if (string.IsNullOrEmpty(type))
        {
            return false;
        }

        if (ResponsesToolOutputTypes.Contains(type))
        {
            return true;
        }

        if (!type.EndsWith("_call_output", StringComparison.Ordinal))
        {
            return false;
        }

        var hasCallIdentity = HasNonNullValue(item, "call_id")
            || HasNonNullValue(item, "tool_call_id")
            || HasNonNullValue(item, "tool_use_id");
        var hasOutput = HasNonNullValue(item, "output") || HasNonNullValue(item, "content");
        return hasCallIdentity && hasOutput;
    }

    private static string ResponsesToolCallName(Dictionary<string, object?> item)
    {
        var type = GetString(item, "type") ?? string.Empty;
        if (HasNonNullValue(item, "name"))
        {
            return GetString(item, "name") ?? string.Empty;
        }

        return type.EndsWith("_call", StringComparison.Ordinal)
            ? type[..^"_call".Length]
            : type;
    }

    private static object? ResponsesToolCallArguments(Dictionary<string, object?> item)
    {
        return GetValue(item, "arguments")
            ?? GetValue(item, "input")
            ?? GetValue(item, "action")
            ?? new Dictionary<string, object?>();
    }

   public static bool SupportsStreamingConversion(string sourceProtocol, string targetProtocol)
   {
        if (sourceProtocol == targetProtocol)
        {
            return true;
        }

        // 仅放行已实现流式转换器的跨协议方向；新增方向时在此登记。
       return (sourceProtocol, targetProtocol) switch
       {
           (Responses, Chat) => true,
           (Responses, Messages) => true,
           (Messages, Chat) => true,
           (Chat, Messages) => true,
           (Chat, Responses) => true,
           (Messages, Responses) => true,
           _ => false
       };
   }

       public static Dictionary<string, object?> ConvertRequest(
           Dictionary<string, object?> payload,
           string sourceProtocol,
           string targetProtocol,
            string upstreamModel,
            IReadOnlyDictionary<string, object?>? compat = null)
       {
           return ConvertRequestWithMetadata(payload, sourceProtocol, targetProtocol, upstreamModel, compat).Request;
       }

       public static RequestConversionResult ConvertRequestWithMetadata(
           Dictionary<string, object?> payload,
           string sourceProtocol,
           string targetProtocol,
           string upstreamModel,
           IReadOnlyDictionary<string, object?>? compat = null)
       {
           ArgumentNullException.ThrowIfNull(payload);
           return ConvertRequestGraph(AsObject(DeepCopy(payload)), sourceProtocol, targetProtocol, upstreamModel, compat);
       }

       // For the endpoint's exclusively owned attempt graph only. A shallow root keeps the
       // working payload's model intact; nested containers already belong to this attempt.
       // Public conversion APIs continue to deep-copy caller-owned graphs.
       internal static RequestConversionResult ConvertOwnedRequestWithMetadata(
           Dictionary<string, object?> payload,
           string sourceProtocol,
           string targetProtocol,
           string upstreamModel,
           IReadOnlyDictionary<string, object?>? compat = null)
       {
           ArgumentNullException.ThrowIfNull(payload);
           return ConvertRequestGraph(new Dictionary<string, object?>(payload, StringComparer.Ordinal),
               sourceProtocol, targetProtocol, upstreamModel, compat);
       }

       private static RequestConversionResult ConvertRequestGraph(
           Dictionary<string, object?> converted,
           string sourceProtocol,
           string targetProtocol,
           string upstreamModel,
           IReadOnlyDictionary<string, object?>? compat)
       {
           converted["model"] = upstreamModel;
           if (sourceProtocol == targetProtocol)
           {
               var mapDeveloperToSystem = targetProtocol == Chat
                   && (compat is not null
                       && compat.TryGetValue("map_developer_to_system", out var configuredMapDeveloperToSystem)
                       && configuredMapDeveloperToSystem is true
                       || IsTruthy(GetValue(converted, "_ocxp_map_developer_to_system")));
               converted.Remove("_ocxp_map_developer_to_system");
               if (sourceProtocol != Responses)
               {
                   SanitizeRequestToolSchemas(converted, targetProtocol);
                   SanitizeRequestToolChoiceConsistency(converted);
               }
               if (mapDeveloperToSystem)
               {
                   foreach (var item in ListValue(converted, "messages"))
                   {
                       if (TryAsObject(item, out var message) && GetString(message, "role") == "developer")
                           message["role"] = "system";
                   }
               }
               return new RequestConversionResult(converted, null);
           }

            ValidateRequestSemanticCompatibility(converted, sourceProtocol, targetProtocol);
            var canonicalTools = sourceProtocol == Responses && targetProtocol is Chat or Messages
                ? ReadCanonicalResponsesRequestTools(converted, compat)
                : null;
            var toolWireNamePlan = canonicalTools is null ? null
                : BuildResponsesToolWireNamePlan(canonicalTools);
            Dictionary<string, object?> result;
            if (targetProtocol is Chat or Responses or Messages)
            {
                var request = ReadCanonicalRequest(
                    converted, sourceProtocol, targetProtocol, compat, toolWireNamePlan, canonicalTools);
                result = targetProtocol switch
                {
                    Chat => RenderCanonicalChatRequest(request, toolWireNamePlan, preserveExtensions: false),
                    Responses => RenderCanonicalResponsesRequest(request, preserveExtensions: false),
                    _ => RenderCanonicalMessagesRequest(request, toolWireNamePlan, preserveExtensions: false)
                };
            }
            else
            {
                // 仍先读取来源再报告目标错误，不为错误路径维护第二套请求图。
                _ = ReadCanonicalRequest(
                    converted, sourceProtocol, targetProtocol, compat, toolWireNamePlan, canonicalTools);
                throw new BadRequestException($"unsupported target protocol: {targetProtocol}");
            }
            SanitizeRequestToolChoiceConsistency(result);
            return new RequestConversionResult(result, toolWireNamePlan?.Mappings);
       }

    /// <summary>将上游响应写为客户入口协议，公开路径隔离调用方输入并恢复客户模型。</summary>
    /// <param name="payload">调用方持有的上游响应，通用入口深复制后转换。</param>
    /// <param name="sourceProtocol">客户原请求协议，也是响应出站协议；公开名称沿请求方向保留。</param>
    /// <param name="targetProtocol">上游协议，也是响应读取协议；不得按响应流向交换实参。</param>
    /// <param name="originalModel">客户原请求模型名；恢复语义沿原转换核心。</param>
    /// <param name="textFormat">客户原结构化输出约束。</param>
    /// <param name="toolCallMappings">客户请求中的原工具身份映射。</param>
    public static Dictionary<string, object?> ConvertResponse(
        Dictionary<string, object?> payload,
        string sourceProtocol,
        string targetProtocol,
        string? originalModel,
        TextFormatInfo? textFormat = null,
        IReadOnlyDictionary<string, ResponsesToolCallMapping>? toolCallMappings = null)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return ConvertResponseCore(AsObject(DeepCopy(payload)), sourceProtocol, targetProtocol,
            originalModel, textFormat, toolCallMappings);
    }

    /// <summary>仅借用本次尝试独占响应，浅根保护输入模型；公开入口继续深复制隔离。</summary>
    internal static Dictionary<string, object?> ConvertOwnedResponse(
        Dictionary<string, object?> payload,
        string sourceProtocol,
        string targetProtocol,
        string? originalModel,
        TextFormatInfo? textFormat = null,
        IReadOnlyDictionary<string, ResponsesToolCallMapping>? toolCallMappings = null)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return ConvertResponseCore(new Dictionary<string, object?>(payload, StringComparer.Ordinal),
            sourceProtocol, targetProtocol, originalModel, textFormat, toolCallMappings);
    }

    private static Dictionary<string, object?> ConvertResponseCore(
        Dictionary<string, object?> converted,
        string sourceProtocol,
        string targetProtocol,
        string? originalModel,
        TextFormatInfo? textFormat,
        IReadOnlyDictionary<string, ResponsesToolCallMapping>? toolCallMappings)
    {

        if (sourceProtocol == targetProtocol)
        {
            if (!string.IsNullOrEmpty(originalModel))
            {
                converted["model"] = originalModel;
            }

            return converted;
        }

        var result = targetProtocol switch
        {
            Chat => FromCanonicalResponse(
                ReadCanonicalChatResponse(converted, originalModel, toolCallMappings), sourceProtocol),
            Messages => FromCanonicalResponse(
                ReadCanonicalMessagesResponse(converted, originalModel, toolCallMappings), sourceProtocol),
            Responses => FromCanonicalResponse(
                ReadCanonicalResponsesResponse(converted, originalModel), sourceProtocol),
            _ => throw new BadRequestException($"unsupported upstream protocol: {targetProtocol}")
        };

        if (textFormat is { Type: "json_schema" } && sourceProtocol == Responses)
        {
            result = ApplyJsonSchemaTextFormat(result, textFormat);
        }

        return result;
    }

    internal static Dictionary<string, object?> ApplyJsonSchemaTextFormat(
        Dictionary<string, object?> responsePayload,
        TextFormatInfo textFormat)
    {
        if (!responsePayload.TryGetValue("output", out var outputObj) || outputObj is not List<object?> output)
        {
            return responsePayload;
        }

        for (var i = 0; i < output.Count; i++)
        {
            if (output[i] is not Dictionary<string, object?> item || GetString(item, "type") != "message")
            {
                continue;
            }

            if (!item.TryGetValue("content", out var contentObj) || contentObj is not List<object?> content)
            {
                continue;
            }

            for (var j = 0; j < content.Count; j++)
            {
                if (content[j] is not Dictionary<string, object?> part || GetString(part, "type") != "output_text")
                {
                    continue;
                }

                var text = GetString(part, "text");
                if (text is null || text.Length == 0)
                {
                    continue;
                }

                var wrapped = SseStreamConverter.WrapTextForJsonSchema(text, textFormat);
                if (!ReferenceEquals(wrapped, text))
                {
                    content[j] = new Dictionary<string, object?>(part, StringComparer.Ordinal)
                    {
                        ["text"] = wrapped
                    };
                }
            }
        }

        return responsePayload;
    }
}
