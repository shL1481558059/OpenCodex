using OpenCodex.Core.Errors;
using OpenCodex.Core.ExternalIntegrations;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Streaming;
using OpenCodex.Core.Services.WebSearch;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.DTOs.Proxy;
using OpenCodex.CoreBase.Services.WebSearch;

namespace OpenCodex.Core.Services.Proxy;

public sealed partial class ProxyEndpointService
{
    /// <summary>
    /// 单次尝试借用同一请求的身份、预算、帧选项和视觉转移失败集，生命周期仍由请求入口持有。
    /// </summary>
    private sealed record ProxyRouteAttemptRequest(
        ProxyEndpointContext Context,
        ProxyIdentity Identity,
        long Started,
        int DefaultTimeout,
        string SessionId,
        string StickyKey,
        bool ContainsImages,
        HashSet<string> FailedVisionRoutes,
        RequestExecutionBudget Budget,
        SseFrameOptions OutputFrames);

    private abstract record ProxyRouteAttemptResult;
    private sealed record SuccessfulRouteAttempt(ProxyEndpointResult Response) : ProxyRouteAttemptResult;
    private sealed record FailoverRouteAttempt(ProxyException Exception) : ProxyRouteAttemptResult;

    /// <summary>
    /// 执行当前候选的准备、协议转换、上游调用与日志；只返回成功或可切换失败，不可切换错误原样传播。
    /// </summary>
    private async Task<ProxyRouteAttemptResult> ExecuteRouteAttemptAsync(
        ProxyRouteAttemptRequest request,
        ProxyRouteDto route,
        TimeSpan candidateCircuitBreakDuration,
        bool halfOpenProbeAcquired,
        ChannelAttemptLogState attemptLog,
        ProxyRequestExecutionState execution)
    {
        var context = request.Context;
        var started = request.Started;
        var defaultTimeout = request.DefaultTimeout;
        var sessionId = request.SessionId;
        var stickyKey = request.StickyKey;
        var requestContainsImages = request.ContainsImages;
        var failedVisionRoutes = request.FailedVisionRoutes;
        var executionBudget = request.Budget;
        var outputFrames = request.OutputFrames;
        var ownerRole = request.Identity.OwnerRole;
        var ownerUserId = request.Identity.OwnerUserId;
        var requestId = attemptLog.RequestId;
        var requestLogId = attemptLog.ParentRequestLogId;
        var ownerUsername = attemptLog.OwnerUsername;
        var apiKeyId = attemptLog.ApiKeyId;
        var payload = attemptLog.Payload;
        var requestModel = attemptLog.RequestModel;
        var isStream = attemptLog.IsStream;
        var candidateChannelId = attemptLog.ChannelId;
        TrackingProxyStreamWriter? trackingWriter = null;
        execution.RequestMetadata = execution.RequestMetadata.WithLogBodies(execution.RequestMetadata.LogBodies! with { UpstreamRequest = null });
        execution.LogInFinally = true;
        execution.PrimaryFailure = null;
        BuiltinToolRequestContext? builtinTools = null;
        try
        {
            if (!string.IsNullOrEmpty(stickyKey))
            {
                await _channelAffinity.RememberAsync(
                    ownerUsername,
                    stickyKey,
                    candidateChannelId);
            }

            execution.ChannelType = JsonDictionaryValue.String(route.Channel, "type");
            execution.ChannelId = candidateChannelId;
            execution.UpstreamModel = route.UpstreamModel;
            attemptLog.ChannelType = execution.ChannelType;
            attemptLog.UpstreamModel = execution.UpstreamModel;
            var multiAgentAction = MultiAgentV2Policy.Resolve(
                context.EntryProtocol,
                execution.ChannelType,
                route.Channel,
                payload);
            if (multiAgentAction == MultiAgentV2Action.Reject)
            {
                throw new BadRequestException(
                    "multi-agent v2 is not supported by this channel; " +
                    $"set compat.{MultiAgentV2Policy.CompatKey} to downgrade or passthrough to override");
            }

            route = ApplyResponsesPassthroughHeaders(
                route,
                context.EntryProtocol,
                execution.ChannelType,
                execution.RequestMetadata,
                multiAgentAction);
            route = ProxySessionHeaderTemplate.Apply(route, sessionId);

            var effectivePayload = payload;
            if (requestContainsImages
                && !route.SupportsImage
                && route.MatchedModelMapping)
            {
                executionBudget.EnsureCall(execution.RequestMetadata, payload, payload, outputFrames, context.EntryProtocol,
                    isStream: false, context.CancellationToken);
                execution.ModelCallStarted = true;
                var fallback = await _imageFallback.RewriteAsync(new ProxyImageFallbackContext(
                    requestId,
                    ownerUsername,
                    apiKeyId,
                    payload,
                    context.EntryProtocol,
                    requestModel,
                    defaultTimeout,
                    execution.RequestMetadata,
                    context.CancellationToken,
                    failedVisionRoutes));
                effectivePayload = fallback.Payload;
            }

            var webSearchMode = _webSearch.CurrentMode();
            var webSearchStrict = _webSearch.CurrentStrict();
            // 此复制界定 attempt 的载荷所有权；后续 owned 重写可复用容器，但不修改客户端图。
            effectivePayload = WebSearchRequestPolicy.ApplyMode(effectivePayload, webSearchMode);

            var channelCompat = JsonDictionaryValue.Object(route.Channel, "compat", WebSearchPayload.DeepCopyObject);
            // 渠道没有 compat 配置时无需重写，跳过整棵载荷的深拷贝。
            if (channelCompat.Count > 0)
            {
                effectivePayload = ChannelCompatRequestRewriter.ApplyOwned(
                    effectivePayload,
                    channelCompat).Payload;
            }
            builtinTools = WebSearchRequestPolicy.RegisterBuiltin(
                effectivePayload,
                webSearchMode,
                context.EntryProtocol,
                execution.ChannelType,
                ownerRole,
                ownerUserId,
                webSearchStrict);
            if (multiAgentAction == MultiAgentV2Action.Downgrade)
            {
                effectivePayload = _multiAgentRepeatGuard.Apply(sessionId, effectivePayload);
            }

            effectivePayload = MultiAgentV2RequestRewriter.ApplyOwned(effectivePayload, multiAgentAction);
            if (context.EntryProtocol == ProtocolConverter.Responses
                && execution.ChannelType is ProtocolConverter.Chat or ProtocolConverter.Messages)
            {
                await _webSearchHistory.RestoreAsync(
                    effectivePayload,
                    ownerUserId,
                    builtinTools?.WebSearchToolName,
                    context.CancellationToken);
            }

            var conversion = ProtocolConversion.ProtocolConversionErrors.Wrap(
                () => ProtocolConverter.ConvertOwnedRequestWithMetadata(
                effectivePayload,
                context.EntryProtocol,
                execution.ChannelType,
                route.UpstreamModel,
                channelCompat));
            execution.UpstreamRequest = conversion.Request;
            // force_params 是最终覆盖：协议转换完成后统一执行一次，避免转换产物与原始字段并存。
            ChannelCompatRequestRewriter.ApplyForceParams(execution.UpstreamRequest, channelCompat);
            execution.UpstreamRequest["model"] = execution.UpstreamModel;
            WebSearchRequestPolicy.FinalizeUpstreamRequest(execution.UpstreamRequest, builtinTools);
            if (isStream) execution.UpstreamRequest["stream"] = true;
            attemptLog.UpstreamRequest = execution.UpstreamRequest;
            executionBudget.EnsureCall(execution.RequestMetadata, effectivePayload, execution.UpstreamRequest, outputFrames, execution.ChannelType!,
                isStream, context.CancellationToken, hasBuiltinTools: builtinTools is not null);
            execution.RequestMetadata = execution.RequestMetadata.WithLogBodies(execution.RequestMetadata.LogBodies! with
            {
                UpstreamRequest = executionBudget.CaptureAuditJson(execution.UpstreamRequest, context.CancellationToken)
            });

            if (requestLogId.HasValue)
            {
                _logs.MarkProcessing(requestLogId.Value, new ProxyRequestLogProcessingContext(
                    ownerUsername,
                    apiKeyId,
                    execution.UpstreamRequest,
                    requestModel,
                    execution.UpstreamModel,
                    execution.ChannelId,
                    execution.ChannelType,
                    isStream)
                { UpstreamRequestBody = executionBudget.TransferToLog(execution.RequestMetadata.LogBodies!.UpstreamRequest) });
            }

            if (requestLogId.HasValue)
            {
                // 先固定本次 attempt 的原始正文引用，避免工具重试或搜索轮次替换主日志正文。
                attemptLog.QueuedLogId = _logs.CreateQueuedLog(new ProxyRequestLogQueuedContext(
                    requestId, ownerUsername, apiKeyId, payload, requestModel, isStream,
                    execution.RequestMetadata.Method, execution.RequestMetadata.Path, execution.RequestMetadata.ClientIp,
                    execution.RequestMetadata.Headers, ProxyRequestTypes.Attempt, requestLogId,
                    execution.RequestMetadata.RawBody)
                {
                    BodyHandles = execution.RequestMetadata.LogBodies,
                    PreparedUpstreamModel = execution.UpstreamModel,
                    PreparedChannelId = execution.ChannelId
                });
            }

            if (isStream)
            {
                if (!ProtocolConverter.SupportsStreamingConversion(context.EntryProtocol, execution.ChannelType))
                {
                    throw new BadRequestException($"streaming conversion is not migrated for {context.EntryProtocol} to {execution.ChannelType}");
                }

                execution.LogInFinally = false;
                trackingWriter = new TrackingProxyStreamWriter(
                    context.StreamWriter,
                    countOnlyMeaningfulWrites: context.EntryProtocol != execution.ChannelType);
                execution.ModelCallStarted = true;
                await _streams.StreamAsync(
                    new ProxyStreamContext(
                        started,
                        requestLogId ?? Guid.Empty,
                        requestId,
                        ownerUsername,
                        apiKeyId,
                        context.ClientPayload ?? payload,
                        effectivePayload,
                        execution.UpstreamRequest,
                        context.EntryProtocol,
                        route,
                        execution.ChannelType,
                        execution.ChannelId,
                        ownerRole,
                        execution.UpstreamModel,
                        requestModel,
                        defaultTimeout,
                        execution.RequestMetadata,
                        trackingWriter,
                        context.CancellationToken)
                    {
                        SnapshotReservation = executionBudget.Reservation,
                        BuiltinTools = builtinTools,
                        ToolCallMappings = conversion.ToolCallMappings
                    });

                await WriteChannelAttemptLogAsync(
                    attemptLog,
                    ProxyHttpStatus.Ok,
                    error: null,
                    failoverEligible: false,
                   upstreamResponse: null,
                  execution.RequestMetadata);
                await _channelCircuitBreaker.RecordSuccessAsync(ownerUsername, candidateChannelId);
                execution.StreamResponseStarted = trackingWriter.HasWritten;
                return new SuccessfulRouteAttempt(
                    new ProxyEndpointResult(200, Payload: null, IsEmpty: true, UpstreamProtocol: execution.ChannelType));
            }

            execution.LogInFinally = false;
            execution.ModelCallStarted = true;
            var result = await _nonStreams.SendAsync(
                new ProxyNonStreamContext(
                    started,
                    requestLogId ?? Guid.Empty,
                    requestId,
                    ownerUsername,
                    apiKeyId,
                    payload,
                    effectivePayload,
                    execution.UpstreamRequest,
                    context.EntryProtocol,
                    route,
                    execution.ChannelType,
                    execution.ChannelId,
                    ownerRole,
                    execution.UpstreamModel,
                    requestModel,
                    defaultTimeout,
                    execution.RequestMetadata,
                    context.CancellationToken)
                {
                    SnapshotReservation = executionBudget.Reservation,
                    BuiltinTools = builtinTools,
                    ToolCallMappings = conversion.ToolCallMappings
                });

            if (result.FailureException is ProxyException failureException)
            {
                throw failureException;
            }

            await WriteChannelAttemptLogAsync(
                attemptLog,
                result.StatusCode,
                error: null,
                failoverEligible: false,
                upstreamResponse: null,
               execution.RequestMetadata);
            await _channelCircuitBreaker.RecordSuccessAsync(ownerUsername, candidateChannelId);
            return new SuccessfulRouteAttempt(
                new ProxyEndpointResult(result.StatusCode, result.Payload, IsEmpty: false, UpstreamProtocol: execution.ChannelType));
        }
        catch (Exception failure) when (ResourceErrors.Normalize(failure) is ProxyException)
        {
            var exception = (ProxyException)ResourceErrors.Normalize(failure);
            execution.PrimaryFailure = exception;
            var counted = exception is StorageCapacityException ? false : await _channelCircuitBreaker.RecordFailureAsync(
               ownerUsername,
               candidateChannelId,
               exception,
               candidateCircuitBreakDuration);
            if (halfOpenProbeAcquired && !counted)
            {
                await _channelCircuitBreaker.ReleaseHalfOpenProbeAsync(
                   ownerUsername,
                   candidateChannelId,
                   candidateCircuitBreakDuration);
            }

            var upstreamErrorResponse = UpstreamErrorBody(failure as ProxyException ?? exception);
            if (isStream)
            {
                execution.StreamResponseStarted = trackingWriter?.HasWritten == true;
            }

            var canFailover = (!isStream || !execution.StreamResponseStarted)
                && builtinTools?.HasExecuted != true
                && exception is not StorageCapacityException
                && ProxyFailoverPolicy.CanFailover(exception);
            await WriteChannelAttemptLogAsync(
                attemptLog,
                exception.StatusCode,
                exception.Message,
                canFailover,
                upstreamErrorResponse,
                execution.RequestMetadata);
            if (canFailover)
            {
                return new FailoverRouteAttempt(exception);
            }

            throw;
        }
        catch (Exception exception)
        {
            execution.PrimaryFailure = exception;
            if (halfOpenProbeAcquired)
            {
                await _channelCircuitBreaker.ReleaseHalfOpenProbeAsync(
                    ownerUsername,
                    candidateChannelId,
                    candidateCircuitBreakDuration);
            }

            await WriteChannelAttemptLogAsync(
                attemptLog,
                exception is OperationCanceledException ? ProxyHttpStatus.ClientClosedRequest : ProxyHttpStatus.InternalServerError,
                exception is OperationCanceledException ? ProxyRequestStatusResolver.ClientCancelledError : exception.Message,
                failoverEligible: false,
                upstreamResponse: null,
                execution.RequestMetadata);

            throw;
        }
    }
    /// <summary>
    /// 按同一 attempt 状态记录结果，已排队日志完成原记录，准备失败时沿用直接写入。
    /// </summary>
    private async Task WriteChannelAttemptLogAsync(
        ChannelAttemptLogState attempt,
        int statusCode,
        string? error,
        bool failoverEligible,
        Dictionary<string, object?>? upstreamResponse,
        ProxyRequestMetadata requestMetadata)
    {
        if (!attempt.ParentRequestLogId.HasValue)
        {
            return;
        }

        var attemptDetails = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["kind"] = "channel_attempt",
            ["route_attempt_number"] = attempt.Number,
            ["route_retry_number"] = Math.Max(0, attempt.Number - 1),
            ["channel_id"] = attempt.ChannelId,
            ["channel_name"] = JsonDictionaryValue.String(attempt.Channel, "name"),
            ["channel_type"] = attempt.ChannelType,
            ["upstream_model"] = attempt.UpstreamModel,
            ["configured_retry_count"] = JsonDictionaryValue.Get(attempt.Channel, "retry_count"),
            ["status_code"] = statusCode,
            ["outcome"] = statusCode >= 400 || !string.IsNullOrWhiteSpace(error) ? "failed" : "success",
            ["failover_eligible"] = failoverEligible,
            ["duration_ms"] = ElapsedMilliseconds(attempt.Started)
        };
        if (!string.IsNullOrWhiteSpace(error))
        {
            attemptDetails["error"] = error;
        }

