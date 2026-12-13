using System.Text.Json;
using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接读取 Responses 响应，保留消息、思考、引用、拒绝与原生工具语义。
    /// </summary>
    internal static CanonicalResponse ReadCanonicalResponsesResponse(
        Dictionary<string, object?> payload, string? originalModel, JsonElement? rawSnapshot = null)
    {
        var snapshot = rawSnapshot is not null;
        var text = new List<string>();
        var reasoning = new List<string>();
        var refusal = new List<string>();
        var annotations = new List<object?>();
        var calls = new List<CanonicalToolCall>();
        var results = new List<CanonicalToolResult>();
        foreach (var value in ListValue(payload, "output"))
        {
            if (!TryAsObject(value, out var item)) continue;
            var type = GetString(item, "type");
            if (type == "message")
            {
                foreach (var content in ListValue(item, "content"))
                {
                    if (!TryAsObject(content, out var block)) continue;
                    if (GetString(block, "type") is "output_text" or "text")
                    {
                        text.Add(Convert.ToString(GetValue(block, "text")) ?? string.Empty);
                        annotations.AddRange(NormalizeAnnotations(GetValue(block, "annotations")));
                    }
                    else if (GetString(block, "type") == "refusal")
                        refusal.Add(StringifyContent(GetValue(block, "refusal") ?? string.Empty));
                }
            }
            else if (type == "reasoning")
            {
                var part = ResponsesReasoningToText(item);
                if (!string.IsNullOrEmpty(part)) reasoning.Add(part);
            }
            else if (type == "mcp_call")
                ReadCanonicalResponsesMcp(item, snapshot, calls, results);
            else if (!IsServerExecutedToolSearchResponseItem(item) && IsResponsesToolCallLike(item))
            {
                var name = ResponsesToolCallName(item);
                var arguments = ResponsesToolCallArguments(item);
                if (GetResponsesToolCallKind(name) == ResponsesToolCallKind.CustomTool)
                    arguments = NormalizeApplyPatchArguments(type ?? string.Empty, name, arguments);
                var serialized = JsonDumps(arguments);
                var id = GetValue(item, "call_id") ?? GetValue(item, "id") ?? NewId("call");
                var namespaceName = GetValue(item, "namespace");
                calls.Add(new CanonicalToolCall
                {
                    Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
                    Name = snapshot ? ProtocolJson.To<string>(name) ?? string.Empty : Convert.ToString(name) ?? string.Empty,
                    Namespace = snapshot ? ProtocolJson.To<string>(namespaceName) : namespaceName as string,
                    Arguments = snapshot ? ProtocolJson.ToElement(serialized) : default,
                    WireId = snapshot ? null : new(id),
                    WireName = snapshot ? null : new(name),
                    WireArguments = snapshot ? null : new(serialized)
                });
            }
        }
        var responseId = GetValue(payload, "id") ?? NewId("resp");
        var model = originalModel ?? GetValue(payload, "model");
        var created = GetValue(payload, "created_at") ?? Now();
        var failed = HasNonNullValue(payload, "error") || GetString(payload, "status") == "failed";
        var error = failed
            ? DeepCopy(GetValue(payload, "error")) ?? Obj(
                ("type", "upstream_error"), ("message", "The upstream response failed."))
            : null;
        var usage = ObjectValue(payload, "usage");
        return new CanonicalResponse
        {
            SourceProtocol = ProtocolKind.Responses,
            Id = snapshot ? ProtocolJson.To<string>(responseId) ?? string.Empty : Convert.ToString(responseId) ?? string.Empty,
            Model = snapshot ? ProtocolJson.To<string>(model) : Convert.ToString(model),
            Created = snapshot
                ? rawSnapshot!.Value.TryGetProperty("created_at", out var rawCreated) ? ProtocolJson.To<long?>(rawCreated) : null
                : created switch { long timestamp => timestamp, int timestamp => timestamp, _ => null },
            WireIdentity = snapshot ? null : new(responseId, model, created),
            Text = string.Concat(text),
            Reasoning = string.Concat(reasoning),
            Refusal = string.Concat(refusal),
            Annotations = snapshot ? annotations.Select(ProtocolJson.ToElement).ToList() : [],
            WireAnnotations = snapshot ? null : annotations,
            ToolCalls = calls,
            ToolResults = results,
            FinishReason = ResponsesStatusToCanonicalFinishReason(payload, calls.Count > 0),
            Usage = new CanonicalUsage
            {
                InputTokens = ToInt(GetValue(usage, "input_tokens") ?? GetValue(usage, "prompt_tokens")),
                OutputTokens = ToInt(GetValue(usage, "output_tokens") ?? GetValue(usage, "completion_tokens")),
                TotalTokens = ToInt(GetValue(usage, "total_tokens")),
                CachedTokens = NestedCachedTokens(usage, "input_tokens_details"),
                ExtensionData = ReadCanonicalUsageSnapshotExtensions(rawSnapshot)
            },
            Status = snapshot && rawSnapshot!.Value.TryGetProperty("status", out var status)
                ? ProtocolJson.To<string>(status) : failed ? "failed" : null,
            Error = snapshot ? ProtocolJson.ToElement(error) : null,
            WireError = snapshot || !failed ? null : new(error),
            Raw = rawSnapshot,
            ExtensionData = rawSnapshot is { } raw ? ReadCanonicalSnapshotExtensions(raw, failed,
                "id", "model", "created", "text", "reasoning", "refusal", "annotations",
                "tool_calls", "tool_results", "finish_reason", "usage") : null
        };
    }

    /// <summary>
    /// 读取原生 MCP 调用及结果，保留服务器值、原始 ID 关联和输出/error 优先级。
    /// </summary>
    private static void ReadCanonicalResponsesMcp(
        Dictionary<string, object?> item, bool snapshot,
        List<CanonicalToolCall> calls, List<CanonicalToolResult> results)
    {
        var id = GetValue(item, "id") ?? NewId("mcp");
        var name = GetValue(item, "name");
        var arguments = GetValue(item, "arguments") ?? "{}";
        var server = GetValue(item, "server_label");
        calls.Add(new CanonicalToolCall
        {
            Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
            Name = snapshot ? ProtocolJson.To<string>(name) ?? string.Empty : Convert.ToString(name) ?? string.Empty,
            NativeType = "mcp",
            ServerName = server as string,
            Arguments = snapshot ? ProtocolJson.ToElement(arguments) : default,
            WireId = snapshot ? null : new(id),
            WireName = snapshot ? null : new(name),
            WireArguments = snapshot ? null : new(arguments),
            WireServerName = snapshot ? null : new(server),
            ExtensionData = snapshot && server is not string
                ? new() { ["server_name"] = ProtocolJson.ToElement(server) } : null
        });
        if (HasNonNullValue(item, "output") || HasNonNullValue(item, "error"))
        {
            var output = GetValue(item, "output") ?? GetValue(item, "error") ?? string.Empty;
            var isError = HasNonNullValue(item, "error");
            results.Add(new CanonicalToolResult
            {
                Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
                NativeType = "mcp",
                Output = snapshot ? ProtocolJson.ToElement(output) : default,
                IsError = isError,
                WireId = snapshot ? null : new(id),
                WireOutput = snapshot ? null : new(output),
                WireIsError = snapshot ? null : new(isError)
            });
        }
    }
}
