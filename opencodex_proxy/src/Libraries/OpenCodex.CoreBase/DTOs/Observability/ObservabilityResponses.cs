using System.Text.Json.Serialization;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.Domain.Proxy;

namespace OpenCodex.CoreBase.DTOs.Observability;

/// <summary>
/// 表示请求日志分页响应。
/// </summary>
public sealed class LogsPageResponse
{
    /// <summary>
    /// 初始化请求日志分页响应。
    /// </summary>
    /// <param name="events">日志事件列表。</param>
    /// <param name="total">符合条件的日志总数。</param>
    /// <param name="page">当前页码。</param>
    /// <param name="pageSize">每页数量。</param>
    public LogsPageResponse(IReadOnlyList<LogEventResponse> events, int total, int page, int pageSize)
    {
        Events = events;
        Total = total;
        Page = page;
        PageSize = pageSize;
    }

    /// <summary>
    /// 获取日志事件列表。
    /// </summary>
    [JsonPropertyName("events")]
    public IReadOnlyList<LogEventResponse> Events { get; }

    /// <summary>
    /// 获取符合条件的日志总数。
    /// </summary>
    [JsonPropertyName("total")]
    public int Total { get; }

    /// <summary>
    /// 获取当前页码。
    /// </summary>
    [JsonPropertyName("page")]
    public int Page { get; }

    /// <summary>
    /// 获取每页数量。
    /// </summary>
    [JsonPropertyName("page_size")]
    public int PageSize { get; }

    /// <summary>
    /// 根据日志分页数据创建响应对象。
    /// </summary>
    /// <param name="page">日志分页数据。</param>
    /// <returns>请求日志分页响应。</returns>
    public static LogsPageResponse From(
        RequestLogPageDto page,
        IReadOnlyDictionary<Guid, string>? apiKeyNames = null,
        IReadOnlyDictionary<Guid, string>? channelNames = null)
    {
        return new LogsPageResponse(
            page.Events.Select(log => LogEventResponse.From(log, apiKeyNames, channelNames)).ToList(),
            page.Total,
            page.Page,
            page.PageSize);
    }
}

/// <summary>
/// 表示请求日志筛选中的访问密钥选项。
/// </summary>
public sealed class LogApiKeyFilterOption
{
    /// <summary>
    /// 初始化 <see cref="LogApiKeyFilterOption"/> 类的新实例。
    /// </summary>
    /// <param name="id">访问密钥标识。</param>
    /// <param name="name">访问密钥显示名称。</param>
    public LogApiKeyFilterOption(Guid id, string? name)
    {
        Id = id;
        Name = name;
    }

    /// <summary>
    /// 获取访问密钥标识。
    /// </summary>
    [JsonPropertyName("id")]
    public Guid Id { get; }

    /// <summary>
    /// 获取访问密钥显示名称。
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; }
}

/// <summary>
/// 表示请求日志列表中的单条事件。
/// </summary>
public sealed class LogEventResponse
{
    /// <summary>
    /// 初始化请求日志列表中的单条事件。
    /// </summary>
    /// <param name="id">日志标识。</param>
    /// <param name="requestId">请求标识。</param>
    /// <param name="createdAt">创建时间戳。</param>
    /// <param name="processingStartedAt">请求进入处理状态的时间戳。</param>
    /// <param name="completedAt">请求完成时间戳。</param>
    /// <param name="processingStartedAt">请求进入处理状态的时间戳。</param>
    /// <param name="completedAt">请求完成时间戳。</param>
    /// <param name="method">请求方法。</param>
    /// <param name="path">请求路径。</param>
    /// <param name="clientIp">客户端地址。</param>
    /// <param name="model">请求模型。</param>
    /// <param name="upstreamModel">上游模型。</param>
    /// <param name="channelId">通道标识。</param>
    /// <param name="requestType">请求日志类型。</param>
    /// <param name="parentRequestLogId">父请求日志标识。</param>
    /// <param name="isStream">是否为流式请求的数值标记。</param>
    /// <param name="ttftMs">首字耗时毫秒数。</param>
    /// <param name="durationMs">总耗时毫秒数。</param>
    /// <param name="statusCode">响应状态码。</param>
    /// <param name="inputTokens">输入令牌数。</param>
    /// <param name="cachedTokens">缓存令牌数。</param>
    /// <param name="outputTokens">输出令牌数。</param>
    /// <param name="cost">请求成本。</param>
    /// <param name="ownerUsername">所属用户名。</param>
    /// <param name="apiKeyId">访问密钥标识。</param>
    /// <param name="apiKeyName">访问密钥显示名称。</param>
    /// <param name="channelName">通道显示名称。</param>
    /// <param name="error">错误消息。</param>
    /// <param name="requestStatus">请求状态。</param>
    public LogEventResponse(
        Guid id,
        string? requestId,
        double? createdAt,
        double? processingStartedAt,
        double? completedAt,
        string? method,
        string? path,
        string? clientIp,
        string? model,
        string? upstreamModel,
        string? channelId,
        string requestType,
        Guid? parentRequestLogId,
        int isStream,
        int? ttftMs,
        int? durationMs,
        int? statusCode,
        int inputTokens,
        int cachedTokens,
        int outputTokens,
        double cost,
        string? ownerUsername,
        Guid? apiKeyId,
        string? apiKeyName,
       string? channelName,
       string? error,
        string requestStatus,
        string displayRequestStatus,
        int attemptCount,
        int failedAttemptCount,
        string? conversationKey,
        string? conversationTurnId,
        string? conversationWindowId,
        string? previousResponseId,
        string? costCurrency = null,
        string? pricingPhase = null,
        string? upstreamResponseModel = null)
    {
        Id = id;
        RequestId = requestId;
        CreatedAt = createdAt;
        ProcessingStartedAt = processingStartedAt;
        CompletedAt = completedAt;
        Method = method;
        Path = path;
        ClientIp = clientIp;
        Model = model;
        UpstreamModel = upstreamModel;
        ChannelId = channelId;
        RequestType = requestType;
        ParentRequestLogId = parentRequestLogId;
        IsStream = isStream;
        TtftMs = ttftMs;
        DurationMs = durationMs;
        StatusCode = statusCode;
        InputTokens = inputTokens;
        CachedTokens = cachedTokens;
        OutputTokens = outputTokens;
        Cost = cost;
        CostCurrency = costCurrency ?? string.Empty;
        OwnerUsername = ownerUsername;
        ApiKeyId = apiKeyId;
        ApiKeyName = apiKeyName;
        ChannelName = channelName;
        Error = error;
        RequestStatus = requestStatus;
        DisplayRequestStatus = displayRequestStatus;
        AttemptCount = attemptCount;
        FailedAttemptCount = failedAttemptCount;
        ConversationKey = conversationKey;
        ConversationTurnId = conversationTurnId;
        ConversationWindowId = conversationWindowId;
        PreviousResponseId = previousResponseId;
        PricingPhase = pricingPhase;
        UpstreamResponseModel = upstreamResponseModel;
    }

