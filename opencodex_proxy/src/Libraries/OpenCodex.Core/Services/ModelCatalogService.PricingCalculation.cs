using System.Text.Json;
using System.Text.Json.Serialization;
using OpenCodex.Core.Domain;
using OpenCodex.CoreBase.Domain.Models;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    /// <summary>
    /// 复用缓存的定价规则，每请求计算时段和用量，再生成与金额一致的计费快照。
    /// </summary>
    public async Task<ModelPricingCalculationResult> CalculateCostAsync(
        Guid? channelId,
        string? requestModel,
        string? upstreamModel,
        ModelUsageVector usage,
        DateTimeOffset billingInstant)
    {
        // 缓存定价解析(按 channelId + requestModel + upstreamModel),扁平 DTO 规避 PricingResolution 不可序列化的问题。
        // rules 与 provider code 随解析结果一起缓存(失效时机与 plan/provider 完全一致,
        // 见 BumpPricingVersion);usage 计算每请求不同,不可缓存。
        var cached = await ResolvePricingCachedAsync(
            channelId,
            Normalize(requestModel),
            Normalize(upstreamModel));
        if (cached is null || !cached.HasModel || !cached.HasPlan)
        {
            return EmptyCalculation(cached?.Reason ?? "model_not_matched", billingInstant);
        }

        var planId = cached.PlanId!.Value;
        if (cached.Rules is null || cached.Rules.Count == 0)
        {
            return EmptyCalculation("pricing_plan_has_no_rules", billingInstant);
        }

        var rules = cached.Rules;
        var modelInfoId = cached.ModelInfoId;
        var channelModelInfoId = cached.ChannelModelInfoId;
        var modelKey = cached.ModelKey!;
        var matchType = cached.MatchType!;
        var matchPattern = cached.MatchPattern!;
        // 时段判定必须每请求现算:定价缓存 TTL 内可能跨越窗口边界,一旦缓存 phase 就会静默算错。
        // 同一请求只判定一次,四个计费项共用,避免 input 落峰段而 output 落谷段。
        var phase = PricingWindowCalendar.Evaluate(
            cached.TimeZoneId,
            cached.OffPeakWindowsJson,
            billingInstant);
        var total = 0m;
        var snapshotRules = new List<ModelPricingSnapshotRule>();
        foreach (var rule in rules)
        {
            var useOffPeak = phase.IsOffPeak && rule.OffPeakEnabled;
            var quantity = Quantity(rule, usage);
            var unitPrice = useOffPeak ? rule.OffPeakUnitPrice : rule.UnitPrice;
            var tiersJson = useOffPeak ? rule.OffPeakTiersJson : rule.TiersJson;
            var cost = CalculateRuleCost(rule.BillingMode, quantity, unitPrice, tiersJson, usage.InputTokens);
            total += cost;
            snapshotRules.Add(new ModelPricingSnapshotRule(
                rule.BillingItem,
                rule.BillingMode,
                quantity,
                unitPrice,
                cost,
                useOffPeak ? PricingPhases.OffPeak : PricingPhases.Peak));
        }

        var providerCode = cached.ProviderCode;
        var snapshot = new ModelPricingSnapshot(
            cached.Reason,
            cached.PlanCurrency ?? "USD",
            total,
            modelInfoId,
            channelModelInfoId,
            planId,
            providerCode,
            modelKey,
            matchType,
            matchPattern,
            phase.Phase,
            phase.Source,
            ToUnixSeconds(billingInstant),
            phase.TimeZoneId,
            phase.MatchedWindow,
            snapshotRules);
        var snapshotJson = JsonSerializer.Serialize(snapshot);

        return new ModelPricingCalculationResult(
            total,
            cached.PlanCurrency ?? "USD",
            modelInfoId,
            channelModelInfoId,
            planId,
            providerCode,
            modelKey,
            matchType,
            matchPattern,
            cached.Reason,
            phase.Phase,
            phase.Source,
            snapshotJson);
    }

    /// <summary>
    /// 按规则选择请求数或 token 数，普通输入不重复计入缓存写入和读取。
    /// </summary>
    private static int Quantity(CachedPricingRule rule, ModelUsageVector usage)
    {
        if (rule.BillingMode == ModelBillingModes.PerRequest)
        {
            return usage.RequestCount;
        }

        return rule.BillingItem switch
        {
            ModelBillingItems.Input => Math.Max(0, usage.InputTokens - usage.CacheWriteTokens - usage.CacheReadTokens),
            ModelBillingItems.Output => usage.OutputTokens,
            ModelBillingItems.CacheWrite => usage.CacheWriteTokens,
            ModelBillingItems.CacheRead => usage.CacheReadTokens,
            _ => 0
        };
    }

    /// <summary>
    /// 按原计费单位计算单条规则金额，非正用量与未知模式仍采用既有零值规则。
    /// </summary>
    private static decimal CalculateRuleCost(
        string billingMode,
        int quantity,
        decimal unitPrice,
        string tiersJson,
        int contextWindow)
    {
        if (quantity <= 0)
        {
            return 0m;
        }

        return billingMode switch
        {
            ModelBillingModes.PerRequest => quantity * unitPrice,
            ModelBillingModes.PerMillionTokens => quantity * unitPrice / 1_000_000m,
            ModelBillingModes.TieredTokens => CalculateContextWindowTierCost(quantity, contextWindow, tiersJson),
            _ => 0m
        };
    }

    /// <summary>
    /// 用本次请求输入长度选定上下文档位，整段按该档单价计费，不分段累乘。
    /// </summary>
    private static decimal CalculateContextWindowTierCost(int quantity, int contextWindow, string tiersJson)
    {
        var tiers = DeserializeTiers(tiersJson);
        if (tiers.Count == 0)
        {
            return 0m;
        }

        // 档位按 up_to 升序排列,取第一个 up_to >= contextWindow 的档;无上限档(up_to=null)兜底。
        var ordered = tiers.OrderBy(tier => tier.UpTo ?? long.MaxValue).ToList();
        var matched = ordered.FirstOrDefault(tier =>
            tier.UpTo.HasValue && tier.UpTo.Value >= contextWindow);
        matched ??= ordered.FirstOrDefault(tier => !tier.UpTo.HasValue);
        if (matched is null)
        {
            return 0m;
        }

        return quantity * matched.UnitPrice / 1_000_000m;
    }

    /// <summary>
    /// 读取历史档位 JSON；空或无法解析时保留既有空档位语义。
    /// </summary>
    private static List<PricingTier> DeserializeTiers(string tiersJson)
    {
        if (string.IsNullOrWhiteSpace(tiersJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<PricingTier>>(tiersJson, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 未匹配模型、计划或规则时返回约定零金额和同一原因的快照。
    /// </summary>
    private static ModelPricingCalculationResult EmptyCalculation(
        string resolution,
        DateTimeOffset billingInstant)
    {
        var snapshot = new ModelPricingSnapshot(
            resolution,
            "USD",
            0m,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            PricingPhases.Peak,
            PricingPhaseSources.Disabled,
            ToUnixSeconds(billingInstant),
            string.Empty,
            null,
            []);
        return new ModelPricingCalculationResult(
            0m,
            "USD",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            resolution,
            PricingPhases.Peak,
            PricingPhaseSources.Disabled,
            JsonSerializer.Serialize(snapshot));
    }

    private static double ToUnixSeconds(DateTimeOffset value)
    {
        return value.ToUnixTimeMilliseconds() / 1000.0;
    }

    private sealed class PricingTier
    {
        [JsonPropertyName("up_to")]
        public long? UpTo { get; set; }

        [JsonPropertyName("unit_price")]
        public decimal UnitPrice { get; set; }
    }
    /// <summary>
    /// 先选择渠道覆盖计划，再尝试全局模型计划，保留请求与上游模型的匹配原因。
    /// </summary>
    private PricingResolution ResolvePricing(
        Guid? channelId,
        string requestModel,
        string? upstreamModel)
    {
        var actualRequestModel = Normalize(requestModel);
        var actualUpstreamModel = Normalize(upstreamModel);
        if (actualRequestModel.Length == 0 && actualUpstreamModel.Length == 0)
        {
            return new PricingResolution("model_not_matched");
        }

        if (channelId.HasValue)
        {
            var channelMatch = ResolveChannelModelMatch(
                channelId.Value,
                actualRequestModel,
                actualUpstreamModel);
            if (channelMatch is not null)
            {
                var channelPlan = FindPlanForChannelModel(channelMatch.Model.Id, channelId.Value);
                if (channelPlan is not null)
                {
                    var usedUpstreamFallback = actualRequestModel.Length > 0
                        && channelMatch.MatchedByUpstream
                        && !string.Equals(
                            actualRequestModel,
                            actualUpstreamModel,
                            StringComparison.OrdinalIgnoreCase);
                    return new PricingResolution(
                        channelMatch.Model,
                        channelPlan,
                        usedUpstreamFallback
                            ? "channel_model_override_upstream_fallback"
                            : "channel_model_override",
                        channelMatch.MatchedPattern);
                }
            }
        }

        var globalModel = ResolveGlobalModelWithFallback(
            actualRequestModel,
            actualUpstreamModel,
            out var globalMatchModel,
            out var globalUsedUpstreamFallback);
        if (globalModel is not null)
        {
            return new PricingResolution(
                globalModel,
                FindPlanForModel(globalModel.Id),
                globalUsedUpstreamFallback
                    ? "global_model_match_upstream_fallback"
                    : "global_model_match",
                ResolveGlobalModelMatchPattern(globalModel, globalMatchModel));
        }

        return new PricingResolution("model_not_matched");
    }

    /// <summary>
    /// 选择模型最新的有效全局计划，排除渠道私有计划。
    /// </summary>
    private ModelPricingPlan? FindPlanForModel(Guid modelInfoId)
    {
        return _plans.TableNoTracking
            .Where(plan => plan.ModelInfoId == modelInfoId
                && plan.ChannelModelInfoId == null
                && plan.ChannelId == null
                && plan.Enabled)
            .OrderByDescending(plan => plan.UpdatedAt)
            .FirstOrDefault();
    }

    /// <summary>
    /// 选择指定渠道模型的最新有效计划，不混入其他渠道。
    /// </summary>
    private ModelPricingPlan? FindPlanForChannelModel(Guid channelModelInfoId, Guid channelId)
    {
        return _plans.TableNoTracking
            .Where(plan => plan.ChannelModelInfoId == channelModelInfoId
                && plan.ChannelId == channelId
                && plan.Enabled)
            .OrderByDescending(plan => plan.UpdatedAt)
            .FirstOrDefault();
    }

    /// <summary>
    /// 保存本次模型与计划选择结果及原因，缓存 DTO 由缓存职责生成。
    /// </summary>
    private sealed class PricingResolution
    {
        public PricingResolution(
            ModelInfo model,
            ModelPricingPlan? plan,
            string reason,
            string? matchPattern = null)
        {
            Model = model;
            Plan = plan;
            Reason = reason;
            MatchPattern = matchPattern ?? model.MatchPattern;
        }

        public PricingResolution(
            ChannelModelInfo model,
            ModelPricingPlan? plan,
            string reason,
            string? matchPattern = null)
        {
            ChannelModel = model;
            Plan = plan;
            Reason = reason;
            MatchPattern = matchPattern ?? model.MatchPattern;
        }

        public PricingResolution(string reason)
        {
            Reason = reason;
            MatchPattern = string.Empty;
        }

        public ModelInfo? Model { get; }

        public ChannelModelInfo? ChannelModel { get; }

        public ModelPricingPlan? Plan { get; }

        public string Reason { get; }

        public bool HasModel => Model is not null || ChannelModel is not null;

        public Guid ProviderId => ChannelModel?.ProviderId ?? Model!.ProviderId;

        public string ModelKey => ChannelModel?.ModelKey ?? Model!.ModelKey;

        public string MatchType => ChannelModel?.MatchType ?? Model!.MatchType;

        public string MatchPattern { get; }
    }


}
