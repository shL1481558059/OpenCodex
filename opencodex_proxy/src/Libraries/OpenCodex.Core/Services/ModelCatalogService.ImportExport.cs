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
    /// v2 导出携带峰谷字段；导入仍兼容 v1。
    /// </summary>
    internal const int ModelCatalogDocumentVersion = 2;

    /// <summary>
    /// 导出全局模型及其供应商和定价，不包含渠道私有模型。
    /// </summary>
    public ApiOpResult<ModelCatalogTransferDocument> ExportModelCatalog()
    {
        var providerById = _providers.TableNoTracking
            .Select(provider => new ProviderLookup(provider.Id, provider.Code, provider.Name))
            .ToDictionary(provider => provider.Id);
        var plansByModel = _plans.TableNoTracking
            .Where(plan => plan.ModelInfoId != null && plan.ChannelModelInfoId == null && plan.ChannelId == null)
            .AsEnumerable()
            .GroupBy(plan => plan.ModelInfoId!.Value)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(plan => plan.UpdatedAt).First());
        var rulesByPlan = _rules.TableNoTracking
            .AsEnumerable()
            .GroupBy(rule => rule.PricingPlanId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(rule => rule.BillingItem, StringComparer.Ordinal)
                    .ThenBy(rule => rule.BillingMode, StringComparer.Ordinal)
                    .ToList());

        var providers = _providers.TableNoTracking
            .OrderBy(provider => provider.SortOrder)
            .AsEnumerable()
            .OrderBy(provider => provider.SortOrder)
            .ThenBy(provider => provider.Code, StringComparer.Ordinal)
            .Select(ToProviderTransfer)
            .ToList();

        var models = _models.TableNoTracking
            .Where(model => model.Scope == ModelInfoScopes.Global && model.ChannelId == null)
            .AsEnumerable()
            .Select(model => ToModelTransfer(
                model,
                providerById.TryGetValue(model.ProviderId, out var provider) ? provider.Code : string.Empty,
                plansByModel.TryGetValue(model.Id, out var plan) ? plan : null,
                plan => rulesByPlan.TryGetValue(plan.Id, out var rules) ? rules : []))
            .ToList();

        return ApiOpResult<ModelCatalogTransferDocument>.Succeed(new ModelCatalogTransferDocument
        {
            Type = "model_catalog",
            Version = ModelCatalogDocumentVersion,
            ExportedAt = DateTimeOffset.UtcNow.ToString("O"),
            Providers = providers,
            Models = models
        });
    }

    /// <summary>
    /// 手工导入使用既有覆盖选项；预览与写入共享同一校验和计数规则。
    /// </summary>
    public ApiOpResult<ModelCatalogImportResult> ImportModelCatalog(
        ModelCatalogTransferDocument document,
        bool dryRun)
    {
        return ImportModelCatalog(document, dryRun, new ModelCatalogImportOptions
        {
            SkipExistingModels = false,
            SkipExistingProviders = false,
            PreserveLocalEnabled = false,
            KeepLocalPricingWhenRemoteNull = false,
            Source = ModelCatalogSources.Manual
        });
    }

    /// <summary>
    /// 先校验并规划变更，预览只返回计划；正式写入在同一事务内完成，提交后更新定价缓存版本。
    /// </summary>
    public ApiOpResult<ModelCatalogImportResult> ImportModelCatalog(
        ModelCatalogTransferDocument document,
        bool dryRun,
        ModelCatalogImportOptions options)
    {
        if (document is null)
        {
            return ImportFailure("request body is required");
        }

        var validation = ValidateImportDocument(document);
        if (validation.Count > 0)
        {
            return ImportFailure(string.Join("; ", validation));
        }

        var existingProviders = _providers.TableNoTracking
            .AsEnumerable()
            .GroupBy(provider => provider.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
        if (existingProviders.Any(pair => pair.Value.Count > 1))
        {
            var duplicate = existingProviders.First(pair => pair.Value.Count > 1).Key;
            return ImportFailure($"provider_code '{duplicate}' is duplicated in the database");
        }

        var existingModels = _models.TableNoTracking
            .Where(model => model.Scope == ModelInfoScopes.Global && model.ChannelId == null)
            .AsEnumerable()
            .GroupBy(model => model.ModelKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
        if (existingModels.Any(pair => pair.Value.Count > 1))
        {
            var duplicate = existingModels.First(pair => pair.Value.Count > 1).Key;
            return ImportFailure($"model_key '{duplicate}' is duplicated in the database");
        }

        var plansByModelId = _plans.TableNoTracking
            .Where(plan => plan.ModelInfoId != null && plan.ChannelModelInfoId == null && plan.ChannelId == null)
            .AsEnumerable()
            .GroupBy(plan => plan.ModelInfoId!.Value)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(plan => plan.UpdatedAt).First());
        var rulesByPlanId = _rules.TableNoTracking
            .AsEnumerable()
            .GroupBy(rule => rule.PricingPlanId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(rule => rule.BillingItem, StringComparer.Ordinal)
                    .ThenBy(rule => rule.BillingMode, StringComparer.Ordinal)
                    .ToList());

        var errors = new List<string>();
        var providerPlans = new List<(ModelCatalogProviderTransfer Transfer, ModelProvider? Entity)>();
        foreach (var item in document.Providers)
        {
            try
            {
                var code = NormalizeProviderCodeRequired(item.Code);
                existingProviders.TryGetValue(code, out var matches);
                var existing = matches?.SingleOrDefault();
                providerPlans.Add((item, existing));
            }
            catch (ArgumentException exception)
            {
                errors.Add(exception.Message);
                providerPlans.Add((item, null));
            }
        }

        var modelPlans = new List<(ModelCatalogModelTransfer Transfer, ModelInfo? Entity, ModelProvider Provider)>();
        var providerIdByCode = new Dictionary<string, ModelProvider>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in existingProviders.Values.SelectMany(providers => providers))
        {
            providerIdByCode[provider.Code] = provider;
        }

        foreach (var item in document.Models)
        {
            ModelProvider? provider = null;
            try
            {
                var providerCode = NormalizeProviderCodeRequired(item.ProviderCode);
                if (existingProviders.TryGetValue(providerCode, out var matches))
                {
                    provider = matches.SingleOrDefault();
                }

                if (provider is null)
                {
                    var transferCode = document.Providers
                        .FirstOrDefault(candidate => string.Equals(
                            NormalizeProviderCode(candidate.Code),
                            providerCode,
                            StringComparison.OrdinalIgnoreCase));
                    if (transferCode is not null)
                    {
                        provider = new ModelProvider
                        {
                            Code = NormalizeProviderCodeRequired(transferCode.Code),
                            Name = DisplayName(transferCode.Name, transferCode.Code),
                            Enabled = transferCode.Enabled,
                            SortOrder = transferCode.SortOrder
                        };
                        providerIdByCode[provider.Code] = provider;
                    }
                }

                if (provider is null)
                {
                    throw new ArgumentException($"provider_code '{item.ProviderCode}' is invalid", nameof(item.ProviderCode));
                }

                var modelKey = NormalizeRequired(item.ModelKey, "model_key");
                existingModels.TryGetValue(modelKey, out var modelMatches);
                var existing = modelMatches?.SingleOrDefault();
                ValidateImportModel(item);
                modelPlans.Add((item, existing, provider));
            }
            catch (ArgumentException exception)
            {
                errors.Add(exception.Message);
                modelPlans.Add((item, null, provider ?? new ModelProvider()));
            }
        }

        if (errors.Count > 0)
        {
            return ImportFailure(string.Join("; ", errors), errors);
        }

        var providerCounts = ImportCounts(
            providerPlans.Select(plan => plan.Entity is null),
            providerPlans.Select(plan => plan.Entity is null
                ? false
                : options.SkipExistingProviders || ProviderUnchanged(plan.Entity, plan.Transfer)));
        // 增量模式将已有模型计为跳过，不参与更新或未变更计数。
        var createdModelKeys = new List<string>();
        var skippedModelKeys = new List<string>();
        var overwrittenModelKeys = new List<string>();
        var modelCreated = new List<bool>();
        var modelUnchanged = new List<bool>();
        foreach (var (transfer, entity, provider) in modelPlans)
        {
            if (entity is null)
            {
                createdModelKeys.Add(NormalizeRequired(transfer.ModelKey, "model_key"));
                modelCreated.Add(true);
                modelUnchanged.Add(false);
            }
            else if (options.SkipExistingModels)
            {
                skippedModelKeys.Add(entity.ModelKey);
                modelCreated.Add(false);
                modelUnchanged.Add(false);
            }
            else
            {
                var unchanged = ModelUnchanged(
                    entity,
                    provider.Id,
                    transfer,
                    plansByModelId,
                    rulesByPlanId);
                if (!unchanged)
                {
                    overwrittenModelKeys.Add(entity.ModelKey);
                }
                modelCreated.Add(false);
                modelUnchanged.Add(unchanged);
            }
        }
        var modelCounts = ImportCounts(modelCreated, modelUnchanged);
        var skipped = skippedModelKeys.Count;

        var pricingDeleted = options.KeepLocalPricingWhenRemoteNull
            ? 0
            : modelPlans.Count(plan => plan.Entity is not null
                && plan.Transfer.Pricing is null
                && plansByModelId.ContainsKey(plan.Entity.Id));

        var result = new ModelCatalogImportResult
        {
            DryRun = dryRun,
            Mode = options.Source == ModelCatalogSources.Sync ? options.Source : null,
            Providers = providerCounts,
            Models = modelCounts,
            Skipped = skipped,
            CreatedModelKeys = createdModelKeys,
            SkippedModelKeys = skippedModelKeys,
            OverwrittenModelKeys = overwrittenModelKeys,
            PricingDeleted = pricingDeleted,
            ErrorCount = 0,
            Errors = []
        };
        if (dryRun)
        {
            return ApiOpResult<ModelCatalogImportResult>.Succeed(result);
        }

        var now = UnixTimeSeconds();
        using var transaction = _dbContext.Database.BeginTransaction();
        try
        {
            var trackedProvidersByCode = new Dictionary<string, ModelProvider>(StringComparer.OrdinalIgnoreCase);
            foreach (var (transfer, existing) in providerPlans)
            {
                var provider = _providers.Table
                    .AsEnumerable()
                    .FirstOrDefault(item => string.Equals(
                        item.Code,
                        NormalizeProviderCodeRequired(transfer.Code),
                        StringComparison.OrdinalIgnoreCase));
                if (provider is null)
                {
                    provider = new ModelProvider
                    {
                        Code = NormalizeProviderCodeRequired(transfer.Code),
                        Name = DisplayName(transfer.Name, transfer.Code),
                        Enabled = transfer.Enabled,
                        SortOrder = transfer.SortOrder,
                        Source = options.Source,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                    _providers.Insert(provider);
                }
                else
                {
                    if (!options.SkipExistingProviders)
                    {
                        provider.Name = DisplayName(transfer.Name, provider.Code);
                        provider.Enabled = transfer.Enabled;
                        provider.SortOrder = transfer.SortOrder;
                        provider.UpdatedAt = now;
                        _providers.Update(provider);
                    }
                }

                trackedProvidersByCode[provider.Code] = provider;
            }

            foreach (var (transfer, existing, _) in modelPlans)
            {
                // 增量同步不更新已有模型。
                var modelKey = NormalizeRequired(transfer.ModelKey, "model_key");
                if (options.SkipExistingModels)
                {
                    var exists = _models.TableNoTracking
                        .AsEnumerable()
                        .Any(item => item.Scope == ModelInfoScopes.Global
                            && item.ChannelId == null
                            && string.Equals(item.ModelKey, modelKey, StringComparison.OrdinalIgnoreCase));
                    if (exists)
                    {
                        continue;
                    }
                }

                var providerCode = NormalizeProviderCodeRequired(transfer.ProviderCode);
                // 写入所需供应商必须来自本次导入，保持现有失败返回。
                if (!trackedProvidersByCode.TryGetValue(providerCode, out var provider) || provider is null)
                {
                    return ImportFailure(
                        $"provider_code '{transfer.ProviderCode}' is not found in the import document");
                }

                var existingModel = _models.Table
                    .AsEnumerable()
                    .FirstOrDefault(item => item.Scope == ModelInfoScopes.Global
                        && item.ChannelId == null
                        && string.Equals(item.ModelKey, modelKey, StringComparison.OrdinalIgnoreCase));
                var model = existingModel ?? new ModelInfo
                    {
                        Scope = ModelInfoScopes.Global,
                        ChannelId = null,
                        ModelKey = modelKey,
                        Source = options.Source,
                        CreatedAt = now
                    };

                model.ProviderId = provider.Id;
                model.DisplayName = DisplayName(transfer.DisplayName, modelKey);
                model.Description = Normalize(transfer.Description);
                var matchType = NormalizeMatchType(transfer.MatchType);
                var matchPatterns = NormalizeMatchPatterns(
                    transfer.MatchPatterns,
                    transfer.MatchPattern,
                    modelKey,
                    matchType);
                model.MatchType = matchType;
                model.MatchPattern = matchPatterns[0];
                model.MatchPatternsJson = SerializeMatchPatterns(matchPatterns);
                var normalizedContext = NormalizeImportedContextWindow(
                    transfer,
                    modelKey,
                    existingModel);
                model.CatalogJson = SerializeObject(normalizedContext.Catalog);
                model.CapabilitiesJson = SerializeObject(normalizedContext.Capabilities);
                // 保留本地启用状态仅作用于已有模型，新模型采用导入值。
                var isNewModel = model.CreatedAt == now;
                if (isNewModel || !options.PreserveLocalEnabled)
                {
                    model.Enabled = transfer.Enabled;
                }
                model.Source = options.Source;
                model.UpdatedAt = now;
                _models.Update(model);

                ReplaceImportedPricing(model, transfer.Pricing, now, options);
            }

            _dbContext.SaveChanges();
            transaction.Commit();
            BumpPricingVersion();
            return ApiOpResult<ModelCatalogImportResult>.Succeed(result);
        }
        catch (Exception exception) when (exception is ArgumentException or DbUpdateException or InvalidOperationException)
        {
            transaction.Rollback();
            return ImportFailure(exception.Message);
        }
    }

    /// <summary>
    /// 按导入选项替换全局定价；远端未提供定价时沿用既有删除或保留规则。
    /// </summary>
    private void ReplaceImportedPricing(
        ModelInfo model,
        ModelCatalogPricingTransfer? pricing,
        double now,
        ModelCatalogImportOptions? options = null)
    {
        var opts = options ?? new ModelCatalogImportOptions { Source = ModelCatalogSources.Manual };
        if (pricing is null)
        {
            // 远端未提供定价且要求保留本地时，不删除已有规则。
            if (!opts.KeepLocalPricingWhenRemoteNull)
            {
                RemovePlans(model.Id, model.ChannelId);
            }
            return;
        }

        RemovePlans(model.Id, model.ChannelId);
        var plan = new ModelPricingPlan
        {
            ModelInfoId = model.Id,
            ChannelModelInfoId = null,
            ChannelId = null,
            Currency = NormalizeCurrency(pricing.Currency),
            TimeZoneId = PricingWindowCalendar.NormalizeTimeZoneId(pricing.TimeZone),
            OffPeakWindowsJson = PricingWindowCalendar.Serialize(pricing.OffPeakWindows),
            Enabled = pricing.Enabled,
            Source = opts.Source,
            CreatedAt = now,
            UpdatedAt = now
        };
        _plans.Insert(plan);

        var rules = pricing.Rules
            .Select(rule => ToImportedPricingRule(plan.Id, rule))
            .ToList();
        if (rules.Count > 0)
        {
            _rules.Insert(rules);
        }
    }

    private static ModelCatalogProviderTransfer ToProviderTransfer(ModelProvider provider)
    {
        return new ModelCatalogProviderTransfer
        {
            Code = provider.Code,
            Name = provider.Name,
            Enabled = provider.Enabled,
            SortOrder = provider.SortOrder
        };
    }

    /// <summary>
    /// 将模型及选中的定价计划写入传输文档，保留原始匹配和峰谷字段。
    /// </summary>
    private static ModelCatalogModelTransfer ToModelTransfer(
        ModelInfo model,
        string providerCode,
        ModelPricingPlan? plan,
        Func<ModelPricingPlan, IReadOnlyList<ModelPricingRule>> rulesForPlan)
    {
        return new ModelCatalogModelTransfer
        {
            ProviderCode = providerCode,
            ModelKey = model.ModelKey,
            DisplayName = model.DisplayName,
            Description = model.Description,
            MatchType = model.MatchType,
            MatchPattern = model.MatchPattern,
            MatchPatterns = ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern).ToList(),
            Catalog = DeserializeObject(model.CatalogJson),
            Capabilities = DeserializeObject(model.CapabilitiesJson),
            Enabled = model.Enabled,
            Pricing = plan is null
                ? null
                : new ModelCatalogPricingTransfer
                {
                    Currency = plan.Currency,
                    TimeZone = plan.TimeZoneId,
                    OffPeakWindows = PricingWindowCalendar.Deserialize(plan.OffPeakWindowsJson).ToList(),
                    Enabled = plan.Enabled,
                    Rules = rulesForPlan(plan).Select(ToPricingRuleTransfer).ToList()
                }
        };
    }

    /// <summary>
    /// 导出规则及峰谷档位，沿用历史档位解析行为。
    /// </summary>
    private static ModelCatalogPricingRuleTransfer ToPricingRuleTransfer(ModelPricingRule rule)
    {
        return new ModelCatalogPricingRuleTransfer
        {
            BillingItem = rule.BillingItem,
            BillingMode = rule.BillingMode,
            UnitPrice = rule.UnitPrice,
            Tiers = DeserializeTiers(rule.TiersJson)
                .Select(tier => new ModelCatalogPricingTierTransfer
                {
                    UpTo = tier.UpTo,
                    UnitPrice = tier.UnitPrice
                })
                .ToList(),
            OffPeakEnabled = rule.OffPeakEnabled,
            OffPeakUnitPrice = rule.OffPeakUnitPrice,
            OffPeakTiers = DeserializeTiers(rule.OffPeakTiersJson)
                .Select(tier => new ModelCatalogPricingTierTransfer
                {
                    UpTo = tier.UpTo,
                    UnitPrice = tier.UnitPrice
                })
                .ToList(),
            Enabled = rule.Enabled
        };
    }

    /// <summary>
    /// 导入规则沿用字段规范化与价格校验，不改变计价精度。
    /// </summary>
    private static ModelPricingRule ToImportedPricingRule(Guid planId, ModelCatalogPricingRuleTransfer rule)
    {
        var billingMode = NormalizeBillingMode(rule.BillingMode);
        ValidateTierRules(billingMode, rule.Tiers, rule.OffPeakEnabled, rule.OffPeakTiers);
        return new ModelPricingRule
        {
            PricingPlanId = planId,
            BillingItem = NormalizeBillingItem(rule.BillingItem),
            BillingMode = billingMode,
            UnitPrice = ValidatePrice(rule.UnitPrice, "unit_price"),
            TiersJson = SerializeImportTiers(rule.Tiers),
            OffPeakEnabled = rule.OffPeakEnabled,
            OffPeakUnitPrice = ValidatePrice(rule.OffPeakUnitPrice, "off_peak_unit_price"),
            OffPeakTiersJson = SerializeImportTiers(rule.OffPeakTiers),
            Enabled = rule.Enabled
        };
    }

    private static string SerializeImportTiers(IEnumerable<ModelCatalogPricingTierTransfer>? tiers)
    {
        return JsonSerializer.Serialize((tiers ?? []).Select(tier => new PricingTier
        {
            UpTo = tier.UpTo,
            UnitPrice = ValidatePrice(tier.UnitPrice, "unit_price")
        }).ToList());
    }

    /// <summary>
    /// 将导入错误聚合为既有 400 结果，同时返回错误计数和明细。
    /// </summary>
    private static ApiOpResult<ModelCatalogImportResult> ImportFailure(
        string description,
        IReadOnlyList<string>? errors = null)
    {
        var details = errors ?? [description];
        return ApiOpResult<ModelCatalogImportResult>.Fail(
            400,
            description,
            new ModelCatalogImportResult
            {
                DryRun = true,
                ErrorCount = details.Count,
                Errors = details
            });
    }

    /// <summary>
    /// 校验文档版本、重复标识和模型字段，聚合错误而不改变逐项检查顺序。
    /// </summary>
    private static List<string> ValidateImportDocument(ModelCatalogTransferDocument document)
    {
        var errors = new List<string>();
        if (!string.Equals(document.Type, "model_catalog", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("type must be 'model_catalog'");
        }

        // v1 没有峰谷字段,导入时按未启用处理;v2 起带 time_zone 与 off_peak_windows。
        if (document.Version is not (1 or ModelCatalogDocumentVersion))
        {
            errors.Add($"version must be 1 or {ModelCatalogDocumentVersion}");
        }

        var providerCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in document.Providers)
        {
            try
            {
                var code = NormalizeProviderCodeRequired(provider.Code);
                if (!providerCodes.Add(code))
                {
                    errors.Add($"provider_code '{code}' is duplicated");
                }

                var name = Normalize(provider.Name);
                if (name.Length == 0)
                {
                    errors.Add($"provider '{code}' name is required");
                }
            }
            catch (ArgumentException exception)
            {
                errors.Add(exception.Message);
            }
        }

        var modelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in document.Models)
        {
            try
            {
                var modelKey = NormalizeRequired(model.ModelKey, "model_key");
                if (!modelKeys.Add(modelKey))
                {
                    errors.Add($"model_key '{modelKey}' is duplicated");
                }

                ValidateImportModel(model);
            }
            catch (ArgumentException exception)
            {
                errors.Add(exception.Message);
            }
        }

        return errors;
    }

    /// <summary>
    /// 校验导入模型的匹配、币种及峰谷规则，未提供定价时不检查定价字段。
    /// </summary>
    private static void ValidateImportModel(ModelCatalogModelTransfer model)
    {
        NormalizeProviderCodeRequired(model.ProviderCode);
        NormalizeRequired(model.ModelKey, "model_key");
        var matchType = NormalizeMatchType(model.MatchType);
        NormalizeMatchPatterns(model.MatchPatterns, model.MatchPattern, model.ModelKey, matchType);
        if (model.Pricing is null)
        {
            return;
        }

        NormalizeCurrency(model.Pricing.Currency);
        PricingWindowCalendar.NormalizeTimeZoneId(model.Pricing.TimeZone);
        PricingWindowCalendar.Normalize(model.Pricing.OffPeakWindows);
        foreach (var rule in model.Pricing.Rules)
        {
            NormalizeBillingItem(rule.BillingItem);
            var billingMode = NormalizeBillingMode(rule.BillingMode);
            ValidatePrice(rule.UnitPrice, "unit_price");
            ValidatePrice(rule.OffPeakUnitPrice, "off_peak_unit_price");
            ValidateTierRules(billingMode, rule.Tiers, rule.OffPeakEnabled, rule.OffPeakTiers);
            foreach (var tier in rule.Tiers.Concat(rule.OffPeakTiers))
            {
                if (tier.UpTo.HasValue && tier.UpTo.Value < 0)
                {
                    throw new ArgumentException("up_to must be a non-negative number", nameof(tier.UpTo));
                }

                ValidatePrice(tier.UnitPrice, "unit_price");
            }
        }
    }

    private static bool ProviderUnchanged(ModelProvider provider, ModelCatalogProviderTransfer transfer)
    {
        return provider.Name == DisplayName(transfer.Name, provider.Code)
            && provider.Enabled == transfer.Enabled
            && provider.SortOrder == transfer.SortOrder;
    }

    /// <summary>
    /// 导入和同步与手工写入共用上下文窗口归一化；新模型按创建处理，已有模型比较原 JSON。
    /// </summary>
    private static (Dictionary<string, object?> Catalog, Dictionary<string, object?> Capabilities)
        NormalizeImportedContextWindow(
            ModelCatalogModelTransfer transfer,
            string modelKey,
            ModelInfo? existing)
    {
        return NormalizeContextWindow(
            SyncCatalogIdentity(
                JsonRequestValue.Object(transfer.Catalog),
                modelKey,
                transfer.DisplayName),
            JsonRequestValue.Object(transfer.Capabilities),
            existing is null ? null : DeserializeObject(existing.CatalogJson),
            existing is null ? null : DeserializeObject(existing.CapabilitiesJson));
    }

    /// <summary>
    /// 按规范化后的模型字段和全局定价判断变更，增量跳过由调用方处理。
    /// </summary>
    private static bool ModelUnchanged(
        ModelInfo model,
        Guid providerId,
        ModelCatalogModelTransfer transfer,
        IReadOnlyDictionary<Guid, ModelPricingPlan> plansByModelId,
        IReadOnlyDictionary<Guid, List<ModelPricingRule>> rulesByPlanId)
    {
        var transferMatchType = NormalizeMatchType(transfer.MatchType);
        var transferMatchPatterns = NormalizeMatchPatterns(
            transfer.MatchPatterns,
            transfer.MatchPattern,
            model.ModelKey,
            transferMatchType);
        var normalizedContext = NormalizeImportedContextWindow(
            transfer,
            model.ModelKey,
            model);
        if (model.ProviderId != providerId
            || model.DisplayName != DisplayName(transfer.DisplayName, model.ModelKey)
            || model.Description != Normalize(transfer.Description)
            || model.MatchType != transferMatchType
            || model.MatchPattern != transferMatchPatterns[0]
            || !ReadMatchPatterns(model.MatchPatternsJson, model.MatchPattern)
                .SequenceEqual(transferMatchPatterns, StringComparer.OrdinalIgnoreCase)
            || model.CatalogJson != SerializeObject(normalizedContext.Catalog)
            || model.CapabilitiesJson != SerializeObject(normalizedContext.Capabilities)
            || model.Enabled != transfer.Enabled)
        {
            return false;
        }

        if (!plansByModelId.TryGetValue(model.Id, out var plan))
        {
            return transfer.Pricing is null;
        }

        if (transfer.Pricing is null)
        {
            return false;
        }

        return PricingUnchanged(model, plan, transfer.Pricing, rulesByPlanId);
    }

    /// <summary>
    /// 比较计划字段及有序定价规则，不重新排序或改变已有空规则判定。
    /// </summary>
    private static bool PricingUnchanged(
        ModelInfo model,
        ModelPricingPlan plan,
        ModelCatalogPricingTransfer transfer,
        IReadOnlyDictionary<Guid, List<ModelPricingRule>> rulesByPlanId)
    {
        if (plan.Currency != NormalizeCurrency(transfer.Currency)
            || plan.TimeZoneId != PricingWindowCalendar.NormalizeTimeZoneId(transfer.TimeZone)
            || plan.OffPeakWindowsJson != PricingWindowCalendar.Serialize(transfer.OffPeakWindows)
            || plan.Enabled != transfer.Enabled
            || plan.ModelInfoId != model.Id
            || plan.ChannelModelInfoId != null
            || plan.ChannelId != null)
        {
            return false;
        }

        if (!rulesByPlanId.TryGetValue(plan.Id, out var rules))
        {
            return true;
        }

        if (rules.Count != transfer.Rules.Count)
        {
            return false;
        }

        var expected = transfer.Rules
            .Select(rule => new ModelPricingRule
            {
                BillingItem = NormalizeBillingItem(rule.BillingItem),
                BillingMode = NormalizeBillingMode(rule.BillingMode),
                UnitPrice = rule.UnitPrice,
                TiersJson = SerializeImportTiers(rule.Tiers),
                OffPeakEnabled = rule.OffPeakEnabled,
                OffPeakUnitPrice = rule.OffPeakUnitPrice,
                OffPeakTiersJson = SerializeImportTiers(rule.OffPeakTiers),
                Enabled = rule.Enabled
            })
            .ToList();
        return rules
            .Select(rule => (
                NormalizeBillingItem(rule.BillingItem),
                NormalizeBillingMode(rule.BillingMode),
                rule.UnitPrice,
                rule.TiersJson,
                rule.OffPeakEnabled,
                rule.OffPeakUnitPrice,
                rule.OffPeakTiersJson,
                rule.Enabled))
            .SequenceEqual(expected.Select(rule =>
                (rule.BillingItem,
                    rule.BillingMode,
                    rule.UnitPrice,
                    rule.TiersJson,
                    rule.OffPeakEnabled,
                    rule.OffPeakUnitPrice,
                    rule.OffPeakTiersJson,
                    rule.Enabled)));
    }

    /// <summary>
    /// 从同一规划序列计算创建、更新及未变更数量，跳过数量单独返回。
    /// </summary>
    private static ModelCatalogImportCounts ImportCounts(
        IEnumerable<bool> created,
        IEnumerable<bool> unchanged)
    {
        var createdList = created.ToList();
        var unchangedList = unchanged.ToList();
        return new ModelCatalogImportCounts
        {
            Created = createdList.Count(value => value),
            Updated = createdList.Count - createdList.Count(value => value) - unchangedList.Count(value => value),
            Unchanged = unchangedList.Count(value => value)
        };
    }

}
