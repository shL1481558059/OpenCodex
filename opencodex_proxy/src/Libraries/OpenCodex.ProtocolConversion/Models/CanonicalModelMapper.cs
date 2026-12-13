using System.Text.Json;
using OpenCodex.ProtocolConversion.Errors;

namespace OpenCodex.ProtocolConversion.Models;

internal static class CanonicalModelMapper
{
    private static readonly HashSet<string> RequestStructureFields = new(StringComparer.Ordinal)
    {
        "model", "messages", "input", "instructions", "system", "tools", "tool_choice", "params"
    };
    private static readonly string[] RequestMessageFields =
    [
        "role", "content", "tool_calls", "tool_call_id", "name", "native_type",
        "reasoning_content", "anthropic_thinking_encrypted", "is_error"
    ];
    /// <summary>
    /// 从已归一化的局部字段生成类型请求，生产路径无需构造整份请求中间图。
    /// </summary>
    internal static CanonicalRequest FromRequestFields(
        object? model, object? messages, object? tools, object? toolChoice, object? parameters,
        ProtocolKind? sourceProtocol, bool preserveWireValues = false,
        Dictionary<string, JsonElement>? extensions = null)
    {
        return new CanonicalRequest
        {
            SourceProtocol = sourceProtocol,
            Model = ReadRequestString(model, preserveWireValues) ?? string.Empty,
            WireModel = preserveWireValues ? new(model) : null,
            Messages = ReadCanonicalRequestMessageFields(messages, preserveWireValues),
            Tools = ReadTools(tools, preserveWireValues),
            ToolChoice = preserveWireValues ? null : ProtocolJson.ToElement(toolChoice),
            WireToolChoice = preserveWireValues ? new(toolChoice) : null,
            Parameters = (preserveWireValues ? null : ReadParameters(parameters))
                ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            WireParameters = preserveWireValues ? parameters as Dictionary<string, object?> : null,
            ExtensionData = extensions
        };
    }

    private static IList<CanonicalMessage> ReadCanonicalRequestMessageFields(object? messages, bool preserveWireValues)
    {
        if (messages is not IList<CanonicalMessage> typed) return ReadRequestMessages(messages, preserveWireValues);
        if (preserveWireValues) return typed;
        // 公开严格边界保留 wire/扩展覆盖与缺失字段，先校验整批调用再读取严格角色。
        return ReadRequestMessages(typed.Select(ProtocolConverter.ProjectCanonicalRequestMessage).Cast<object?>().ToList(),
            preserveWireValues: false);
    }

    public static Dictionary<string, object?> ToSameProtocolResponseGraph(CanonicalResponse value, ProtocolKind source)
    {
        var raw = value.Raw!.Value;
        var result = (Dictionary<string, object?>)ProtocolJson.ToObject(raw)!;
        var baselineResponse = source switch
        {
            ProtocolKind.Chat => ProtocolConverter.ReadCanonicalChatResponse(result, null, null, raw),
            ProtocolKind.Messages => ProtocolConverter.ReadCanonicalMessagesResponse(result, null, null, raw),
            ProtocolKind.Responses => ProtocolConverter.ReadCanonicalResponsesResponse(result, null, raw),
            _ => throw new ArgumentOutOfRangeException("protocol")
        };
        var baseline = ReadResponseProjectionFields(baselineResponse);
        var current = ReadResponseProjectionFields(value);
        var changed = current.Where((field, index) => !JsonElement.DeepEquals(
            ProtocolJson.ToElement(field.Value), ProtocolJson.ToElement(baseline[index].Value)))
            .Select(field => field.Field)
            .ToHashSet(StringComparer.Ordinal);

        // Raw is the immutable wire baseline. Only changed typed fields replace its known projections.
        if (changed.Count > 0)
        {
            if (source == ProtocolKind.Responses) ValidateResponseStatusMutation(value, changed);
            var generated = ProtocolConverter.FromCanonicalResponse(value, source.ToWireValue());
            foreach (var key in new[] { "id", "model", "status", "error" })
            {
                if (changed.Contains(key)) ProjectField(result, generated, key);
            }
            if (changed.Contains("created"))
                ProjectField(result, generated, source == ProtocolKind.Responses ? "created_at" : "created");
            var contentChanged = changed.Overlaps(new[] { "text", "reasoning", "refusal", "annotations", "tool_calls", "tool_results", "anthropic_thinking_encrypted" });
            if (source == ProtocolKind.Chat && (contentChanged || changed.Contains("finish_reason")))
                ProjectChatFields(result, generated, changed);
            else if (source == ProtocolKind.Messages)
            {
                if (contentChanged) ProjectSingleRawText(result, value.Text, source, changed);
                if (changed.Contains("finish_reason")) ProjectField(result, generated, "stop_reason");
            }
            else if (source == ProtocolKind.Responses)
            {
                if (contentChanged) ProjectSingleRawText(result, value.Text, source, changed);
                if (changed.Contains("finish_reason"))
                {
                    ProjectField(result, generated, "status");
                    ProjectField(result, generated, "incomplete_details");
                }
            }
            if (changed.Contains("usage")) ProjectSameProtocolUsage(result, value.Usage, source,
                (Dictionary<string, object?>)baseline.Single(field => field.Field == "usage").Value!);
            if (changed.Contains("status") && value.Status == "failed" && source != ProtocolKind.Responses)
            {
                result.Remove("choices"); result.Remove("content"); result.Remove("stop_reason");
                if (source == ProtocolKind.Messages) result["type"] = "error";
            }
        }

        if (value.ExtensionData is not null)
        {
            foreach (var (key, item) in value.ExtensionData)
            {
                if (key is not ("id" or "model" or "created" or "created_at" or "status" or "error" or "usage"
                    or "choices" or "content" or "output" or "stop_reason" or "stop_sequence" or "incomplete_details"
                    or "type" or "role" or "object" or "text" or "reasoning" or "refusal" or "annotations" or "tool_calls" or "tool_results"))
                    result[key] = ProtocolJson.ToObject(item);
            }
        }
        return result;
    }

