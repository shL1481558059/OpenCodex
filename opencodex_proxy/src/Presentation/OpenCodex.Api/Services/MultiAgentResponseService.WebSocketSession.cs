using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc;
using OpenCodex.Api.Infrastructure;
using OpenCodex.Core.Errors;
using OpenCodex.Core.Services.MultiAgent;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.Services.Proxy;

namespace OpenCodex.Api.Services;

public sealed partial class MultiAgentResponseService
{
    /// <summary>
    /// 一条连接的收发、单响应和命令边界，借用入口资源并统一身份与终态，不改变释放位置。
    /// </summary>
    private sealed class ResponsesWebSocketSession(
        MultiAgentResponseService owner,
        ResponsesWebSocketState connection,
        WebSocket socket,
        CancellationTokenSource stop,
        SemaphoreSlim sendGate,
        CancellationToken ct,
        MultiAgentRunStore store,
        ProxyRequestMetadata metadata,
        ILogger<MultiAgentResponseService> logger,
        HttpContext httpContext,
        ProxyIdentity identity,
        OpenCodex.CoreBase.Services.IModelCatalogService catalog)
    {

        private Task Send(Dictionary<string, object?> item) => SendFrame(item, recordIdentity: true);

        /// <summary>
        /// 发送门串行化身份、终态与序号登记；失败终态可按原规则跳过持久化身份写入。
        /// </summary>
        private async Task SendFrame(Dictionary<string, object?> item, bool recordIdentity)
        {
            await sendGate.WaitAsync(ct);
            try
            {
                var type = JsonDictionaryValue.String(item, "type");
                if (type is "response.completed" or "response.failed" or "response.incomplete" && connection.TerminalResponseId.Length > 0) return;
                var nextSequence = connection.Sequence;
                if (item.TryGetValue("sequence_number", out var value))
                {
                    nextSequence = Math.Max(connection.Sequence + 1, WebSearchPayload.ToInt(value, connection.Sequence));
                    item["sequence_number"] = nextSequence;
                }
                if (OpenCodex.ProtocolConversion.Json.ProtocolJsonWriter.Count(item, audit: false, ct)
                    > OpenCodex.ProtocolConversion.ProtocolConversionParameters.Current.SseMaxEventBytes)
                    throw new InvalidDataException("A generated WebSocket message exceeds configured MaxEventBytes.");
                var responseId = JsonDictionaryValue.Get(item, "response") is IReadOnlyDictionary<string, object?> response
                    ? JsonDictionaryValue.String(response, "id") : "";
                if (type == "response.created" && responseId.Length > 0)
                {
                    connection.ActiveResponseId = responseId;
                    if (recordIdentity) connection.KnownIds!.RememberId(responseId,
                        connection.IdentityReservation ?? throw new InvalidOperationException("The response has no identity reservation."), ct);
                }
                else if (type is "response.completed" or "response.failed" or "response.incomplete" && responseId.Length > 0)
                {
                    if (recordIdentity) connection.KnownIds!.RememberCompletion(responseId,
                        connection.IdentityReservation ?? throw new InvalidOperationException("The response has no identity reservation."), ct);
                    connection.TerminalResponseId = responseId;
                }
                connection.Sequence = nextSequence;
                await OpenCodex.ProtocolConversion.Streaming.WebSocketJsonWriter.SendAsync(socket, item,
                    OpenCodex.ProtocolConversion.ProtocolConversionParameters.Current.SseMaxEventBytes, ct);
            }
            finally { sendGate.Release(); }
        }

        /// <summary>
        /// 按原错误格式发送并关闭输出，然后取消同一连接。
        /// </summary>
        private async Task ErrorAndClose(string message, int status = 400, string code = "invalid_payload")
        {
            await Send(new Dictionary<string, object?>
            {
                ["type"] = "error",
                ["status"] = status,
                ["error"] = new Dictionary<string, object?> { ["type"] = status == 507 ? "insufficient_storage" : "invalid_request_error", ["code"] = code, ["message"] = message }
            });
            await socket.CloseOutputAsync(WebSocketCloseStatus.InvalidPayloadData, "Invalid request", ct);
            stop.Cancel();
        }

        private Task InjectionFailed(string responseId, List<object?> input)
        {
            var completed = connection.KnownIds!.IsCompleted(responseId) || connection.TerminalResponseId == responseId;
            return Send(new Dictionary<string, object?>
            {
                ["type"] = "response.inject.failed",
                ["sequence_number"] = 0,
                ["response_id"] = responseId,
                ["input"] = input,
                ["error"] = new Dictionary<string, object?>
                {
                    ["code"] = completed ? "response_already_completed" : "response_not_found",
                    ["message"] = completed ? "The response has already completed." : "The response was not found on this connection."
                }
            });
        }

        /// <summary>
        /// 执行原生或旧代理响应，保留运行租约、失败终态和注入排空的原释放顺序。
        /// </summary>
        private async Task Execute(Dictionary<string, object?> request, MultiAgentRun? run, Channel<MultiAgentInjection> channel,
            bool generate, CancellationToken responseCt)
        {
            var binding = connection.Binding;
            var runtimeLease = binding is null ? await store.AcquireRequestAsync(run!, responseCt) : null;
            var responseId = "";
            connection.ActiveModel = JsonDictionaryValue.String(request, "model");

            try
            {
                if (binding is not null)
                {
                    // Upgrade headers identify a connection, not each subsequent response.create.
                    // Without a per-message turn identity, content equality cannot imply a retry.
                    var result = generate
                        ? await owner.ExecuteClient(request, binding, metadata, Send, responseCt, requestScopedTurn: false)
                        : await owner.ExecuteClientWarmup(request, binding, Send, responseCt);
                    responseId = JsonDictionaryValue.String(result, "id");
                }
                else
                {
                    var persist = JsonDictionaryValue.Get(request, "store") is not false;
                    var runtime = new MultiAgentRuntime(run!, (payload, onEvent, token) => owner.CallModelAsync(payload, metadata, onEvent, token), Send,
                        () => store.SaveAsync(run!, CancellationToken.None, persist), streamingOptions: owner.StreamingOptions());
                    await runtime.ExecuteAsync(request, responseCt, channel.Reader);
                }
            }
            catch (OperationCanceledException) when (responseCt.IsCancellationRequested) { }
            catch (Exception exception)
            {
                logger.LogError(exception, "Multi-agent WebSocket response failed for run {RunId}", run?.Id ?? binding?.ThreadId);
                if (connection.TerminalResponseId.Length > 0) return;
                var failure = ResourceErrors.Normalize(exception);
                var code = failure is StorageCapacityException capacity ? capacity.ErrorCode
                    : failure is UpstreamException upstream && upstream.ErrorCode is { Length: > 0 } ? upstream.ErrorCode
                    : failure is BadRequestException ? "invalid_request" : "server_error";
                var status = failure is ProxyException proxy ? proxy.StatusCode : 502;
                var failedId = connection.ActiveResponseId.Length > 0 ? connection.ActiveResponseId : run?.LastResponseId ?? responseId;
                if (failedId.Length == 0 || !connection.KnownIds!.Knows(failedId))
                {
                    await ErrorAndClose(failure is ProxyException ? failure.Message : "The multi-agent response failed.", status, code);
                    return;
                }
                await SendFrame(new Dictionary<string, object?>
                {
                    ["type"] = "response.failed",
                    ["sequence_number"] = 0,
                    ["response"] = new Dictionary<string, object?>
                    {
                        ["id"] = failedId,
                        ["object"] = "response",
                        ["status"] = "failed",
                        ["model"] = JsonDictionaryValue.String(request, "model"),
                        ["output"] = new List<object?>(),
                        ["error"] = new Dictionary<string, object?>
                        {
                            ["code"] = code,
                            ["status"] = status,
                            ["message"] = failure is ProxyException ? failure.Message : "The multi-agent response failed. Check server logs before retrying."
                        }
                    }
                }, recordIdentity: false);
                // The failed terminal is authoritative for this response even though sending it
                // deliberately avoids fallible storage writes in the failure path.
                connection.KnownIds!.MarkCompleted(failedId);
            }
            finally
            {
                // Identity is registered by Send, never by a fallible cleanup operation.
                channel.Writer.TryComplete();
                try
                {
                    if (runtimeLease is not null) await runtimeLease.DisposeAsync();
                }
                finally
                {
                    try
                    {
                        while (channel.Reader.TryRead(out var pending))
                        {
                            pending.Dispose();
                            if (!ct.IsCancellationRequested) await InjectionFailed(pending.ResponseId, pending.Input);
                        }
                    }
                    finally { while (channel.Reader.TryRead(out var abandoned)) abandoned.Dispose(); }
                }
            }
        }

        /// <summary>
        /// 接收并分派连接命令，退出时等待活动响应后依次释放其取消源、身份预留及已知 ID。
        /// </summary>
        public async Task<IActionResult> RunConnectionAsync(long byteLimit, MultiAgentStreamingOptions limits)
        {
            try
            {
                connection.KnownIds = httpContext.RequestServices.GetRequiredService<ClientConnectionCache>().Open(identity.ApiKeyId);
                while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    Dictionary<string, object?> item;
                    try
                    {
                        var received = await WebSocketRequestReader.ReadAsync(socket, byteLimit, ct);
                        if (received is null) return new EmptyResult();
                        item = received;
                    }
                    catch (OpenCodex.ProtocolConversion.Protocols.RequestBudgetExceededException exception)
                    {
                        await ErrorAndClose(exception.Message, 413, "request_too_large");
                        return new EmptyResult();
                    }
                    catch (JsonException)
                    {
                        await ErrorAndClose("The message must be a valid text JSON object.");
                        return new EmptyResult();
                    }

                    var type = JsonDictionaryValue.String(item, "type");
                    if (type == "response.create")
                    { if (!await HandleCreateAsync(item, limits)) return new EmptyResult(); }
                    else if (type == "response.interrupt")
                    { await HandleInterruptAsync(item); }
                    else if (type == "response.inject")
                    { if (!await HandleInjectAsync(item, limits)) return new EmptyResult(); }
                    else
                    {
                        await ErrorAndClose("Supported event types are response.create, response.inject, and response.interrupt.");
                        return new EmptyResult();
                    }
                }
            }
            catch (SnapshotPersistenceException exception)
            {
                await ErrorAndClose(exception.Message, 507, "snapshot_write_failed");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (WebSocketException exception)
            {
                logger.LogDebug(exception, "Multi-agent WebSocket disconnected");
            }
            finally
            {
                stop.Cancel();
                connection.Injections?.Writer.TryComplete();
                try
                {
                    try { await connection.Active; }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                    catch (WebSocketException) { }
                }
                finally
                {
                    try { connection.ActiveStop?.Dispose(); }
                    finally
                    {
                        try { connection.IdentityReservation?.Dispose(); }
                        finally { connection.KnownIds?.Dispose(); }
                    }
                }
            }
            return new EmptyResult();
        }
        /// <summary>
        /// 解析生成请求并选择原生/旧代理/通用路径，保留单活动响应和身份重置边界。
        /// </summary>
        private async Task<bool> HandleCreateAsync(Dictionary<string, object?> item, MultiAgentStreamingOptions limits)
        {
            if (!connection.Active.IsCompleted)
            {
                await Send(new Dictionary<string, object?>
                {
                    ["type"] = "error",
                    ["status"] = 400,
                    ["error"] = new Dictionary<string, object?>
                    {
                        ["type"] = "invalid_request_error",
                        ["code"] = "response_in_progress",
                        ["message"] = "Only one response may be active on this connection. The current response is still running."
                    }
                });
                return true;
            }
            item.Remove("type");
            var generate = JsonDictionaryValue.Get(item, "generate") is not false;
            var model = JsonDictionaryValue.String(item, "model");
            if (model.Length == 0)
            {
                await ErrorAndClose("model is required.");
                return false;
            }
            var options = JsonDictionaryValue.Object(item, "multi_agent", WebSearchPayload.DeepCopyObject);
            if (JsonDictionaryValue.Get(options, "enabled") is false)
            {
                var genericDisabled = httpContext.RequestServices.GetRequiredService<ResponsesWebSocketClientService>();
                item["type"] = "response.create";
                await genericDisabled.HandleAsync(socket, item, metadata, ct);
                return false;
            }
            var clientIdentity = MultiAgentClientIdentity.Parse(metadata.Headers);
            var existingNative = clientIdentity is not null
                && await owner.NativeSessions.TryGetAsync(identity.ApiKeyId, clientIdentity.ThreadId, ct) is not null;
            var simulatesMultiAgent = !existingNative && await ModelSimulationPolicy.IsEnabledAsync(
                catalog, httpContext.RequestServices.GetRequiredService<IProxyRouteService>(),
                identity.OwnerUsername, model);
            if (!simulatesMultiAgent && !existingNative)
            {
                var generic = httpContext.RequestServices.GetRequiredService<ResponsesWebSocketClientService>();
                item["type"] = "response.create";
                await generic.HandleAsync(socket, item, metadata, ct);
                return false;
            }
            connection.SessionId ??= owner.SessionId(item);
            try
            {
                connection.Binding = await owner.ResolveClientBinding(item, clientIdentity, simulatesMultiAgent, ct);
                if (connection.Binding is not null)
                    connection.Run = null;
                else
                {
                    if (!simulatesMultiAgent)
                    {
                        await ErrorAndClose("v2 Agent simulation is not enabled for this model in the model catalog.");
                        return false;
                    }
                    connection.Run = await store.GetAsync($"{identity.ApiKeyId:N}:{connection.SessionId}",
                    JsonDictionaryValue.String(item, "previous_response_id"), () => new MultiAgentRun
                    {
                        Model = model,
                        Template = MultiAgentProtocol.NormalizeRequest(item),
                        MaxConcurrentSubagents = MultiAgentResponseService.ConcurrentLimit(options),
                        CompactThresholdTokens = owner.CompactThreshold(item),
                        Agents = new Dictionary<string, MultiAgentState>(StringComparer.Ordinal)
                        {
                            ["/root"] = new() { Name = "/root", History = MultiAgentProtocol.InitialHistory(item) }
                        }
                    }, ct, identity.ApiKeyId);
                }
                if (connection.Run is not null && connection.Run.Model != model)
                    throw new BadRequestException("Start a new session to change models.");
                if (!generate)
                {
                    if (connection.Binding is null)
                        throw new BadRequestException("Native prewarm requires a client thread identity.");
                    item.Remove("generate");
                }
            }
            catch (Exception exception) when (exception is BadRequestException or KeyNotFoundException)
            {
                await ErrorAndClose(exception.Message);
                return false;
            }
            connection.Injections = Channel.CreateBounded<MultiAgentInjection>(new BoundedChannelOptions(limits.MaxPendingInjections)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait
            });
            connection.ActiveStop?.Dispose();
            connection.ActiveStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connection.ActiveResponseId = "";
            connection.ActiveModel = "";
            connection.TerminalResponseId = "";
            connection.IdentityReservation?.Dispose();
            // 命令仅由已打开 KnownIds 的接收循环调用，保持原初始化边界。
            connection.IdentityReservation = connection.KnownIds!.ReserveIdentity(ct);
            connection.Active = Execute(item, connection.Run, connection.Injections, generate, connection.ActiveStop.Token);
            return true;
        }
        /// <summary>
        /// 校验响应身份后取消活动执行，拒绝命令不改变当前响应或关闭连接。
        /// </summary>
        private async Task HandleInterruptAsync(Dictionary<string, object?> item)
        {
            var responseId = JsonDictionaryValue.String(item, "response_id");
            var mode = JsonDictionaryValue.String(item, "mode");
            if (responseId.Length == 0 || mode is not ("" or "discard_partial_items"))
            {
                await Send(new Dictionary<string, object?>
                {
                    ["type"] = "response.interrupt.failed",
                    ["response_id"] = responseId,
                    ["error"] = new Dictionary<string, object?>
                    {
                        ["code"] = "invalid_request",
                        ["message"] = "response.interrupt requires response_id and mode discard_partial_items."
                    }
                });
                return;
            }

            var interrupted = false;
            if (!connection.Active.IsCompleted && connection.ActiveResponseId == responseId
                && connection.TerminalResponseId != responseId && connection.ActiveStop is not null)
            {
                connection.ActiveStop.Cancel();
                await connection.Active;
                interrupted = connection.TerminalResponseId != responseId;
            }

            if (connection.KnownIds!.Knows(responseId) || connection.ActiveResponseId == responseId || connection.TerminalResponseId == responseId)
            {
                await Send(new Dictionary<string, object?>
                {
                    ["type"] = "response.interrupt.accepted",
                    ["response_id"] = responseId
                });
                if (interrupted)
                {
                    await Send(new Dictionary<string, object?>
                    {
                        ["type"] = "response.incomplete",
                        ["response"] = InterruptedResponse(responseId, connection.ActiveModel)
                    });
                }
            }
            else
            {
                await Send(new Dictionary<string, object?>
                {
                    ["type"] = "response.interrupt.failed",
                    ["response_id"] = responseId,
                    ["error"] = new Dictionary<string, object?>
                    {
                        ["code"] = "response_not_found",
                        ["message"] = "The response was not found on this connection."
                    }
                });
            }
        }
        /// <summary>
        /// 校验旧代理工具注入，按原字节/队列上限接收并绑定释放租约；原生路径保持禁用。
        /// </summary>
        private async Task<bool> HandleInjectAsync(Dictionary<string, object?> item, MultiAgentStreamingOptions limits)
        {
            if (connection.Binding is not null)
            {
                await ErrorAndClose("Native clients return tool results in the next response.create. response.inject is supported only for legacy server agents.");
                return false;
            }
            var responseId = JsonDictionaryValue.String(item, "response_id");
            if (responseId.Length == 0 || JsonDictionaryValue.Get(item, "input") is not List<object?> input
                || input.Count == 0 || input.Any(value => value is not IReadOnlyDictionary<string, object?> output
                    || JsonDictionaryValue.String(output, "type") is not ("function_call_output" or "custom_tool_call_output")
                    || JsonDictionaryValue.String(output, "call_id").Length == 0 || !output.ContainsKey("output")))
            {
                await ErrorAndClose("response.inject requires response_id and a non-empty input array of objects.");
                return false;
            }
            var responseCompleted = connection.TerminalResponseId == responseId;
            if (!responseCompleted && !connection.Active.IsCompleted && connection.Injections is not null)
            {
                var weight = InjectionWeight(input, limits.MaxPendingInjectionBytes);
                var charged = Interlocked.Add(ref connection.PendingInjectionBytes, weight);
                if (charged <= limits.MaxPendingInjectionBytes)
                {
                    var queued = new MultiAgentInjection { ResponseId = responseId, Input = input, QueueLease = new InjectionLease(() => Interlocked.Add(ref connection.PendingInjectionBytes, -weight)) };
                    if (connection.Injections.Writer.TryWrite(queued)) return true;
                    queued.Dispose();
                }
                else Interlocked.Add(ref connection.PendingInjectionBytes, -weight);
                await Send(new()
                {
                    ["type"] = "response.inject.failed",
                    ["response_id"] = responseId,
                    ["input"] = input,
                    ["error"] = new Dictionary<string, object?> { ["code"] = "queue_limit_exceeded", ["message"] = "The injection queue admission limit was reached; the input was not accepted." }
                });
                return true;
            }
            await InjectionFailed(responseId, input);
            return true;
        }
        private static Dictionary<string, object?> InterruptedResponse(string id, string model) => new()
        {
            ["id"] = id,
            ["object"] = "response",
            ["status"] = "incomplete",
            ["model"] = model,
            ["output"] = new List<object?>(),
            ["incomplete_details"] = new Dictionary<string, object?> { ["reason"] = "interrupted" }
        };
        private sealed class InjectionLease(Action release) : IDisposable
        { private Action? _release = release; public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke(); }
        private static long InjectionWeight(object? value, long cap, int depth = 0)
        {
            if (depth > 64) return cap + 1;
            if (value is string text) return 24L + 2L * text.Length;
            long total = 64;
            if (value is IReadOnlyDictionary<string, object?> map)
            { foreach (var pair in map) { total += 64 + 2L * pair.Key.Length + InjectionWeight(pair.Value, cap, depth + 1); if (total > cap) return cap + 1; } }
            else if (value is IReadOnlyList<object?> items)
            { foreach (var item in items) { total += 8 + InjectionWeight(item, cap, depth + 1); if (total > cap) return cap + 1; } }
            return total;
        }
    }

    /// <summary>
    /// 一条连接持有活动响应、终态、注入和身份状态；资源生命周期仍由连接入口负责。
    /// </summary>
    private sealed class ResponsesWebSocketState
    {
        public Task Active { get; set; } = Task.CompletedTask;
        public CancellationTokenSource? ActiveStop { get; set; }
        public string ActiveResponseId { get; set; } = "";
        public string ActiveModel { get; set; } = "";
        public string TerminalResponseId { get; set; } = "";
        public Channel<MultiAgentInjection>? Injections { get; set; }
        public MultiAgentRun? Run { get; set; }
        public NativeClientSession? Binding { get; set; }
        public string? SessionId { get; set; }
        public ClientConnectionCache.Connection? KnownIds { get; set; }
        public SnapshotReservation? IdentityReservation { get; set; }
        public long PendingInjectionBytes;
        public int Sequence { get; set; }
    }
}
