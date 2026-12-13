using System.Diagnostics;
using OpenCodex.Core.Errors;
using OpenCodex.ProtocolConversion.Streaming;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.DTOs.Proxy;

namespace OpenCodex.Core.Services.Proxy;

public sealed partial class ProxyEndpointService
{
    /// <summary>
    /// 执行请求预算、候选调度和审计收尾；已有有效流输出后不将异常改写为普通 HTTP 响应。
    /// </summary>
    public async Task<ProxyEndpointResult> ProxyAsync(ProxyEndpointContext context)
    {
        var started = Stopwatch.GetTimestamp();
        var identity = _identity.RequireIdentity();
        var requestState = _requests.StartRequest();
        var requestId = requestState.RequestId;
        var ownerUsername = identity.OwnerUsername;
        Guid? apiKeyId = identity.ApiKeyId;
        var defaultTimeout = requestState.DefaultTimeout;
        var execution = new ProxyRequestExecutionState(context.RequestMetadata);
        Dictionary<string, object?>? payload = null;
        Dictionary<string, object?>? upstreamResponse = null;
        string? requestModel = null;
        var statusCode = 200;
        string? error = null;
        object? errorResponse = null;
        Guid? requestLogId = null;
        RequestExecutionBudget? executionBudget = null;
        var outputFrames = new SseFrameOptions();

        try
        {
            payload = context.Payload;
            if (payload is null)
            {
                throw new BadRequestException("request body must be a JSON object");
            }

            executionBudget = RequestExecutionBudget.Create(_auditSpool, execution.RequestMetadata,
                context.SnapshotReservation, CancellationToken.None);
            execution.RequestMetadata = executionBudget.Attach(execution.RequestMetadata);
            RequestExecutionBudget.ValidateRequest(payload, context.CancellationToken);
            executionBudget.EnsureQueued(execution.RequestMetadata, context.ClientPayload ?? payload, context.CancellationToken);
            var originalBodies = execution.RequestMetadata.LogBodies ?? new ProxyLogBodyHandles(null, null);
            execution.RequestMetadata = execution.RequestMetadata.WithLogBodies(originalBodies with
            {
                Headers = originalBodies.Headers ?? executionBudget.CaptureAuditJson(execution.RequestMetadata.Headers, context.CancellationToken),
                Request = originalBodies.Request ?? (execution.RequestMetadata.RawBody is { Length: > 0 } rawBody
                    ? executionBudget.CaptureAuditUtf8(rawBody.Span, context.CancellationToken)
                    : executionBudget.CaptureAuditJson(context.ClientPayload ?? payload, context.CancellationToken)),
                UpstreamRequest = null
            });
            requestModel = JsonDictionaryValue.String(payload, "model");
            var sessionId = ProxySessionHeaderTemplate.ResolveSessionId(execution.RequestMetadata, payload);
            var requestContainsImages = ProxyImageRequestDetector.ContainsImageInput(payload, context.EntryProtocol);
            // 请求级共享:主请求换渠道重试时不再重复尝试已失败的视觉转移路由。
            var failedVisionRoutes = new HashSet<string>(StringComparer.Ordinal);
            var stickyKey = JsonDictionaryValue.String(payload, "prompt_cache_key");
            var isStream = payload.TryGetValue("stream", out var streamValue) && streamValue is true;
            requestLogId = _logs.CreateQueuedLog(new ProxyRequestLogQueuedContext(
                requestId,
                ownerUsername,
                apiKeyId,
                payload,
                requestModel,
                isStream,
                execution.RequestMetadata.Method,
                execution.RequestMetadata.Path,
                execution.RequestMetadata.ClientIp,
                execution.RequestMetadata.Headers,
                rawRequestBody: execution.RequestMetadata.RawBody)
            { BodyHandles = executionBudget.TransferLogBodies(execution.RequestMetadata.LogBodies!) });
            var candidates = await OrderCandidatesAsync(
                ownerUsername,
                requestModel,
                stickyKey);

            ProxyException? lastFailoverException = null;
            var routeAttemptNumber = 0;
            var attemptRequest = new ProxyRouteAttemptRequest(
                context, identity, started, defaultTimeout, sessionId, stickyKey,
                requestContainsImages, failedVisionRoutes, executionBudget, outputFrames);
            foreach (var candidate in candidates)
            {
                var candidateChannelId = JsonDictionaryValue.String(candidate.Route.Channel, "id");
                var candidateEnabled = !candidate.Route.Channel.TryGetValue("enabled", out var enabledValue) || enabledValue is true;
                var candidateCircuitBreakDuration = TimeSpan.FromSeconds(Math.Max(
                    0,
                   IntValue(candidate.Route.Channel, "circuit_break_duration_seconds", 0)));
                var healthStatus = await _channelCircuitBreaker.GetHealthStatusAsync(
                    ownerUsername,
                    candidateChannelId,
                    candidateEnabled,
                     candidateCircuitBreakDuration);
                if (healthStatus == ChannelHealthStatus.Open)
                {
                    continue;
                }

                var halfOpenProbeAcquired = false;
                if (healthStatus == ChannelHealthStatus.HalfOpen)
                {
                    halfOpenProbeAcquired = await _channelCircuitBreaker.TryAcquireHalfOpenProbeAsync(
                       ownerUsername,
                       candidateChannelId,
                       candidateCircuitBreakDuration);
                    if (!halfOpenProbeAcquired)
                    {
                        continue;
                    }
                }

                using var capacityLease = await _channelCapacity.TryAcquireAsync(
                    ownerUsername,
                    candidate.Route.Channel,
                    candidate.Route.OriginalModel,
                    candidate.Route.UpstreamModel);
                if (capacityLease is null)
                {
                    if (halfOpenProbeAcquired)
                    {
                        await _channelCircuitBreaker.ReleaseHalfOpenProbeAsync(
                           ownerUsername,
                           candidateChannelId,
                           candidateCircuitBreakDuration);
                    }
                    continue;
                }

                routeAttemptNumber++;
                var attemptLog = new ChannelAttemptLogState(
                    requestLogId, requestId, ownerUsername, apiKeyId, payload, requestModel,
                    candidate.Route.Channel, candidateChannelId, isStream, routeAttemptNumber, Stopwatch.GetTimestamp());
                switch (await ExecuteRouteAttemptAsync(
                    attemptRequest, candidate.Route, candidateCircuitBreakDuration,
                    halfOpenProbeAcquired, attemptLog, execution))
                {
                    case SuccessfulRouteAttempt completed:
                        return completed.Response;
                    case FailoverRouteAttempt failover:
                        lastFailoverException = failover.Exception;
                        break;
                }
            }

            if (lastFailoverException is not null)
            {
                throw lastFailoverException;
            }

            var modelLabel = string.IsNullOrWhiteSpace(requestModel)
                ? "requested route"
                : $"model {requestModel.Trim()}";
            throw new RoutingException(
                $"all enabled channels for {modelLabel} are at capacity",
                ProxyHttpStatus.TooManyRequests);
        }
        catch (Exception failure) when (ResourceErrors.Normalize(failure) is ProxyException)
        {
            var exception = (ProxyException)ResourceErrors.Normalize(failure);
            execution.PrimaryFailure = exception;
            if (execution.StreamResponseStarted)
            {
                throw;
            }

            // UpstreamException 携带上游原始状态码和错误细节，仅供日志记录；
            // 返回给客户端时统一使用 502，避免暴露上游/渠道内部信息。
            statusCode = exception is UpstreamException
                ? ProxyHttpStatus.BadGateway
                : exception.StatusCode;
            error = exception.Message;
            errorResponse = exception.ToResponse();
            upstreamResponse = UpstreamErrorBody(exception);
            return new ProxyEndpointResult(statusCode, errorResponse, IsEmpty: false, UpstreamProtocol: execution.ChannelType);
        }
        catch (OperationCanceledException exception) when (context.CancellationToken.IsCancellationRequested)
        {
            execution.PrimaryFailure = exception;
            statusCode = ProxyHttpStatus.ClientClosedRequest;
            error = ProxyRequestStatusResolver.ClientCancelledError;
            throw;
        }
        catch (Exception exception)
        {
            execution.PrimaryFailure = exception;
            throw;
        }
        finally
        {
            try
            {
                if (execution.LogInFinally)
                {
                    if (executionBudget is not null && !execution.ModelCallStarted)
                    {
                        executionBudget.EnsureAudit(CancellationToken.None);
                    }
                    var logContext = new ProxyLogContext(
                            requestId,
                            ownerUsername,
                            apiKeyId,
                            payload,
                            execution.UpstreamRequest,
                            UpstreamResponse: upstreamResponse,
                            ResponsePayload: null,
                            errorResponse,
                            requestModel,
                            execution.UpstreamModel,
                            execution.ChannelId,
                            execution.ChannelType,
                            IsStream: false,
                            TtftMs: null,
                            statusCode,
                            ElapsedMilliseconds(started),
                            error,
                            WebSearchDetails: null);
                    if (requestLogId.HasValue)
                    {
                        await _logs.CompleteLogAsync(requestLogId.Value, logContext, execution.RequestMetadata);
                    }
                    else
                    {
                        await _logs.WriteLogAsync(logContext, execution.RequestMetadata);
                    }
                }
            }
            catch (Exception auditFailure) when (execution.PrimaryFailure is not null)
            {
                throw ResourceErrors.Combine(execution.PrimaryFailure, auditFailure);
            }
            finally { executionBudget?.Dispose(); }
        }
    }

