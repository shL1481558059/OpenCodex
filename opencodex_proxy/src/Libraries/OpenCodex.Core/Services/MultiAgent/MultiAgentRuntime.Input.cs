using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenCodex.Core.Errors;
using OpenCodex.CoreBase.Abstractions;

namespace OpenCodex.Core.Services.MultiAgent;

public sealed partial class MultiAgentRuntime
{
    /// <summary>
    /// 验证本次响应与待处理工具结果，接受后保存再发注入事件，非法输入不改写历史。
    /// </summary>
    private async Task Inject(MultiAgentInjection injection, CancellationToken ct)
    {
        var error = injection.ResponseId == _run.LastResponseId ? null : "response_not_found";
        if (error is null && injection.Input.OfType<Dictionary<string, object?>>()
            .Any(i => !_run.PendingCalls.ContainsKey(Text(i, "call_id")) && !_run.ReceivedCalls.Contains(Text(i, "call_id"))))
            error = "invalid_tool_call";
        if (error is not null)
        {
            await Event("response.inject.failed", ("response_id", injection.ResponseId), ("input", injection.Input),
                ("error", new { code = error, message = "The injection does not reference an active response and pending tool call." }));
            return;
        }
        await AcceptInput(new Dictionary<string, object?> { ["input"] = injection.Input }, ct);
        await _save();
        await Event("response.inject.created", ("response_id", injection.ResponseId));
    }

    /// <summary>
    /// 接收新工具结果和用户消息，保留调用/内容去重、历史插入及客户端通知顺序。
    /// </summary>
    private async Task AcceptInput(Dictionary<string, object?> request, CancellationToken ct)
    {
        var input = JsonDictionaryValue.Get(request, "input") is string text
            ? new List<object?> { Message("user", text) } : JsonDictionaryValue.List(request, "input");
        if (_client is not null && _run.ModelTurns == 0 && _run.PendingCalls.Count == 0)
        {
            // 服务端已建立分支，客户端继承结果属于历史；记录其身份以支持完整历史重试。
            foreach (var inherited in input.OfType<Dictionary<string, object?>>()
                         .Where(item => Text(item, "type") is "function_call_output" or "custom_tool_call_output"))
            {
                var inheritedId = Text(inherited, "call_id");
                if (inheritedId.Length > 0) _run.ReceivedCalls.Add(inheritedId);
            }
        }
        foreach (var item in input.OfType<Dictionary<string, object?>>())
        {
            var type = Text(item, "type");
            if (type is not ("function_call_output" or "custom_tool_call_output")) continue;
            var callId = Text(item, "call_id");
            if (_run.ReceivedCalls.Contains(callId)) continue;
            if (!_run.PendingCalls.TryGetValue(callId, out var agentName))
            {
                if (callId.StartsWith("call_ma_", StringComparison.Ordinal))
                    throw new BadRequestException($"Unknown pending multi-agent tool call: {callId}");
                continue;
            }
            var agent = _run.Agents[agentName];
            var clean = WebSearchPayload.DeepCopyObject(item);
            clean.Remove("agent");
            if (_client?.ToolResult is { } receive)
            {
                var call = agent.History.OfType<Dictionary<string, object?>>()
                    .FirstOrDefault(i => Text(i, "call_id") == callId && Text(i, "type") is "function_call" or "custom_tool_call")
                    ?? throw new UpstreamException("Pending client tool call is missing from agent history.");
                await receive(WebSearchPayload.DeepCopyObject(call), WebSearchPayload.DeepCopyObject(clean), ct);
            }
            _run.PendingCalls.Remove(callId);
            var completedTurn = agent.CompletedTurns.FirstOrDefault(t => t.Items.OfType<Dictionary<string, object?>>()
                .Any(i => Text(i, "call_id") == callId && Text(i, "type") is "function_call" or "custom_tool_call"));
            if (completedTurn is null) agent.History.Add(clean);
            else
            {
                completedTurn.Items.Add(WebSearchPayload.DeepCopy(clean));
                var insertion = agent.History.FindIndex(i => i is Dictionary<string, object?> d && Text(d, "call_id") == callId) + 1;
                while (insertion < agent.History.Count && agent.History[insertion] is Dictionary<string, object?> d
                    && Text(d, "type") is "function_call" or "custom_tool_call" or "function_call_output" or "custom_tool_call_output") insertion++;
                agent.History.Insert(insertion, clean);
                if (insertion <= agent.CurrentTurnStart) agent.CurrentTurnStart++;
            }
            _run.ReceivedCalls.Add(callId);
            if (agent.Status == "tool_wait" && !_run.PendingCalls.Values.Contains(agentName)) agent.Status = "ready";
        }
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in input.OfType<Dictionary<string, object?>>()
            .Where(i => Text(i, "role") == "user" && Text(i, "type") is "" or "message"))
        {
            var key = Text(item, "id");
            if (key.Length == 0)
            {
                var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(item))));
                var occurrence = occurrences.GetValueOrDefault(contentHash) + 1;
                occurrences[contentHash] = occurrence;
                key = $"{Text(request, "previous_response_id")}:{contentHash}:{occurrence}";
            }
            if (_run.SeenUserMessages.Add(key) && _run.ModelTurns > 0)
            {
                var root = _run.Agents["/root"];
                QueueTask(root, [WebSearchPayload.DeepCopy(item)], JsonSerializer.Serialize(item));
                _run.Finished = false;
            }
        }
        if (_client is not null)
        {
            var reports = new List<object?>();
            foreach (var message in input.OfType<Dictionary<string, object?>>().Where(item => Text(item, "type") == "agent_message"))
            {
                var converted = (Dictionary<string, object?>)MultiAgentProtocol.InitialHistory(new()
                { ["input"] = new List<object?> { message } }).Single()!;
                var id = Text(message, "id");
                if (id.Length > 0) converted["id"] = message["id"];
                var key = id.Length > 0 ? "client-agent-message:id:" + id
                    : "client-agent-message:content:" + Convert.ToHexString(SHA256.HashData(
                        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(converted))));
                if (_run.SeenUserMessages.Add(key)) reports.Add(converted);
            }
            if (reports.Count > 0 && _run.ModelTurns > 0)
            {
                var root = _run.Agents["/root"];
                // 报告归当前任务；已完成 actor 对整批报告只恢复一次。
                if (root.TaskStarted) root.Mailbox.AddRange(reports);
                else QueueTask(root, reports, JsonSerializer.Serialize(reports));
                _run.Finished = false;
            }
        }
        _run.ClientInputCount = input.Count;
    }

}
