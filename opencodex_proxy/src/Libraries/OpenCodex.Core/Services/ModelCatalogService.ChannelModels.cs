using OpenCodex.Core.Domain;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Models;
using OpenCodex.CoreBase.Results;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    /// <summary>
    /// 在当前用户渠道范围内列出映射与覆盖模型，批量附带全局和渠道定价。
    /// </summary>
    public ApiOpResult<ChannelModelInfoListResponse> ListChannelModelInfos(Guid channelId)
    {
        var channel = FindChannelInScope(channelId);
        if (channel is null)
        {
            return ApiOpResult<ChannelModelInfoListResponse>.Fail(404, "channel not found");
        }

        var providerById = ProviderMap();
        var channelModels = _channelModels.TableNoTracking
            .Where(model => model.ChannelId == channel.Id)
            .OrderByDescending(model => model.UpdatedAt)
            .AsEnumerable()
            .ToList();
        var rows = ListChannelModelMappings(channel)
            .GroupBy(item => item.RequestModel, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        var mappedOverrideIds = new HashSet<Guid>();
        foreach (var row in rows)
        {
            var overrideMatch = ResolveChannelModelMatch(
                channelModels,
                row.RequestModel,
                row.UpstreamModel);
            if (overrideMatch is not null)
            {
                mappedOverrideIds.Add(overrideMatch.Model.Id);
            }
        }

        foreach (var model in channelModels.Where(model => !mappedOverrideIds.Contains(model.Id)))
        {
            rows.Add((
                ChannelRequestModel(model),
                Normalize(model.UpstreamModel)));
        }

        // 批量取回覆盖模型与全局模型的 plan/rules，避免每个请求模型各查一次。
        var overrideModels = channelModels.DistinctBy(model => model.Id).ToList();
        var plansByChannelModel = PlansByChannelModelId(
            overrideModels.Select(model => model.Id).ToList(),
            channel.Id);
        var channelRulesByPlan = RulesByPlanIds(plansByChannelModel.Values.Select(plan => plan.Id).ToList());

        var lookupModels = rows
            .SelectMany(row => new[] { row.RequestModel, row.UpstreamModel })
            .Where(model => Normalize(model).Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var globalMatches = new Dictionary<Guid, ModelInfo>();
        var globalModels = ResolveGlobalModels(lookupModels);
        foreach (var globalModel in globalModels.Values)
        {
            if (globalModel is not null)
            {
                globalMatches.TryAdd(globalModel.Id, globalModel);
            }
        }

        var plansByGlobalModel = PlansByModelId(globalMatches.Keys.ToList());
        var globalRulesByPlan = RulesByPlanIds(plansByGlobalModel.Values.Select(plan => plan.Id).ToList());

        var items = rows
            .Select(row =>
            {
                var overrideMatch = ResolveChannelModelMatch(
                    channelModels,
                    row.RequestModel,
                    row.UpstreamModel);
                var globalModel = ResolveGlobalModelFromLookup(
                    globalModels,
                    row.RequestModel,
                    row.UpstreamModel);
                var overrideModel = overrideMatch?.Model;
                return new ChannelModelInfoListItemResponse(
                    row.RequestModel,
                    row.UpstreamModel,
                    overrideModel is not null,
                    globalModel is null ? null : ToModelResponse(
                        globalModel,
                        providerById,
                        plansByGlobalModel.TryGetValue(globalModel.Id, out var plan) ? plan : null,
                        globalRulesByPlan),
                    overrideModel is null ? null : ToChannelModelResponse(
                        overrideModel,
                        providerById,
                        plansByChannelModel.TryGetValue(overrideModel.Id, out var channelPlan) ? channelPlan : null,
                        channelRulesByPlan,
                        row.RequestModel));
            })
            .OrderBy(item => item.RequestModel, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.UpstreamModel, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return ApiOpResult<ChannelModelInfoListResponse>.Succeed(
            new ChannelModelInfoListResponse(channel.Id, channel.Name, items));
    }

    /// <summary>
    /// 按请求模型或历史上游映射创建/更新覆盖模型，再替换定价并失效缓存。
    /// </summary>
    public ApiOpResult<ChannelModelInfoResponsePayload> UpsertChannelModelInfo(
        Guid channelId,
        ChannelModelInfoUpsertRequest request)
    {
        try
        {
            ValidatePricingRequest(request.Pricing);
            var channel = FindChannelInScope(channelId);
            if (channel is null)
            {
                return ChannelModelValidationFailure("channel not found", 404);
            }

            var now = UnixTimeSeconds();
            var upstreamModel = NormalizeRequired(request.UpstreamModel, "upstream_model");
            var requestModel = ResolveChannelRequestModel(
                channel,
                request.RequestModel,
                upstreamModel);
            var provider = ResolveProvider(request.ProviderId, request.ProviderCode);
            var modelKey = NormalizeRequired(request.ModelKey, "model_key");
            var channelModels = _channelModels.Table
                .Where(model => model.ChannelId == channel.Id)
                .AsEnumerable()
                .ToList();
            var existing = channelModels.FirstOrDefault(model => string.Equals(
                    model.RequestModel,
                    requestModel,
                    StringComparison.OrdinalIgnoreCase))
                ?? channelModels.FirstOrDefault(model =>
                    IsLegacyChannelModel(model)
                    && string.Equals(
                        model.UpstreamModel,
                        upstreamModel,
                        StringComparison.OrdinalIgnoreCase));

            if (existing is null)
            {
                existing = new ChannelModelInfo
                {
                    Id = Guid.NewGuid(),
                    ChannelId = channel.Id,
                    CreatedAt = now
                };
                AssignChannelModel(existing, request, provider.Id, requestModel, upstreamModel, modelKey, now);
                _channelModels.Insert(existing);
            }
            else
            {
                AssignChannelModel(existing, request, provider.Id, requestModel, upstreamModel, modelKey, now);
                _channelModels.Update(existing);
            }

            ReplacePricing(existing, request.Pricing, ModelCatalogSources.Manual, now);
            BumpPricingVersion();

            return ApiOpResult<ChannelModelInfoResponsePayload>.Succeed(
                new ChannelModelInfoResponsePayload(
                    ToChannelModelResponseForSingle(existing, ProviderMap(), requestModel)));
        }
        catch (ArgumentException exception)
        {
            return ChannelModelValidationFailure(exception.Message);
        }
    }

    /// <summary>
    /// 删除当前用户范围内的渠道覆盖及其计划，保留渠道与模型的原失败结果。
    /// </summary>
    public ApiOpResult DeleteChannelModelInfo(Guid channelId, Guid id)
    {
        var channel = FindChannelInScope(channelId);
        if (channel is null)
        {
            return ApiOpResult.Fail(404, "channel not found");
        }

        var model = _channelModels.Table.FirstOrDefault(item => item.ChannelId == channel.Id && item.Id == id);
        if (model is null)
        {
            return ApiOpResult.Fail(404, "channel model info not found");
        }

        RemovePlansForChannelModel(model.Id);
        _channelModels.Delete(model);
        BumpPricingVersion();
        return ApiOpResult.Succeed();
    }

    /// <summary>
    /// 普通用户仅能访问自己的渠道，超级管理员可跨 owner；不可见渠道按未找到处理。
    /// </summary>
    private Channel? FindChannelInScope(Guid channelId)
    {
        if (channelId == Guid.Empty)
        {
            return null;
        }

        var currentUser = _workContext.RequireUser();
        var channel = _channels.TableNoTracking.FirstOrDefault(item => item.Id == channelId);
        if (channel is null)
        {
            return null;
        }

        return currentUser.Role == "superadmin" || channel.OwnerUserId == currentUser.UserId
            ? channel
            : null;
    }

    /// <summary>
    /// 优先读取有效数据库映射，未取得映射时沿用历史渠道 JSON 读取规则。
    /// </summary>
    private IReadOnlyList<(string RequestModel, string UpstreamModel)> ListChannelModelMappings(Channel channel)
    {
        var mappings = _mappings.TableNoTracking
            .Where(mapping => mapping.ChannelId == channel.Id && mapping.Enabled)
            .OrderBy(mapping => mapping.Position)
            .Select(mapping => new { mapping.RequestModel, mapping.UpstreamModel })
            .ToList()
            .Select(mapping =>
            {
                var requestModel = Normalize(mapping.RequestModel);
                var upstreamModel = Normalize(mapping.UpstreamModel);
                return (
                    RequestModel: requestModel,
                    UpstreamModel: upstreamModel.Length > 0 ? upstreamModel : requestModel);
            })
            .Where(mapping => mapping.RequestModel.Length > 0)
            .ToList();
        if (mappings.Count > 0)
        {
            return mappings;
        }

        foreach (var item in DeserializeList(channel.ModelsJson))
        {
            if (item is not IReadOnlyDictionary<string, object?> mapping)
            {
                continue;
            }

            var requestModel = Normalize(JsonDictionaryValue.String(mapping, "model"));
            var upstreamModel = Normalize(JsonDictionaryValue.String(mapping, "upstream_model"));
            if (requestModel.Length == 0)
            {
                continue;
            }

            mappings.Add((
                requestModel,
                upstreamModel.Length > 0 ? upstreamModel : requestModel));
        }

        return mappings;
    }

    /// <summary>
    /// 恢复请求模型并核对其上游映射，未指定请求模型时沿用原上游反查规则。
    /// </summary>
    private string ResolveChannelRequestModel(
        Channel channel,
        string? requestedRequestModel,
        string upstreamModel)
    {
        var normalizedRequestModel = Normalize(requestedRequestModel);
        var mappings = ListChannelModelMappings(channel);
        if (normalizedRequestModel.Length > 0)
        {
            var mapping = mappings.FirstOrDefault(item => string.Equals(
                item.RequestModel,
                normalizedRequestModel,
                StringComparison.OrdinalIgnoreCase));
            if (mapping.RequestModel is not null
                && mapping.UpstreamModel is not null
                && !string.Equals(
                    mapping.UpstreamModel,
                    upstreamModel,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    "request_model does not map to upstream_model",
                    nameof(requestedRequestModel));
            }

            return mapping.RequestModel is not null
                ? Normalize(mapping.RequestModel)
                : normalizedRequestModel;
        }

        var byUpstream = mappings.FirstOrDefault(item => string.Equals(
            item.UpstreamModel,
            upstreamModel,
            StringComparison.OrdinalIgnoreCase));
        return Normalize(byUpstream.RequestModel).Length > 0
            ? Normalize(byUpstream.RequestModel)
            : upstreamModel;
    }

    private static string ChannelRequestModel(ChannelModelInfo model)
    {
        var requestModel = Normalize(model.RequestModel);
        if (requestModel.Length > 0)
        {
            return requestModel;
        }

        var matchedPattern = ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern)
            .Select(Normalize)
            .FirstOrDefault(pattern => pattern.Length > 0);
        return matchedPattern ?? Normalize(model.UpstreamModel);
    }

    /// <summary>
    /// 写入覆盖模型的业务字段，实体身份和创建时间由创建入口持有。
    /// </summary>
    private static void AssignChannelModel(
        ChannelModelInfo model,
        ChannelModelInfoUpsertRequest request,
        Guid providerId,
        string requestModel,
        string upstreamModel,
        string modelKey,
        double now)
    {
        var previousCatalog = DeserializeObject(model.CatalogJson);
        var previousCapabilities = DeserializeObject(model.CapabilitiesJson);
        var normalizedContext = NormalizeContextWindow(
            SyncCatalogIdentity(request.Catalog, modelKey, request.DisplayName),
            JsonRequestValue.Object(request.Capabilities),
            previousCatalog,
            previousCapabilities);
        model.RequestModel = requestModel;
        model.UpstreamModel = upstreamModel;
        model.ProviderId = providerId;
        model.ModelKey = modelKey;
        model.DisplayName = DisplayName(request.DisplayName, modelKey);
        model.Description = Normalize(request.Description);
        var matchType = NormalizeMatchType(request.MatchType);
        var matchPatterns = NormalizeMatchPatterns(
            request.MatchPatterns,
            request.MatchPattern,
            requestModel,
            matchType);
        model.MatchType = matchType;
        model.MatchPattern = matchPatterns[0];
        model.MatchPatternsJson = SerializeMatchPatterns(matchPatterns);
        model.CatalogJson = SerializeObject(normalizedContext.Catalog);
        model.CapabilitiesJson = SerializeObject(normalizedContext.Capabilities);
        model.Enabled = request.Enabled;
        model.Source = ModelCatalogSources.Manual;
        model.UpdatedAt = now;
    }

    private ChannelModelInfoResponse ToChannelModelResponse(
        ChannelModelInfo model,
        IReadOnlyDictionary<Guid, ProviderLookup> providerById,
        ModelPricingPlan? plan,
        IReadOnlyDictionary<Guid, List<ModelPricingRule>> rulesByPlan,
        string? requestModel = null)
    {
        providerById.TryGetValue(model.ProviderId, out var provider);

        return new ChannelModelInfoResponse(
            model.Id,
            model.ChannelId,
            Normalize(requestModel).Length > 0 ? Normalize(requestModel) : ChannelRequestModel(model),
            model.UpstreamModel,
            model.ProviderId,
            provider?.Code ?? string.Empty,
            provider?.Name ?? string.Empty,
            model.ModelKey,
            model.DisplayName,
            model.Description,
            model.MatchType,
            model.MatchPattern,
            ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern),
            DeserializeObject(model.CatalogJson),
            DeserializeObject(model.CapabilitiesJson),
            model.Enabled,
            model.Source,
            plan is null ? null : ToPlanResponse(plan, rulesByPlan),
            model.CreatedAt,
            model.UpdatedAt);
    }

    private ChannelModelInfoResponse ToChannelModelResponseForSingle(
        ChannelModelInfo model,
        IReadOnlyDictionary<Guid, ProviderLookup> providerById,
        string? requestModel = null)
    {
        var plansByModel = PlansByChannelModelId([model.Id], model.ChannelId);
        var rulesByPlan = RulesByPlanIds(plansByModel.Values.Select(plan => plan.Id).ToList());
        return ToChannelModelResponse(
            model,
            providerById,
            plansByModel.TryGetValue(model.Id, out var plan) ? plan : null,
            rulesByPlan,
            requestModel);
    }

    /// <summary>按 ModelInfoId 批量取回全局模型的最新启用计划，并按 Id 建索引。</summary>
    private static ApiOpResult<ChannelModelInfoResponsePayload> ChannelModelValidationFailure(
        string message,
        int statusCode = 400)
    {
        return ApiOpResult<ChannelModelInfoResponsePayload>.Fail(statusCode, message);
    }

}
