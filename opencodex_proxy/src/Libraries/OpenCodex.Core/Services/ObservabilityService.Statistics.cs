using OpenCodex.Core.Domain;
using OpenCodex.Core.Errors;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Observability;
using OpenCodex.CoreBase.Results;

namespace OpenCodex.Core.Services;

public sealed partial class ObservabilityService
{
    private static readonly IReadOnlyDictionary<string, int> StatsRangeGranularity =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["1h"] = 1,
            ["6h"] = 5,
            ["24h"] = 15,
            ["7d"] = 120,
            ["30d"] = 720
        };

    private static readonly IReadOnlyDictionary<string, int> StatsRangeHours =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["1h"] = 1,
            ["6h"] = 6,
            ["24h"] = 24,
            ["7d"] = 24 * 7,
            ["30d"] = 24 * 30
        };

    /// <summary>
    /// 在当前用户范围内组装统计响应，保留汇总、时间序列和分布的原查询顺序。
    /// </summary>
    public ApiOpResult<StatsResponse> ReadStats(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters)
    {
        var (currentUsername, isSuperadmin) = CurrentScope();
        return ApiOpResult<StatsResponse>.Succeed(StatsResponse.From(QueryStats(
            rangeKey,
            startTs,
            endTs,
            ScopedFilters(filters, currentUsername, isSuperadmin))));
    }

    /// <summary>
    /// 查询同一时间窗内的摘要，默认统计排除和显式 request_type 仍由共用过滤负责。
    /// </summary>
    public ApiOpResult<StatsSummaryResponse> ReadStatsSummary(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters)
    {
        var (currentUsername, isSuperadmin) = CurrentScope();
        var resolved = ResolveStatsRange(rangeKey, startTs, endTs);
        var scopedFilters = ScopedFilters(filters, currentUsername, isSuperadmin);
        var baseQuery = CreateStatsQuery(resolved, scopedFilters);

        var summary = QueryStatsSummary(baseQuery, resolved);

        return ApiOpResult<StatsSummaryResponse>.Succeed(StatsSummaryResponse.From(summary));
    }

    /// <summary>
    /// 查询当前用户范围内的完整时间桶序列，保留空桶和精度规则。
    /// </summary>
    public ApiOpResult<IReadOnlyList<StatsPointResponse>> ReadStatsTimeseries(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters)
    {
        var (currentUsername, isSuperadmin) = CurrentScope();
        var resolved = ResolveStatsRange(rangeKey, startTs, endTs);
        var scopedFilters = ScopedFilters(filters, currentUsername, isSuperadmin);
        var query = CreateStatsQuery(resolved, scopedFilters);
        var points = QueryStatsPoints(query, resolved);

        return ApiOpResult<IReadOnlyList<StatsPointResponse>>.Succeed(
            points.Select(StatsPointResponse.From).ToList());
    }

    /// <summary>
    /// 查询模型分布，保留未知模型标签及原前二十项排序。
    /// </summary>
    public ApiOpResult<IReadOnlyList<StatsModelDistributionResponse>> ReadStatsModelDistribution(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters)
    {
        var (currentUsername, isSuperadmin) = CurrentScope();
        var resolved = ResolveStatsRange(rangeKey, startTs, endTs);
        var scopedFilters = ScopedFilters(filters, currentUsername, isSuperadmin);
        var query = CreateStatsQuery(resolved, scopedFilters);
        var distribution = QueryModelDistribution(query);
        return ApiOpResult<IReadOnlyList<StatsModelDistributionResponse>>.Succeed(
            distribution.Select(StatsModelDistributionResponse.From).ToList());
    }

    /// <summary>
    /// 查询错误分布，沿用成功/取消排除条件及渠道、状态分组规则。
    /// </summary>
    public ApiOpResult<IReadOnlyList<ErrorDistributionResponse>> ReadStatsErrorDistribution(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters)
    {
        var (currentUsername, isSuperadmin) = CurrentScope();
        var resolved = ResolveStatsRange(rangeKey, startTs, endTs);
        var scopedFilters = ScopedFilters(filters, currentUsername, isSuperadmin);
        var query = CreateStatsQuery(resolved, scopedFilters);
        var distribution = QueryErrorDistribution(query);
        return ApiOpResult<IReadOnlyList<ErrorDistributionResponse>>.Succeed(
            distribution.Select(ErrorDistributionResponse.From).ToList());
    }

    /// <summary>
    /// 以已解析的半开窗口构造统计查询，owner 范围由调用入口注入，共用原过滤和默认统计口径。
    /// </summary>
    private IQueryable<RequestLog> CreateStatsQuery(
        ResolvedStatsRange resolved,
        IReadOnlyDictionary<string, object?> filters) =>
        ApplyLogFilters(
            _logRepository.TableNoTracking
                .Where(log => log.CreatedAt >= resolved.StartTs && log.CreatedAt < resolved.EndTs),
            filters);

    /// <summary>
    /// 同一查询窗口依次生成曲线、模型分布、错误分布与摘要，不重复解析窗口。
    /// </summary>
    private StatsDto QueryStats(
        string? rangeKey = "1h",
        object? startTs = null,
        object? endTs = null,
        IReadOnlyDictionary<string, object?>? filters = null)
    {
        var resolved = ResolveStatsRange(rangeKey, startTs, endTs);
        var query = CreateStatsQuery(resolved, filters ?? new Dictionary<string, object?>());

        var points = QueryStatsPoints(query, resolved);
        var modelDistribution = QueryModelDistribution(query);
        var errorDistribution = QueryErrorDistribution(query);
        var summary = QueryStatsSummary(query, resolved);
        var usdCnyRate = ResolveUsdCnyRate();

        return new StatsDto(
            resolved.RangeKey,
            TimestampToIso(resolved.StartTs),
            TimestampToIso(resolved.EndTs),
            resolved.GranularityMinutes,
            usdCnyRate,
            summary,
            points,
            modelDistribution,
            errorDistribution);
    }

    /// <summary>
    /// 按现有 SQL 聚合摘要和分币种成本，保留独立成功计数、近期窗口及舍入规则。
    /// </summary>
    private StatsSummaryDto QueryStatsSummary(
        IQueryable<RequestLog> query,
        ResolvedStatsRange resolved)
    {
        var effectiveEndTs = Math.Min(resolved.EndTs, UnixTimeSeconds());
        var recentStartTs = Math.Max(resolved.StartTs, effectiveEndTs - 3600);
        var latestWindowStartTs = Math.Max(
            resolved.StartTs,
            effectiveEndTs - resolved.GranularityMinutes * 60.0);

        // 一次条件聚合取回全部标量，recent / latest 窗口用 CASE WHEN 表达，
        // 避免每个面板各发一条 SQL。GroupBy(_ => 1) 在空表时返回 0 行，
        // FirstOrDefault() 得到 null，回退成全 0 的摘要。
        var row = query
            .GroupBy(_ => 1)
            .Select(g => new
            {
                RequestCount = g.Count(),
                InputTokens = g.Sum(log => (long)log.InputTokens),
                CachedTokens = g.Sum(log => (long)log.CachedTokens),
                OutputTokens = g.Sum(log => (long)log.OutputTokens),
                Cost = g.Sum(log => log.Cost),
                RecentRequestCount = g.Count(log =>
                    log.CreatedAt >= recentStartTs && log.CreatedAt < effectiveEndTs),
                RecentInputTokens = g.Sum(log =>
                    log.CreatedAt >= recentStartTs && log.CreatedAt < effectiveEndTs
                        ? (long)log.InputTokens
                        : 0L),
                RecentCachedTokens = g.Sum(log =>
                    log.CreatedAt >= recentStartTs && log.CreatedAt < effectiveEndTs
                        ? (long)log.CachedTokens
                        : 0L),
                RecentOutputTokens = g.Sum(log =>
                    log.CreatedAt >= recentStartTs && log.CreatedAt < effectiveEndTs
                        ? (long)log.OutputTokens
                        : 0L),
                RecentCost = g.Sum(log =>
                    log.CreatedAt >= recentStartTs && log.CreatedAt < effectiveEndTs
                        ? log.Cost
                        : 0),
                LatestWindowCount = g.Count(log =>
                    log.CreatedAt >= latestWindowStartTs && log.CreatedAt < effectiveEndTs),
                LatestTokens = g.Sum(log =>
                    log.CreatedAt >= latestWindowStartTs && log.CreatedAt < effectiveEndTs
                        ? (long)log.InputTokens + (long)log.OutputTokens
                        : 0L)
            })
            .FirstOrDefault();
        if (row is null)
        {
            return new StatsSummaryDto(
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                0, 0, 0, 0);
        }

        // IsSuccessfulPredicate() 是 Expression<Func<...>>，IGrouping 的 Count 只收
        // Func<...>，表达式树里没法直接复用同一个 predicate，因此 successCount
        // 保留为独立的第 2 条查询，口径不变。
        var successCount = query.Count(IsSuccessfulPredicate());

        // 成本按来源币种分组聚合（低基数，扫描行数与主聚合一致），
        // 再用当前汇率折算成人民币/美元两种口径。单条日志的原始币种成本
        // 仍然保留在 Cost / CostCurrency 中，不参与折算。
        var usdCnyRate = ResolveUsdCnyRate();
        var currencyCosts = query
            .GroupBy(log => log.CostCurrency)
            .Select(g => new
            {
                Currency = g.Key ?? "USD",
                TotalCost = g.Sum(log => log.Cost),
                RecentCost = g.Sum(log =>
                    log.CreatedAt >= recentStartTs && log.CreatedAt < effectiveEndTs
                        ? log.Cost
                        : 0)
            })
            .ToList();

        double cnyCost = 0;
        double usdCost = 0;
        double recentCnyCost = 0;
        double recentUsdCost = 0;
        foreach (var item in currencyCosts)
        {
            if (string.Equals(item.Currency, "CNY", StringComparison.OrdinalIgnoreCase))
            {
                cnyCost += item.TotalCost;
                recentCnyCost += item.RecentCost;
            }
            else
            {
                // 非 CNY（默认 USD）先折算成人民币，再统一除汇率得到美元口径。
                cnyCost += item.TotalCost * usdCnyRate;
                recentCnyCost += item.RecentCost * usdCnyRate;
            }
        }

        usdCost = usdCnyRate > 0 ? cnyCost / usdCnyRate : cnyCost;
        recentUsdCost = usdCnyRate > 0 ? recentCnyCost / usdCnyRate : recentCnyCost;

        return new StatsSummaryDto(
            row.RequestCount,
            successCount,
            row.RecentRequestCount,
            row.InputTokens,
            row.CachedTokens,
            row.OutputTokens,
            row.InputTokens + row.OutputTokens,
            row.RecentInputTokens + row.RecentOutputTokens,
            Math.Round(row.Cost, 6),
            Math.Round(row.RecentCost, 6),
            row.LatestWindowCount > 0
                ? Math.Round((double)row.LatestWindowCount / resolved.GranularityMinutes, 2)
                : 0,
            row.LatestTokens > 0
                ? Math.Round((double)row.LatestTokens / resolved.GranularityMinutes, 2)
                : 0,
            Math.Round(cnyCost, 6),
            Math.Round(usdCost, 6),
            Math.Round(recentCnyCost, 6),
            Math.Round(recentUsdCost, 6));
    }

    /// <summary>
    /// 数据库计算桶号及聚合值，内存仅补齐空桶并组装原 TTFT、缓存与成本指标。
    /// </summary>
    private IReadOnlyList<StatsPointDto> QueryStatsPoints(
        IQueryable<RequestLog> query,
        ResolvedStatsRange resolved)
    {
        var bucketSeconds = resolved.GranularityMinutes * 60.0;
        var bucketCount = Math.Max(
            1,
            (int)Math.Floor((resolved.EndTs - resolved.StartTs + bucketSeconds - 1) / bucketSeconds));

        // 桶号在数据库端计算，SUM/COUNT 全部下推，只把聚合结果拉回内存。
        // Math.Floor 保持 double 语义，避免 (long) 被翻译成 float->bigint 的
        // PostgreSQL 四舍五入（与 SQLite 的截断不一致），到内存侧再转 int。
        var grouped = query
            .GroupBy(log => Math.Floor((log.CreatedAt!.Value - resolved.StartTs) / bucketSeconds))
            .Select(group => new
            {
                Bucket = group.Key,
                Count = group.Count(),
                Cost = group.Sum(log => log.Cost),
                InputTokens = group.Sum(log => (long)log.InputTokens),
                CachedTokens = group.Sum(log => (long)log.CachedTokens),
                OutputTokens = group.Sum(log => (long)log.OutputTokens),
                // 用 double 累加避免大桶内 TTFT 总和溢出 int，且与原内存 Average 的浮点语义一致。
                TtftSum = group.Sum(log => log.TtftMs > 0 ? (double?)log.TtftMs : null),
                TtftCount = group.Count(log => log.TtftMs > 0)
            })
            .ToList();
        var byBucket = grouped.ToDictionary(item => (int)item.Bucket);

        // 每个时间桶按来源币种聚合成本，低基数（USD/CNY），只多一次下推的
        // GROUP BY (bucket, currency)，再折算成人民币/美元口径供前端双币种展示。
        var usdCnyRate = ResolveUsdCnyRate();
        var costByCurrency = query
            .GroupBy(log => new
            {
                Bucket = Math.Floor((log.CreatedAt!.Value - resolved.StartTs) / bucketSeconds),
                Currency = log.CostCurrency
            })
            .Select(g => new
            {
                Bucket = g.Key.Bucket,
                Currency = g.Key.Currency ?? "USD",
                Cost = g.Sum(log => log.Cost)
            })
            .ToList();
        var cnyByBucket = new Dictionary<int, double>();
        var usdByBucket = new Dictionary<int, double>();
        foreach (var item in costByCurrency)
        {
            var bucket = (int)item.Bucket;
            var cost = item.Cost;
            if (string.Equals(item.Currency, "CNY", StringComparison.OrdinalIgnoreCase))
            {
                cnyByBucket.TryGetValue(bucket, out var existing);
                cnyByBucket[bucket] = existing + cost;
                usdByBucket.TryGetValue(bucket, out var existingUsd);
                usdByBucket[bucket] = existingUsd + cost / usdCnyRate;
            }
            else
            {
                cnyByBucket.TryGetValue(bucket, out var existing);
                cnyByBucket[bucket] = existing + cost * usdCnyRate;
                usdByBucket.TryGetValue(bucket, out var existingUsd);
                usdByBucket[bucket] = existingUsd + cost;
            }
        }

        var points = new List<StatsPointDto>(bucketCount);
        for (var index = 0; index < bucketCount; index++)
        {
            var bucketEnd = resolved.StartTs + (index + 1) * bucketSeconds;
            if (!byBucket.TryGetValue(index, out var item))
            {
                // GroupBy 不会产生空桶，这里补零，保证曲线点数完整。
                points.Add(new StatsPointDto(
                    TimestampToIso(bucketEnd),
                    0,
                    0,
                    0,
                    0,
                    null,
                    null,
                    0,
                    cnyByBucket.TryGetValue(index, out var emptyCny) ? emptyCny : 0,
                    usdByBucket.TryGetValue(index, out var emptyUsd) ? emptyUsd : 0));
                continue;
            }

            // TTFT 平均只统计 TtftMs > 0 的请求，与原来的内存 Average 语义一致。
            var avgTtft = item.TtftCount > 0 && item.TtftSum.HasValue
                ? item.TtftSum.Value / (double)item.TtftCount
                : (double?)null;
            var cacheDenominator = item.InputTokens + item.CachedTokens;
            points.Add(new StatsPointDto(
                TimestampToIso(bucketEnd),
                Math.Round(item.Cost, 6),
                item.InputTokens,
                item.CachedTokens,
                item.OutputTokens,
                avgTtft is null ? null : Math.Round(avgTtft.Value, 1),
                cacheDenominator > 0
                    ? Math.Round((double)item.CachedTokens / cacheDenominator, 4)
                    : null,
                item.Count > 0
                    ? Math.Round((double)item.Count / resolved.GranularityMinutes, 2)
                    : 0,
                cnyByBucket.TryGetValue(index, out var cny) ? Math.Round(cny, 6) : 0,
                usdByBucket.TryGetValue(index, out var usd) ? Math.Round(usd, 6) : 0));
        }

        return points;
    }

    private double ResolveUsdCnyRate()
    {
        var rate = _proxySettings.GetDecimal(
            PricingDefaults.UsdCnyRateSettingKey,
            (decimal)PricingDefaults.UsdCnyRate);
        return rate > 0 ? (double)rate : PricingDefaults.UsdCnyRate;
    }

    private List<ModelDistributionDto> QueryModelDistribution(
        IQueryable<RequestLog> query)
    {
        var grouped = query
            .GroupBy(log => new
            {
                Model = log.Model == null || log.Model == "" ? "unknown" : log.Model,
                ChannelId = log.ChannelId
            })
            .Select(group => new
            {
                Model = group.Key.Model ?? "unknown",
                ChannelId = group.Key.ChannelId,
                Count = group.Count()
            })
            .ToList();
        if (grouped.Count == 0)
        {
            return [];
        }

        var channelNames = ReadChannelNames(
            grouped
                .Where(item => item.ChannelId.HasValue)
                .Select(item => item.ChannelId));

        return grouped
            .GroupBy(
                item => FormatModelDistributionLabel(item.Model, item.ChannelId, channelNames),
                StringComparer.Ordinal)
            .Select(group => new ModelDistributionDto(
                group.Key,
                group.Sum(item => item.Count)))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Model, StringComparer.Ordinal)
            .Take(20)
            .ToList();
    }

    private static string FormatModelDistributionLabel(
        string model,
        Guid? channelId,
        IReadOnlyDictionary<Guid, string> channelNames)
    {
        if (!ChannelScopedModelId.TryParse(model, out var scopedChannelId, out var scopedModel)
            || (channelId.HasValue && channelId.Value != scopedChannelId))
        {
            return model;
        }

        if (channelId.HasValue
            && channelNames.TryGetValue(scopedChannelId, out var channelName)
            && !string.IsNullOrWhiteSpace(channelName))
        {
            return $"{channelName.Trim()}/{scopedModel}";
        }

        return scopedModel;
    }

    private List<ErrorDistributionDto> QueryErrorDistribution(
        IQueryable<RequestLog> query)
    {
        var grouped = query
            .Where(log =>
                (log.LifecycleStatus == null || log.LifecycleStatus != ProxyRequestLifecycleStatus.Cancelled)
                && (log.StatusCode == null || log.StatusCode != ProxyHttpStatus.ClientClosedRequest)
                && !(
                    log.LifecycleStatus == ProxyRequestLifecycleStatus.Success
                    || (log.LifecycleStatus == null && log.StatusCode != null && log.StatusCode < 400
                        && (log.Error == null || log.Error == ""))))
            .GroupBy(log => new
            {
                ChannelId = log.ChannelId,
                StatusCode = log.StatusCode ?? 0
            })
            .Select(group => new
            {
                ChannelId = group.Key.ChannelId,
                StatusCode = group.Key.StatusCode,
                Count = group.Count()
            })
            .OrderByDescending(item => item.Count)
            .Take(30)
            .ToList();
        if (grouped.Count == 0)
        {
            return [];
        }

        var channelIds = grouped
            .Where(item => item.ChannelId.HasValue)
            .Select(item => item.ChannelId!.Value)
            .Distinct()
            .ToList();
        var channelNames = ReadChannelNames(channelIds.Select(id => (Guid?)id));

        return grouped
            .Select(item =>
            {
                var channelName = item.ChannelId.HasValue
                    && channelNames.TryGetValue(item.ChannelId.Value, out var name)
                    ? name
                    : "未知渠道";
                return new ErrorDistributionDto(
                    item.ChannelId?.ToString() ?? "",
                    channelName,
                    item.StatusCode,
                    item.Count);
            })
            .ToList();
    }

    private static System.Linq.Expressions.Expression<Func<RequestLog, bool>> IsSuccessfulPredicate()
    {
        return log => log.LifecycleStatus == ProxyRequestLifecycleStatus.Success
            || (log.LifecycleStatus == null && log.StatusCode != null && log.StatusCode < 400
                && (log.Error == null || log.Error == ""));
    }

    /// <summary>
    /// 按预定义或自定义范围求时间窗和粒度，非法或缺省值保留原兼容规则。
    /// </summary>
    private static ResolvedStatsRange ResolveStatsRange(
        string? rangeKey,
        object? startTs,
        object? endTs)
    {
        var normalizedRange = (rangeKey ?? "1h").Trim();
        var now = UnixTimeSeconds();
        if (normalizedRange == "custom")
        {
            var parsedEnd = ParseTimestamp(endTs);
            var parsedStart = ParseTimestamp(startTs);
            var endValue = parsedEnd ?? now;
            var startValue = parsedStart ?? endValue - 3600;
            if (startValue >= endValue)
            {
                startValue = endValue - 3600;
            }

            return new ResolvedStatsRange(
                "custom",
                startValue,
                endValue,
                StatsGranularityForSeconds(endValue - startValue));
        }

        if (!StatsRangeHours.ContainsKey(normalizedRange))
        {
            normalizedRange = "1h";
        }

        var seconds = StatsRangeHours[normalizedRange] * 3600.0;
        return new ResolvedStatsRange(
            normalizedRange,
            now - seconds,
            now,
            StatsRangeGranularity[normalizedRange]);
    }

    private static int StatsGranularityForSeconds(double seconds)
    {
        var minutes = Math.Max(1, seconds / 60);
        const int targetPoints = 72;
        var rawGranularity = Math.Max(1, (int)Math.Floor((minutes + targetPoints - 1) / targetPoints));
        foreach (var choice in new[] { 1, 3, 5, 10, 15, 30, 60, 120, 360, 720, 1440 })
        {
            if (rawGranularity <= choice)
            {
                return choice;
            }
        }

        return 1440;
    }

    private static double? ParseTimestamp(object? value)
    {
        if (IsEmptyLogFilterValue(value) || !TryConvertDouble(value, out var parsed))
        {
            return null;
        }

        if (parsed > 10_000_000_000)
        {
            parsed /= 1000;
        }

        return parsed > 0 ? parsed : null;
    }

    /// <summary>
    /// 保存一次统计查询的范围、起止和粒度，供各聚合共享，不缓存请求结果。
    /// </summary>
    private sealed class ResolvedStatsRange
    {
        public ResolvedStatsRange(string rangeKey, double startTs, double endTs, int granularityMinutes)
        {
            RangeKey = rangeKey;
            StartTs = startTs;
            EndTs = endTs;
            GranularityMinutes = granularityMinutes;
        }

        public string RangeKey { get; }

        public double StartTs { get; }

        public double EndTs { get; }

        public int GranularityMinutes { get; }
    }

}