    private static void ProjectSingleRawText(Dictionary<string, object?> output, string text,
        ProtocolKind source, HashSet<string> changed)
    {
        if (changed.Overlaps(new[] { "reasoning", "refusal", "annotations", "tool_calls", "tool_results", "anthropic_thinking_encrypted" }))
            throw new BadRequestException($"Structured changes cannot be projected losslessly into a raw {source.ToWireValue()} response.");

        // The canonical Text is an aggregate. Only one original text node has an unambiguous edit target.
        var field = source == ProtocolKind.Messages ? "content" : "output";
        if (!output.TryGetValue(field, out var content) || content is not List<object?> items)
            throw new BadRequestException($"Changing raw {source.ToWireValue()} Text requires an original {field} array and exactly one original text block.");
        var blocks = source == ProtocolKind.Messages
            ? items.OfType<Dictionary<string, object?>>()
                .Where(block => block.GetValueOrDefault("type") is "text").ToList()
            : items.OfType<Dictionary<string, object?>>()
                .Where(item => item.GetValueOrDefault("type") is "message")
                .SelectMany(item => item.GetValueOrDefault("content") is List<object?> parts
                    ? parts.OfType<Dictionary<string, object?>>()
                    : throw new BadRequestException("Changing raw Responses Text requires original message content arrays."))
                .Where(block => block.GetValueOrDefault("type") is "output_text" or "text").ToList();
        if (blocks.Count != 1)
            throw new BadRequestException($"Changing raw {source.ToWireValue()} Text requires exactly one original text block; an aggregate edit has no lossless target.");
        blocks[0]["text"] = text;
    }

    private static void ValidateResponseStatusMutation(CanonicalResponse value, HashSet<string> changed)
    {
        if (!changed.Contains("status") && !changed.Contains("finish_reason")) return;
        if (changed.Contains("status") && value.Status is null)
            throw new BadRequestException("An explicit Responses status cannot be cleared.");
        ValidateResponseStatusForRendering(value);
    }