        var logContext = new ProxyLogContext(
                attempt.RequestId,
                attempt.OwnerUsername,
                attempt.ApiKeyId,
                attempt.Payload,
                attempt.UpstreamRequest,
                upstreamResponse,
                ResponsePayload: attemptDetails,
                ErrorResponse: null,
                attempt.RequestModel,
                attempt.UpstreamModel,
                attempt.ChannelId,
                attempt.ChannelType,
                attempt.IsStream,
                TtftMs: null,
                statusCode,
                ElapsedMilliseconds(attempt.Started),
                error,
                WebSearchDetails: null,
                RequestType: ProxyRequestTypes.Attempt,
                ParentRequestLogId: attempt.ParentRequestLogId);
        if (attempt.QueuedLogId is { } existingId)
            await _logs.CompleteLogAsync(existingId, logContext, requestMetadata);
        else
            await _logs.WriteLogAsync(logContext, requestMetadata);
    }

    /// <summary>
    /// 固定一次 attempt 的请求和路由身份；准备阶段只补上游字段及原排队日志 ID，不复制载荷。
    /// </summary>
    private sealed class ChannelAttemptLogState(
        Guid? parentRequestLogId,
        string requestId,
        string ownerUsername,
        Guid? apiKeyId,
        Dictionary<string, object?> payload,
        string? requestModel,
        IReadOnlyDictionary<string, object?> channel,
        string channelId,
        bool isStream,
        int number,
        long started)
    {
        public Guid? ParentRequestLogId { get; } = parentRequestLogId;
        public string RequestId { get; } = requestId;
        public string OwnerUsername { get; } = ownerUsername;
        public Guid? ApiKeyId { get; } = apiKeyId;
        public Dictionary<string, object?> Payload { get; } = payload;
        public string? RequestModel { get; } = requestModel;
        public IReadOnlyDictionary<string, object?> Channel { get; } = channel;
        public string ChannelId { get; } = channelId;
        public bool IsStream { get; } = isStream;
        public int Number { get; } = number;
        public long Started { get; } = started;
        public Dictionary<string, object?>? UpstreamRequest { get; set; }
        public string? UpstreamModel { get; set; }
        public string? ChannelType { get; set; }
        public Guid? QueuedLogId { get; set; }
    }


}
