using System.Text.Json;
using OpenCodex.Core.Domain;
using OpenCodex.CoreBase.Domain.Models;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    public bool SupportsImage(Guid? channelId, string? model)
    {
        return SupportsImage(channelId, model, model);
    }

    /// <summary>
    /// 图像能力先读取渠道显式覆盖，再读取请求或上游匹配的全局模型。
    /// </summary>
    public bool SupportsImage(Guid? channelId, string? model, string? upstreamModel)
    {
        var requestModel = Normalize(model);
        var actualUpstreamModel = Normalize(upstreamModel);
        if (requestModel.Length == 0 && actualUpstreamModel.Length == 0)
        {
            return false;
        }

        if (channelId.HasValue)
        {
            var channelMatch = ResolveChannelModelMatch(
                channelId.Value,
                requestModel,
                actualUpstreamModel);
            if (channelMatch is not null)
            {
                var channelCapabilities = DeserializeObject(channelMatch.Model.CapabilitiesJson);
                if (channelCapabilities.ContainsKey("supports_image"))
                {
                    return ReadBoolean(channelCapabilities, "supports_image") == true;
                }
            }
        }

        var globalModel = ResolveGlobalModelWithFallback(
            requestModel,
            actualUpstreamModel,
            out _,
            out _);
        return globalModel is not null && SupportsImage(globalModel.CapabilitiesJson);
    }

    /// <summary>
    /// 优先匹配请求模型，仅未匹配时尝试不同的上游模型，并记录采用的模型和原因。
    /// </summary>
    private ModelInfo? ResolveGlobalModelWithFallback(
        string requestModel,
        string upstreamModel,
        out string matchedModel,
        out bool usedUpstreamFallback)
    {
        var normalizedRequestModel = Normalize(requestModel);
        if (normalizedRequestModel.Length > 0)
        {
            var requestMatch = ResolveGlobalModel(normalizedRequestModel);
            if (requestMatch is not null)
            {
                matchedModel = normalizedRequestModel;
                usedUpstreamFallback = false;
                return requestMatch;
            }
        }

        var normalizedUpstreamModel = Normalize(upstreamModel);
        if (normalizedUpstreamModel.Length > 0
            && !string.Equals(
                normalizedUpstreamModel,
                normalizedRequestModel,
                StringComparison.OrdinalIgnoreCase))
        {
            var upstreamMatch = ResolveGlobalModel(normalizedUpstreamModel);
            if (upstreamMatch is not null)
            {
                matchedModel = normalizedUpstreamModel;
                usedUpstreamFallback = normalizedRequestModel.Length > 0;
                return upstreamMatch;
            }
        }

        matchedModel = normalizedRequestModel.Length > 0
            ? normalizedRequestModel
            : normalizedUpstreamModel;
        usedUpstreamFallback = false;
        return null;
    }

    private ChannelModelMatch? ResolveChannelModelMatch(
        Guid channelId,
        string requestModel,
        string upstreamModel)
    {
        var models = _channelModels.TableNoTracking
            .Where(model => model.ChannelId == channelId && model.Enabled)
            .AsEnumerable()
            .ToList();
        return ResolveChannelModelMatch(models, requestModel, upstreamModel);
    }

    /// <summary>
    /// 依次匹配请求模型、显式表达式和历史上游覆盖，保留各分支的排序与选择条件。
    /// </summary>
    private static ChannelModelMatch? ResolveChannelModelMatch(
        IReadOnlyList<ChannelModelInfo> models,
        string requestModel,
        string upstreamModel)
    {
        var normalizedRequestModel = Normalize(requestModel);
        var normalizedUpstreamModel = Normalize(upstreamModel);
        if (models.Count == 0)
        {
            return null;
        }

        if (normalizedRequestModel.Length > 0)
        {
            var requestMatch = models
                .Where(model => string.Equals(
                    Normalize(model.RequestModel),
                    normalizedRequestModel,
                    StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(model => model.UpdatedAt)
                .ThenBy(model => model.Id)
                .FirstOrDefault();
            if (requestMatch is not null)
            {
                return new ChannelModelMatch(
                    requestMatch,
                    normalizedRequestModel,
                    matchedByUpstream: false);
            }

            var aliasMatch = models
                .Where(HasExplicitMatchPatterns)
                .Select(model => new
                {
                    Model = model,
                    Rank = MatchRank(
                        model.MatchType,
                        ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern),
                        normalizedRequestModel)
                })
                .Where(item => item.Rank is not null)
                .OrderBy(item => item.Rank!.Priority)
                .ThenByDescending(item => item.Rank!.PatternLength)
                .ThenByDescending(item => item.Model.UpdatedAt)
                .ThenBy(item => item.Model.UpstreamModel, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (aliasMatch is not null)
            {
                return new ChannelModelMatch(
                    aliasMatch.Model,
                    aliasMatch.Rank!.Pattern,
                    matchedByUpstream: false);
            }
        }

        if (normalizedUpstreamModel.Length > 0)
        {
            var upstreamMatch = models
                .Where(model =>
                    IsLegacyChannelModel(model)
                    && string.Equals(
                        model.UpstreamModel,
                        normalizedUpstreamModel,
                        StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(model => model.UpdatedAt)
                .ThenBy(model => model.Id)
                .FirstOrDefault();
            if (upstreamMatch is not null)
            {
                var patterns = ReadMatchPatterns(
                    upstreamMatch.MatchPatternsJson,
                    upstreamMatch.MatchPattern);
                return new ChannelModelMatch(
                    upstreamMatch,
                    patterns.FirstOrDefault() ?? upstreamMatch.MatchPattern,
                    matchedByUpstream: true);
            }
        }

        return null;
    }

    /// <summary>
    /// 批量解析多个上游模型的全局复合匹配。只加载一次 enabled 全局模型与
    /// provider 排序，保留与 <see cref="ResolveGlobalModel"/> 完全相同的
    /// MatchRank 打分与排序语义，避免列表接口随模型数量线性触发全表查询。
    /// </summary>
    private IReadOnlyDictionary<string, ModelInfo?> ResolveGlobalModels(
        IReadOnlyCollection<string> modelNames)
    {
        var distinctNames = modelNames
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (distinctNames.Count == 0)
        {
            return new Dictionary<string, ModelInfo?>(StringComparer.OrdinalIgnoreCase);
        }

        // 空名统一跳过，避免对空白输入做无意义打分。
        var normalizedNames = distinctNames
            .Select(Normalize)
            .Where(name => name.Length > 0)
            .ToList();
        if (normalizedNames.Count == 0)
        {
            return new Dictionary<string, ModelInfo?>(StringComparer.OrdinalIgnoreCase);
        }

        var providerSort = _providers.TableNoTracking
            .Select(provider => new { provider.Id, provider.SortOrder })
            .ToDictionary(provider => provider.Id, provider => provider.SortOrder);
        var globalModels = _models.TableNoTracking
            .Where(model => model.Enabled && model.Scope == ModelInfoScopes.Global && model.ChannelId == null)
            .AsEnumerable()
            .Select(model => new
            {
                Model = model,
                ProviderSort = providerSort.TryGetValue(model.ProviderId, out var sort) ? sort : int.MaxValue,
                MatchPatterns = ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern)
            })
            .ToList();

        var result = new Dictionary<string, ModelInfo?>(StringComparer.OrdinalIgnoreCase);
        foreach (var modelName in distinctNames)
        {
            var normalized = Normalize(modelName);
            if (normalized.Length == 0)
            {
                result[modelName] = null;
                continue;
            }

            var model = globalModels
                .Select(item => new
                {
                    item.Model,
                    item.ProviderSort,
                    Rank = MatchRank(item.Model.MatchType, item.MatchPatterns, normalized)
                })
                .Where(item => item.Rank is not null)
                .OrderBy(item => item.Rank!.Priority)
                .ThenByDescending(item => item.Rank!.PatternLength)
                .ThenBy(item => item.ProviderSort)
                .ThenBy(item => item.Model.ModelKey, StringComparer.OrdinalIgnoreCase)
                .Select(item => item.Model)
                .FirstOrDefault();
            result[modelName] = model;
        }

        return result;
    }

    public bool SimulatesMultiAgent(string model)
    {
        return SimulatesMultiAgent(null, model, model);
    }

    /// <summary>
    /// 多代理能力先读取渠道显式设置，再沿相同模型匹配规则读取全局能力。
    /// </summary>
    public bool SimulatesMultiAgent(Guid? channelId, string model, string? upstreamModel)
    {
        var requestModel = Normalize(model);
        var actualUpstreamModel = Normalize(upstreamModel);
        if (channelId.HasValue)
        {
            var channelMatch = ResolveChannelModelMatch(channelId.Value, requestModel, actualUpstreamModel);
            if (channelMatch is not null
                && ReadBoolean(DeserializeObject(channelMatch.Model.CapabilitiesJson), "v2_agent_simulation") is { } enabled)
            {
                return enabled;
            }
        }

        var info = ResolveGlobalModelWithFallback(requestModel, actualUpstreamModel, out _, out _);
        return info is not null
            && ReadBoolean(DeserializeObject(info.CapabilitiesJson), "v2_agent_simulation") == true;
    }

    private ModelInfo? ResolveGlobalModel(string modelName)
    {
        var normalized = Normalize(modelName);
        if (normalized.Length == 0)
        {
            return null;
        }

        return ResolveGlobalModels([normalized]).TryGetValue(normalized, out var model)
            ? model
            : null;
    }

    private static string ResolveGlobalModelMatchPattern(ModelInfo model, string modelName)
    {
        var normalized = Normalize(modelName);
        if (normalized.Length == 0)
        {
            return model.MatchPattern;
        }

        var matched = ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern)
            .Select(pattern => MatchRank(model.MatchType, [pattern], normalized))
            .Where(score => score is not null)
            .OrderByDescending(score => score!.PatternLength)
            .FirstOrDefault();
        return matched?.Pattern ?? model.MatchPattern;
    }

    /// <summary>
    /// 按匹配模式打分，同模式保留最长的已匹配表达式，不改变大小写比较规则。
    /// </summary>
    private static MatchScore? MatchRank(
        string matchType,
        IReadOnlyList<string> patterns,
        string modelName)
    {
        MatchScore? best = null;
        var comparison = StringComparison.OrdinalIgnoreCase;
        foreach (var pattern in patterns)
        {
            var normalizedPattern = Normalize(pattern);
            if (normalizedPattern.Length == 0)
            {
                continue;
            }

            var matched = matchType switch
            {
                ModelMatchTypes.Exact => string.Equals(modelName, normalizedPattern, comparison),
                ModelMatchTypes.Prefix => modelName.StartsWith(normalizedPattern, comparison),
                ModelMatchTypes.Suffix => modelName.EndsWith(normalizedPattern, comparison),
                ModelMatchTypes.Contains => modelName.Contains(normalizedPattern, comparison),
                _ => false
            };
            if (!matched)
            {
                continue;
            }

            var score = new MatchScore(MatchPriority(matchType), normalizedPattern);
            if (best is null || score.PatternLength > best.PatternLength)
            {
                best = score;
            }
        }

        return best;
    }

    private static int MatchPriority(string matchType)
    {
        return matchType switch
        {
            ModelMatchTypes.Exact => 0,
            ModelMatchTypes.Prefix => 1,
            ModelMatchTypes.Suffix => 2,
            ModelMatchTypes.Contains => 3,
            _ => 100
        };
    }

    private static bool IsLegacyChannelModel(ChannelModelInfo model)
    {
        var requestModel = Normalize(model.RequestModel);
        if (requestModel.Length == 0)
        {
            return true;
        }

        return !HasExplicitMatchPatterns(model)
            && string.Equals(
                requestModel,
                Normalize(model.UpstreamModel),
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 从同一次批量查询中优先取请求模型，未取得时采用上游模型匹配。
    /// </summary>
    private static ModelInfo? ResolveGlobalModelFromLookup(
        IReadOnlyDictionary<string, ModelInfo?> models,
        string requestModel,
        string upstreamModel)
    {
        var normalizedRequestModel = Normalize(requestModel);
        if (normalizedRequestModel.Length > 0
            && models.TryGetValue(normalizedRequestModel, out var requestMatch)
            && requestMatch is not null)
        {
            return requestMatch;
        }

        var normalizedUpstreamModel = Normalize(upstreamModel);
        return normalizedUpstreamModel.Length > 0
            && models.TryGetValue(normalizedUpstreamModel, out var upstreamMatch)
            ? upstreamMatch
            : null;
    }

    private static string NormalizeMatchType(string? value)
    {
        var normalized = Normalize(value).ToLowerInvariant();
        return normalized switch
        {
            "" => ModelMatchTypes.Exact,
            ModelMatchTypes.Exact => normalized,
            ModelMatchTypes.Prefix => normalized,
            ModelMatchTypes.Suffix => normalized,
            ModelMatchTypes.Contains => normalized,
            _ => throw new ArgumentException("match_type is invalid", nameof(value))
        };
    }

    /// <summary>
    /// 归一化并去重匹配表达式，缺省时采用旧单表达式或模型标识。
    /// </summary>
    private static List<string> NormalizeMatchPatterns(
        IReadOnlyList<string>? matchPatterns,
        string? matchPattern,
        string modelKey,
        string matchType)
    {
        var source = matchPatterns is { Count: > 0 }
            ? matchPatterns
            : [matchPattern ?? string.Empty];
        var normalized = source
            .Select(Normalize)
            .Where(pattern => pattern.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalized.Count == 0)
        {
            normalized.Add(NormalizeRequired(modelKey, "model_key"));
        }

        if (normalized.Count > 1 && matchType != ModelMatchTypes.Exact)
        {
            throw new ArgumentException(
                "only exact match supports multiple match patterns",
                nameof(matchPatterns));
        }

        return normalized;
    }

    private static string SerializeMatchPatterns(IReadOnlyList<string> patterns)
    {
        return JsonSerializer.Serialize(patterns);
    }

    /// <summary>
    /// 读取历史多表达式 JSON，无法取得有效列表时沿用旧单表达式。
    /// </summary>
    private static IReadOnlyList<string> ReadMatchPatterns(
        string? matchPatternsJson,
        string primaryPattern)
    {
        if (string.IsNullOrWhiteSpace(matchPatternsJson))
        {
            return [primaryPattern];
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(matchPatternsJson);
            var normalized = parsed?
                .Select(Normalize)
                .Where(pattern => pattern.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (normalized is { Count: > 0 })
            {
                return normalized;
            }
        }
        catch (JsonException)
        {
        }

        return [primaryPattern];
    }

    private static bool HasExplicitMatchPatterns(ChannelModelInfo model)
    {
        if (string.IsNullOrWhiteSpace(model.MatchPatternsJson))
        {
            return false;
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(model.MatchPatternsJson)?
                .Any(pattern => Normalize(pattern).Length > 0) == true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool SupportsImage(string capabilitiesJson)
    {
        return DeserializeObject(capabilitiesJson).TryGetValue("supports_image", out var value)
            && value is true;
    }

    private sealed class ChannelModelMatch
    {
        public ChannelModelMatch(
            ChannelModelInfo model,
            string matchedPattern,
            bool matchedByUpstream)
        {
            Model = model;
            MatchedPattern = matchedPattern;
            MatchedByUpstream = matchedByUpstream;
        }

        public ChannelModelInfo Model { get; }

        public string MatchedPattern { get; }

        public bool MatchedByUpstream { get; }
    }

    private sealed class MatchScore
    {
        public MatchScore(int priority, string pattern)
        {
            Priority = priority;
            Pattern = pattern;
            PatternLength = pattern.Length;
        }

        public int Priority { get; }

        public string Pattern { get; }

        public int PatternLength { get; }
    }

}