    internal static void ValidateResponseStatusForRendering(CanonicalResponse value)
    {
        if (value.Status == "failed")
        {
            if (value.FinishReason != "stop" || value.Error is null || value.Error.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                throw new BadRequestException("Changing a response to failed requires an explicit error.");
            return;
        }
        var status = value.FinishReason switch
        {
            "stop" or "tool_calls" => "completed",
            "length" or "content_filter" => "incomplete",
            _ => throw new BadRequestException("The modified response finish reason cannot be represented by Responses.")
        };
        if (value.Status is not null && value.Status != status)
            throw new BadRequestException("The explicit response Status conflicts with FinishReason.");
    }

    private static void ProjectField(Dictionary<string, object?> output, Dictionary<string, object?> generated, string key)
    {
        if (generated.TryGetValue(key, out var value)) output[key] = value;
        else output.Remove(key);
    }

    private static void ProjectChatFields(Dictionary<string, object?> output, Dictionary<string, object?> generated, HashSet<string> changed)
    {
        if (!generated.TryGetValue("choices", out var generatedChoices)) return;
        var generatedChoice = (Dictionary<string, object?>)((List<object?>)generatedChoices!)[0]!;
        if (!output.TryGetValue("choices", out var rawChoices) || ((List<object?>)rawChoices!).Count == 0)
        {
            output["choices"] = generatedChoices;
            return;
        }
        var choice = (Dictionary<string, object?>)((List<object?>)rawChoices!)[0]!;
        var message = (Dictionary<string, object?>)choice["message"]!;
        var generatedMessage = (Dictionary<string, object?>)generatedChoice["message"]!;
        foreach (var (canonical, wire) in new[] { ("text", "content"), ("reasoning", "reasoning_content"),
            ("refusal", "refusal"), ("annotations", "annotations"), ("tool_calls", "tool_calls"),
            ("anthropic_thinking_encrypted", "anthropic_thinking_encrypted") })
            if (changed.Contains(canonical)) ProjectField(message, generatedMessage, wire);
        if (changed.Contains("finish_reason")) ProjectField(choice, generatedChoice, "finish_reason");
    }

    private static void ProjectSameProtocolUsage(Dictionary<string, object?> output, CanonicalUsage usage,
        ProtocolKind source, Dictionary<string, object?> baseline)
    {
        var wire = output.GetValueOrDefault("usage") as Dictionary<string, object?> ?? new Dictionary<string, object?>(StringComparer.Ordinal);
        if (usage.ExtensionData is not null)
        {
            foreach (var (key, value) in usage.ExtensionData)
                if (key is not ("input_tokens" or "output_tokens" or "total_tokens" or "cached_tokens" or "prompt_tokens" or "completion_tokens" or "cache_read_input_tokens" or "cache_creation_input_tokens"))
                    wire[key] = ProtocolJson.ToObject(value);
        }
        foreach (var (canonical, target, count) in new[] {
            ("input_tokens", source == ProtocolKind.Chat ? "prompt_tokens" : "input_tokens", usage.InputTokens),
            ("output_tokens", source == ProtocolKind.Chat ? "completion_tokens" : "output_tokens", usage.OutputTokens),
            ("total_tokens", "total_tokens", usage.TotalTokens) })
            if (!Equals(baseline[canonical], count)) wire[target] = count;
        var cachedChanged = !Equals(baseline["cached_tokens"], usage.CachedTokens);
        if (source == ProtocolKind.Messages)
        {
            var details = usage.ExtensionData;
            var detailsChanged = details is not null && new[] { "cache_read_input_tokens", "cache_creation_input_tokens" }
                .Any(key => details.TryGetValue(key, out var value) && !JsonElement.DeepEquals(value, ProtocolJson.ToElement(baseline.GetValueOrDefault(key))));
            if (cachedChanged || detailsChanged)
            {
                if (details is null || !details.TryGetValue("cache_read_input_tokens", out var read)
                    || !details.TryGetValue("cache_creation_input_tokens", out var creation)
                    || read.ValueKind != JsonValueKind.Number || creation.ValueKind != JsonValueKind.Number
                    || !read.TryGetInt32(out var readTokens) || !creation.TryGetInt32(out var creationTokens)
                    || readTokens < 0 || creationTokens < 0 || (long)readTokens + creationTokens != usage.CachedTokens)
                    throw new BadRequestException("Changing Messages cache counts requires explicit read/creation details whose sum equals CachedTokens.");
                wire["cache_read_input_tokens"] = readTokens;
                wire["cache_creation_input_tokens"] = creationTokens;
            }
        }
        else
        {
            var key = source == ProtocolKind.Chat ? "prompt_tokens_details" : "input_tokens_details";
            var details = wire.GetValueOrDefault(key) as Dictionary<string, object?>;
            if (cachedChanged)
            {
                details ??= new Dictionary<string, object?>(StringComparer.Ordinal);
                wire[key] = details;
            }
            if (details is not null && (cachedChanged || details.ContainsKey("cached_tokens")))
                details["cached_tokens"] = usage.CachedTokens;
        }
        output["usage"] = wire;
    }

    /// <summary>
    /// 旧图与 Raw 变化检测共享字段投影，保持原始身份和数值/容器读取顺序；比较不构造整份图。
    /// </summary>
    internal static (string Field, object? Value)[] ReadResponseProjectionFields(CanonicalResponse value) =>
    [
        ("id", value.WireIdentity?.Id ?? value.Id),
        ("model", value.WireIdentity is { } identity ? identity.Model : value.Model),
        ("created", value.WireIdentity?.Created ?? value.Created),
        ("text", value.Text),
        ("reasoning", value.Reasoning),
        ("refusal", value.Refusal),
        ("annotations", value.WireAnnotations?.ToList()
            ?? value.Annotations.Select(item => ProtocolJson.ToObject(item)).ToList()),
        ("tool_calls", value.ToolCalls.Select(WriteToolCall).Cast<object?>().ToList()),
        ("tool_results", value.ToolResults.Select(WriteToolResult).Cast<object?>().ToList()),
        ("status", value.Status),
        ("finish_reason", value.FinishReason),
        ("usage", WriteUsage(value.Usage)),
        ("anthropic_thinking_encrypted", value.AnthropicThinkingEncrypted),
        ("error", value.WireError is { } error ? error.Value : ProtocolJson.ToObject(value.Error))
    ];

    internal static List<CanonicalMessage> ReadRequestMessages(object? value, bool preserveWireValues)
    {
        if (value is not IEnumerable<object?> items)
        {
            return [];
        }

        var result = new List<CanonicalMessage>();
        foreach (var item in items)
        {
            if (item is not Dictionary<string, object?> message)
            {
                continue;
            }

            result.Add(new CanonicalMessage
            {
                Role = ReadRequestString(message.GetValueOrDefault("role"), preserveWireValues) ?? "user",
                WireRole = preserveWireValues ? new(message.GetValueOrDefault("role")) : null,
                WireContent = new(message.GetValueOrDefault("content")),
                WireFields = message.Keys.ToHashSet(StringComparer.Ordinal),
                Content = preserveWireValues
                    ? ProtocolConverter.ReadWireCanonicalContent(message.GetValueOrDefault("content"))
                    : ReadContent(message.GetValueOrDefault("content")),
                ToolCalls = ReadRequestToolCalls(message.GetValueOrDefault("tool_calls"), preserveWireValues),
                ToolCallId = ReadRequestString(message.GetValueOrDefault("tool_call_id"), preserveWireValues),
                WireToolCallId = preserveWireValues ? new(message.GetValueOrDefault("tool_call_id")) : null,
                WireIsError = preserveWireValues ? new(message.GetValueOrDefault("is_error")) : null,
                Name = ReadRequestString(message.GetValueOrDefault("name"), preserveWireValues),
                WireName = preserveWireValues ? new(message.GetValueOrDefault("name")) : null,
                NativeType = ReadRequestString(message.GetValueOrDefault("native_type"), preserveWireValues),
                ReasoningContent = ReadRequestString(message.GetValueOrDefault("reasoning_content"), preserveWireValues),
                WireReasoningContent = preserveWireValues ? new(message.GetValueOrDefault("reasoning_content")) : null,
                AnthropicThinkingEncrypted = ReadRequestString(message.GetValueOrDefault("anthropic_thinking_encrypted"), preserveWireValues),
                WireThinkingEncrypted = preserveWireValues ? new(message.GetValueOrDefault("anthropic_thinking_encrypted")) : null,
                IsError = preserveWireValues
                    ? message.GetValueOrDefault("is_error") as bool?
                    : ProtocolJson.To<bool?>(message.GetValueOrDefault("is_error")),
                WireExtensionData = preserveWireValues ? ReadWireExtensions(message,
                    "role", "content", "tool_calls", "tool_call_id", "name", "native_type",
                    "reasoning_content", "anthropic_thinking_encrypted", "is_error") : null,
                ExtensionData = preserveWireValues ? null : ReadExtensions(message,
                    "role", "content", "tool_calls", "tool_call_id", "name", "native_type",
                    "reasoning_content", "anthropic_thinking_encrypted", "is_error")
            });
        }
        return result;
    }

    internal static Dictionary<string, object?> WriteMessage(CanonicalMessage message)
    {
        var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["role"] = message.Role,
            ["content"] = WriteContent(message.Content),
            ["tool_calls"] = message.ToolCalls?.Select(WriteRequestToolCall).Cast<object?>().ToList(),
            ["tool_call_id"] = message.ToolCallId,
            ["name"] = message.Name,
            ["native_type"] = message.NativeType,
            ["reasoning_content"] = message.ReasoningContent,
            ["anthropic_thinking_encrypted"] = message.AnthropicThinkingEncrypted,
            ["is_error"] = message.IsError
        };
        WriteExtensions(graph, message.ExtensionData);
        if (message.WireExtensionData is { } wireExtensions)
            foreach (var (key, value) in wireExtensions) graph.TryAdd(key, value);
        return graph;
    }

