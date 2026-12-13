using System.Text.Json;
using System.Threading.Channels;
using OpenCodex.Core.Errors;
using OpenCodex.ProtocolConversion;
using OpenCodex.CoreBase.Abstractions;

namespace OpenCodex.Core.Services.MultiAgent;

public sealed partial class MultiAgentRuntime
{
    /// <summary>
    /// 接收模板、指令和工具结果后恢复根任务，再保存并发出创建事件；保留原准备阶段异常边界。
    /// </summary>
    private async Task<MultiAgentState> PrepareExecutionAsync(Dictionary<string, object?> request, CancellationToken ct)
    {
        _run.Template = MultiAgentProtocol.ApplyUpdates(_run.Template, request);
        if (_client is not null) _run.Template = _client.Tools.ApplyToTemplate(_run.Template);
        var instructions = JsonDictionaryValue.List(request, "input").OfType<Dictionary<string, object?>>()
            .Where(i => Text(i, "role") is "system" or "developer" && Text(i, "type") is "" or "message").ToList();
        if (instructions.Count > 0) _run.InstructionMessages = instructions.Select(WebSearchPayload.DeepCopy).ToList();
        await AcceptInput(request, ct);
        // 上游失败不关闭任务；下一请求沿用同代任务和已接收的工具结果。
        var rootActor = _run.Agents["/root"];
        if (rootActor.Status == "retryable")
        {
            rootActor.Status = "ready";
            rootActor.LastError = null;
        }
        if (rootActor.Status == "completed") StartNextTask(rootActor);
        _run.LastResponseId = Id("resp");
        await _save();
        await Event("response.created", ("response", Response("in_progress")));
        await Event("response.in_progress", ("response", Response("in_progress")));
        var knownCalls = JsonDictionaryValue.List(request, "input").OfType<Dictionary<string, object?>>()
            .Where(i => Text(i, "type") is "function_call" or "custom_tool_call").Select(i => Text(i, "call_id")).ToHashSet();
        foreach (var pending in _run.PendingCalls.Where(p => !knownCalls.Contains(p.Key)))
        {
            var call = _run.Agents[pending.Value].History.OfType<Dictionary<string, object?>>()
                .First(i => Text(i, "call_id") == pending.Key);
            await Item(pending.Value, call);
        }
        return rootActor;
    }

    /// <summary>
    /// 由协调器按队列顺序接收模型事件，不在模型任务中直接推进运行状态。
    /// </summary>
    private async Task DrainModelEventsAsync()
    {
        while (_modelEvents.Reader.TryRead(out var modelEvent)) await ProcessModelEvent(modelEvent);
    }

    /// <summary>
    /// 接收外部工具注入，处理成功或失败都释放该注入的队列资源。
    /// </summary>
    private async Task DrainInjectionsAsync(ChannelReader<MultiAgentInjection> injections, CancellationToken ct)
    {
        while (injections.TryRead(out var injection))
            try { await Inject(injection, ct); }
            finally { injection.Dispose(); }
    }

    /// <summary>
    /// 邮箱到达或截止时间到达时完成等待，保留原快照遍历和时刻读取。
    /// </summary>
    private async Task CompleteReadyWaitsAsync()
    {
        foreach (var agent in _run.Agents.Values.ToList())
        {
            if (agent.WaitingCallId is not null && (agent.Mailbox.Count > 0 || agent.WaitUntil <= _time.GetUtcNow()))
                await CompleteWait(agent);
        }
    }

