using System.Text.Json;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接读取 Chat 响应；提供快照时保留公开 Canonical 契约，否则保留生产 wire 值。
    /// </summary>
    internal static CanonicalResponse ReadCanonicalChatResponse(
        Dictionary<string, object?> payload, string? originalModel,
        IReadOnlyDictionary<string, ResponsesToolCallMapping>? toolCallMappings,
        JsonElement? rawSnapshot = null)
    {
        var choice = FirstObject(ListValue(payload, "choices")) ?? new Dictionary<string, object?>(StringComparer.Ordinal);
        var message = ObjectValue(choice, "message");
        var id = GetValue(payload, "id") ?? NewId("chatcmpl");
        var model = originalModel ?? GetValue(payload, "model");
        var created = GetValue(payload, "created") ?? Now();
        var failed = HasNonNullValue(payload, "error") || GetString(payload, "status") == "failed";
        var error = failed
            ? DeepCopy(GetValue(payload, "error")) ?? Obj(
                ("type", "upstream_error"), ("message", "The upstream response failed."))
            : null;
        var snapshot = rawSnapshot is not null;
        var annotations = NormalizeAnnotations(GetValue(message, "annotations"));

        return new CanonicalResponse
        {
            SourceProtocol = ProtocolKind.Chat,
            Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
            Model = snapshot ? ProtocolJson.To<string>(model) : Convert.ToString(model),
            Created = snapshot
                ? rawSnapshot!.Value.TryGetProperty("created", out var rawCreated)
                    ? ProtocolJson.To<long?>(rawCreated) : null
                : created switch { long value => value, int value => value, _ => null },
            WireIdentity = snapshot ? null : new(id, model, created),
            Text = StringifyContent(GetValue(message, "content") ?? string.Empty),
            Reasoning = ChatReasoningText.Extract(message),
            Refusal = StringifyContent(GetValue(message, "refusal") ?? string.Empty),
            Annotations = snapshot ? annotations.Select(ProtocolJson.ToElement).ToList() : [],
            WireAnnotations = snapshot ? null : annotations,
            ToolCalls = ReadCanonicalChatCalls(message, toolCallMappings, snapshot),
            FinishReason = ChatFinishReasonToCanonical(GetValue(choice, "finish_reason")),
            Usage = ReadCanonicalChatUsage(ObjectValue(payload, "usage"), rawSnapshot),
            Status = snapshot && rawSnapshot!.Value.TryGetProperty("status", out var rawStatus)
                ? ProtocolJson.To<string>(rawStatus) : failed ? "failed" : null,
            Error = snapshot ? ProtocolJson.ToElement(error) : null,
            WireError = snapshot || !failed ? null : new(error),
            Raw = rawSnapshot,
            ExtensionData = rawSnapshot is { } raw ? ReadCanonicalSnapshotExtensions(raw, failed,
                "id", "model", "created", "text", "reasoning", "refusal", "annotations",
                "tool_calls", "finish_reason", "usage") : null
        };
    }

    /// <summary>
    /// 读取 Chat 工具调用，复用已声明的工具类型与名称恢复，不重复推断 wire 身份。
    /// </summary>
    private static List<CanonicalToolCall> ReadCanonicalChatCalls(
        Dictionary<string, object?> message,
        IReadOnlyDictionary<string, ResponsesToolCallMapping>? mappings, bool snapshot)
    {
        var calls = new List<CanonicalToolCall>();
        foreach (var item in ListValue(message, "tool_calls"))
        {
            if (!TryAsObject(item, out var call)) continue;
            var callType = GetString(call, "type") ?? "function";
            var function = ObjectValue(call, callType == "custom" ? "custom" : "function");
            var name = GetString(function, "name");
            var shape = ResolveResponsesToolCallShape(name, mappings);
            if (callType == "custom" && mappings is not null && shape.ItemType != "custom_tool_call")
                throw new UpstreamException("Upstream custom call conflicts with the declared tool type.");
            var responseName = string.IsNullOrEmpty(shape.Name) ? name : shape.Name;
            var namespaceName = mappings is not null
                ? shape.Namespace : NamespaceCallParts(responseName, shape.Namespace).Namespace;
            var arguments = callType == "custom"
                ? GetValue(function, "input") ?? string.Empty
                : GetValue(function, "arguments") ?? "{}";
            if (callType == "function" && UsesCustomInputEnvelope(name, mappings))
                arguments = DecodeCustomToolArguments(arguments);
            var nativeType = mappings is not null ? "function" : null;
            if (callType == "custom") nativeType = "custom";
            if (shape.Kind != ResponsesToolCallKind.Function)
            {
                nativeType = shape.Kind == ResponsesToolCallKind.CustomTool
                    ? "apply_patch"
                    : shape.ItemType == "custom_tool_call" ? "custom"
                    : shape.ItemType.EndsWith("_call", StringComparison.Ordinal)
                        ? shape.ItemType[..^"_call".Length] : shape.ItemType;
            }
            var id = GetValue(call, "id") ?? NewId("call");
            calls.Add(new CanonicalToolCall
            {
                Id = snapshot ? ProtocolJson.To<string>(id) ?? string.Empty : Convert.ToString(id) ?? string.Empty,
                Name = responseName ?? string.Empty,
                Namespace = namespaceName,
                NativeType = nativeType,
                Arguments = snapshot ? ProtocolJson.ToElement(arguments) : default,
                WireId = snapshot ? null : new(id),
                WireName = snapshot ? null : new(responseName),
                WireArguments = snapshot ? null : new(arguments)
            });
        }
        return calls;
    }

    /// <summary>
    /// 读取规范化 token 计数，公开快照的扩展明细共享原始不可变 usage 值。
    /// </summary>
    private static CanonicalUsage ReadCanonicalChatUsage(
        Dictionary<string, object?> usage, JsonElement? snapshot)
    {
        return new CanonicalUsage
        {
            InputTokens = ToInt(GetValue(usage, "prompt_tokens") ?? GetValue(usage, "input_tokens")),
            OutputTokens = ToInt(GetValue(usage, "completion_tokens") ?? GetValue(usage, "output_tokens")),
            TotalTokens = ToInt(GetValue(usage, "total_tokens")),
            CachedTokens = NestedCachedTokens(usage, "prompt_tokens_details", "input_tokens_details"),
            ExtensionData = ReadCanonicalUsageSnapshotExtensions(snapshot)
        };
    }

    /// <summary>
    /// 从不可变 usage 快照读取非规范计数字段，供各协议读取器共享扩展规则。
    /// </summary>
    private static Dictionary<string, JsonElement>? ReadCanonicalUsageSnapshotExtensions(JsonElement? snapshot)
    {
        if (snapshot is { } raw && raw.TryGetProperty("usage", out var rawUsage)
            && rawUsage.ValueKind == JsonValueKind.Object)
        {
            var extensions = rawUsage.EnumerateObject()
                .Where(property => property.Name is not ("input_tokens" or "output_tokens" or "total_tokens" or "cached_tokens"))
                .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
            return extensions.Count == 0 ? null : extensions;
        }
        return null;
    }

    /// <summary>
    /// 保留原图未占用的根扩展，失败时 status/error 由规范字段接管。
    /// </summary>
    private static Dictionary<string, JsonElement>? ReadCanonicalSnapshotExtensions(
        JsonElement raw, bool failed, params string[] known)
    {
        var fields = new HashSet<string>(known, StringComparer.Ordinal);
        if (failed) { fields.Add("status"); fields.Add("error"); }
        var extensions = raw.EnumerateObject().Where(property => !fields.Contains(property.Name))
            .ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
        return extensions.Count == 0 ? null : extensions;
    }
}