    /// <summary>
    /// 获取日志标识。
    /// </summary>
    [JsonPropertyName("id")]
    public Guid Id { get; }

    /// <summary>
    /// 获取请求标识。
    /// </summary>
    [JsonPropertyName("request_id")]
    public string? RequestId { get; }

    /// <summary>
    /// 获取创建时间戳。
    /// </summary>
    [JsonPropertyName("created_at")]
    public double? CreatedAt { get; }

    /// <summary>
    /// 获取请求进入处理状态的时间戳。
    /// </summary>
    [JsonPropertyName("processing_started_at")]
    public double? ProcessingStartedAt { get; }

    /// <summary>
    /// 获取请求完成时间戳。
    /// </summary>
    [JsonPropertyName("completed_at")]
    public double? CompletedAt { get; }

    /// <summary>
    /// 获取请求方法。
    /// </summary>
    [JsonPropertyName("method")]
    public string? Method { get; }

    /// <summary>
    /// 获取请求路径。
    /// </summary>
    [JsonPropertyName("path")]
    public string? Path { get; }

    /// <summary>
    /// 获取客户端地址。
    /// </summary>
    [JsonPropertyName("client_ip")]
    public string? ClientIp { get; }

    /// <summary>
    /// 获取请求模型。
    /// </summary>
    [JsonPropertyName("model")]
    public string? Model { get; }

    /// <summary>
    /// 获取上游模型。
    /// </summary>
    [JsonPropertyName("upstream_model")]
    public string? UpstreamModel { get; }

    /// <summary>
    /// 获取上游响应体中的模型 id；缺失时为 null。
    /// </summary>
    [JsonPropertyName("upstream_response_model")]
    public string? UpstreamResponseModel { get; }

    /// <summary>
    /// 获取通道标识。
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; }

    /// <summary>
    /// 获取请求日志类型。
    /// </summary>
    [JsonPropertyName("request_type")]
    public string RequestType { get; }

    /// <summary>
    /// 获取父请求日志标识。
    /// </summary>
    [JsonPropertyName("parent_request_log_id")]
    public Guid? ParentRequestLogId { get; }

    [JsonPropertyName("conversation_key")]
    public string? ConversationKey { get; }

    [JsonPropertyName("conversation_turn_id")]
    public string? ConversationTurnId { get; }

    [JsonPropertyName("conversation_window_id")]
    public string? ConversationWindowId { get; }

    [JsonPropertyName("previous_response_id")]
    public string? PreviousResponseId { get; }

    /// <summary>
    /// 获取是否为流式请求的数值标记。
    /// </summary>
    [JsonPropertyName("is_stream")]
    public int IsStream { get; }

    /// <summary>
    /// 获取首字耗时毫秒数。
    /// </summary>
    [JsonPropertyName("ttft_ms")]
    public int? TtftMs { get; }

    /// <summary>
    /// 获取总耗时毫秒数。
    /// </summary>
    [JsonPropertyName("duration_ms")]
    public int? DurationMs { get; }

    /// <summary>
    /// 获取响应状态码。
    /// </summary>
    [JsonPropertyName("status_code")]
    public int? StatusCode { get; }

    /// <summary>
    /// 获取输入令牌数。
    /// </summary>
    [JsonPropertyName("input_tokens")]
    public int InputTokens { get; }

    /// <summary>
    /// 获取缓存令牌数。
    /// </summary>
    [JsonPropertyName("cached_tokens")]
    public int CachedTokens { get; }

    /// <summary>
    /// 获取输出令牌数。
    /// </summary>
    [JsonPropertyName("output_tokens")]
    public int OutputTokens { get; }

    /// <summary>
    /// 获取请求成本。
    /// </summary>
    [JsonPropertyName("cost")]
    public double Cost { get; }

    /// <summary>
    /// 获取成本币种。
    /// </summary>
    [JsonPropertyName("cost_currency")]
    public string CostCurrency { get; }

    /// <summary>
    /// 获取计费时段：peak / off_peak；价格计划未启用峰谷时为 null。
    /// </summary>
    [JsonPropertyName("pricing_phase")]
    public string? PricingPhase { get; }

    /// <summary>
    /// 获取所属用户名。
    /// </summary>
    [JsonPropertyName("owner_username")]
    public string? OwnerUsername { get; }

    /// <summary>
    /// 获取访问密钥标识。
    /// </summary>
    [JsonPropertyName("api_key_id")]
    public Guid? ApiKeyId { get; }

    /// <summary>
    /// 获取访问密钥显示名称。
    /// </summary>
    [JsonPropertyName("api_key_name")]
    public string? ApiKeyName { get; }

    /// <summary>
    /// 获取通道显示名称。
    /// </summary>
    [JsonPropertyName("channel_name")]
    public string? ChannelName { get; }

    /// <summary>
    /// 获取错误消息。
    /// </summary>
    [JsonPropertyName("error")]
    public string? Error { get; }

    /// <summary>
    /// 获取请求状态。
    /// </summary>
    [JsonPropertyName("request_status")]
    public string RequestStatus { get; }

    /// <summary>
    /// 获取用于展示的请求状态（如 success_with_retry）。
    /// </summary>
    [JsonPropertyName("display_request_status")]
    public string DisplayRequestStatus { get; }

    /// <summary>
    /// 获取该主请求下的渠道尝试次数。
    /// </summary>
    [JsonPropertyName("attempt_count")]
    public int AttemptCount { get; }

    /// <summary>
    /// 获取该主请求下失败的渠道尝试次数。
    /// </summary>
    [JsonPropertyName("failed_attempt_count")]
    public int FailedAttemptCount { get; }

    /// <summary>
    /// 根据日志事件数据创建响应对象。
    /// </summary>
    /// <param name="log">日志事件数据。</param>
    /// <returns>请求日志列表事件响应。</returns>
    public static LogEventResponse From(
        RequestLogEventDto log,
        IReadOnlyDictionary<Guid, string>? apiKeyNames = null,
        IReadOnlyDictionary<Guid, string>? channelNames = null)
    {
        return new LogEventResponse(
            log.Id,
            log.RequestId,
            log.CreatedAt,
            log.ProcessingStartedAt,
            log.CompletedAt,
            log.Method,
            log.Path,
            log.ClientIp,
            log.Model,
            log.UpstreamModel,
            log.ChannelId?.ToString(),
            log.RequestType,
            log.ParentRequestLogId,
            log.IsStream ? 1 : 0,
            log.TtftMs,
            log.DurationMs,
            log.StatusCode,
            log.InputTokens,
            log.CachedTokens,
            log.OutputTokens,
            log.Cost,
            log.OwnerUsername,
            log.ApiKeyId,
            ReadApiKeyName(log.ApiKeyId, apiKeyNames),
            ReadChannelName(log.ChannelId, channelNames),
            log.Error,
            log.RequestStatus,
            ResolveDisplayRequestStatus(log.RequestStatus, log.AttemptCount, log.FailedAttemptCount),
            log.AttemptCount,
            log.FailedAttemptCount,
            log.ConversationKey,
            log.ConversationTurnId,
            log.ConversationWindowId,
            log.PreviousResponseId,
            log.CostCurrency,
            log.PricingPhase,
            log.UpstreamResponseModel);
    }

    private static string ResolveDisplayRequestStatus(
        string requestStatus,
        int attemptCount,
        int failedAttemptCount)
    {
        if (requestStatus == ProxyRequestLifecycleStatus.Success
            && failedAttemptCount > 0)
        {
            return "success_with_retry";
        }

        return requestStatus;
    }

    private static string? ReadApiKeyName(
        Guid? apiKeyId,
        IReadOnlyDictionary<Guid, string>? apiKeyNames)
    {
        return apiKeyId.HasValue && apiKeyNames is not null && apiKeyNames.TryGetValue(apiKeyId.Value, out var name)
            ? name
            : null;
    }

    /// <summary>
    /// 从通道名称映射中读取指定通道的名称。
    /// </summary>
    /// <param name="channelIdText">通道标识文本。</param>
    /// <param name="channelNames">通道标识到名称的映射。</param>
    /// <returns>通道显示名称；如果未提供映射或未命中则返回 null。</returns>
    private static string? ReadChannelName(
        string? channelIdText,
        IReadOnlyDictionary<Guid, string>? channelNames)
    {
        if (channelNames is null || !Guid.TryParse(channelIdText, out var channelId) || channelId == Guid.Empty)
        {
            return null;
        }

        return channelNames.TryGetValue(channelId, out var name) ? name : null;
    }
}