    /// <summary>
    /// 公开消息先批量准备字段并验证调用；类型内容回读由门面在协议检查后显式执行。
    /// </summary>
    internal static IReadOnlyList<CanonicalFacadeMessageFields> PrepareFacadeRequestMessageFields(IList<CanonicalMessage> messages)
    {
        var fields = new List<CanonicalFacadeMessageFields>();
        foreach (var message in messages)
        {
            var content = WriteContent(message.Content);
            var calls = message.ToolCalls?.Select(WriteRequestToolCall).Cast<object?>().ToList();
            var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
            WriteExtensions(metadata, message.ExtensionData, RequestMessageFields);
            if (message.WireExtensionData is { } wireExtensions)
                foreach (var (key, value) in wireExtensions)
                    if (!RequestMessageFields.Contains(key, StringComparer.Ordinal)) metadata.TryAdd(key, value);
            fields.Add(new(message, content, calls, metadata));
        }
        return fields;
    }

    internal static IList<CanonicalMessage> ReadFacadeRequestMessages(
        IReadOnlyList<CanonicalFacadeMessageFields> fields, bool preserveWireValues)
    {
        var result = new List<CanonicalMessage>(fields.Count);
        foreach (var item in fields)
        {
            var message = item.Source;
            var keys = new HashSet<string>(RequestMessageFields, StringComparer.Ordinal);
            keys.UnionWith(item.Metadata.Keys);
            result.Add(new()
            {
                Role = message.Role ?? "user",
                Content = preserveWireValues ? ProtocolConverter.ReadWireCanonicalContent(item.Content) : ReadContent(item.Content),
                ToolCalls = ReadRequestToolCalls(item.Calls, preserveWireValues),
                ToolCallId = message.ToolCallId, Name = message.Name, NativeType = message.NativeType,
                ReasoningContent = message.ReasoningContent, AnthropicThinkingEncrypted = message.AnthropicThinkingEncrypted,
                IsError = message.IsError,
                WireRole = preserveWireValues ? new(message.Role) : null, WireContent = new(item.Content), WireFields = keys,
                WireToolCallId = preserveWireValues ? new(message.ToolCallId) : null,
                WireName = preserveWireValues ? new(message.Name) : null,
                WireReasoningContent = preserveWireValues ? new(message.ReasoningContent) : null,
                WireThinkingEncrypted = preserveWireValues ? new(message.AnthropicThinkingEncrypted) : null,
                WireIsError = preserveWireValues ? new(message.IsError) : null,
                WireExtensionData = preserveWireValues && item.Metadata.Count > 0 ? item.Metadata : null,
                ExtensionData = preserveWireValues ? null : ReadExtensions(item.Metadata)
            });
        }
        return result;
    }

