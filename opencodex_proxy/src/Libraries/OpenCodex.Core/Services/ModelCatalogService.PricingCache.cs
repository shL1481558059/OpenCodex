using System.Threading;
using OpenCodex.CoreBase.Caching;
using StackExchange.Redis;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    private static readonly TimeSpan PricingCacheTtl = TimeSpan.FromSeconds(60);

    private static int _localPricingVersion;
    private static int _lastKnownRedisPricingVersion;
    private static int _pendingRedisPricingVersionBump;

    /// <summary>
    /// 按当前版本缓存模型与计划解析，缓存键包含渠道、请求模型和上游模型，不缓存请求用量。
    /// </summary>
    private async Task<CachedPricingResolution?> ResolvePricingCachedAsync(
        Guid? channelId,
        string requestModel,
        string? upstreamModel)
    {
        var versions = await GetPricingVersionsAsync();
        return await _cache.GetOrCreateAsync(
            CacheKeys.PricingContext(
                versions.RedisVersion,
                versions.LocalVersion,
                channelId,
                requestModel,
                upstreamModel),
            () => Task.FromResult(ToCached(ResolvePricing(channelId, requestModel, upstreamModel))),
            PricingCacheTtl);
    }

    /// <summary>
    /// 获取全局与本地版本，Redis 恢复后补交待处理失效；读取失败沿用原观察值。
    /// </summary>
    private async Task<(int RedisVersion, int LocalVersion)> GetPricingVersionsAsync()
    {
        var redisVersion = Volatile.Read(ref _lastKnownRedisPricingVersion);
        if (_redis is not null && _redis.IsAvailable)
        {
            var db = _redis.GetDatabase();
            if (db is not null)
            {
                var pendingBump = Interlocked.Exchange(ref _pendingRedisPricingVersionBump, 0);
                try
                {
                    var observedRedisVersion = pendingBump > 0
                        ? checked((int)await db.StringIncrementAsync(PricingVersionKey))
                        : await ReadRedisPricingVersionAsync(db);
                    redisVersion = AdvanceLastKnownRedisPricingVersionTo(observedRedisVersion);
                }
                catch (RedisException)
                {
                    if (pendingBump > 0)
                    {
                        Interlocked.Exchange(ref _pendingRedisPricingVersionBump, 1);
                    }
                }
            }
        }

        return (redisVersion, Volatile.Read(ref _localPricingVersion));
    }

    private static async Task<int> ReadRedisPricingVersionAsync(IDatabase db)
    {
        var value = await db.StringGetAsync(PricingVersionKey);
        return value.HasValue ? (int)value : 0;
    }

    internal static readonly string PricingVersionKey = "pricing:version";

    internal static int BumpLocalPricingVersion()
    {
        return Interlocked.Increment(ref _localPricingVersion);
    }

    /// <summary>
    /// 并发观察只能推进已知 Redis 版本，迟到的较旧读取不能倒退缓存代次。
    /// </summary>
    private static int AdvanceLastKnownRedisPricingVersionTo(int version)
    {
        var current = Volatile.Read(ref _lastKnownRedisPricingVersion);
        while (current < version)
        {
            var observed = Interlocked.CompareExchange(
                ref _lastKnownRedisPricingVersion,
                version,
                current);
            if (observed == current)
            {
                return version;
            }

            current = observed;
        }

        return current;
    }

    /// <summary>
    /// 先失效本进程，再推进 Redis；暂时失败时保留待补标志，不改变原缓存策略。
    /// </summary>
    private void BumpPricingVersion()
    {
        BumpLocalPricingVersion();
        if (_redis is not null && _redis.IsAvailable)
        {
            var db = _redis.GetDatabase();
            if (db is not null)
            {
                Interlocked.Exchange(ref _pendingRedisPricingVersionBump, 0);
                try
                {
                    var redisVersion = checked((int)db.StringIncrement(PricingVersionKey));
                    AdvanceLastKnownRedisPricingVersionTo(redisVersion);
                    return;
                }
                catch (RedisException)
                {
                    // 本次变更已由进程内版本隔离，Redis 恢复后补一次全局失效。
                }
            }
        }

        if (_redis is not null)
        {
            Interlocked.Exchange(ref _pendingRedisPricingVersionBump, 1);
        }
    }

    /// <summary>
    /// 将已选中的模型和计划投影为缓存 DTO，同时加载同一计划的有效规则和供应商代码。
    /// </summary>
    private CachedPricingResolution ToCached(PricingResolution resolution)
    {
        var hasModel = resolution.HasModel;
        var providerCode = hasModel ? LoadProviderCode(resolution.ProviderId) : null;
        var rules = resolution.Plan is null
            ? null
            : LoadEnabledRules(resolution.Plan.Id);
        return new CachedPricingResolution(
            hasModel,
            resolution.Plan is not null,
            resolution.Plan?.Id,
            resolution.Plan?.Currency,
            resolution.Plan?.TimeZoneId ?? string.Empty,
            resolution.Plan?.OffPeakWindowsJson ?? "[]",
            hasModel ? resolution.ProviderId : null,
            providerCode,
            resolution.Model?.Id,
            resolution.ChannelModel?.Id,
            rules,
            hasModel ? resolution.ModelKey : null,
            hasModel ? resolution.MatchType : null,
            hasModel ? resolution.MatchPattern : null,
            resolution.Reason);
    }

    private string? LoadProviderCode(Guid providerId)
    {
        return _providers.TableNoTracking
            .Where(provider => provider.Id == providerId)
            .Select(provider => provider.Code)
            .FirstOrDefault();
    }

    /// <summary>
    /// 按已有查询顺序读取有效规则，无规则时保留空解析结果。
    /// </summary>
    private IReadOnlyList<CachedPricingRule>? LoadEnabledRules(Guid planId)
    {
        var rules = _rules.TableNoTracking
            .Where(rule => rule.PricingPlanId == planId && rule.Enabled)
            .Select(rule => new CachedPricingRule(
                rule.BillingItem,
                rule.BillingMode,
                rule.UnitPrice,
                rule.TiersJson,
                rule.OffPeakEnabled,
                rule.OffPeakUnitPrice,
                rule.OffPeakTiersJson))
            .ToList();
        return rules.Count == 0 ? null : rules;
    }

    /// <summary>
    /// 缓存模型匹配、定价计划与规则事实；请求时段和用量在计算阶段求值。
    /// </summary>
    private sealed record CachedPricingResolution(
        bool HasModel,
        bool HasPlan,
        Guid? PlanId,
        string? PlanCurrency,
        string TimeZoneId,
        string OffPeakWindowsJson,
        Guid? ProviderId,
        string? ProviderCode,
        Guid? ModelInfoId,
        Guid? ChannelModelInfoId,
        IReadOnlyList<CachedPricingRule>? Rules,
        string? ModelKey,
        string? MatchType,
        string? MatchPattern,
        string Reason);

    private sealed record CachedPricingRule(
        string BillingItem,
        string BillingMode,
        decimal UnitPrice,
        string TiersJson,
        bool OffPeakEnabled,
        decimal OffPeakUnitPrice,
        string OffPeakTiersJson);

}
