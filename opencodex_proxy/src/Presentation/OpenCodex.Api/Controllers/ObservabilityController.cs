using Microsoft.AspNetCore.Mvc;
using OpenCodex.Api.Services;
using OpenCodex.CoreBase.DTOs.Observability;
using OpenCodex.CoreBase.Services;

namespace OpenCodex.Api.Controllers;

public sealed class ObservabilityController : AuthenticatedApiControllerBase
{
    // 统计端点不接受日志时间范围及父日志导航字段，保留原端点的字段边界。
    private const string StatsFilterFields =
        nameof(LogFilterCriteria.RequestId) + "," +
        nameof(LogFilterCriteria.Model) + "," +
        nameof(LogFilterCriteria.UpstreamModel) + "," +
        nameof(LogFilterCriteria.ChannelId) + "," +
        nameof(LogFilterCriteria.OwnerUsername) + "," +
        nameof(LogFilterCriteria.ApiKeyId) + "," +
        nameof(LogFilterCriteria.Path) + "," +
        nameof(LogFilterCriteria.RequestType) + "," +
        nameof(LogFilterCriteria.StatusCode) + "," +
        nameof(LogFilterCriteria.IsStream) + "," +
        nameof(LogFilterCriteria.ClientIp) + "," +
        nameof(LogFilterCriteria.Error) + "," +
        nameof(LogFilterCriteria.RequestStatus) + "," +
        nameof(LogFilterCriteria.ConversationKey) + "," +
        nameof(LogFilterCriteria.ConversationTurnId) + "," +
        nameof(LogFilterCriteria.ConversationWindowId) + "," +
        nameof(LogFilterCriteria.PreviousResponseId);
    private const string OptionFilterFields = StatsFilterFields + "," +
        nameof(LogFilterCriteria.CreatedFrom) + "," + nameof(LogFilterCriteria.CreatedTo);

    private readonly IObservabilityQueryService _observability;

    public ObservabilityController(
        IWorkContext workContext,
        IObservabilityQueryService observability)
        : base(workContext)
    {
        _observability = observability;
    }

    /// <summary>
    /// 查询当前用户可见日志，页码和筛选值沿用字符串契约。
    /// </summary>
    [HttpGet("/logs")]
    public IActionResult Logs(
        [FromQuery(Name = "")] LogFilterCriteria filters,
        string page = "1",
        string page_size = "50")
    {
        RequireUser();
        return Api(_observability.ReadLogsPage(
            page,
            page_size,
            filters));
    }

    /// <summary>
    /// 查询筛选候选项，当前字段的排除由既有查询服务负责。
    /// </summary>
    [HttpGet("/log-filter-options")]
    public IActionResult LogFilterOptions(
        [FromQuery(Name = ""), Bind(OptionFilterFields)] LogFilterCriteria filters,
        string field = "",
        string q = "")
    {
        RequireUser();
        return Api(_observability.ReadLogFilterOption(
            field,
            q,
            filters));
    }

    [HttpGet("/logs/{logId:guid}")]
    public IActionResult LogDetail(Guid logId, string type = "metadata")
    {
        RequireUser();
        return string.Equals(type, "metadata", StringComparison.Ordinal)
            ? Api(_observability.ReadLogById(logId))
            : Api(_observability.ReadLogContentById(logId, type));
    }

    [HttpDelete("/logs")]
    public IActionResult ClearLogs()
    {
        RequireSuperadmin();
        return Api(_observability.ClearLogs());
    }

    /// <summary>
    /// 查询当前用户统计，时间范围和日志筛选字段分别绑定。
    /// </summary>
    [HttpGet("/stats")]
    public IActionResult Stats(
        [FromQuery(Name = ""), Bind(StatsFilterFields)] LogFilterCriteria filters,
        string range = "1h",
        string? start = null,
        string? end = null)
    {
        RequireUser();
        return Api(_observability.ReadStats(
            range,
            start,
            end,
            filters));
    }
    /// <summary>
    /// 查询汇总统计，不接入日志时间和父日志导航字段。
    /// </summary>
    [HttpGet("/stats/summary")]
    public IActionResult StatsSummary(
        [FromQuery(Name = ""), Bind(StatsFilterFields)] LogFilterCriteria filters,
        string range = "1h",
        string? start = null,
        string? end = null)
    {
        RequireUser();
        return Api(_observability.ReadStatsSummary(
            range,
            start,
            end,
            filters));
    }

    /// <summary>
    /// 查询时间序列，保留统计时间范围和筛选边界。
    /// </summary>
    [HttpGet("/stats/timeseries")]
    public IActionResult StatsTimeseries(
        [FromQuery(Name = ""), Bind(StatsFilterFields)] LogFilterCriteria filters,
        string range = "1h",
        string? start = null,
        string? end = null)
    {
        RequireUser();
        return Api(_observability.ReadStatsTimeseries(
            range,
            start,
            end,
            filters));
    }

    /// <summary>
    /// 查询模型分布，沿用统计端点的字段范围。
    /// </summary>
    [HttpGet("/stats/model-distribution")]
    public IActionResult StatsModelDistribution(
        [FromQuery(Name = ""), Bind(StatsFilterFields)] LogFilterCriteria filters,
        string range = "1h",
        string? start = null,
        string? end = null)
    {
        RequireUser();
        return Api(_observability.ReadStatsModelDistribution(
            range,
            start,
            end,
            filters));
    }

    /// <summary>
    /// 查询错误分布，沿用统计端点的字段范围。
    /// </summary>
    [HttpGet("/stats/error-distribution")]
    public IActionResult StatsErrorDistribution(
        [FromQuery(Name = ""), Bind(StatsFilterFields)] LogFilterCriteria filters,
        string range = "1h",
        string? start = null,
        string? end = null)
    {
        RequireUser();
        return Api(_observability.ReadStatsErrorDistribution(
            range,
            start,
            end,
            filters));
    }

    [HttpGet("/monitor/active-channels")]
    public IActionResult MonitorActiveChannels()
    {
        RequireUser();
        return Api(_observability.ReadActiveChannelQueue());
    }

    [HttpGet("/monitor/recent-errors")]
    public IActionResult MonitorRecentErrors()
    {
        RequireUser();
        return Api(_observability.ReadRecentErrors(5));
    }
}