    /// <summary>
    /// 同 Chat 只向最终消息补齐旧兼容字段，不覆盖已转换的角色/内容或构造中间消息图。
    /// </summary>
    internal static void ApplyFacadeChatMessageFields(Dictionary<string, object?> message, CanonicalFacadeMessageFields item)
    {
        var source = item.Source;
        message.TryAdd("role", source.Role);
        message.TryAdd("content", item.Content);
        message.TryAdd("tool_calls", item.Calls);
        message.TryAdd("tool_call_id", source.ToolCallId);
        message.TryAdd("name", source.Name);
        message.TryAdd("native_type", source.NativeType);
        message.TryAdd("reasoning_content", source.ReasoningContent);
        message.TryAdd("anthropic_thinking_encrypted", source.AnthropicThinkingEncrypted);
        message.TryAdd("is_error", source.IsError);
        foreach (var (key, value) in item.Metadata) message.TryAdd(key, value);
    }

    private static IList<CanonicalContentPart> ReadContent(object? value)
    {
        var result = new List<CanonicalContentPart>();
        if (value is string text)
        {
            result.Add(new CanonicalContentPart { Type = "text", Text = text });
            return result;
        }
        if (value is not IEnumerable<object?> items)
        {
            return result;
        }

        foreach (var item in items)
        {
            if (item is not Dictionary<string, object?> part)
            {
                continue;
            }
            var image = part.GetValueOrDefault("image_url");
            var detail = part.GetValueOrDefault("detail");
            if (image is Dictionary<string, object?> imageObject)
            {
                image = imageObject.GetValueOrDefault("url");
                detail = imageObject.GetValueOrDefault("detail");
            }
            result.Add(new CanonicalContentPart
            {
                Type = ProtocolJson.To<string>(part.GetValueOrDefault("type")) ?? "text",
                Text = ProtocolJson.To<string>(part.GetValueOrDefault("text")),
                ImageUrl = ProtocolJson.To<string>(image),
                Detail = ProtocolJson.To<string>(detail),
                FileId = ProtocolJson.To<string>(part.GetValueOrDefault("file_id")),
                FileData = ProtocolJson.To<string>(part.GetValueOrDefault("file_data")),
                FileName = ProtocolJson.To<string>(part.GetValueOrDefault("filename")),
                FileUrl = ProtocolJson.To<string>(part.GetValueOrDefault("file_url")),
                ExtensionData = ReadExtensions(part,
                    "type", "text", "image_url", "detail", "file_id", "file_data", "filename", "file_url")
            });
        }
        return result;
    }

    internal static List<object?> WriteContent(IList<CanonicalContentPart> parts) =>
        parts.Select(WriteContentPart).Cast<object?>().ToList();

