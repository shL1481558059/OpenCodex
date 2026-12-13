using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接读取类型请求及历史写入 Responses；内容和工具继续复用局部协议边界。
    /// </summary>
    internal static Dictionary<string, object?> RenderCanonicalResponsesRequest(
        CanonicalRequest request, bool preserveExtensions)
    {
        var result = Obj(("model", request.WireModel is { } model ? model.Value : request.Model));
        MergeInto(result, ProjectCanonicalRequestParameters(request));
        AdaptResponsesRequestParameters(result);

        var (instructions, input) = MessagesToResponsesInput(request.Messages);
        if (!string.IsNullOrEmpty(instructions)) result["instructions"] = instructions;
        result["input"] = input;
        var tools = WriteCanonicalResponsesTools(request.Tools);
        if (tools.Count > 0) result["tools"] = tools;
        var choice = request.WireToolChoice is { } wireChoice
            ? wireChoice.Value : ProtocolJson.ToObject(request.ToolChoice);
        if (choice is not null) result["tool_choice"] = ToolChoiceToResponses(choice);
        RenameMaxTokensForResponses(result);
        if (!preserveExtensions) FilterRequestParameters(result, Responses);
        return result;
    }

    private static void AdaptResponsesRequestParameters(Dictionary<string, object?> result)
    {
        if (HasNonNullValue(result, "reasoning_effort") && !HasNonNullValue(result, "reasoning"))
            result["reasoning"] = Obj(("effort", GetValue(result, "reasoning_effort")));
        if (TryAsObject(GetValue(result, "response_format"), out var format) && !HasNonNullValue(result, "text"))
            result["text"] = Obj(("format", ChatResponseFormatToResponsesFormat(format)));
        if (TryAsObject(GetValue(result, "output_config"), out var output)
            && TryAsObject(GetValue(output, "format"), out var outputFormat) && !HasNonNullValue(result, "text"))
            result["text"] = Obj(("format", DeepCopy(outputFormat)));

    }

    private static void RenameMaxTokensForResponses(Dictionary<string, object?> result)
    {
        if (result.ContainsKey("max_tokens") && !result.ContainsKey("max_output_tokens"))
        {
            result["max_output_tokens"] = result["max_tokens"];
            result.Remove("max_tokens");
        }
    }
}
