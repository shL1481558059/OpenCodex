using System.Text.Json;
using System.Threading.Channels;
using OpenCodex.Core.Errors;
using OpenCodex.ProtocolConversion;
using OpenCodex.CoreBase.Abstractions;

namespace OpenCodex.Core.Services.MultiAgent;

// 单一协调器持有状态推进；模型调用由外部委托在独立作用域并发执行。
public sealed partial class MultiAgentRuntime
{
    private readonly MultiAgentRun _run;
    private readonly MultiAgentModelCall _model;
    private readonly Func<Dictionary<string, object?>, Task> _emit;
    private readonly Func<Task> _save;
    private readonly TimeProvider _time;
    private readonly MultiAgentClientRuntimeHooks? _client;
    private readonly Dictionary<string, (Task<Dictionary<string, object?>> Task, CancellationTokenSource Stop, int Generation, string Round, Dictionary<string, object?> Request)> _active = [];
    private readonly List<object?> _output = [];
    private int _sequence;
    private readonly MultiAgentDeltaBudget _deltaBudget;
    private readonly int _maxDeltaFields;

    public MultiAgentRuntime(MultiAgentRun run,
        Func<Dictionary<string, object?>, CancellationToken, Task<Dictionary<string, object?>>> model,
        Func<Dictionary<string, object?>, Task> emit, Func<Task> save, TimeProvider? timeProvider = null,
        MultiAgentClientRuntimeHooks? client = null, MultiAgentStreamingOptions? streamingOptions = null)
        : this(run, (payload, _, token) => model(payload, token), emit, save, timeProvider, client, streamingOptions) { }

    public MultiAgentRuntime(MultiAgentRun run, MultiAgentModelCall model,
        Func<Dictionary<string, object?>, Task> emit, Func<Task> save, TimeProvider? timeProvider = null,
        MultiAgentClientRuntimeHooks? client = null, MultiAgentStreamingOptions? streamingOptions = null)
    {
        _run = run;
        _model = model;
        _emit = emit;
        _save = save;
        _time = timeProvider ?? TimeProvider.System;
        _client = client;
        var options = streamingOptions ?? new();
        _deltaBudget = new MultiAgentDeltaBudget(options);
        _maxDeltaFields = options.MaxAccumulatedDeltaFields;
    }

