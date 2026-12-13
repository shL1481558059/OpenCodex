using System.Text.Json;
using OpenCodex.Core.Domain;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.DTOs.Models;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    /// <summary>
    /// 替换全局模型定价，先删除旧计划；未提供新定价时保留原删除语义。
    /// </summary>
    private void ReplacePricing(
        ModelInfo model,
        ModelPricingPlanRequest? request,
        string source,
        double now)
    {
        RemovePlans(model.Id, model.ChannelId);
        if (request is null)
        {
            return;
        }

        var plan = new ModelPricingPlan
        {
            ModelInfoId = model.Id,
            ChannelId = model.ChannelId,
            Currency = NormalizeCurrency(request.Currency),
            TimeZoneId = PricingWindowCalendar.NormalizeTimeZoneId(request.TimeZone),
            OffPeakWindowsJson = PricingWindowCalendar.Serialize(request.OffPeakWindows),
            Enabled = request.Enabled,
            Source = source,
            CreatedAt = now,
            UpdatedAt = now
        };
        _plans.Insert(plan);

        var rules = NormalizeRules(request.Rules)
            .Select(rule => ToPricingRule(plan.Id, rule))
            .ToList();
        if (rules.Count > 0)
        {
            _rules.Insert(rules);
        }
    }

    /// <summary>
    /// 替换渠道覆盖定价，计划仅关联当前渠道模型，不混入全局定价。
    /// </summary>
    private void ReplacePricing(
        ChannelModelInfo model,
        ModelPricingPlanRequest? request,
        string source,
        double now)
    {
        RemovePlansForChannelModel(model.Id);
        if (request is null)
        {
            return;
        }

        var plan = new ModelPricingPlan
        {
            ModelInfoId = null,
            ChannelModelInfoId = model.Id,
            ChannelId = model.ChannelId,
            Currency = NormalizeCurrency(request.Currency),
            TimeZoneId = PricingWindowCalendar.NormalizeTimeZoneId(request.TimeZone),
            OffPeakWindowsJson = PricingWindowCalendar.Serialize(request.OffPeakWindows),
            Enabled = request.Enabled,
            Source = source,
            CreatedAt = now,
            UpdatedAt = now
        };
        _plans.Insert(plan);

        var rules = NormalizeRules(request.Rules)
            .Select(rule => ToPricingRule(plan.Id, rule))
            .ToList();
        if (rules.Count > 0)
        {
            _rules.Insert(rules);
        }
    }

    private void RemovePlans(Guid modelInfoId, Guid? channelId)
    {
        var plans = _plans.Table
            .Where(plan => plan.ModelInfoId == modelInfoId
                && plan.ChannelModelInfoId == null
                && plan.ChannelId == channelId)
            .ToList();
        RemovePlans(plans);
    }

    private void RemovePlansForChannelModel(Guid channelModelInfoId)
    {
        var plans = _plans.Table
            .Where(plan => plan.ChannelModelInfoId == channelModelInfoId)
            .ToList();
        RemovePlans(plans);
    }

    /// <summary>
    /// 先删除计划下的规则，再删除计划，保持仓库操作顺序。
    /// </summary>
    private void RemovePlans(IReadOnlyList<ModelPricingPlan> plans)
    {
        if (plans.Count == 0)
        {
            return;
        }

        var planIds = plans.Select(plan => plan.Id).ToList();
        var rules = _rules.Table
            .Where(rule => planIds.Contains(rule.PricingPlanId))
            .ToList();
        if (rules.Count > 0)
        {
            _rules.Delete(rules);
        }
        _plans.Delete(plans);
    }

    /// <summary>
    /// 将计划及规则投影为管理台响应，保留峰谷字段和历史档位读取行为。
    /// </summary>
    private static ModelPricingPlanResponse ToPlanResponse(
        ModelPricingPlan plan,
        IReadOnlyDictionary<Guid, List<ModelPricingRule>> rulesByPlan)
    {
        var rules = (rulesByPlan.TryGetValue(plan.Id, out var raw)
                ? raw
                : [])
            .OrderBy(rule => rule.BillingItem)
            .Select(rule => new ModelPricingRuleResponse(
                rule.Id,
                rule.BillingItem,
                rule.BillingMode,
                rule.UnitPrice,
                DeserializeList(rule.TiersJson),
                rule.OffPeakEnabled,
                rule.OffPeakUnitPrice,
                DeserializeList(rule.OffPeakTiersJson),
                rule.Enabled))
            .ToList();

        return new ModelPricingPlanResponse(
            plan.Id,
            plan.ModelInfoId,
            plan.ChannelModelInfoId,
            plan.ChannelId,
            plan.Currency,
            plan.TimeZoneId,
            PricingWindowCalendar.Deserialize(plan.OffPeakWindowsJson),
            plan.Enabled,
            plan.Source,
            rules,
            plan.CreatedAt,
            plan.UpdatedAt);
    }

    /// <summary>
    /// 批量读取全局模型的最新管理计划，不增加计费阶段才使用的启用筛选。
    /// </summary>
    private Dictionary<Guid, ModelPricingPlan> PlansByModelId(IReadOnlyCollection<Guid> modelIds)
    {
        if (modelIds.Count == 0)
        {
            return [];
        }

        var plans = new List<ModelPricingPlan>();
        foreach (var page in Pages(modelIds))
        {
            plans.AddRange(_plans.TableNoTracking
                .Where(plan => plan.ModelInfoId != null
                    && plan.ChannelModelInfoId == null
                    && plan.ChannelId == null
                    && plan.Enabled
                    && page.Contains(plan.ModelInfoId!.Value))
                .ToList());
        }

        return plans
            .GroupBy(plan => plan.ModelInfoId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(plan => plan.UpdatedAt).First());
    }

    /// <summary>按 ChannelModelInfoId 批量取回某渠道的最新启用计划，并按 Id 建索引。</summary>
    /// <summary>
    /// 批量读取指定渠道模型的最新管理计划，保留原分页和计划选择。
    /// </summary>
    private Dictionary<Guid, ModelPricingPlan> PlansByChannelModelId(
        IReadOnlyCollection<Guid> channelModelIds,
        Guid channelId)
    {
        if (channelModelIds.Count == 0)
        {
            return [];
        }

        var plans = new List<ModelPricingPlan>();
        foreach (var page in Pages(channelModelIds))
        {
            plans.AddRange(_plans.TableNoTracking
                .Where(plan => plan.ChannelModelInfoId != null
                    && plan.ChannelId == channelId
                    && plan.Enabled
                    && page.Contains(plan.ChannelModelInfoId!.Value))
                .ToList());
        }

        return plans
            .GroupBy(plan => plan.ChannelModelInfoId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(plan => plan.UpdatedAt).First());
    }

    /// <summary>按 PricingPlanId 批量取回全部规则，并按 plan Id 分组。</summary>
    /// <summary>
    /// 批量读取管理计划的规则，保留原作用域与规则排序。
    /// </summary>
    private Dictionary<Guid, List<ModelPricingRule>> RulesByPlanIds(IReadOnlyCollection<Guid> planIds)
    {
        if (planIds.Count == 0)
        {
            return [];
        }

        var rules = new List<ModelPricingRule>();
        foreach (var page in Pages(planIds))
        {
            rules.AddRange(_rules.TableNoTracking
                .Where(rule => page.Contains(rule.PricingPlanId))
                .ToList());
        }

        return rules
            .GroupBy(rule => rule.PricingPlanId)
            .ToDictionary(group => group.Key, group => group.ToList());
    }

    /// <summary>把 Guid 集合切成页，每页最多 900 个，规避 SQLite 单查询 999 参数上限。</summary>
    private static IEnumerable<IReadOnlyCollection<Guid>> Pages(IReadOnlyCollection<Guid> ids)
    {
        const int pageSize = 900;
        var list = ids as List<Guid> ?? ids.ToList();
        for (var offset = 0; offset < list.Count; offset += pageSize)
        {
            yield return list.GetRange(offset, Math.Min(pageSize, list.Count - offset));
        }
    }

    private static IReadOnlyList<ModelPricingRuleRequest> NormalizeRules(IEnumerable<ModelPricingRuleRequest>? rules)
    {
        var normalized = (rules ?? []).ToList();
        if (normalized.Count > 0)
        {
            return normalized;
        }

        return
        [
            new ModelPricingRuleRequest { BillingItem = ModelBillingItems.Input, BillingMode = ModelBillingModes.PerMillionTokens },
            new ModelPricingRuleRequest { BillingItem = ModelBillingItems.Output, BillingMode = ModelBillingModes.PerMillionTokens },
            new ModelPricingRuleRequest { BillingItem = ModelBillingItems.CacheWrite, BillingMode = ModelBillingModes.PerMillionTokens },
            new ModelPricingRuleRequest { BillingItem = ModelBillingItems.CacheRead, BillingMode = ModelBillingModes.PerMillionTokens }
        ];
    }

    private static ModelPricingRule ToPricingRule(Guid planId, ModelPricingRuleRequest rule)
    {
        var billingMode = NormalizeBillingMode(rule.BillingMode);
        ValidateTierRules(billingMode, rule.Tiers, rule.OffPeakEnabled, rule.OffPeakTiers);
        return new ModelPricingRule
        {
            PricingPlanId = planId,
            BillingItem = NormalizeBillingItem(rule.BillingItem),
            BillingMode = billingMode,
            UnitPrice = ValidatePrice(rule.UnitPrice, "unit_price"),
            TiersJson = SerializeTiers(rule.Tiers),
            OffPeakEnabled = rule.OffPeakEnabled,
            OffPeakUnitPrice = ValidatePrice(rule.OffPeakUnitPrice, "off_peak_unit_price"),
            OffPeakTiersJson = SerializeTiers(rule.OffPeakTiers),
            Enabled = rule.Enabled
        };
    }

    // 价格计划的校验必须在写库之前跑完:仓储的 Insert 会立即 SaveChanges,
    // 校验失败若发生在插入之后,会留下一个没有价格的模型,该模型后续请求会静默按 0 成本记账。
    /// <summary>
    /// 校验已提供的计划和规则，未提供计划时不新增定价要求。
    /// </summary>
    private static void ValidatePricingRequest(ModelPricingPlanRequest? request)
    {
        if (request is null)
        {
            return;
        }

        NormalizeCurrency(request.Currency);
        PricingWindowCalendar.NormalizeTimeZoneId(request.TimeZone);
        PricingWindowCalendar.Normalize(request.OffPeakWindows);
        foreach (var rule in NormalizeRules(request.Rules))
        {
            ToPricingRule(Guid.Empty, rule);
        }
    }

    // 阶梯计价校验:峰/谷档位必须至少一档、至少保留一个无上限兜底档(up_to=null),
    // 且最多一个兜底档,否则窗口可能落在任何档位之外而静默按 0 计费。
    private static void ValidateTierRules(
        string billingMode,
        IEnumerable<ModelPricingTierRequest>? tiers,
        bool offPeakEnabled,
        IEnumerable<ModelPricingTierRequest>? offPeakTiers)
    {
        if (billingMode != ModelBillingModes.TieredTokens)
        {
            return;
        }

        ValidateTierList(
            tiers?.Select(tier => new PricingTier { UpTo = tier.UpTo, UnitPrice = tier.UnitPrice }),
            "tiers");
        if (offPeakEnabled)
        {
            ValidateTierList(
                offPeakTiers?.Select(tier => new PricingTier { UpTo = tier.UpTo, UnitPrice = tier.UnitPrice }),
                "off_peak_tiers");
        }
    }

    private static void ValidateTierRules(
        string billingMode,
        IEnumerable<ModelCatalogPricingTierTransfer>? tiers,
        bool offPeakEnabled,
        IEnumerable<ModelCatalogPricingTierTransfer>? offPeakTiers)
    {
        if (billingMode != ModelBillingModes.TieredTokens)
        {
            return;
        }

        ValidateTierList(
            tiers?.Select(tier => new PricingTier { UpTo = tier.UpTo, UnitPrice = tier.UnitPrice }),
            "tiers");
        if (offPeakEnabled)
        {
            ValidateTierList(
                offPeakTiers?.Select(tier => new PricingTier { UpTo = tier.UpTo, UnitPrice = tier.UnitPrice }),
                "off_peak_tiers");
        }
    }

    /// <summary>
    /// 校验阶梯上限与价格，保留非空及唯一无上限档位的既有要求。
    /// </summary>
    private static void ValidateTierList(IEnumerable<PricingTier>? tiers, string fieldName)
    {
        var list = tiers?.ToList() ?? [];
        if (list.Count == 0)
        {
            throw new ArgumentException(
                $"{fieldName} is required when billing_mode is tiered_tokens",
                fieldName);
        }

        var openEnded = list.Count(tier => tier.UpTo is null);
        if (openEnded > 1)
        {
            throw new ArgumentException(
                $"{fieldName} must have at most one unlimited tier (up_to: null)",
                fieldName);
        }

        if (list.Any(tier => tier.UpTo is not null && tier.UpTo <= 0))
        {
            throw new ArgumentException(
                $"{fieldName} up_to must be positive when set",
                fieldName);
        }
    }

    private static string NormalizeBillingItem(string? value)
    {
        var normalized = Normalize(value).ToLowerInvariant();
        return normalized switch
        {
            ModelBillingItems.Input => normalized,
            ModelBillingItems.Output => normalized,
            ModelBillingItems.CacheWrite => normalized,
            ModelBillingItems.CacheRead => normalized,
            _ => throw new ArgumentException("billing_item is invalid", nameof(value))
        };
    }

    private static string NormalizeBillingMode(string? value)
    {
        var normalized = Normalize(value).ToLowerInvariant();
        return normalized switch
        {
            "" => ModelBillingModes.PerMillionTokens,
            ModelBillingModes.PerRequest => normalized,
            ModelBillingModes.PerMillionTokens => normalized,
            ModelBillingModes.TieredTokens => normalized,
            _ => throw new ArgumentException("billing_mode is invalid", nameof(value))
        };
    }

    private static string NormalizeCurrency(string? value)
    {
        var normalized = Normalize(value).ToUpperInvariant();
        return normalized.Length == 0 ? "USD" : normalized;
    }

    private static decimal ValidatePrice(decimal value, string field)
    {
        if (value < 0)
        {
            throw new ArgumentException($"{field} must be a non-negative number", field);
        }

        return value;
    }

    private static string SerializeTiers(IEnumerable<ModelPricingTierRequest>? tiers)
    {
        return JsonSerializer.Serialize((tiers ?? []).Select(tier => new PricingTier
        {
            UpTo = tier.UpTo,
            UnitPrice = ValidatePrice(tier.UnitPrice, "unit_price")
        }).ToList());
    }

}
