using OpenCodex.CoreBase.DTOs.Observability;
using OpenCodex.CoreBase.Results;

namespace OpenCodex.CoreBase.Services;

/// <summary>
/// 定义后台观测数据服务。
/// </summary>
public interface IObservabilityService
{
    /// <summary>
    /// 读取请求日志分页数据。
    /// </summary>
    /// <param name="page">页码请求值。</param>
    /// <param name="pageSize">每页数量请求值。</param>
    /// <param name="filters">日志筛选条件。</param>
    /// <returns>请求日志分页结果。</returns>
    ApiOpResult<LogsPageResponse> ReadLogsPage(
        object? page,
        object? pageSize,
        IReadOnlyDictionary<string, object?> filters);

    /// <summary>
    /// 读取指定日志筛选字段的可选值。
    /// </summary>
    /// <param name="field">筛选字段名称。</param>
    /// <param name="query">筛选值查询内容。</param>
    /// <param name="filters">已有筛选条件。</param>
    /// <returns>筛选字段可选值结果。</returns>
    ApiOpResult<IReadOnlyDictionary<string, object>> ReadLogFilterOption(
        string field,
        object? query,
        IReadOnlyDictionary<string, object?> filters);

    /// <summary>
    /// 读取指定日志详情。
    /// </summary>
    /// <param name="logId">日志标识。</param>
    /// <returns>日志详情结果。</returns>
   ApiOpResult<LogDetailResponse> ReadLogById(
        Guid logId);

    ApiOpResult<LogDetailContentResponse> ReadLogContentById(Guid logId, string type);

    /// <summary>
    /// 读取统计数据。
    /// </summary>
    /// <param name="rangeKey">统计范围键。</param>
    /// <param name="startTs">自定义开始时间戳。</param>
    /// <param name="endTs">自定义结束时间戳。</param>
    /// <param name="filters">日志筛选条件。</param>
    /// <returns>统计数据结果。</returns>
    ApiOpResult<StatsResponse> ReadStats(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters);

    /// <summary>
    /// 读取当前请求队列快照。
    /// </summary>
    /// <returns>当前正在处理请求的渠道聚合结果。</returns>
    ApiOpResult<ActiveChannelQueueResponse> ReadActiveChannelQueue();

    /// <summary>
    /// 读取最近错误请求的摘要列表。
    /// </summary>
    /// <param name="limit">返回条数上限。</param>
    /// <returns>最近错误请求摘要列表结果。</returns>
    ApiOpResult<IReadOnlyList<RecentErrorItemResponse>> ReadRecentErrors(
        int limit);

    /// <summary>
    /// 清除全部请求日志、Web Search 续传记录及其关联详情和流式行记录。
    /// </summary>
    /// <returns>清除操作结果，载荷为已删除的记录总数。</returns>
    ApiOpResult<ClearLogsResponse> ClearLogs();

    /// <summary>
    /// 读取统计摘要（只走数据库聚合，不物化全量日志）。
    /// </summary>
    ApiOpResult<StatsSummaryResponse> ReadStatsSummary(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters);

    /// <summary>
    /// 读取统计时间序列（曲线）。
    /// </summary>
    ApiOpResult<IReadOnlyList<StatsPointResponse>> ReadStatsTimeseries(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters);

    /// <summary>
    /// 读取模型分布统计。
    /// </summary>
    ApiOpResult<IReadOnlyList<StatsModelDistributionResponse>> ReadStatsModelDistribution(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters);

    /// <summary>
    /// 读取错误分布统计。
    /// </summary>
    ApiOpResult<IReadOnlyList<ErrorDistributionResponse>> ReadStatsErrorDistribution(
        string rangeKey,
        object? startTs,
        object? endTs,
        IReadOnlyDictionary<string, object?> filters);
}