/// <summary>
/// 表示请求日志详情响应。
/// </summary>
public sealed class LogDetailResponse
{
    /// <summary>
    /// 初始化请求日志详情响应。
    /// </summary>
    /// <param name="id">日志标识。</param>
    /// <param name="requestId">请求标识。</param>
    /// <param name="createdAt">创建时间戳。</param>
    /// <param name="method">请求方法。</param>
    /// <param name="path">请求路径。</param>
    /// <param name="clientIp">客户端地址。</param>
    /// <param name="model">请求模型。</param>
    /// <param name="upstreamModel">上游模型。</param>
    /// <param name="channelId">通道标识。</param>
    /// <param name="requestType">请求日志类型。</param>
    /// <param name="parentRequestLogId">父请求日志标识。</param>
    /// <param name="isStream">是否为流式请求的数值标记。</param>
    /// <param name="ttftMs">首字耗时毫秒数。</param>
    /// <param name="durationMs">总耗时毫秒数。</param>
    /// <param name="statusCode">响应状态码。</param>
    /// <param name="inputTokens">输入令牌数。</param>
    /// <param name="cachedTokens">缓存令牌数。</param>
    /// <param name="outputTokens">输出令牌数。</param>
    /// <param name="cost">请求成本。</param>
    /// <param name="ownerUsername">所属用户名。</param>
    /// <param name="apiKeyId">访问密钥标识。</param>
    /// <param name="apiKeyName">访问密钥显示名称。</param>
    /// <param name="channelName">通道显示名称。</param>
    /// <param name="error">错误消息。</param>
    /// <param name="requestStatus">请求状态。</param>
    /// <param name="requestHeaders">请求头内容。</param>
    /// <param name="requestBody">请求体内容。</param>
    /// <param name="upstreamRequestBody">上游请求体内容。</param>
    /// <param name="upstreamResponseBody">上游响应体内容。</param>
    /// <param name="responseBody">响应体内容。</param>
    /// <param name="webSearchJson">联网搜索记录内容。</param>
    /// <param name="ocrJson">OCR 记录内容。</param>
    public LogDetailResponse(
        Guid id,
        string? requestId,
        double? createdAt,
        double? processingStartedAt,
        double? completedAt,
        string? method,
        string? path,
        string? clientIp,
        string? model,
        string? upstreamModel,
        string? channelId,
        string requestType,
        Guid? parentRequestLogId,
        int isStream,
        int? ttftMs,
        int? durationMs,
        int? statusCode,
        int inputTokens,
        int cachedTokens,
        int outputTokens,
        double cost,
        string? ownerUsername,
        Guid? apiKeyId,
        string? apiKeyName,
        string? channelName,
        string? error,
        string requestStatus,
        string? requestHeaders,
        string? requestBody,
        string? upstreamRequestBody,
        string? upstreamResponseBody,
        string? responseBody,
        string? webSearchJson,
        string? ocrJson,
        string? conversationKey,
        string? conversationTurnId,
        string? conversationWindowId,
        string? previousResponseId,
        string displayRequestStatus,
        int attemptCount,
        int failedAttemptCount,
        string? costCurrency = null,
        string? pricingPhase = null,
        string? upstreamResponseModel = null)
    {
        Id = id;
        RequestId = requestId;
        CreatedAt = createdAt;
        ProcessingStartedAt = processingStartedAt;
        CompletedAt = completedAt;
        Method = method;
        Path = path;
        ClientIp = clientIp;
        Model = model;
        UpstreamModel = upstreamModel;
        ChannelId = channelId;
        RequestType = requestType;
        ParentRequestLogId = parentRequestLogId;
        IsStream = isStream;
        TtftMs = ttftMs;
        DurationMs = durationMs;
        StatusCode = statusCode;
        InputTokens = inputTokens;
        CachedTokens = cachedTokens;
        OutputTokens = outputTokens;
        Cost = cost;
        CostCurrency = costCurrency ?? string.Empty;
        OwnerUsername = ownerUsername;
        ApiKeyId = apiKeyId;
        ApiKeyName = apiKeyName;
        ChannelName = channelName;
        Error = error;
        RequestStatus = requestStatus;
        RequestHeaders = requestHeaders;
        RequestBody = requestBody;
        UpstreamRequestBody = upstreamRequestBody;
        UpstreamResponseBody = upstreamResponseBody;
        ResponseBody = responseBody;
        WebSearchJson = webSearchJson;
        OcrJson = ocrJson;
        ConversationKey = conversationKey;
        ConversationTurnId = conversationTurnId;
        ConversationWindowId = conversationWindowId;
        PreviousResponseId = previousResponseId;
        DisplayRequestStatus = displayRequestStatus;
        AttemptCount = attemptCount;
        FailedAttemptCount = failedAttemptCount;
        PricingPhase = pricingPhase;
        UpstreamResponseModel = upstreamResponseModel;
    }

