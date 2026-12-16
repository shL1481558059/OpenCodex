using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenCodex.Core.Domain;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Models;
using OpenCodex.CoreBase.Results;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    /// <summary>
    /// 查询全局模型并附带定价，保留供应商、启用状态和匹配表达式的既有过滤语义。
    /// </summary>
    public ApiOpResult<ModelInfoListResponse> ListModels(
        string? query,
        string? providerCode,
        bool? enabled)
    {
        var providerById = ProviderMap();
        var normalizedProvider = Normalize(providerCode).ToLowerInvariant();
        var providerIds = normalizedProvider.Length == 0
            ? null
            : providerById.Values
                .Where(provider => string.Equals(provider.Code, normalizedProvider, StringComparison.OrdinalIgnoreCase))
                .Select(provider => provider.Id)
                .ToHashSet();

        var normalizedQuery = Normalize(query).ToLowerInvariant();

        var modelQuery = _models.TableNoTracking
            .Where(model => model.Scope == ModelInfoScopes.Global && model.ChannelId == null);
        if (providerIds is not null)
        {
            modelQuery = modelQuery.Where(model => providerIds.Contains(model.ProviderId));
        }

        if (enabled.HasValue)
        {
            modelQuery = modelQuery.Where(model => model.Enabled == enabled.Value);
        }

        var models = modelQuery
            .OrderBy(model => model.ModelKey)
            .ToList();

        if (normalizedQuery.Length > 0)
        {
            models = models
                .Where(model =>
                    model.ModelKey.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                    || model.DisplayName.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                    || model.MatchPattern.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                    || ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern)
                        .Any(pattern => pattern.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
                    || ProviderText(providerById, model.ProviderId).Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var plansByModel = PlansByModelId(models.Select(model => model.Id).ToList());
        var rulesByPlan = RulesByPlanIds(plansByModel.Values.Select(plan => plan.Id).ToList());
        return ApiOpResult<ModelInfoListResponse>.Succeed(new ModelInfoListResponse(
            models
                .Select(model => ToModelResponse(
                    model,
                    providerById,
                    plansByModel.TryGetValue(model.Id, out var plan) ? plan : null,
                    rulesByPlan))
                .ToList()));
    }

    /// <summary>
    /// 按模型标识去重生成选择项，保留既有查询范围和排序。
    /// </summary>
    public ApiOpResult<IReadOnlyList<SelectOption<string>>> ListModelSelectOptions(string? query)
    {
        var queryText = (query ?? string.Empty).Trim();
        var modelQuery = _models.TableNoTracking
            .Where(model => model.Scope == ModelInfoScopes.Global);

        var options = modelQuery
            .OrderBy(model => model.ModelKey)
            .ThenBy(model => model.DisplayName)
            .Select(model => new { model.ModelKey, model.DisplayName })
            .AsEnumerable()
            .Where(model => queryText.Length == 0
                || model.ModelKey.Contains(queryText, StringComparison.OrdinalIgnoreCase)
                || model.DisplayName.Contains(queryText, StringComparison.OrdinalIgnoreCase))
            .GroupBy(item => item.ModelKey, StringComparer.Ordinal)
            .Select(group => new SelectOption<string>(
                group.Key,
                string.IsNullOrWhiteSpace(group.First().DisplayName) ? group.Key : group.First().DisplayName))
            .ToList();
        return ApiOpResult<IReadOnlyList<SelectOption<string>>>.Succeed(options);
    }

    /// <summary>
    /// 按 ID 读取模型及定价，无效 ID 或未找到模型采用原失败结果，不增加作用域过滤。
    /// </summary>
    public ApiOpResult<ModelInfoResponsePayload> ReadModelInfoById(Guid id)
    {
        if (id == Guid.Empty)
        {
            return ApiOpResult<ModelInfoResponsePayload>.Fail(400, "model id is required");
        }

        var providerById = ProviderMap();
        var model = _models.TableNoTracking.FirstOrDefault(m => m.Id == id);
        if (model is null)
        {
            return ApiOpResult<ModelInfoResponsePayload>.Fail(404, "model not found");
        }

        var plansByModel = PlansByModelId([model.Id]);
        var rulesByPlan = RulesByPlanIds(plansByModel.Values.Select(plan => plan.Id).ToList());
        return ApiOpResult<ModelInfoResponsePayload>.Succeed(
            new ModelInfoResponsePayload(ToModelResponse(
                model,
                providerById,
                plansByModel.TryGetValue(model.Id, out var plan) ? plan : null,
                rulesByPlan)));
    }

    /// <summary>
    /// 校验并创建全局模型及定价，写入后沿用既有缓存版本更新。
    /// </summary>
    public ApiOpResult<ModelInfoResponsePayload> CreateModel(ModelInfoCreateRequest request)
    {
        try
        {
            ValidatePricingRequest(request.Pricing);
            var now = UnixTimeSeconds();
            var provider = ResolveProvider(request.ProviderId, request.ProviderCode);
            var modelKey = NormalizeRequired(request.ModelKey, "model_key");
            var scope = ModelInfoScopes.Global;
            Guid? channelId = null;

            if (ModelExists(scope, channelId, modelKey, null))
            {
                return ModelValidationFailure("model_key already exists");
            }

            var matchType = NormalizeMatchType(request.MatchType);
            var matchPatterns = NormalizeMatchPatterns(
                request.MatchPatterns,
                request.MatchPattern,
                modelKey,
                matchType);
            var normalizedContext = NormalizeContextWindow(
                SyncCatalogIdentity(request.Catalog, modelKey, request.DisplayName),
                JsonRequestValue.Object(request.Capabilities));
            var model = new ModelInfo
            {
                Scope = scope,
                ProviderId = provider.Id,
                ChannelId = channelId,
                ModelKey = modelKey,
                DisplayName = DisplayName(request.DisplayName, modelKey),
                Description = Normalize(request.Description),
                MatchType = matchType,
                MatchPattern = matchPatterns[0],
                MatchPatternsJson = SerializeMatchPatterns(matchPatterns),
                CatalogJson = SerializeObject(normalizedContext.Catalog),
                CapabilitiesJson = SerializeObject(normalizedContext.Capabilities),
                Enabled = request.Enabled,
                Source = ModelCatalogSources.Manual,
                CreatedAt = now,
                UpdatedAt = now
            };

            _models.Insert(model);
            ReplacePricing(model, request.Pricing, ModelCatalogSources.Manual, now);
            BumpPricingVersion();

            return ApiOpResult<ModelInfoResponsePayload>.Succeed(
                new ModelInfoResponsePayload(ToModelResponseForSingle(model, ProviderMap())));
        }
        catch (ArgumentException exception)
        {
            return ModelValidationFailure(exception.Message);
        }
    }

    /// <summary>
    /// 更新全局模型的匹配、目录与定价字段，保留唯一性和失败返回。
    /// </summary>
    public ApiOpResult<ModelInfoResponsePayload> UpdateModel(Guid id, ModelInfoUpdateRequest request)
    {
        try
        {
            ValidatePricingRequest(request.Pricing);
            var model = _models.Table.FirstOrDefault(item => item.Id == id);
            if (model is null)
            {
                return ApiOpResult<ModelInfoResponsePayload>.Fail(404, "model not found");
            }

            var oldChannelId = model.ChannelId;
            var provider = ResolveProvider(request.ProviderId, request.ProviderCode);
            var modelKey = NormalizeRequired(request.ModelKey, "model_key");
            var scope = ModelInfoScopes.Global;
            Guid? channelId = null;

            if (ModelExists(scope, channelId, modelKey, id))
            {
                return ModelValidationFailure("model_key already exists");
            }

            var now = UnixTimeSeconds();
            var matchType = NormalizeMatchType(request.MatchType);
            var matchPatterns = NormalizeMatchPatterns(
                request.MatchPatterns,
                request.MatchPattern,
                modelKey,
                matchType);
            var previousCatalog = DeserializeObject(model.CatalogJson);
            var previousCapabilities = DeserializeObject(model.CapabilitiesJson);
            var normalizedContext = NormalizeContextWindow(
                SyncCatalogIdentity(request.Catalog, modelKey, request.DisplayName),
                JsonRequestValue.Object(request.Capabilities),
                previousCatalog,
                previousCapabilities);
            model.Scope = scope;
            model.ProviderId = provider.Id;
            model.ChannelId = channelId;
            model.ModelKey = modelKey;
            model.DisplayName = DisplayName(request.DisplayName, modelKey);
            model.Description = Normalize(request.Description);
            model.MatchType = matchType;
            model.MatchPattern = matchPatterns[0];
            model.MatchPatternsJson = SerializeMatchPatterns(matchPatterns);
            model.CatalogJson = SerializeObject(normalizedContext.Catalog);
            model.CapabilitiesJson = SerializeObject(normalizedContext.Capabilities);
            model.Enabled = request.Enabled;
            model.Source = ModelCatalogSources.Manual;
            model.UpdatedAt = now;
            _models.Update(model);

            if (oldChannelId != channelId)
            {
                RemovePlans(model.Id, oldChannelId);
            }
            ReplacePricing(model, request.Pricing, ModelCatalogSources.Manual, now);
            BumpPricingVersion();

            return ApiOpResult<ModelInfoResponsePayload>.Succeed(
                new ModelInfoResponsePayload(ToModelResponseForSingle(model, ProviderMap())));
        }
        catch (ArgumentException exception)
        {
            return ModelValidationFailure(exception.Message);
        }
    }

    /// <summary>
    /// 启用模型先停用，已停用模型才删除实体与定价计划；两条路径都更新缓存版本。
    /// </summary>
    public ApiOpResult<ModelInfoResponsePayload> DeleteModel(Guid id)
    {
        var model = _models.Table.FirstOrDefault(item => item.Id == id);
        if (model is null)
        {
            return ApiOpResult<ModelInfoResponsePayload>.Fail(404, "model not found");
        }

        if (model.Enabled)
        {
            // 启用状态：执行停用（软删除）
            model.Enabled = false;
            model.UpdatedAt = UnixTimeSeconds();
            _models.Update(model);
            BumpPricingVersion();
            return ApiOpResult<ModelInfoResponsePayload>.Succeed(
                new ModelInfoResponsePayload(ToModelResponseForSingle(model, ProviderMap())));
        }

        // 停用状态：执行真正删除（硬删除）
        RemovePlans(model.Id, model.ChannelId);
        _models.Delete(model);
        BumpPricingVersion();
        return ApiOpResult<ModelInfoResponsePayload>.Succeed(null);
    }

    /// <summary>
    /// 在同一事务内批量更新或删除全局模型，保留逐项错误及提交后的缓存失效。
    /// </summary>
    public ApiOpResult<ModelBatchActionResult> BatchModels(ModelBatchActionRequest request)
    {
        var action = Normalize(request.Action).ToLowerInvariant();
        if (action is not ("enable" or "disable" or "delete"))
        {
            return ApiOpResult<ModelBatchActionResult>.Fail(
                400,
                "action must be one of 'enable', 'disable' or 'delete'");
        }

        var ids = (request.Ids ?? [])
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
        {
            return ApiOpResult<ModelBatchActionResult>.Fail(400, "ids is required");
        }

        var models = _models.Table
            .Where(model => model.Scope == ModelInfoScopes.Global
                && model.ChannelId == null
                && ids.Contains(model.Id))
            .ToList();
        if (models.Count == 0)
        {
            return ApiOpResult<ModelBatchActionResult>.Fail(404, "no model found");
        }

        var now = UnixTimeSeconds();
        var updatedIds = new List<Guid>();
        var deletedIds = new List<Guid>();
        var errors = new List<string>();

        using var transaction = _dbContext.Database.BeginTransaction();
        try
        {
            foreach (var model in models)
            {
                if (action == "enable")
                {
                    if (!model.Enabled)
                    {
                        model.Enabled = true;
                        model.UpdatedAt = now;
                        _models.Update(model);
                        updatedIds.Add(model.Id);
                    }
                }
                else if (action == "disable")
                {
                    if (model.Enabled)
                    {
                        model.Enabled = false;
                        model.UpdatedAt = now;
                        _models.Update(model);
                        updatedIds.Add(model.Id);
                    }
                }
                else
                {
                    if (model.Enabled)
                    {
                        errors.Add($"model '{model.ModelKey}' is enabled; disable it first");
                    }
                    else
                    {
                        RemovePlans(model.Id, model.ChannelId);
                        _models.Delete(model);
                        deletedIds.Add(model.Id);
                    }
                }
            }

            _dbContext.SaveChanges();
            transaction.Commit();
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException)
        {
            transaction.Rollback();
            return ApiOpResult<ModelBatchActionResult>.Fail(500, exception.Message);
        }

        if (updatedIds.Count > 0 || deletedIds.Count > 0)
        {
            BumpPricingVersion();
        }

        return ApiOpResult<ModelBatchActionResult>.Succeed(
            new ModelBatchActionResult(action, updatedIds, deletedIds, errors));
    }

    private bool ModelExists(string scope, Guid? channelId, string modelKey, Guid? excludeId)
    {
        return _models.TableNoTracking.Any(model =>
            model.Scope == scope
            && model.ChannelId == channelId
            && model.ModelKey == modelKey
            && (!excludeId.HasValue || model.Id != excludeId.Value));
    }

    /// <summary>
    /// 组装全局模型响应，供应商与定价来自本次查询的批量投影。
    /// </summary>
    private ModelInfoResponse ToModelResponse(
        ModelInfo model,
        IReadOnlyDictionary<Guid, ProviderLookup> providerById,
        ModelPricingPlan? plan,
        IReadOnlyDictionary<Guid, List<ModelPricingRule>> rulesByPlan)
    {
        providerById.TryGetValue(model.ProviderId, out var provider);

        return new ModelInfoResponse(
            model.Id,
            model.Scope,
            model.ProviderId,
            provider?.Code ?? string.Empty,
            provider?.Name ?? string.Empty,
            model.ChannelId,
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

    private ModelInfoResponse ToModelResponseForSingle(
        ModelInfo model,
        IReadOnlyDictionary<Guid, ProviderLookup> providerById)
    {
        var plansByModel = PlansByModelId([model.Id]);
        var rulesByPlan = RulesByPlanIds(plansByModel.Values.Select(plan => plan.Id).ToList());
        return ToModelResponse(
            model,
            providerById,
            plansByModel.TryGetValue(model.Id, out var plan) ? plan : null,
            rulesByPlan);
    }

    private static ApiOpResult<ModelInfoResponsePayload> ModelValidationFailure(string message)
    {
        return ApiOpResult<ModelInfoResponsePayload>.Fail(400, message);
    }

}
