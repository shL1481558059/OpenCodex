using System.Text.Json;
using OpenCodex.CoreBase.Abstractions;

namespace OpenCodex.Core.Services.MultiAgent;

public sealed partial class MultiAgentRuntime
{
    /// <summary>
    /// 后代有排队任务或非终结状态时，父任务尚不能完成，保留原字符串状态范围。
    /// </summary>
    private bool HasUnfinishedDescendants(MultiAgentState agent) => _run.Agents.Values.Any(a =>
        a.Name.StartsWith(agent.Name + "/", StringComparison.Ordinal)
        && (a.PendingTasks.Count > 0 || a.Status is not ("completed" or "failed" or "incomplete" or "interrupted")));

    /// <summary>
    /// 首次开始当前任务时固定代次，已预占的任务不重新初始化。
    /// </summary>
    private static void BeginTask(MultiAgentState agent)
    {
        if (agent.TaskStarted) return;
        agent.TaskStarted = true;
        if (agent.CurrentTaskGeneration == 0) agent.CurrentTaskGeneration = agent.Generation;
    }

    /// <summary>
    /// 为新任务分配递增代次并隔离消息，空闲 actor 立即预占下一任务。
    /// </summary>
    private void QueueTask(MultiAgentState agent, List<object?> messages, string description)
    {
        agent.PendingTasks.Add(new MultiAgentPendingTask
        {
            Generation = ++agent.Generation,
            Description = description,
            Messages = messages.Select(WebSearchPayload.DeepCopy).ToList()
        });
        if (!agent.TaskStarted) StartNextTask(agent);
    }

    /// <summary>
    /// 按队列顺序预占下一任务，保留待工具/等待状态，不把多次分派合为同一任务。
    /// </summary>
    private bool StartNextTask(MultiAgentState agent)
    {
        if (agent.TaskStarted || agent.PendingTasks.Count == 0) return false;
        var next = agent.PendingTasks[0];
        agent.PendingTasks.RemoveAt(0);
        agent.CurrentTaskGeneration = next.Generation;
        agent.LastTaskMessage = next.Description;
        agent.LastError = null;
        agent.CurrentTurnStart = agent.History.Count;
        agent.CurrentTurnPrefix.Clear();
        agent.Mailbox.AddRange(next.Messages);
        // 立即预占，防止调度前的后续分派被合并到同一任务。
        agent.TaskStarted = true;
        agent.Status = _run.PendingCalls.Values.Contains(agent.Name) ? "tool_wait"
            : agent.WaitingCallId is not null ? "waiting" : "ready";
        return true;
    }

    /// <summary>
    /// 压缩历史前保存当前任务原片段，摘要只作为上下文，不重复记入任务原记录。
    /// </summary>
    private static void ApplyCompactedHistory(MultiAgentState agent, List<object?> history)
    {
        if (agent.TaskStarted)
            agent.CurrentTurnPrefix.AddRange(agent.History.Skip(agent.CurrentTurnStart).Select(WebSearchPayload.DeepCopy));
        agent.History = history;
        // 摘要属于上下文，不是当前任务原始记录的第二份副本。
        agent.CurrentTurnStart = history.Count;
    }

    /// <summary>
    /// 将已开始任务的原片段和当前历史提交为同一代次轮次，之后解除预占。
    /// </summary>
    private void FinishTask(MultiAgentState agent, string status)
    {
        if (!agent.TaskStarted) return;
        agent.CompletedTurns.Add(new MultiAgentTaskTurn
        {
            Generation = agent.CurrentTaskGeneration,
            Status = status,
            Items = agent.CurrentTurnPrefix.Concat(agent.History.Skip(agent.CurrentTurnStart)).Select(WebSearchPayload.DeepCopy).ToList()
        });
        agent.CurrentTurnPrefix.Clear();
        agent.CurrentTurnStart = agent.History.Count;
        agent.TaskStarted = false;
    }

    /// <summary>
    /// 保存子代理失败并通知父代理，然后尝试下一任务，不取消其他兄弟任务。
    /// </summary>
    private async Task FailAgent(MultiAgentState agent, string status, string message)
    {
        agent.Status = status;
        agent.LastError = message;
        FinishTask(agent, status);
        await Send(agent.Name, agent.Parent, JsonSerializer.Serialize(new
        {
            status,
            error = message,
            task = agent.LastTaskMessage,
            generation = agent.CurrentTaskGeneration
        }), "FAILURE");
        StartNextTask(agent);
    }
}