    /// <summary>
    /// 获取日志标识。
    /// </summary>
    [JsonPropertyName("id")]
    public Guid Id { get; }

    /// <summary>
    /// 获取请求标识。
    /// </summary>
    [JsonPropertyName("request_id")]
    public string? RequestId { get; }

    /// <summary>
    /// 获取创建时间戳。
    /// </summary>
    [JsonPropertyName("created_at")]
    public double? CreatedAt { get; }

    /// <summary>
    /// 获取请求进入处理状态的时间戳。
    /// </summary>
    [JsonPropertyName("processing_started_at")]
    public double? ProcessingStartedAt { get; }

    /// <summary>
    /// 获取请求完成时间戳。
    /// </summary>
    [JsonPropertyName("completed_at")]
    public double? CompletedAt { get; }

    /// <summary>
    /// 获取请求方法。
    /// </summary>
    [JsonPropertyName("method")]
    public string? Method { get; }

    /// <summary>
    /// 获取请求路径。
    /// </summary>
    [JsonPropertyName("path")]
    public string? Path { get; }

    /// <summary>
    /// 获取客户端地址。
    /// </summary>
    [JsonPropertyName("client_ip")]
    public string? ClientIp { get; }

    /// <summary>
    /// 获取请求模型。
    /// </summary>
    [JsonPropertyName("model")]
    public string? Model { get; }

    /// <summary>
    /// 获取上游模型。
    /// </summary>
    [JsonPropertyName("upstream_model")]
    public string? UpstreamModel { get; }

    /// <summary>
    /// 获取上游响应体中的模型 id；缺失时为 null。
    /// </summary>
    [JsonPropertyName("upstream_response_model")]
    public string? UpstreamResponseModel { get; }

