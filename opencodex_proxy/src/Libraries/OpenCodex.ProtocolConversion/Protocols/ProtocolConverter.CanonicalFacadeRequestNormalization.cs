using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// Canonical 直接规范化为目标请求与类型声明，不生成中间 Responses 请求或 tools 数组。
    /// </summary>
    internal static (CanonicalRequest Request, ToolWireNamePlan Plan) NormalizeFacadeCanonicalRequest(
        CanonicalRequest source, ProtocolKind target, IReadOnlyDictionary<string, object?>? compat)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        MergeInto(parameters, ProjectCanonicalRequestParameters(source));
        AdaptResponsesRequestParameters(parameters);
        var nativeResults = IndexCanonicalMcpHistoryResults(source);
        var declarations = source.Tools.Select(tool =>
            CanonicalModelMapper.PrepareFacadeToolDefinition(tool, preserveWireValues: true)).ToList();
        var preparedTools = PrepareCanonicalResponsesTools(source.Tools);
        var choice = source.WireToolChoice is { } rawChoice ? rawChoice.Value : ProtocolJson.ToObject(source.ToolChoice);
        var projectedChoice = choice is null ? null : ToolChoiceToResponses(choice);
        if (choice is Dictionary<string, object?> original && projectedChoice is Dictionary<string, object?> projected
            && original.TryGetValue("namespace", out var ns))
            projected["namespace"] = ns;
        RenameMaxTokensForResponses(parameters);

        var originalNames = BuildResponsesToolWireNamePlan(declarations);
        _ = IndexFacadeRequestCalls(source);
        var tools = NormalizePreparedCanonicalTools(preparedTools, compat);
        var plan = BuildResponsesToolWireNamePlan(tools);
        var mapDeveloperToSystem = target == ProtocolKind.Messages
            || target == ProtocolKind.Chat
                && compat is not null
                && compat.TryGetValue("map_developer_to_system", out var configuredMapDeveloperToSystem)
                && configuredMapDeveloperToSystem is true;
        var history = NormalizeFacadeCanonicalHistory(
            source, nativeResults, originalNames, plan, mapDeveloperToSystem);
        var model = source.WireModel is { } rawModel ? rawModel.Value : source.Model;
        return (CanonicalModelMapper.FromRequestFields(
            model, history, tools, projectedChoice, CopyCommonRequestParams(parameters, Responses), source.SourceProtocol,
            preserveWireValues: target != ProtocolKind.Chat), plan);
    }
}