    /// <summary>
    /// 按原 agent 顺序和并发限制启动模型任务，每个任务保留独立载荷、代次、轮次与取消源。
    /// </summary>
    private void ScheduleReadyAgents(CancellationToken ct)
    {
        foreach (var agent in _run.Agents.Values.Where(a => a.Status == "ready").ToList())
        {
            if (_active.ContainsKey(agent.Name) || agent.WaitingCallId is not null || _run.PendingCalls.Values.Contains(agent.Name)) continue;
            if (agent.Name != "/root" && _active.Keys.Count(n => n != "/root") >= _run.MaxConcurrentSubagents)
                continue;
            var compact = agent.LastInputTokens >= _run.CompactThresholdTokens;
            var calls = compact ? 2 : 1;
            BeginTask(agent);
            DeliverMailbox(agent);
            var payload = WebSearchPayload.DeepCopyObject(_run.Template);
            var history = agent.History.Select(WebSearchPayload.DeepCopy).ToList();
            if (_run.InstructionMessages is not null)
                history = _run.InstructionMessages.Select(WebSearchPayload.DeepCopy).Concat(history.Where(i =>
                    i is not Dictionary<string, object?> d || Text(d, "role") is not ("system" or "developer"))).ToList();
            history.Add(Message("developer", AgentInstructions(agent)));
            payload["input"] = history;
            payload["stream"] = false;
            payload["prompt_cache_key"] = $"{_run.Id}:{_client?.AgentName ?? agent.Name}";
            agent.Status = "running";
            _run.ModelTurns += calls;
            var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var round = Id("round");
            _active.Add(agent.Name, (RunModel(payload, compact, compact ? ContinuationAnchors(agent) : [],
                (e, _) => EnqueueModelEvent(agent.Name, round, e, stop.Token), stop.Token), stop, agent.CurrentTaskGeneration, round, payload));
        }
    }
    /// <summary>
    /// 空闲时等待注入或截止时间；返回 false 仅表示按原规则交回控制或完成，不生成空成功。
    /// </summary>
    private async Task<bool> WaitForIdleWorkAsync(
        MultiAgentState rootActor,
        ChannelReader<MultiAgentInjection>? injections,
        CancellationToken ct)
    {
        // HTTP 只剩客户端工具时交回控制；有注入通道时继续同一运行。
        if (_run.PendingCalls.Count > 0)
        {
            if (injections is null) return false;
            var deadline = _run.Agents.Values.Where(a => a.WaitingCallId is not null)
                .Select(a => a.WaitUntil!.Value).Order().FirstOrDefault();
            if (deadline == default)
            {
                if (!await injections.WaitToReadAsync(ct)) throw new OperationCanceledException(ct);
            }
            else
            {
                var timer = Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, (deadline - _time.GetUtcNow()).TotalMilliseconds)), _time, ct);
                await Task.WhenAny(timer, injections.WaitToReadAsync(ct).AsTask());
            }
            return true;
        }
        var waiting = _run.Agents.Values.Where(a => a.Status == "waiting").ToList();
        if (waiting.Count > 0)
        {
            var delay = waiting.Min(a => a.WaitUntil!.Value) - _time.GetUtcNow();
            if (delay > TimeSpan.Zero)
            {
                var timer = Task.Delay(delay, _time, ct);
                if (injections is null) await timer;
                else await Task.WhenAny(timer, injections.WaitToReadAsync(ct).AsTask());
            }
            return true;
        }
        _run.Finished = _run.Agents["/root"].Status == "completed"
            && !HasUnfinishedDescendants(_run.Agents["/root"])
            && _run.Agents["/root"].Mailbox.Count == 0;
        if (!_run.Finished)
            throw new BadRequestException(_run.Agents["/root"].LastError
                ?? "The agent task has not completed and has no runnable work. Resume it with a new task.");
        if (_output.Count == 0)
        {
            // 已提交答案的重试只重放原结果，不再次执行工具或生成空完成。
            var finalItems = rootActor.CompletedTurns.LastOrDefault()?.Items
                .OfType<Dictionary<string, object?>>()
                .Where(i => Text(i, "type") == "message" && Text(i, "phase") == "final_answer")
                .ToList() ?? [];
            if (finalItems.Count == 0)
                throw new BadRequestException("The completed agent task has no final answer available to replay.");
            foreach (var item in finalItems) await Item(rootActor.Name, item);
        }
        return false;
    }

    /// <summary>
    /// 等待模型、事件、注入或截止时间；仅模型任务完成时提交该轮结果并释放其取消源。
    /// </summary>
    private async Task WaitForActiveWorkAsync(ChannelReader<MultiAgentInjection>? injections, CancellationToken ct)
    {
        var waits = _active.Values.Select(v => (Task)v.Task).ToList();
        waits.Add(_modelEvents.Reader.WaitToReadAsync(ct).AsTask());
        if (injections is not null) waits.Add(injections.WaitToReadAsync(ct).AsTask());
        var deadlines = _run.Agents.Values.Where(a => a.WaitingCallId is not null).Select(a => a.WaitUntil!.Value).ToList();
        if (deadlines.Count > 0)
            waits.Add(Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1, (deadlines.Min() - _time.GetUtcNow()).TotalMilliseconds)), _time, ct));
        var finished = await Task.WhenAny(waits);
        if (!_active.Values.Any(v => v.Task == finished)) return;
        var name = _active.First(p => p.Value.Task == finished).Key;
        var operation = _active[name];
        _active.Remove(name);
        var current = _run.Agents[name];
        try
        {
            var result = await operation.Task;
            if (!operation.Stop.IsCancellationRequested)
            {
                if (_client is not null && Text(result, "status") == "completed")
                    ProtocolConversion.ProtocolConversionErrors.Wrap(
                        () => ProtocolConverter.ValidateResponsesToolCalls(operation.Request, result));
                await ProcessTurn(current, result, operation.Round, ct);
            }
            else await CloseModelItems(operation.Round);
        }
        catch (OperationCanceledException) when (operation.Stop.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            await CloseModelItems(operation.Round);
        }
        catch (IncompleteModelResponse exception) when (current.Parent.Length > 0)
        {
            await CloseModelItems(operation.Round);
            await FailAgent(current, "incomplete", JsonSerializer.Serialize(exception.Details));
        }
        catch (ProxyException exception) when (current.Parent.Length > 0)
        {
            await CloseModelItems(operation.Round);
            await FailAgent(current, "failed", exception.Message);
        }
        finally { operation.Stop.Dispose(); }
        await _save();
    }

    /// <summary>
    /// 按原顺序停止模型、取消待处理事件、等待并释放操作，再恢复 running 状态和保存。
    /// </summary>
    private async Task FinishActiveOperationsAsync()
    {
        foreach (var operation in _active.Values) operation.Stop.Cancel();
        while (_modelEvents.Reader.TryRead(out var pendingEvent)) pendingEvent.Accepted.TrySetCanceled();
        foreach (var operation in _active.Values)
        {
            try { await operation.Task; } catch (OperationCanceledException) { } catch (ProxyException) { }
            operation.Stop.Dispose();
        }
        foreach (var agent in _run.Agents.Values.Where(a => a.Status == "running")) agent.Status = "ready";
        _active.Clear();
        foreach (var live in _liveItems.Values) live.Deltas.Clear();
        _liveItems.Clear();
        await _save();
    }
}