    internal static Dictionary<string, object?> WriteContentPart(CanonicalContentPart part)
    {
        if (part.WirePart is { Value: Dictionary<string, object?> raw })
            return new Dictionary<string, object?>(raw, StringComparer.Ordinal);
        var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["type"] = part.Type
        };
        if (part.Text is not null) graph["text"] = part.Text;
        if (part.FileId is not null) graph["file_id"] = part.FileId;
        if (part.FileData is not null) graph["file_data"] = part.FileData;
        if (part.FileName is not null) graph["filename"] = part.FileName;
        if (part.FileUrl is not null) graph["file_url"] = part.FileUrl;
        if (part.Type == "image_url")
        {
            var image = new Dictionary<string, object?> { ["url"] = part.ImageUrl };
            if (part.Detail is not null) image["detail"] = part.Detail;
            graph["image_url"] = image;
        }
        else
        {
            if (part.ImageUrl is not null) graph["image_url"] = part.ImageUrl;
            if (part.Detail is not null) graph["detail"] = part.Detail;
        }
        WriteExtensions(graph, part.ExtensionData, "text", "image_url", "detail", "file_id", "file_data", "filename", "file_url");
        return graph;
    }

    internal static IList<CanonicalToolDefinition> ReadTools(object? value, bool preserveWireValues)
    {
        if (value is IList<CanonicalToolDefinition> typed)
            return preserveWireValues ? typed : typed.Select(tool =>
                PrepareFacadeToolDefinition(tool, preserveWireValues: false)).ToList();
        if (value is not IEnumerable<object?> items)
        {
            return [];
        }

        var result = new List<CanonicalToolDefinition>();
        foreach (var item in items)
        {
            if (item is not Dictionary<string, object?> tool)
            {
                continue;
            }
            var metadata = tool.Where(pair => pair.Key is not ("name" or "type" or "parameters"))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            result.Add(CreateRequestToolDefinition(tool.GetValueOrDefault("name"), tool.GetValueOrDefault("type"),
                tool.GetValueOrDefault("parameters"), metadata, preserveWireValues));
        }
        return result;
    }

    /// <summary>
    /// 从工具字段直接构造 Canonical，统一声明叶名、namespace、schema 与元数据的读取边界。
    /// </summary>
    internal static CanonicalToolDefinition CreateRequestToolDefinition(
        object? name, object? type, object? parameters, Dictionary<string, object?> metadata, bool preserveWireValues)
    {
        var declaration = metadata.GetValueOrDefault("raw") as Dictionary<string, object?>;
        var namespaceName = ReadRequestString(metadata.GetValueOrDefault("namespace"), preserveWireValues);
        var declaredName = ReadRequestString(declaration is null ? name : declaration.GetValueOrDefault("name"), preserveWireValues)
            ?? string.Empty;
        var prefix = namespaceName + "__";
        if (declaration is null && !string.IsNullOrEmpty(namespaceName) && declaredName.StartsWith(prefix, StringComparison.Ordinal))
            declaredName = declaredName[prefix.Length..];
        return new()
        {
            Name = declaredName,
            WireName = preserveWireValues ? new(name) : null,
            WireType = preserveWireValues ? new(type) : null,
            WireInputSchema = preserveWireValues ? new(parameters) : null,
            WireExtensionData = preserveWireValues ? metadata : null,
            Type = ReadRequestString(declaration is null ? type : declaration.GetValueOrDefault("type"), preserveWireValues) ?? "function",
            Namespace = namespaceName,
            NativeType = ReadRequestString(metadata.GetValueOrDefault("native_type"), preserveWireValues),
            InputSchema = preserveWireValues ? null : ProtocolJson.ToElement(parameters),
            ExtensionData = preserveWireValues ? null : ReadExtensions(metadata, "namespace", "native_type")
        };
    }

    internal static List<object?> WriteTools(IList<CanonicalToolDefinition> tools)
    {
        return tools.Select(tool =>
        {
            var fields = ReadToolOutputFields(tool);
            var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = fields.Name,
                ["type"] = fields.Type,
                ["namespace"] = fields.Namespace,
                ["native_type"] = fields.NativeType,
                ["parameters"] = fields.Parameters
            };
            foreach (var (key, value) in fields.Metadata) graph[key] = value;
            return (object?)graph;
        }).ToList();
    }

    /// <summary>
    /// 唯一工具输出字段读取：公开字段恢复 Raw 权威性，wire 元数据保留结构覆盖和原始引用。
    /// </summary>
    internal static CanonicalToolOutputFields ReadToolOutputFields(CanonicalToolDefinition tool)
    {
        object? name = tool.WireName is { } wireName ? wireName.Value
            : string.IsNullOrEmpty(tool.Namespace) ? tool.Name : $"{tool.Namespace}__{tool.Name}";
        object? type = tool.WireType is { } wireType ? wireType.Value : tool.Type;
        object? namespaceValue = tool.Namespace;
        object? nativeType = tool.NativeType ?? tool.Type;
        object? parameters = tool.WireInputSchema is { } schema ? schema.Value : ProtocolJson.ToObject(tool.InputSchema);
        var metadata = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (tool.WireExtensionData is { } wireExtensions)
        {
            foreach (var (key, value) in wireExtensions)
            {
                switch (key)
                {
                    case "name": name = value; break;
                    case "type": type = value; break;
                    case "namespace": namespaceValue = value; break;
                    case "native_type": nativeType = value; break;
                    case "parameters": parameters = value; break;
                    default: metadata[key] = value; break;
                }
            }
            return new(name, type, namespaceValue, nativeType, parameters, metadata);
        }
        if (tool.ExtensionData is { } extensions)
            foreach (var (key, value) in extensions)
                if (key is not ("name" or "type" or "namespace" or "native_type" or "parameters"))
                    metadata[key] = ProtocolJson.ToObject(value);
        if (metadata.GetValueOrDefault("raw") is Dictionary<string, object?> || tool.Type != "function")
        {
            var declaration = metadata.GetValueOrDefault("raw") as Dictionary<string, object?>
                ?? new Dictionary<string, object?>(StringComparer.Ordinal);
            declaration["type"] = tool.Type;
            declaration["name"] = tool.Name;
            if (tool.Type == "function") declaration["parameters"] = ProtocolJson.ToObject(tool.InputSchema);
            foreach (var key in new[] { "description", "format", "strict", "defer_loading", "allowed_callers", "output_schema" })
                if (metadata.TryGetValue(key, out var value)) declaration[key] = value;
            metadata["raw"] = declaration;
        }
        return new(name, type, namespaceValue, nativeType, parameters, metadata);
    }

    /// <summary>
    /// 工具字段按边界直接准备为 wire 或公开类型，保留权威性与 JSON 数值约定，不生成工具图。
    /// </summary>
    internal static CanonicalToolDefinition PrepareFacadeToolDefinition(CanonicalToolDefinition tool, bool preserveWireValues = true)
    {
        var fields = ReadToolOutputFields(tool);
        var metadata = new Dictionary<string, object?>(fields.Metadata, StringComparer.Ordinal)
        {
            ["namespace"] = fields.Namespace,
            ["native_type"] = fields.NativeType
        };
        return CreateRequestToolDefinition(fields.Name, fields.Type, fields.Parameters, metadata, preserveWireValues);
    }

    // Request graphs use Chat-shaped nested function objects; response graphs are flat.
    /// <summary>
    /// 读取请求调用身份与原文参数，将合法服务器名提升为强类型并保留其他扩展。
    /// </summary>
    internal static List<CanonicalToolCall>? ReadRequestToolCalls(object? value, bool preserveWireValues)
    {
        if (value is null) return preserveWireValues ? null : [];
        var result = new List<CanonicalToolCall>();
        if (preserveWireValues && value is not IEnumerable<object?>) return result;
        foreach (var item in (IEnumerable<object?>)value)
        {
            if (preserveWireValues && item is not Dictionary<string, object?>) continue;
            var call = (Dictionary<string, object?>)item!;
            var function = preserveWireValues
                ? call.GetValueOrDefault("function") as Dictionary<string, object?> ?? new(StringComparer.Ordinal)
                : (Dictionary<string, object?>)call["function"]!;
            var name = ReadRequestString(
                preserveWireValues ? function.GetValueOrDefault("name") : function["name"], preserveWireValues);
            if (!preserveWireValues && string.IsNullOrEmpty(name))
                throw new BadRequestException("A canonical request tool call requires a function name.");
            var serverName = call.GetValueOrDefault("server_name") as string;
            var extensions = preserveWireValues ? null
                : ReadExtensions(call, "id", "type", "function", "name", "arguments", "namespace", "native_type");
            if (serverName is not null)
            {
                extensions?.Remove("server_name");
                if (extensions?.Count == 0) extensions = null;
            }
            result.Add(new CanonicalToolCall
            {
                Id = ReadRequestString(preserveWireValues ? call.GetValueOrDefault("id") : call["id"], preserveWireValues) ?? string.Empty,
                WireId = preserveWireValues ? new(call.GetValueOrDefault("id")) : null,
                WireName = preserveWireValues ? new(function.GetValueOrDefault("name")) : null,
                WireArguments = preserveWireValues ? new(function.GetValueOrDefault("arguments")) : null,
                WireType = preserveWireValues ? new(call.GetValueOrDefault("type")) : null,
                WireNativeType = preserveWireValues ? new(call.GetValueOrDefault("native_type")) : null,
                WireNamespace = preserveWireValues ? new(call.GetValueOrDefault("namespace")) : null,
                WireFunction = preserveWireValues && call.GetValueOrDefault("function") is not Dictionary<string, object?>
                    ? new(call.GetValueOrDefault("function")) : null,
                WireFunctionFields = preserveWireValues ? function.Keys.ToHashSet(StringComparer.Ordinal) : null,
                WireFields = call.Keys.ToHashSet(StringComparer.Ordinal),
                Name = name ?? string.Empty,
                Namespace = ReadRequestString(call.GetValueOrDefault("namespace"), preserveWireValues),
                Arguments = preserveWireValues ? default : ProtocolJson.ToElement(function["arguments"]),
                NativeType = ReadRequestString(call.GetValueOrDefault("native_type"), preserveWireValues),
                ServerName = serverName,
                FunctionExtensionData = preserveWireValues ? null : ReadExtensions(function, "name", "arguments"),
                WireFunctionExtensionData = preserveWireValues ? ReadWireExtensions(function, "name", "arguments") : null,
                WireRequestExtensionData = preserveWireValues
                    ? ReadWireExtensions(call, "id", "type", "function", "namespace", "native_type") : null,
                ExtensionData = extensions
            });
        }
        return result;
    }

    private static string? ReadRequestString(object? value, bool preserveWireValues) =>
        preserveWireValues ? value as string : ProtocolJson.To<string>(value);

    private static IReadOnlyDictionary<string, object?>? ReadWireExtensions(
        Dictionary<string, object?> graph, params string[] reserved)
    {
        Dictionary<string, object?>? extensions = null;
        foreach (var (key, value) in graph)
        {
            if (reserved.Contains(key, StringComparer.Ordinal)) continue;
            extensions ??= new(StringComparer.Ordinal);
            extensions[key] = value;
        }
        return extensions;
    }

    /// <summary>
    /// 读取调用参数并沿用公开字段的既有校验，原始 wire 参数保持原值。
    /// </summary>
    internal static object? ReadRequestToolCallArguments(CanonicalToolCall call)
    {
        if (call.WireId is null && (string.IsNullOrEmpty(call.Id) || string.IsNullOrEmpty(call.Name)
            || call.Arguments.ValueKind == JsonValueKind.Undefined))
            throw new BadRequestException("A canonical request tool call requires id, name and arguments.");
        return call.WireArguments is { } wireArguments ? wireArguments.Value
            : call.Arguments.ValueKind == JsonValueKind.String
                ? call.Arguments.GetString()! : call.Arguments.GetRawText();
    }

    /// <summary>
    /// 写入请求调用图，强类型服务器名优先，未指定时保留旧扩展回退。
    /// </summary>
    internal static Dictionary<string, object?> WriteRequestToolCall(CanonicalToolCall call)
    {
        var arguments = ReadRequestToolCallArguments(call);
        var function = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["name"] = call.WireName is { } name ? name.Value : call.Name,
            ["arguments"] = arguments
        };
        WriteExtensions(function, call.FunctionExtensionData);
        if (call.WireFunctionExtensionData is { } functionExtensions)
            foreach (var (key, value) in functionExtensions) function.TryAdd(key, value);
        var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = call.WireId is { } id ? id.Value : call.Id,
            ["type"] = call.WireType is { } type ? type.Value : "function",
            ["function"] = call.WireFunction is { } wireFunction ? wireFunction.Value : function,
            ["namespace"] = call.WireNamespace is { } ns ? ns.Value : call.Namespace,
            ["native_type"] = call.WireNativeType is { } nativeType ? nativeType.Value : call.NativeType
        };
        if (call.ServerName is not null) graph["server_name"] = call.ServerName;
        WriteExtensions(graph, call.ExtensionData, "name", "arguments");
        if (call.WireRequestExtensionData is { } wireExtensions)
            foreach (var (key, value) in wireExtensions) graph.TryAdd(key, value);
        return graph;
    }

    /// <summary>
    /// 写入响应调用图，类型字段保持权威，未指定服务器名时允许旧扩展回退。
    /// </summary>
    private static Dictionary<string, object?> WriteToolCall(CanonicalToolCall call)
    {
        var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = call.WireId is { } id ? id.Value : call.Id,
            ["name"] = call.WireName is { } name ? name.Value : call.Name,
            ["namespace"] = call.Namespace,
            ["arguments"] = call.WireArguments is { } arguments ? arguments.Value
                : (object?)call.ArgumentText ?? ProtocolJson.ToObject(call.Arguments),
            ["native_type"] = call.NativeType
        };
        if (call.WireServerName is { } server) graph["server_name"] = server.Value;
        else if (call.ServerName is not null) graph["server_name"] = call.ServerName;
        WriteExtensions(graph, call.ExtensionData);
        return graph;
    }

    private static Dictionary<string, object?> WriteToolResult(CanonicalToolResult result)
    {
        var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = result.WireId is { } id ? id.Value : result.Id,
            ["output"] = result.WireOutput is { } output ? output.Value : ProtocolJson.ToObject(result.Output),
            ["is_error"] = result.WireIsError is { } error ? error.Value : result.IsError,
            ["native_type"] = result.NativeType
        };
        WriteExtensions(graph, result.ExtensionData);
        return graph;
    }

    private static Dictionary<string, object?> WriteUsage(CanonicalUsage usage)
    {
        var graph = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["input_tokens"] = usage.InputTokens,
            ["output_tokens"] = usage.OutputTokens,
            ["total_tokens"] = usage.TotalTokens,
            ["cached_tokens"] = usage.CachedTokens
        };
        WriteExtensions(graph, usage.ExtensionData);
        return graph;
    }

    internal static IReadOnlyDictionary<string, JsonElement>? ReadParameters(object? value)
    {
        return value is Dictionary<string, object?> parameters
            ? parameters.ToDictionary(pair => pair.Key, pair => ProtocolJson.ToElement(pair.Value), StringComparer.Ordinal)
            : null;
    }

    internal static Dictionary<string, object?> WriteParameters(IReadOnlyDictionary<string, JsonElement>? parameters) =>
        parameters?.Where(pair => !RequestStructureFields.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => ProtocolJson.ToObject(pair.Value), StringComparer.Ordinal)
        ?? new Dictionary<string, object?>(StringComparer.Ordinal);

    private static Dictionary<string, JsonElement>? ReadExtensions(
        IReadOnlyDictionary<string, object?> graph,
        params string[] known)
    {
        var knownSet = new HashSet<string>(known, StringComparer.Ordinal);
        var extensions = graph
            .Where(pair => !knownSet.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => ProtocolJson.ToElement(pair.Value), StringComparer.Ordinal);
        return extensions.Count == 0 ? null : extensions;
    }

    private static void WriteExtensions(
        Dictionary<string, object?> graph,
        IReadOnlyDictionary<string, JsonElement>? extensions,
        params string[] reserved)
    {
        if (extensions is null)
        {
            return;
        }
        foreach (var (key, value) in extensions)
        {
            if (!graph.ContainsKey(key) && !reserved.Contains(key, StringComparer.Ordinal))
                graph[key] = ProtocolJson.ToObject(value);
        }
    }
}