    /// <summary>
    /// 获取通道标识。
    /// </summary>
    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; }

    /// <summary>
    /// 获取请求日志类型。
    /// </summary>
    [JsonPropertyName("request_type")]
    public string RequestType { get; }

    /// <summary>
    /// 获取父请求日志标识。
    /// </summary>
    [JsonPropertyName("parent_request_log_id")]
    public Guid? ParentRequestLogId { get; }

    [JsonPropertyName("conversation_key")]
    public string? ConversationKey { get; }

    [JsonPropertyName("conversation_turn_id")]
    public string? ConversationTurnId { get; }

    [JsonPropertyName("conversation_window_id")]
    public string? ConversationWindowId { get; }

    [JsonPropertyName("previous_response_id")]
    public string? PreviousResponseId { get; }

    [JsonPropertyName("display_request_status")]
    public string DisplayRequestStatus { get; }

    [JsonPropertyName("attempt_count")]
    public int AttemptCount { get; }

    [JsonPropertyName("failed_attempt_count")]
    public int FailedAttemptCount { get; }

    /// <summary>
    /// 获取是否为流式请求的数值标记。
    /// </summary>
    [JsonPropertyName("is_stream")]
    public int IsStream { get; }

    /// <summary>
    /// 获取首字耗时毫秒数。
    /// </summary>
    [JsonPropertyName("ttft_ms")]
    public int? TtftMs { get; }

    /// <summary>
    /// 获取总耗时毫秒数。
    /// </summary>
    [JsonPropertyName("duration_ms")]
    public int? DurationMs { get; }

    /// <summary>
    /// 获取响应状态码。
    /// </summary>
    [JsonPropertyName("status_code")]
    public int? StatusCode { get; }

    /// <summary>
    /// 获取输入令牌数。
    /// </summary>
    [JsonPropertyName("input_tokens")]
    public int InputTokens { get; }

    /// <summary>
    /// 获取缓存令牌数。
    /// </summary>
    [JsonPropertyName("cached_tokens")]
    public int CachedTokens { get; }

    /// <summary>
    /// 获取输出令牌数。
    /// </summary>
    [JsonPropertyName("output_tokens")]
    public int OutputTokens { get; }

    /// <summary>
    /// 获取请求成本。
    /// </summary>
    [JsonPropertyName("cost")]
    public double Cost { get; }

    /// <summary>
    /// 获取成本币种。
    /// </summary>
    [JsonPropertyName("cost_currency")]
    public string CostCurrency { get; }

    /// <summary>
    /// 获取计费时段：peak / off_peak；价格计划未启用峰谷时为 null。
    /// </summary>
    [JsonPropertyName("pricing_phase")]
    public string? PricingPhase { get; }

    /// <summary>
    /// 获取所属用户名。
    /// </summary>
    [JsonPropertyName("owner_username")]
    public string? OwnerUsername { get; }

    /// <summary>
    /// 获取访问密钥标识。
    /// </summary>
    [JsonPropertyName("api_key_id")]
    public Guid? ApiKeyId { get; }

    /// <summary>
    /// 获取访问密钥显示名称。
    /// </summary>
    [JsonPropertyName("api_key_name")]
    public string? ApiKeyName { get; }

    /// <summary>
    /// 获取通道显示名称。
    /// </summary>
    [JsonPropertyName("channel_name")]
    public string? ChannelName { get; }

    /// <summary>
    /// 获取错误消息。
    /// </summary>
    [JsonPropertyName("error")]
    public string? Error { get; }

    /// <summary>
    /// 获取请求状态。
    /// </summary>
    [JsonPropertyName("request_status")]
    public string RequestStatus { get; }

    /// <summary>
    /// 获取请求头内容。
    /// </summary>
    [JsonPropertyName("request_headers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestHeaders { get; }

    /// <summary>
    /// 获取请求体内容。
    /// </summary>
    [JsonPropertyName("request_body")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestBody { get; }

    /// <summary>
    /// 获取上游请求体内容。
    /// </summary>
    [JsonPropertyName("upstream_request_body")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UpstreamRequestBody { get; }

    /// <summary>
    /// 获取上游响应体内容。
    /// </summary>
    [JsonPropertyName("upstream_response_body")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UpstreamResponseBody { get; }

    /// <summary>
    /// 获取响应体内容。
    /// </summary>
    [JsonPropertyName("response_body")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResponseBody { get; }

    /// <summary>
    /// 获取联网搜索记录内容。
    /// </summary>
    [JsonPropertyName("web_search_json")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WebSearchJson { get; }

    /// <summary>
    /// 获取 OCR 记录内容。
    /// </summary>
    [JsonPropertyName("ocr_json")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OcrJson { get; }

    /// <summary>
    /// 根据请求日志详情数据创建响应对象。
    /// </summary>
    /// <param name="log">请求日志详情数据。</param>
    /// <returns>请求日志详情响应。</returns>
    public static LogDetailResponse From(
        RequestLogDto log,
        IReadOnlyDictionary<Guid, string>? apiKeyNames = null,
        IReadOnlyDictionary<Guid, string>? channelNames = null)
    {
        var logEvent = LogEventResponse.From(new RequestLogEventDto(
            log.Id,
            log.RequestId,
            log.CreatedAt,
            log.ProcessingStartedAt,
            log.CompletedAt,
            log.Method,
            log.Path,
            log.ClientIp,
            log.Model,
            log.UpstreamModel,
            log.ChannelId?.ToString(),
            log.RequestType,
            log.ParentRequestLogId,
            log.IsStream,
            log.TtftMs,
            log.DurationMs,
            log.StatusCode,
            log.InputTokens,
            log.CachedTokens,
            log.OutputTokens,
            log.Cost,
            log.OwnerUsername,
            log.ApiKeyId,
            log.Error,
            log.RequestStatus,
            log.ConversationKey,
            log.ConversationTurnId,
            log.ConversationWindowId,
            log.PreviousResponseId,
            log.AttemptCount,
            log.FailedAttemptCount,
            log.CostCurrency,
            log.PricingPhase,
            log.UpstreamResponseModel), apiKeyNames, channelNames);

        return new LogDetailResponse(
            logEvent.Id,
            logEvent.RequestId,
            logEvent.CreatedAt,
            logEvent.ProcessingStartedAt,
            logEvent.CompletedAt,
            logEvent.Method,
            logEvent.Path,
            logEvent.ClientIp,
            logEvent.Model,
            logEvent.UpstreamModel,
            logEvent.ChannelId,
            logEvent.RequestType,
            logEvent.ParentRequestLogId,
            logEvent.IsStream,
            logEvent.TtftMs,
            logEvent.DurationMs,
            logEvent.StatusCode,
            logEvent.InputTokens,
            logEvent.CachedTokens,
            logEvent.OutputTokens,
            logEvent.Cost,
            logEvent.OwnerUsername,
            logEvent.ApiKeyId,
            logEvent.ApiKeyName,
            logEvent.ChannelName,
            logEvent.Error,
            logEvent.RequestStatus,
            log.RequestHeaders,
            log.RequestBody,
            log.UpstreamRequestBody,
            log.UpstreamResponseBody,
            log.ResponseBody,
            log.WebSearchJson,
            log.OcrJson,
            logEvent.ConversationKey,
            logEvent.ConversationTurnId,
            logEvent.ConversationWindowId,
            logEvent.PreviousResponseId,
            logEvent.DisplayRequestStatus,
            logEvent.AttemptCount,
            logEvent.FailedAttemptCount,
            logEvent.CostCurrency,
            logEvent.PricingPhase,
            logEvent.UpstreamResponseModel);
    }
}

/// <summary>
/// 表示日志详情中单个内容槽位的响应。
/// </summary>
public sealed class LogDetailContentResponse
{
    public LogDetailContentResponse(string type, string? content)
    {
        Type = type;
        Content = content;
    }

    [JsonPropertyName("type")]
    public string Type { get; }

    [JsonPropertyName("content")]
    public string? Content { get; }
}

/// <summary>
/// 表示后台观测统计响应。
/// </summary>
public sealed class StatsResponse
{
    /// <summary>
    /// 初始化后台观测统计响应。
    /// </summary>
    /// <param name="range">统计范围名称。</param>
    /// <param name="start">统计开始时间。</param>
    /// <param name="end">统计结束时间。</param>
    /// <param name="granularityMinutes">统计粒度分钟数。</param>
    /// <param name="currencyRate">币种换算比例。</param>
    /// <param name="summary">统计汇总。</param>
    /// <param name="points">统计时间点列表。</param>
    /// <param name="modelDistribution">模型分布列表。</param>
    /// <param name="errorDistribution">错误分布列表。</param>
    public StatsResponse(
        string range,
        string start,
        string end,
        int granularityMinutes,
        double currencyRate,
        StatsSummaryResponse summary,
        IReadOnlyList<StatsPointResponse> points,
        IReadOnlyList<StatsModelDistributionResponse> modelDistribution,
        IReadOnlyList<ErrorDistributionResponse> errorDistribution)
    {
        Range = range;
        Start = start;
        End = end;
        GranularityMinutes = granularityMinutes;
        CurrencyRate = currencyRate;
        Summary = summary;
        Points = points;
        ModelDistribution = modelDistribution;
        ErrorDistribution = errorDistribution;
    }

    /// <summary>
    /// 获取统计范围名称。
    /// </summary>
    [JsonPropertyName("range")]
    public string Range { get; }

    /// <summary>
    /// 获取统计开始时间。
    /// </summary>
    [JsonPropertyName("start")]
    public string Start { get; }

    /// <summary>
    /// 获取统计结束时间。
    /// </summary>
    [JsonPropertyName("end")]
    public string End { get; }

    /// <summary>
    /// 获取统计粒度分钟数。
    /// </summary>
    [JsonPropertyName("granularity_minutes")]
    public int GranularityMinutes { get; }

    /// <summary>
    /// 获取币种换算比例。
    /// </summary>
    [JsonPropertyName("currency_rate")]
    public double CurrencyRate { get; }

    /// <summary>
    /// 获取统计汇总。
    /// </summary>
    [JsonPropertyName("summary")]
    public StatsSummaryResponse Summary { get; }

    /// <summary>
    /// 获取统计时间点列表。
    /// </summary>
    [JsonPropertyName("points")]
    public IReadOnlyList<StatsPointResponse> Points { get; }

    /// <summary>
    /// 获取模型分布列表。
    /// </summary>
    [JsonPropertyName("model_distribution")]
    public IReadOnlyList<StatsModelDistributionResponse> ModelDistribution { get; }

    /// <summary>
    /// 获取错误分布列表。
    /// </summary>
    [JsonPropertyName("error_distribution")]
    public IReadOnlyList<ErrorDistributionResponse> ErrorDistribution { get; }

    /// <summary>
    /// 根据统计数据创建响应对象。
    /// </summary>
    /// <param name="stats">统计数据。</param>
    /// <returns>后台观测统计响应。</returns>
    public static StatsResponse From(StatsDto stats)
    {
        return new StatsResponse(
            stats.Range,
            stats.Start,
            stats.End,
            stats.GranularityMinutes,
            stats.CurrencyRate,
            StatsSummaryResponse.From(stats.Summary),
            stats.Points.Select(StatsPointResponse.From).ToList(),
            stats.ModelDistribution.Select(StatsModelDistributionResponse.From).ToList(),
            stats.ErrorDistribution.Select(ErrorDistributionResponse.From).ToList());
    }
}

/// <summary>
/// 表示仪表盘请求队列响应。
/// </summary>
public sealed class ActiveChannelQueueResponse
{
    public ActiveChannelQueueResponse(
        string generatedAt,
        IReadOnlyList<ActiveChannelQueueItemResponse> channels)
    {
        GeneratedAt = generatedAt;
        Channels = channels;
    }

    [JsonPropertyName("generated_at")]
    public string GeneratedAt { get; }

    [JsonPropertyName("channels")]
    public IReadOnlyList<ActiveChannelQueueItemResponse> Channels { get; }

    public static ActiveChannelQueueResponse From(ActiveChannelQueueDto queue)
    {
        return new ActiveChannelQueueResponse(
            queue.GeneratedAt,
            queue.Channels.Select(ActiveChannelQueueItemResponse.From).ToList());
    }
}

/// <summary>
/// 表示仪表盘请求队列中的单个渠道项。
/// </summary>
public sealed class ActiveChannelQueueItemResponse
{
    public ActiveChannelQueueItemResponse(
        string channelId,
        string channelName,
        int processingCount,
        IReadOnlyList<ActiveChannelQueueModelResponse> models)
    {
        ChannelId = channelId;
        ChannelName = channelName;
        ProcessingCount = processingCount;
        Models = models;
    }

    [JsonPropertyName("channel_id")]
    public string ChannelId { get; }

    [JsonPropertyName("channel_name")]
    public string ChannelName { get; }

    [JsonPropertyName("processing_count")]
    public int ProcessingCount { get; }

    [JsonPropertyName("models")]
    public IReadOnlyList<ActiveChannelQueueModelResponse> Models { get; }

    public static ActiveChannelQueueItemResponse From(ActiveChannelQueueItemDto item)
    {
        return new ActiveChannelQueueItemResponse(
            item.ChannelId,
            item.ChannelName,
            item.ProcessingCount,
            item.Models.Select(ActiveChannelQueueModelResponse.From).ToList());
    }
}

/// <summary>
/// 表示仪表盘请求队列中的单个模型对项。
/// </summary>
public sealed class ActiveChannelQueueModelResponse
{
    public ActiveChannelQueueModelResponse(
        string? model,
        string? upstreamModel,
        int processingCount)
    {
        Model = model;
        UpstreamModel = upstreamModel;
        ProcessingCount = processingCount;
    }

    [JsonPropertyName("model")]
    public string? Model { get; }

    [JsonPropertyName("upstream_model")]
    public string? UpstreamModel { get; }

    [JsonPropertyName("processing_count")]
    public int ProcessingCount { get; }

    public static ActiveChannelQueueModelResponse From(ActiveChannelQueueModelDto item)
    {
        return new ActiveChannelQueueModelResponse(
            item.Model,
            item.UpstreamModel,
            item.ProcessingCount);
    }
}

/// <summary>
/// 表示后台观测统计汇总响应。
/// </summary>
public sealed class StatsSummaryResponse
{
    /// <summary>
    /// 初始化后台观测统计汇总响应。
    /// </summary>
    /// <param name="requestCount">请求总数。</param>
    /// <param name="successCount">成功请求数。</param>
    /// <param name="recent1hRequestCount">最近一小时请求数。</param>
    /// <param name="inputTokens">输入令牌数。</param>
    /// <param name="cachedTokens">缓存令牌数。</param>
    /// <param name="outputTokens">输出令牌数。</param>
    /// <param name="totalTokens">令牌总数。</param>
    /// <param name="recent1hTokens">最近一小时令牌数。</param>
    /// <param name="cost">总成本。</param>
    /// <param name="recent1hCost">最近一小时成本。</param>
    /// <param name="rpm">每分钟请求数。</param>
    /// <param name="tpm">每分钟令牌数。</param>
    public StatsSummaryResponse(
        int requestCount,
        int successCount,
        int recent1hRequestCount,
        long inputTokens,
        long cachedTokens,
        long outputTokens,
        long totalTokens,
        long recent1hTokens,
        double cost,
        double recent1hCost,
        double rpm,
        double tpm,
        double costCny = 0,
        double costUsd = 0,
        double recent1hCostCny = 0,
        double recent1hCostUsd = 0)
    {
        RequestCount = requestCount;
        SuccessCount = successCount;
        Recent1hRequestCount = recent1hRequestCount;
        InputTokens = inputTokens;
        CachedTokens = cachedTokens;
        OutputTokens = outputTokens;
        TotalTokens = totalTokens;
        Recent1hTokens = recent1hTokens;
        Cost = cost;
        Recent1hCost = recent1hCost;
        Rpm = rpm;
        Tpm = tpm;
        CostCny = costCny;
        CostUsd = costUsd;
        Recent1hCostCny = recent1hCostCny;
        Recent1hCostUsd = recent1hCostUsd;
    }

    /// <summary>
    /// 获取请求总数。
    /// </summary>
    [JsonPropertyName("request_count")]
    public int RequestCount { get; }

    /// <summary>
    /// 获取成功请求数。
    /// </summary>
    [JsonPropertyName("success_count")]
    public int SuccessCount { get; }

    /// <summary>
    /// 获取最近一小时请求数。
    /// </summary>
    [JsonPropertyName("recent_1h_request_count")]
    public int Recent1hRequestCount { get; }

    /// <summary>
    /// 获取输入令牌数。
    /// </summary>
    [JsonPropertyName("input_tokens")]
    public long InputTokens { get; }

    /// <summary>
    /// 获取缓存令牌数。
    /// </summary>
    [JsonPropertyName("cached_tokens")]
    public long CachedTokens { get; }

    /// <summary>
    /// 获取输出令牌数。
    /// </summary>
    [JsonPropertyName("output_tokens")]
    public long OutputTokens { get; }

    /// <summary>
    /// 获取令牌总数。
    /// </summary>
    [JsonPropertyName("total_tokens")]
    public long TotalTokens { get; }

    /// <summary>
    /// 获取最近一小时令牌数。
    /// </summary>
    [JsonPropertyName("recent_1h_tokens")]
    public long Recent1hTokens { get; }

    /// <summary>
    /// 获取总成本。
    /// </summary>
    [JsonPropertyName("cost")]
    public double Cost { get; }

    /// <summary>
    /// 获取最近一小时成本。
    /// </summary>
    [JsonPropertyName("recent_1h_cost")]
    public double Recent1hCost { get; }

    /// <summary>
    /// 获取每分钟请求数。
    /// </summary>
    [JsonPropertyName("rpm")]
    public double Rpm { get; }

    /// <summary>
    /// 获取每分钟令牌数。
    /// </summary>
    [JsonPropertyName("tpm")]
    public double Tpm { get; }

    /// <summary>
    /// 获取总成本（人民币口径）。
    /// </summary>
    [JsonPropertyName("cost_cny")]
    public double CostCny { get; }

    /// <summary>
    /// 获取总成本（美元口径）。
    /// </summary>
    [JsonPropertyName("cost_usd")]
    public double CostUsd { get; }

    /// <summary>
    /// 获取最近一小时成本（人民币口径）。
    /// </summary>
    [JsonPropertyName("recent_1h_cost_cny")]
    public double Recent1hCostCny { get; }

    /// <summary>
    /// 获取最近一小时成本（美元口径）。
    /// </summary>
    [JsonPropertyName("recent_1h_cost_usd")]
    public double Recent1hCostUsd { get; }

    /// <summary>
    /// 根据统计汇总数据创建响应对象。
    /// </summary>
    /// <param name="summary">统计汇总数据。</param>
    /// <returns>后台观测统计汇总响应。</returns>
    public static StatsSummaryResponse From(StatsSummaryDto summary)
    {
        return new StatsSummaryResponse(
            summary.RequestCount,
            summary.SuccessCount,
            summary.Recent1hRequestCount,
            summary.InputTokens,
            summary.CachedTokens,
            summary.OutputTokens,
            summary.TotalTokens,
            summary.Recent1hTokens,
            summary.Cost,
            summary.Recent1hCost,
            summary.Rpm,
            summary.Tpm,
            summary.CostCny,
            summary.CostUsd,
            summary.Recent1hCostCny,
            summary.Recent1hCostUsd);
    }
}

/// <summary>
/// 表示后台观测统计时间点响应。
/// </summary>
public sealed class StatsPointResponse
{
    /// <summary>
    /// 初始化后台观测统计时间点响应。
    /// </summary>
    /// <param name="time">统计时间。</param>
    /// <param name="cost">成本。</param>
    /// <param name="inputTokens">输入令牌数。</param>
    /// <param name="cachedTokens">缓存令牌数。</param>
    /// <param name="outputTokens">输出令牌数。</param>
    /// <param name="avgTtftMs">平均首字耗时毫秒数。</param>
    /// <param name="cacheHitRate">缓存命中率。</param>
    /// <param name="rpm">每分钟请求数。</param>
    public StatsPointResponse(
        string time,
        double cost,
        long inputTokens,
        long cachedTokens,
        long outputTokens,
        double? avgTtftMs,
        double? cacheHitRate,
        double rpm,
        double costCny = 0,
        double costUsd = 0)
    {
        Time = time;
        Cost = cost;
        InputTokens = inputTokens;
        CachedTokens = cachedTokens;
        OutputTokens = outputTokens;
        AvgTtftMs = avgTtftMs;
        CacheHitRate = cacheHitRate;
        Rpm = rpm;
        CostCny = costCny;
        CostUsd = costUsd;
    }

    /// <summary>
    /// 获取统计时间。
    /// </summary>
    [JsonPropertyName("time")]
    public string Time { get; }

    /// <summary>
    /// 获取成本。
    /// </summary>
    [JsonPropertyName("cost")]
    public double Cost { get; }

    /// <summary>
    /// 获取输入令牌数。
    /// </summary>
    [JsonPropertyName("input_tokens")]
    public long InputTokens { get; }

    /// <summary>
    /// 获取缓存令牌数。
    /// </summary>
    [JsonPropertyName("cached_tokens")]
    public long CachedTokens { get; }

    /// <summary>
    /// 获取输出令牌数。
    /// </summary>
    [JsonPropertyName("output_tokens")]
    public long OutputTokens { get; }

    /// <summary>
    /// 获取平均首字耗时毫秒数。
    /// </summary>
    [JsonPropertyName("avg_ttft_ms")]
    public double? AvgTtftMs { get; }

    /// <summary>
    /// 获取缓存命中率。
    /// </summary>
    [JsonPropertyName("cache_hit_rate")]
    public double? CacheHitRate { get; }

    /// <summary>
    /// 获取每分钟请求数。
    /// </summary>
    [JsonPropertyName("rpm")]
    public double Rpm { get; }

    /// <summary>
    /// 获取该时间点累计成本（人民币口径）。
    /// </summary>
    [JsonPropertyName("cost_cny")]
    public double CostCny { get; }

    /// <summary>
    /// 获取该时间点累计成本（美元口径）。
    /// </summary>
    [JsonPropertyName("cost_usd")]
    public double CostUsd { get; }

    /// <summary>
    /// 根据统计时间点数据创建响应对象。
    /// </summary>
    /// <param name="point">统计时间点数据。</param>
    /// <returns>后台观测统计时间点响应。</returns>
    public static StatsPointResponse From(StatsPointDto point)
    {
        return new StatsPointResponse(
            point.Time,
            point.Cost,
            point.InputTokens,
            point.CachedTokens,
            point.OutputTokens,
            point.AvgTtftMs,
            point.CacheHitRate,
            point.Rpm,
            point.CostCny,
            point.CostUsd);
    }
}

/// <summary>
/// 表示模型分布统计响应。
/// </summary>
public sealed class StatsModelDistributionResponse
{
    /// <summary>
    /// 初始化模型分布统计响应。
    /// </summary>
    /// <param name="model">模型名称。</param>
    /// <param name="count">请求数量。</param>
    public StatsModelDistributionResponse(string model, int count)
    {
        Model = model;
        Count = count;
    }

    /// <summary>
    /// 获取模型名称。
    /// </summary>
    [JsonPropertyName("model")]
    public string Model { get; }

    /// <summary>
    /// 获取请求数量。
    /// </summary>
    [JsonPropertyName("count")]
    public int Count { get; }

    /// <summary>
    /// 根据模型分布数据创建响应对象。
    /// </summary>
    /// <param name="item">模型分布数据。</param>
    /// <returns>模型分布统计响应。</returns>
    public static StatsModelDistributionResponse From(ModelDistributionDto item)
    {
        return new StatsModelDistributionResponse(item.Model, item.Count);
    }
}

/// <summary>
/// 表示清除全部日志的响应。
/// </summary>
public sealed class ClearLogsResponse
{
    /// <summary>
    /// 初始化 <see cref="ClearLogsResponse"/> 类的新实例。
    /// </summary>
    /// <param name="deletedLogs">已删除的请求日志数。</param>
    /// <param name="deletedContentRefs">已删除的日志内容引用数。</param>
    /// <param name="deletedContentBlocks">已删除的共享内容块数。</param>
    /// <param name="deletedWebSearchContinuations">已删除的 Web Search 续传记录数。</param>
    public ClearLogsResponse(
        int deletedLogs,
        int deletedContentRefs,
        int deletedContentBlocks,
        int deletedWebSearchContinuations)
    {
        DeletedLogs = deletedLogs;
        DeletedContentRefs = deletedContentRefs;
        DeletedContentBlocks = deletedContentBlocks;
        DeletedWebSearchContinuations = deletedWebSearchContinuations;
    }

    /// <summary>
    /// 获取已删除的请求日志数。
    /// </summary>
    [JsonPropertyName("deleted_logs")]
    public int DeletedLogs { get; }

    /// <summary>
    /// 获取已删除的日志内容引用数。
    /// </summary>
    [JsonPropertyName("deleted_content_refs")]
    public int DeletedContentRefs { get; }

    /// <summary>
    /// 获取已删除的共享内容块数。
    /// </summary>
    [JsonPropertyName("deleted_content_blocks")]
    public int DeletedContentBlocks { get; }

    /// <summary>
    /// 获取已删除的 Web Search 续传记录数。
    /// </summary>
    [JsonPropertyName("deleted_web_search_continuations")]
    public int DeletedWebSearchContinuations { get; }
}

/// <summary>
/// 表示按渠道和状态码分组的错误分布响应项。
/// </summary>
public sealed class ErrorDistributionResponse
{
    public ErrorDistributionResponse(string channelId, string channelName, int statusCode, int count)
    {
        ChannelId = channelId;
        ChannelName = channelName;
        StatusCode = statusCode;
        Count = count;
    }

    [JsonPropertyName("channel_id")]
    public string ChannelId { get; }

    [JsonPropertyName("channel_name")]
    public string ChannelName { get; }

    [JsonPropertyName("status_code")]
    public int StatusCode { get; }

    [JsonPropertyName("count")]
    public int Count { get; }

    public static ErrorDistributionResponse From(ErrorDistributionDto item)
    {
        return new ErrorDistributionResponse(item.ChannelId, item.ChannelName, item.StatusCode, item.Count);
    }
}

/// <summary>
/// 表示最近错误请求的摘要项响应。
/// </summary>
public sealed class RecentErrorItemResponse
{
    public RecentErrorItemResponse(
        Guid id,
        double? createdAt,
        string? model,
        string? upstreamModel,
        string? channelId,
        string? channelName,
        int? statusCode,
        string? error)
    {
        Id = id;
        CreatedAt = createdAt;
        Model = model;
        UpstreamModel = upstreamModel;
        ChannelId = channelId;
        ChannelName = channelName;
        StatusCode = statusCode;
        Error = error;
    }

    [JsonPropertyName("id")]
    public Guid Id { get; }

    [JsonPropertyName("created_at")]
    public double? CreatedAt { get; }

    [JsonPropertyName("model")]
    public string? Model { get; }

    [JsonPropertyName("upstream_model")]
    public string? UpstreamModel { get; }

    [JsonPropertyName("channel_id")]
    public string? ChannelId { get; }

    [JsonPropertyName("channel_name")]
    public string? ChannelName { get; }

    [JsonPropertyName("status_code")]
    public int? StatusCode { get; }

    [JsonPropertyName("error")]
    public string? Error { get; }

    public static RecentErrorItemResponse From(RecentErrorItemDto item)
    {
        return new RecentErrorItemResponse(
            item.Id,
            item.CreatedAt,
            item.Model,
            item.UpstreamModel,
            item.ChannelId?.ToString(),
            item.ChannelName,
            item.StatusCode,
            item.Error);
    }
}
