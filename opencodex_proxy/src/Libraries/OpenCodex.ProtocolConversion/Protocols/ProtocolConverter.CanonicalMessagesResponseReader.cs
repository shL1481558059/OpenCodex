using System.Text.Json;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接读取 Messages 响应，保留思考签名、MCP 结果与生产/公开快照边界。
    /// </summary>
    internal static CanonicalResponse ReadCanonicalMessagesResponse(
        Dictionary<string, object?> payload, string? originalModel,
        IReadOnlyDictionary<string, ResponsesToolCallMapping>? mappings, JsonElement? rawSnapshot = null)
    {
        var snapshot = rawSnapshot is not null;
        var text = new List<string>();
        var reasoning = new List<string>();
        var thinkingBlocks = new List<object?>();
        var calls = new List<CanonicalToolCall>();
        var results = new List<CanonicalToolResult>();
        foreach (var item in ListValue(payload, "content"))
        {
            if (!TryAsObject(item, out var block)) continue;
            var type = GetString(block, "type");
            if (type is "thinking" or "redacted_thinking")
            {
                var cleaned = Obj(("type", type));
                if (type == "thinking")
                {
                    var value = StringifyContent(GetValue(block, "thinking") ?? string.Empty);
                    if (!string.IsNullOrEmpty(value)) reasoning.Add(value);
                    cleaned["thinking"] = value;
                }
                else if (block.TryGetValue("data", out var data)) cleaned["data"] = data;
                if (block.TryGetValue("signature", out var signature)) cleaned["signature"] = signature;
                thinkingBlocks.Add(cleaned);
            }
            else if (type == "text") text.Add(Convert.ToString(GetValue(block, "text")) ?? string.Empty);
            else if (type is "tool_use" or "mcp_tool_use")
                calls.Add(ReadCanonicalMessagesCall(block, mappings, snapshot));
            else if (type == "mcp_tool_result")
            {
                var resultId = GetValue(block, "tool_use_id");
                var output = StringifyContent(GetValue(block, "content") ?? string.Empty);
                var isError = GetValue(block, "is_error") ?? false;
                results.Add(new CanonicalToolResult
                {
                    Id = snapshot ? ProtocolJson.To<string>(resultId) ?? string.Empty : Convert.ToString(resultId) ?? string.Empty,
                    Output = snapshot ? ProtocolJson.ToElement(output) : default,
                    IsError = snapshot ? ProtocolJson.To<bool?>(isError) : isError as bool?,
                    NativeType = "mcp",
                    WireId = snapshot ? null : new(resultId),
                    WireOutput = snapshot ? null : new(output),
                    WireIsError = snapshot ? null : new(isError)
                });
            }
        }
        var id = GetValue(payload, "id") ?? NewId("msg");
        var model = originalModel ?? GetValue(payload, "model");
        var failed = HasNonNullValue(payload, "error") || GetString(payload, "status") == "failed";
        var error = failed
            ? DeepCopy(GetValue(payload, "error")) ?? Obj(
                ("type", "upstream_error"), ("message", "The upstream response failed."))
            : null;
        var created = Now();
        var encoded = thinkingBlocks.Count > 0
            && thinkingBlocks.Any(item => (item as Dictionary<string, object?>)?.ContainsKey("signature") == true)
                ? EncodeAnthropicThinkingBlocks(thinkingBlocks) : null;
        return new CanonicalResponse
        {
            SourceProtocol = ProtocolKind.Messages,
            Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
            Model = snapshot ? ProtocolJson.To<string>(model) : Convert.ToString(model),
            Created = snapshot
                ? rawSnapshot!.Value.TryGetProperty("created", out var rawCreated) ? ProtocolJson.To<long?>(rawCreated) : null
                : created,
            WireIdentity = snapshot ? null : new(id, model, created),
            Text = string.Concat(text),
            Reasoning = string.Concat(reasoning),
            AnthropicThinkingEncrypted = encoded,
            ToolCalls = calls,
            ToolResults = results,
            FinishReason = MessagesStopReasonToCanonical(GetValue(payload, "stop_reason")),
            Usage = ReadCanonicalMessagesUsage(ObjectValue(payload, "usage"), rawSnapshot),
            Status = snapshot && rawSnapshot!.Value.TryGetProperty("status", out var status)
                ? ProtocolJson.To<string>(status) : failed ? "failed" : null,
            Error = snapshot ? ProtocolJson.ToElement(error) : null,
            WireError = snapshot || !failed ? null : new(error),
            Raw = rawSnapshot,
            ExtensionData = rawSnapshot is { } raw ? ReadCanonicalSnapshotExtensions(raw, failed,
                "id", "model", "created", "text", "reasoning", "anthropic_thinking_encrypted",
                "tool_calls", "tool_results", "finish_reason", "usage") : null
        };
    }

    /// <summary>
    /// 读取普通或 MCP 调用，复用类型/名称恢复并保留 wire 参数和服务器值。
    /// </summary>
    private static CanonicalToolCall ReadCanonicalMessagesCall(
        Dictionary<string, object?> block, IReadOnlyDictionary<string, ResponsesToolCallMapping>? mappings, bool snapshot)
    {
        var mcp = GetString(block, "type") == "mcp_tool_use";
        var name = GetValue(block, "name");
        var arguments = JsonDumps(GetValue(block, "input") ?? new Dictionary<string, object?>());
        if (!mcp && UsesCustomInputEnvelope(name, mappings)) arguments = DecodeCustomToolArguments(arguments);
        string? namespaceName = null;
        var nativeType = mcp ? "mcp" : mappings is not null ? "function" : null;
        if (!mcp)
        {
            var shape = ResolveResponsesToolCallShape(name, mappings);
            if (mappings is not null) { name = shape.Name; namespaceName = shape.Namespace; }
            if (shape.Kind != ResponsesToolCallKind.Function)
            {
                nativeType = shape.Kind == ResponsesToolCallKind.CustomTool ? "apply_patch"
                    : shape.ItemType == "custom_tool_call" ? "custom"
                    : shape.ItemType.EndsWith("_call", StringComparison.Ordinal)
                        ? shape.ItemType[..^"_call".Length] : shape.ItemType;
                if (!string.IsNullOrEmpty(shape.Namespace)) namespaceName = shape.Namespace;
            }
        }
        var id = GetValue(block, "id") ?? NewId("call");
        var server = mcp ? GetValue(block, "server_name") : null;
        return new CanonicalToolCall
        {
            Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
            Name = snapshot ? ProtocolJson.To<string>(name) ?? string.Empty : Convert.ToString(name) ?? string.Empty,
            Namespace = namespaceName,
            NativeType = nativeType,
            ServerName = server as string,
            Arguments = snapshot ? ProtocolJson.ToElement(arguments) : default,
            WireId = snapshot ? null : new(id),
            WireName = snapshot ? null : new(name),
            WireArguments = snapshot ? null : new(arguments),
            WireServerName = snapshot || !mcp ? null : new(server),
            ExtensionData = snapshot && mcp && server is not string
                ? new() { ["server_name"] = ProtocolJson.ToElement(server) } : null
        };
    }

    /// <summary>
    /// 读取 Messages 的输入、输出及 read/creation 缓存计数，不改变聚合口径。
    /// </summary>
    private static CanonicalUsage ReadCanonicalMessagesUsage(Dictionary<string, object?> usage, JsonElement? snapshot)
    {
        var input = ToInt(GetValue(usage, "input_tokens"));
        var output = ToInt(GetValue(usage, "output_tokens"));
        return new CanonicalUsage
        {
            InputTokens = input,
            OutputTokens = output,
            TotalTokens = input + output,
            CachedTokens = ToInt(GetValue(usage, "cache_creation_input_tokens"))
                + ToInt(GetValue(usage, "cache_read_input_tokens")),
            ExtensionData = ReadCanonicalUsageSnapshotExtensions(snapshot)
        };
    }
}