    /// <summary>
    /// 接收请求后按单协调器推进事件、等待和模型轮次，保留原恢复、失败与持久化顺序。
    /// </summary>
    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> request, CancellationToken ct,
        ChannelReader<MultiAgentInjection>? injections = null)
    {
        var rootActor = await PrepareExecutionAsync(request, ct);
        var startInput = _run.InputTokens;
        var startOutput = _run.OutputTokens;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                await DrainModelEventsAsync();
                if (injections is not null)
                {
                    await DrainInjectionsAsync(injections, ct);
                }
                await CompleteReadyWaitsAsync();
                ScheduleReadyAgents(ct);

                if (_active.Count == 0)
                {
                    if (await WaitForIdleWorkAsync(rootActor, injections, ct)) continue;
                    break;
                }

                await WaitForActiveWorkAsync(injections, ct);
            }
            var response = Response("completed");
            response["usage"] = Usage(_run.InputTokens - startInput, _run.OutputTokens - startOutput);
            await _save();
            await Event("response.completed", ("response", response));
            return response;
        }
        catch (IncompleteModelResponse exception)
        {
            var root = _run.Agents["/root"];
            root.Status = "retryable";
            root.LastError = JsonSerializer.Serialize(exception.Details);
            _run.Finished = false;
            await CloseModelItems();
            var response = Response("incomplete");
            response["incomplete_details"] = exception.Details;
            response["usage"] = Usage(_run.InputTokens - startInput, _run.OutputTokens - startOutput);
            await Event("response.incomplete", ("response", response));
            return response;
        }
        catch (ProxyException exception)
        {
            var root = _run.Agents["/root"];
            var retryable = exception is UpstreamException;
            root.Status = retryable ? "retryable" : "failed";
            root.LastError = exception.Message;
            _run.Finished = false;
            if (!retryable) FinishTask(root, "failed");
            await CloseModelItems();
            var response = Response("failed");
            response["error"] = new Dictionary<string, object?>
            { ["code"] = exception.ErrorType, ["message"] = exception.Message, ["retryable"] = retryable };
            response["usage"] = Usage(_run.InputTokens - startInput, _run.OutputTokens - startOutput);
            await Event("response.failed", ("response", response));
            return response;
        }
        finally
        {
            await FinishActiveOperationsAsync();
        }
    }

    /// <summary>
    /// 接受完整模型与工具批次后提交历史和状态，再发布输出，保留失败回滚及父子任务顺序。
    /// </summary>
    private async Task ProcessTurn(MultiAgentState agent, Dictionary<string, object?> response, string round, CancellationToken ct)
    {
        var usage = JsonDictionaryValue.Object(response, "usage", WebSearchPayload.DeepCopyObject);
        response.Remove("_ocxp_compacted_history", out var compacted);
        _run.InputTokens += WebSearchPayload.ToInt(JsonDictionaryValue.Get(response, "_ocxp_summary_input_tokens"), 0);
        _run.OutputTokens += WebSearchPayload.ToInt(JsonDictionaryValue.Get(response, "_ocxp_summary_output_tokens"), 0);
        _run.InputTokens += WebSearchPayload.ToInt(JsonDictionaryValue.Get(usage, "input_tokens"), 0);
        _run.OutputTokens += WebSearchPayload.ToInt(JsonDictionaryValue.Get(usage, "output_tokens"), 0);
        if (Text(response, "status") == "incomplete")
            throw new IncompleteModelResponse(JsonDictionaryValue.Get(response, "incomplete_details"));
        if (Text(response, "status") == "failed")
            throw new UpstreamException("A model response failed; the multi-agent task has not completed.",
                body: JsonDictionaryValue.Get(response, "error"));
        if (Text(response, "status") != "completed")
            throw new UpstreamException("The model response did not reach a successful terminal status.");
        var items = JsonDictionaryValue.List(response, "output").OfType<Dictionary<string, object?>>().ToList();
        var forkHistory = (compacted as List<object?> ?? agent.History).Select(WebSearchPayload.DeepCopy).ToList();
        var hasCalls = items.Any(i => Text(i, "type") is "function_call" or "custom_tool_call");
        var messages = items.Where(i => Text(i, "type") == "message" && JsonDictionaryValue.List(i, "content")
            .OfType<Dictionary<string, object?>>()
            .Any(part => Text(part, "type") == "output_text" && !string.IsNullOrWhiteSpace(Text(part, "text"))
                || Text(part, "type") == "refusal" && !string.IsNullOrWhiteSpace(Text(part, "refusal"))))
            .ToList();
        var hasFinalMessage = messages.Any(i => Text(i, "phase") != "commentary");
        if (!hasCalls && messages.Count == 0)
            throw new UpstreamException("The model returned neither a nonempty message nor a supported tool call.");
        var preparedCalls = new List<Dictionary<string, object?>>();
        var terminalItems = new List<Dictionary<string, object?>>();
        try
        {
            if (_client is not null)
            {
                // Validate the complete batch before creating any external reservations.
                foreach (var item in items.Where(item => Text(item, "type") is "function_call" or "custom_tool_call"))
                {
                    if (MultiAgentProtocol.ActionName(Text(item, "name")) is not null)
                        throw new UpstreamException("The model returned a server-only collaboration action in native client mode.");
                    if (_client.Tools.Action(item) is not null) _client.Tools.Arguments(item);
                }
            }
            for (var sourceIndex = 0; sourceIndex < items.Count; sourceIndex++)
            {
                var raw = items[sourceIndex];
                var item = WebSearchPayload.DeepCopyObject(raw);
                item.Remove("agent");
                var type = Text(item, "type");
                if (type is "function_call" or "custom_tool_call")
                {
                    item["call_id"] = FindLiveItem(round, sourceIndex)?.CallId ?? Id("call_ma");
                    if (_client?.BeforeToolCall is { } prepare)
                    {
                        await prepare(agent, item, forkHistory.Select(WebSearchPayload.DeepCopy).ToList(), ct);
                        preparedCalls.Add(WebSearchPayload.DeepCopyObject(item));
                    }
                }
                terminalItems.Add(item);
            }
        }
        catch
        {
            // Cleanup must finish even when cancellation caused preparation to fail.
            if (preparedCalls.Count > 0 && _client?.RollbackToolCalls is { } rollback)
                await rollback(preparedCalls, CancellationToken.None);
            throw;
        }
        // Commit context only after the model response and the complete tool batch are accepted.
        if (compacted is List<object?> compactedHistory) ApplyCompactedHistory(agent, compactedHistory);
        agent.History.AddRange(terminalItems);
        agent.LastInputTokens = WebSearchPayload.ToInt(JsonDictionaryValue.Get(usage, "input_tokens"), 0);
        agent.Status = hasCalls || !hasFinalMessage ? "ready"
            : agent.Mailbox.Count > 0 ? "ready"
            : HasUnfinishedDescendants(agent) ? "finalizing" : "completed";
        // Register the whole client batch before exposing any executable item. A
        // disconnect after the first done event must not orphan the remaining calls.
        foreach (var item in terminalItems.Where(i => Text(i, "type") is "function_call" or "custom_tool_call"))
        {
            if (_client is null && Text(item, "type") == "function_call"
                && MultiAgentProtocol.ActionName(Text(item, "name")) is not null) continue;
            _run.PendingCalls.Add(Text(item, "call_id"), agent.Name);
            agent.Status = "tool_wait";
        }
        foreach (var item in terminalItems.Where(i => Text(i, "type") == "message"))
            item["phase"] = agent.Status == "completed" && Text(item, "phase") != "commentary"
                ? "final_answer" : "commentary";
        if (!hasCalls && agent.Status == "completed") FinishTask(agent, "completed");
        await _save();
        for (var sourceIndex = 0; sourceIndex < terminalItems.Count; sourceIndex++)
        {
            var item = terminalItems[sourceIndex];
            var type = Text(item, "type");
            if (_client is null && type == "function_call" && MultiAgentProtocol.ActionName(Text(item, "name")) is { } action)
                await ExecuteAction(agent, item, action, forkHistory);
            else if (type is "function_call" or "custom_tool_call")
            {
                await FinishModelItem(agent.Name, round, sourceIndex, item);
            }
            else if (type == "message")
            {
                await FinishModelItem(agent.Name, round, sourceIndex, item);
            }
            else if (FindLiveItem(round, sourceIndex) is not null)
                await FinishModelItem(agent.Name, round, sourceIndex, item);
        }
        if (_client is null && !hasCalls && agent.Status == "completed" && agent.Parent.Length > 0)
        {
            var text = string.Join("\n", items.Where(i => Text(i, "type") == "message")
                .SelectMany(i => JsonDictionaryValue.List(i, "content")).OfType<Dictionary<string, object?>>()
                .Select(i => Text(i, "text")));
            await Send(agent.Name, agent.Parent, text, "FINAL_ANSWER");
        }
        if (!hasCalls && agent.Status == "completed") StartNextTask(agent);
    }

    private void DeliverMailbox(MultiAgentState agent)
    {
        agent.History.AddRange(agent.Mailbox);
        agent.Mailbox.Clear();
    }

    private string AgentInstructions(MultiAgentState agent)
    {
        if (_client is not null)
            return $"Your identity is {_client.AgentName}. Parent: {_client.ParentName}. Use the provided collaboration tools for agent coordination. The client manages native agent threads, tools and lifecycle; the OpenCodex server manages each agent's model context and token-based compaction. All agents share the client workspace. Your final answer completes your current task."
                + (_client.ParentName.Length > 0
                    ? " Inherited conversation is background context. Execute your latest assigned task; the ancestor's request to delegate has already been fulfilled by creating you."
                    : " Synthesize completed subagent reports before giving your final answer.");
        return $"{MultiAgentProtocol.RootInstructions}\nYour identity is {agent.Name}. Parent: {agent.Parent}. Use only ocxp_ma_* actions for agent coordination. Your final answer completes your current task and is delivered to your parent. All agents share the client workspace.\n{(agent.Parent.Length > 0 ? $"Inherited conversation is background context. Execute your latest assigned task below; the ancestor's request to delegate has already been fulfilled by creating you.\nCurrent assignment: {agent.LastTaskMessage}" : "Synthesize completed subagent reports before giving your final answer.")}";
    }

    private async Task Item(string agent, Dictionary<string, object?> source)
    {
        var item = WebSearchPayload.DeepCopyObject(source);
        item["id"] = Id(Text(item, "type") == "message" ? "msg" : "item");
        item["agent"] = new Dictionary<string, object?> { ["agent_name"] = _client?.AgentName ?? agent };
        var index = _output.Count;
        _output.Add(item);
        _run.OutputHistory.Add(item);
        var added = WebSearchPayload.DeepCopyObject(item);
        var type = Text(item, "type");
        if (type == "message") { added["content"] = new List<object?>(); added["status"] = "in_progress"; }
        if (type == "function_call") added["arguments"] = "";
        if (type == "custom_tool_call") added["input"] = "";
        await Event("response.output_item.added", ("output_index", index), ("item", added), ("agent", item["agent"]));
        if (type == "message")
        {
            var content = JsonDictionaryValue.List(item, "content");
            for (var n = 0; n < content.Count; n++)
            {
                var part = (Dictionary<string, object?>)content[n]!;
                await Event("response.content_part.added", ("item_id", item["id"]), ("output_index", index), ("content_index", n), ("part", new Dictionary<string, object?> { ["type"] = "output_text", ["text"] = "", ["annotations"] = new List<object?>() }), ("agent", item["agent"]));
                await Event("response.output_text.delta", ("item_id", item["id"]), ("output_index", index), ("content_index", n), ("delta", Text(part, "text")), ("agent", item["agent"]));
                await Event("response.output_text.done", ("item_id", item["id"]), ("output_index", index), ("content_index", n), ("text", Text(part, "text")), ("agent", item["agent"]));
                await Event("response.content_part.done", ("item_id", item["id"]), ("output_index", index), ("content_index", n), ("part", part), ("agent", item["agent"]));
            }
        }
        else if (type is "function_call" or "custom_tool_call")
        {
            var field = type == "function_call" ? "arguments" : "input";
            var input = JsonDictionaryValue.Get(item, field)?.ToString() ?? "";
            await Event($"response.{type}_{field}.delta", ("item_id", item["id"]), ("output_index", index), ("delta", input), ("agent", item["agent"]));
            await Event($"response.{type}_{field}.done", ("item_id", item["id"]), ("output_index", index), (field, input), ("agent", item["agent"]));
        }
        await Event("response.output_item.done", ("output_index", index), ("item", item), ("agent", item["agent"]));
    }

    private Task Event(string type, params (string Key, object? Value)[] fields)
    {
        var data = fields.ToDictionary(p => p.Key, p => p.Value);
        data["type"] = type;
        data["sequence_number"] = _sequence++;
        return _emit(data);
    }

    private Dictionary<string, object?> Response(string status) => new()
    {
        ["id"] = _run.LastResponseId,
        ["object"] = "response",
        ["created_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ["status"] = status,
        ["model"] = _run.Model,
        ["output"] = _output.ToList(),
        ["error"] = null,
        ["parallel_tool_calls"] = true,
        ["usage"] = Usage(0, 0)
    };
    private static Dictionary<string, object?> Usage(long input, long output) => new()
    { ["input_tokens"] = input, ["output_tokens"] = output, ["total_tokens"] = input + output };
    private static string Id(string prefix) => $"{prefix}_{Guid.NewGuid():N}";
    private static string Text(IReadOnlyDictionary<string, object?> value, string key) => JsonDictionaryValue.String(value, key);
    private static Dictionary<string, object?> Message(string role, string text) => new()
    { ["type"] = "message", ["role"] = role, ["content"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "input_text", ["text"] = text } } };

    private sealed class IncompleteModelResponse(object? details) : Exception
    {
        public object? Details { get; } = details;
    }
}
