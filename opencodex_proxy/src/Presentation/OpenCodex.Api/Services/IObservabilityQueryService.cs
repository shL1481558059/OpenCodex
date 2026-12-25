using Microsoft.AspNetCore.Mvc;
using OpenCodex.CoreBase.Results;
using OpenCodex.CoreBase.DTOs.Observability;

namespace OpenCodex.Api.Services;

/// <summary>
/// 观测数据查询服务：统一把日志/统计过滤参数转换成筛选字典。
/// </summary>
public interface IObservabilityQueryService
{
    ApiOpResult<LogsPageResponse> ReadLogsPage(
        string page,
        string pageSize,
        LogFilterCriteria criteria);

    ApiOpResult<IReadOnlyDictionary<string, object>> ReadLogFilterOption(
        string field,
        string q,
        LogFilterCriteria criteria);

    ApiOpResult<LogDetailResponse> ReadLogById(Guid logId);

    ApiOpResult<LogDetailContentResponse> ReadLogContentById(Guid logId, string type);

    ApiOpResult<ActiveChannelQueueResponse> ReadActiveChannelQueue();

    ApiOpResult<IReadOnlyList<RecentErrorItemResponse>> ReadRecentErrors(int limit);

    ApiOpResult<ClearLogsResponse> ClearLogs();

    ApiOpResult<StatsResponse> ReadStats(
        string range,
        string? start,
        string? end,
        LogFilterCriteria criteria);

    ApiOpResult<StatsSummaryResponse> ReadStatsSummary(
        string range,
        string? start,
        string? end,
        LogFilterCriteria criteria);

    ApiOpResult<IReadOnlyList<StatsPointResponse>> ReadStatsTimeseries(
        string range,
        string? start,
        string? end,
        LogFilterCriteria criteria);

    ApiOpResult<IReadOnlyList<StatsModelDistributionResponse>> ReadStatsModelDistribution(
        string range,
        string? start,
        string? end,
        LogFilterCriteria criteria);

    ApiOpResult<IReadOnlyList<ErrorDistributionResponse>> ReadStatsErrorDistribution(
        string range,
        string? start,
        string? end,
        LogFilterCriteria criteria);
}

/// <summary>
/// API 层日志/统计筛选条件，显式绑定既有 snake_case query 名称，不提前解析字符串值。
/// </summary>
public sealed class LogFilterCriteria
{
    [FromQuery(Name = "request_id")]
    public string? RequestId { get; init; }
    [FromQuery(Name = "model")]
    public string? Model { get; init; }
    [FromQuery(Name = "upstream_model")]
    public string? UpstreamModel { get; init; }
    [FromQuery(Name = "channel_id")]
    public string? ChannelId { get; init; }
    [FromQuery(Name = "owner_username")]
    public string? OwnerUsername { get; init; }
    [FromQuery(Name = "api_key_id")]
    public string? ApiKeyId { get; init; }
    [FromQuery(Name = "path")]
    public string? Path { get; init; }
    [FromQuery(Name = "request_type")]
    public string? RequestType { get; init; }
    [FromQuery(Name = "status_code")]
    public string? StatusCode { get; init; }
    [FromQuery(Name = "is_stream")]
    public string? IsStream { get; init; }
    [FromQuery(Name = "client_ip")]
    public string? ClientIp { get; init; }
    [FromQuery(Name = "error")]
    public string? Error { get; init; }
    [FromQuery(Name = "request_status")]
    public string? RequestStatus { get; init; }
    [FromQuery(Name = "created_from")]
    public string? CreatedFrom { get; init; }
    [FromQuery(Name = "created_to")]
    public string? CreatedTo { get; init; }
    [FromQuery(Name = "conversation_key")]
    public string? ConversationKey { get; init; }
    [FromQuery(Name = "conversation_turn_id")]
    public string? ConversationTurnId { get; init; }
    [FromQuery(Name = "conversation_window_id")]
    public string? ConversationWindowId { get; init; }
    [FromQuery(Name = "previous_response_id")]
    public string? PreviousResponseId { get; init; }
    [FromQuery(Name = "parent_request_log_id")]
    public string? ParentRequestLogId { get; init; }
}