    /// <summary>
    /// 依次按会话亲和、渠道优先级、活动请求数和原候选顺序排序。
    /// </summary>
    private async Task<IReadOnlyList<OrderedRouteCandidate>> OrderCandidatesAsync(
        string ownerUsername,
        string? requestModel,
        string? stickyKey)
    {
        var candidates = await _routes.ListRouteCandidatesAsync(ownerUsername, requestModel);
        var preferredChannelId = string.IsNullOrEmpty(stickyKey)
            ? null
            : await _channelAffinity.GetPreferredChannelIdAsync(ownerUsername, stickyKey);
        var orderedCandidates = candidates
            .Select((candidate, index) => new
            {
                Candidate = candidate,
                Priority = PriorityValue(candidate.Channel),
                ActiveRequests = _channelCapacity.GetActiveRequests(
                    ownerUsername,
                    JsonDictionaryValue.String(candidate.Channel, "id")),
                Order = index,
                IsPreferred = preferredChannelId is not null
                    && string.Equals(
                        JsonDictionaryValue.String(candidate.Channel, "id"),
                        preferredChannelId,
                        StringComparison.Ordinal)
            })
            .OrderByDescending(item => item.IsPreferred)
            .ThenBy(item => item.Priority)
            .ThenBy(item => item.ActiveRequests)
            .ThenBy(item => item.Order);

        return orderedCandidates
            .Select(item => new OrderedRouteCandidate(item.Candidate))
            .ToList();
    }

    private sealed record OrderedRouteCandidate(ProxyRouteDto Route);    /// <summary>
                                                                         /// 请求入口持有跨 attempt 的处理与审计事实；失败时保留最后已赋值字段，不生成默认响应。
                                                                         /// </summary>
    private sealed class ProxyRequestExecutionState(ProxyRequestMetadata requestMetadata)
    {
        public ProxyRequestMetadata RequestMetadata { get; set; } = requestMetadata;
        public Dictionary<string, object?>? UpstreamRequest { get; set; }
        public string? UpstreamModel { get; set; }
        public string? ChannelId { get; set; }
        public string? ChannelType { get; set; }
        public bool LogInFinally { get; set; } = true;
        public bool StreamResponseStarted { get; set; }
        public bool ModelCallStarted { get; set; }
        public Exception? PrimaryFailure { get; set; }
    }
}