internal readonly record struct CanonicalToolOutputFields(
    object? Name, object? Type, object? Namespace, object? NativeType, object? Parameters,
    Dictionary<string, object?> Metadata);

internal readonly record struct CanonicalFacadeMessageFields(
    CanonicalMessage Source, List<object?> Content, List<object?>? Calls, Dictionary<string, object?> Metadata);

public static class ProtocolJson
{
    public static JsonElement ToElement(object? value) =>
        JsonSerializer.SerializeToElement(value);

    public static object? ToObject(JsonElement? value)
    {
        if (value is null || value.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return null;
        }
        return FromJsonElement(value.Value);
    }

    public static object? FromJsonElement(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().ToDictionary(
            property => property.Name,
            property => FromJsonElement(property.Value),
            StringComparer.Ordinal),
        JsonValueKind.Array => value.EnumerateArray().Select(FromJsonElement).ToList(),
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number when value.TryGetInt32(out var integer) => integer,
        JsonValueKind.Number when value.TryGetInt64(out var longValue) => longValue,
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    public static T? To<T>(object? value)
    {
        if (value is null)
        {
            return default;
        }
        if (value is JsonElement element)
        {
            return element.ValueKind == JsonValueKind.Undefined ? default : element.Deserialize<T>();
        }
        if (value is T typed)
        {
            return typed;
        }
        return JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToElement(value));
    }
}
