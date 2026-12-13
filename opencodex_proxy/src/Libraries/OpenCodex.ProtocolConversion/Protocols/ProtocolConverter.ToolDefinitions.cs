using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    // 工具声明的读取、规范化与写出；名称和 choice 分别归同类其他 partial。
    private static readonly string[] ResponsesToolMetadataFields =
    [
        "defer_loading",
        "allowed_callers",
        "strict",
        "output_schema"
    ];

    private static List<CanonicalToolDefinition> ReadCanonicalResponsesTools(
        object? tools, IReadOnlyDictionary<string, object?>? compat)
    {
        var result = new List<CanonicalToolDefinition>();
        foreach (var item in AsOptionalList(tools))
        {
            result.AddRange(ReadCanonicalResponsesToolItems(item, compat));
        }

        return DedupeCanonicalTools(result);
    }

    /// <summary>
    /// 顶层与动态工具声明共用类型生成及去重，保持先声明者优先和输入扫描顺序。
    /// </summary>
    internal static List<CanonicalToolDefinition> ReadCanonicalResponsesRequestTools(
        Dictionary<string, object?> payload, IReadOnlyDictionary<string, object?>? compat)
    {
        var result = ReadCanonicalResponsesTools(GetValue(payload, "tools"), compat);
        if (!TryAsList(GetValue(payload, "input"), out var inputItems))
        {
            return result;
        }

        foreach (var item in inputItems)
        {
            if (!TryAsObject(item, out var inputItem))
            {
                continue;
            }

            var inputType = GetString(inputItem, "type");
            // Codex / Responses advanced tool loading: tools may appear mid-input instead of
            // only on the top-level tools array.
            if (inputType is not ("additional_tools" or "tool_search_output"))
            {
                continue;
            }

            result.AddRange(ReadCanonicalResponsesTools(GetValue(inputItem, "tools"), compat));
        }

        return DedupeCanonicalTools(result);
    }

    /// <summary>
    /// Chat 工具直接构造 Canonical，声明身份与提示元数据共用旧规则，不先生成工具字典。
    /// </summary>
    internal static IList<CanonicalToolDefinition> ReadCanonicalChatRequestTools(
        object? tools, IReadOnlyDictionary<string, object?>? compat)
    {
        var result = new List<CanonicalToolDefinition>();
        foreach (var item in AsOptionalList(tools))
        {
            if (!TryAsObject(item, out var tool))
            {
                continue;
            }

            var function = GetString(tool, "type") == "function" ? ObjectValue(tool, "function") : tool;
            var rawName = Convert.ToString(GetValue(function, "name")) ?? string.Empty;
            var normalizedName = rawName.Replace("-", "_", StringComparison.Ordinal);
            var nativeType = IsApplyPatchName(normalizedName) ? "apply_patch" : "function";
            var name = rawName;
            var description = GetValue(function, "description") ?? string.Empty;
            var parameters = GetValue(function, "parameters") ?? new Dictionary<string, object?>();
            var metadata = Obj(
                ("description", description),
                ("native_type", nativeType));
            if (rawName.Length > 0)
            {
                if (rawName.Contains(LegacyNamespaceSeparator, StringComparison.Ordinal))
                {
                    name = NamespaceNameToChat(rawName);
                    metadata["namespace"] = rawName[..rawName.LastIndexOf(LegacyNamespaceSeparator, StringComparison.Ordinal)];
                }
                else
                {
                    var (namespaceName, _) = NamespaceCallParts(rawName);
                    if (!string.IsNullOrEmpty(namespaceName))
                    {
                        metadata["namespace"] = namespaceName;
                    }
                }
            }

            if (nativeType == "apply_patch" && compat is not null)
            {
                metadata["compat"] = new Dictionary<string, object?>(compat, StringComparer.Ordinal);
                metadata = RewriteApplyPatchToolDescription(metadata);
            }

            result.Add(CanonicalModelMapper.CreateRequestToolDefinition(name, null, parameters, metadata, preserveWireValues: true));
        }

        return result;
    }

    /// <summary>
    /// Messages 声明直接生成类型工具，服务器补全保留所有声明的隔离复制边界。
    /// </summary>
    internal static IList<CanonicalToolDefinition> ReadCanonicalMessagesRequestTools(object? tools, object? mcpServers)
    {
        var result = new List<CanonicalToolDefinition>();
        foreach (var item in AsOptionalList(tools))
        {
            if (!TryAsObject(item, out var tool))
            {
                continue;
            }

            if (IsAnthropicMcpToolset(tool))
            {
                result.Add(ReadCanonicalAnthropicMcpToolset(tool));
                continue;
            }

            var name = GetValue(tool, "name");
            var description = GetValue(tool, "description") ?? string.Empty;
            var parameters = GetValue(tool, "input_schema") ?? new Dictionary<string, object?>();
            result.Add(CanonicalModelMapper.CreateRequestToolDefinition(name, null, parameters, Obj(
                ("description", description), ("native_type", "function")), preserveWireValues: true));
        }

        return EnrichCanonicalMcpToolsWithAnthropicServers(result, mcpServers);
    }

    /// <summary>
    /// Responses 声明直接读取类型字段，先保留全部字段读取顺序，再按原规则输出 namespace 分组。
    /// </summary>
    private static List<object?> WriteCanonicalResponsesTools(IList<CanonicalToolDefinition> tools)
    {
        var prepared = PrepareCanonicalResponsesTools(tools);
        var result = new List<object?>();
        var namespaceGroups = new Dictionary<string, List<object?>>(StringComparer.Ordinal);
        var namespaceDescriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var tool in prepared)
        {
            var metadata = (Dictionary<string, object?>)tool.WireExtensionData!;
            var raw = metadata["raw"];
            var namespaceName = tool.Namespace;
            if (string.IsNullOrEmpty(namespaceName))
            {
                result.Add(raw);
                continue;
            }
            if (!namespaceGroups.TryGetValue(namespaceName, out var group))
            {
                group = [];
                namespaceGroups[namespaceName] = group;
            }
            group.Add(raw);
            var description = GetString(metadata, "namespace_description");
            if (!string.IsNullOrEmpty(description)) namespaceDescriptions[namespaceName] = description;
        }
        foreach (var (namespaceName, innerTools) in namespaceGroups)
        {
            var namespaceTool = Obj(("type", "namespace"), ("name", namespaceName), ("tools", innerTools));
            if (namespaceDescriptions.TryGetValue(namespaceName, out var description)) namespaceTool["description"] = description;
            result.Add(namespaceTool);
        }
        return result;
    }

    /// <summary>
    /// 声明准备保存必要 Raw 快照和类型归属；与最终写入共享验证及顺序，不构造 namespace 中间协议。
    /// </summary>
    private static List<CanonicalToolDefinition> PrepareCanonicalResponsesTools(IList<CanonicalToolDefinition> tools)
    {
        var result = new List<CanonicalToolDefinition>();
        var namespaceGroups = new Dictionary<string, List<CanonicalToolDefinition>>(StringComparer.Ordinal);
        var namespaceDescriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
        var outputFields = tools.Select(CanonicalModelMapper.ReadToolOutputFields).ToList();
        foreach (var fields in outputFields)
        {
            var metadata = fields.Metadata;
            var nativeType = NormalizeJsonValue(fields.NativeType) as string ?? "function";
            if (nativeType == NativeRemoteMcpType && GetString(metadata, "mcp_kind") == NativeRemoteMcpKind)
            {
                var mcpMetadata = new Dictionary<string, object?>(metadata, StringComparer.Ordinal) { ["name"] = fields.Name };
                if (!TryCanonicalMcpToolToResponses(mcpMetadata, out var responseMcpTool, out var error))
                {
                    ThrowRemoteMcpConversionError(mcpMetadata, Responses, error);
                }

                result.Add(CreatePreparedCanonicalTool(responseMcpTool, null));
                continue;
            }

            var namespaceName = NormalizeJsonValue(fields.Namespace) as string;
            if (!string.IsNullOrEmpty(namespaceName))
            {
                var name = Convert.ToString(NormalizeJsonValue(fields.Name)) ?? string.Empty;
                var prefix = $"{namespaceName}{NamespaceSeparator}";
                var bareName = name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
                if (bareName.Contains(LegacyNamespaceSeparator, StringComparison.Ordinal))
                {
                    bareName = bareName[(bareName.LastIndexOf(LegacyNamespaceSeparator, StringComparison.Ordinal) + 1)..];
                }

                if (!namespaceGroups.TryGetValue(namespaceName, out var group))
                {
                    group = [];
                    namespaceGroups[namespaceName] = group;
                }

                var namespaceDescription = GetString(metadata, "namespace_description");
                if (!string.IsNullOrEmpty(namespaceDescription))
                {
                    namespaceDescriptions[namespaceName] = namespaceDescription;
                }

                Dictionary<string, object?> innerTool;
                if (nativeType == "function")
                {
                    innerTool = Obj(
                        ("type", "function"),
                        ("name", bareName),
                        ("description", GetValue(metadata, "description") ?? string.Empty),
                        ("parameters", NormalizeJsonValue(fields.Parameters) ?? new Dictionary<string, object?>()));
                }
                else if (TryAsObject(GetValue(metadata, "raw"), out var namespaceRaw) && namespaceRaw.Count > 0)
                {
                    innerTool = AsObject(DeepCopy(namespaceRaw));
                    innerTool["name"] = bareName;
                }
                else
                {
                    innerTool = Obj(
                        ("type", nativeType),
                        ("name", bareName),
                        ("description", GetValue(metadata, "description") ?? string.Empty),
                        ("parameters", NormalizeJsonValue(fields.Parameters) ?? new Dictionary<string, object?>()));
                }

                CopyResponsesToolMetadata(metadata, innerTool);
                group.Add(CreatePreparedCanonicalTool(innerTool, namespaceName));
                continue;
            }

            if (TryAsObject(GetValue(metadata, "raw"), out var raw) && raw.Count > 0)
            {
                result.Add(CreatePreparedCanonicalTool(AsObject(DeepCopy(raw)), null));
                continue;
            }

            var functionTool = Obj(
                ("type", "function"),
                ("name", NormalizeJsonValue(fields.Name)),
                ("description", GetValue(metadata, "description") ?? string.Empty),
                ("parameters", NormalizeJsonValue(fields.Parameters) ?? new Dictionary<string, object?>()));
            CopyResponsesToolMetadata(metadata, functionTool);
            result.Add(CreatePreparedCanonicalTool(functionTool, null));
        }

        foreach (var (namespaceName, innerTools) in namespaceGroups)
        {
            foreach (var tool in innerTools)
            {
                if (namespaceDescriptions.TryGetValue(namespaceName, out var description))
                    ((Dictionary<string, object?>)tool.WireExtensionData!)["namespace_description"] = description;
                result.Add(tool);
            }
        }

        return result;
    }

    private static CanonicalToolDefinition CreatePreparedCanonicalTool(Dictionary<string, object?> raw, string? namespaceName)
    {
        var metadata = Obj(
            ("description", raw.GetValueOrDefault("description")),
            ("native_type", GetString(raw, "type") ?? "function"),
            ("raw", raw));
        if (namespaceName is not null) metadata["namespace"] = namespaceName;
        return CanonicalModelMapper.CreateRequestToolDefinition(raw.GetValueOrDefault("name"), null,
            raw.GetValueOrDefault("parameters"), metadata, preserveWireValues: true);
    }

    /// <summary>
    /// 准备好的类型声明直接规范化，namespace 元数据在叶节点之后应用；不生成中间 tools 协议数组。
    /// </summary>
    private static List<CanonicalToolDefinition> NormalizePreparedCanonicalTools(
        IList<CanonicalToolDefinition> preparedTools, IReadOnlyDictionary<string, object?>? compat)
    {
        var result = new List<CanonicalToolDefinition>();
        foreach (var prepared in preparedTools)
        {
            var preparedMetadata = (Dictionary<string, object?>)prepared.WireExtensionData!;
            var raw = (Dictionary<string, object?>)preparedMetadata["raw"]!;
            // Raw 自身含 namespace 时仍按既有扩展读取边界展开，不把它当成普通叶声明。
            IList<CanonicalToolDefinition> leaves = prepared.NativeType == "namespace"
                ? ReadCanonicalResponsesToolItems(raw, compat)
                : [NormalizePreparedCanonicalTool(prepared, compat)];
            foreach (var leaf in leaves)
            {
                if (string.IsNullOrEmpty(prepared.Namespace))
                {
                    result.Add(leaf);
                    continue;
                }
                var name = Convert.ToString(NormalizeJsonValue(leaf.WireName!.Value.Value)) ?? string.Empty;
                var metadata = new Dictionary<string, object?>(leaf.WireExtensionData!, StringComparer.Ordinal);
                metadata["namespace"] = prepared.Namespace;
                var description = GetString(preparedMetadata, "namespace_description");
                if (!string.IsNullOrEmpty(description)) metadata["namespace_description"] = description;
                result.Add(CanonicalModelMapper.CreateRequestToolDefinition(
                    $"{prepared.Namespace}{NamespaceSeparator}{name}", leaf.WireType!.Value.Value,
                    leaf.WireInputSchema!.Value.Value, metadata, preserveWireValues: true));
            }
        }
        return DedupeCanonicalTools(result);
    }

    private static List<object?> CanonicalToolsToChat(
        IList<CanonicalToolDefinition> tools,
        ToolWireNamePlan? toolWireNamePlan)
    {
        var result = new List<object?>();
        var outputFields = tools.Select(CanonicalModelMapper.ReadToolOutputFields).ToList();
        foreach (var fields in outputFields)
        {
            var metadata = fields.Metadata;
            var nativeType = NormalizeJsonValue(fields.NativeType) as string ?? string.Empty;
            if (nativeType == NativeRemoteMcpType && GetString(metadata, "mcp_kind") == NativeRemoteMcpKind)
            {
                var mcpMetadata = new Dictionary<string, object?>(metadata, StringComparer.Ordinal) { ["name"] = fields.Name };
                ThrowRemoteMcpConversionError(
                    mcpMetadata,
                    Chat,
                    "Chat Completions has no native remote MCP tool definition; use a Responses/Messages upstream or an explicit proxy-side MCP bridge");
            }

            if (NormalizeJsonValue(fields.Name) is null)
            {
                continue;
            }

            metadata = RewriteApplyPatchToolDescription(nativeType, metadata);
            var identity = CanonicalResponsesToolIdentity(fields.Name,
                NormalizeJsonValue(fields.Namespace) as string, GetValue(metadata, "raw"));
            var entry = toolWireNamePlan?.Resolve(identity.Name, identity.Namespace);
            var wireName = entry?.WireName
                ?? NamespaceNameToChat(Convert.ToString(NormalizeJsonValue(fields.Name)) ?? string.Empty);
            var description = Convert.ToString(GetValue(metadata, "description")) ?? string.Empty;
            if (entry?.UsesNamespacePrefix == true)
            {
                description = AddWireNameDescriptionContract(description, wireName);
            }

            var chatFunction = Obj(
                ("name", wireName),
                ("description", description),
                ("parameters", SanitizeToolSchema(NormalizeJsonValue(fields.Parameters) ?? new Dictionary<string, object?>())));
            if (HasNonNullValue(metadata, "strict"))
            {
                chatFunction["strict"] = GetValue(metadata, "strict");
            }

            result.Add(Obj(
                ("type", "function"),
                ("function", chatFunction)));
        }

        return result;
    }

    private static List<object?> CanonicalToolsToAnthropic(
        IReadOnlyList<CanonicalToolOutputFields> tools,
        ToolWireNamePlan? toolWireNamePlan)
    {
        var result = new List<object?>();
        foreach (var fields in tools)
        {
            var metadata = fields.Metadata;
            var nativeType = NormalizeJsonValue(fields.NativeType) as string ?? string.Empty;
            if (nativeType == NativeRemoteMcpType && GetString(metadata, "mcp_kind") == NativeRemoteMcpKind)
            {
                var mcpMetadata = new Dictionary<string, object?>(metadata, StringComparer.Ordinal) { ["name"] = fields.Name };
                if (!TryCanonicalMcpToolToAnthropic(mcpMetadata, out var anthropicMcpTool, out var error))
                {
                    ThrowRemoteMcpConversionError(mcpMetadata, Messages, error);
                }

                result.Add(anthropicMcpTool);
                continue;
            }

            if (NormalizeJsonValue(fields.Name) is null)
            {
                continue;
            }

            metadata = RewriteApplyPatchToolDescription(nativeType, metadata);
            var identity = CanonicalResponsesToolIdentity(fields.Name,
                NormalizeJsonValue(fields.Namespace) as string, GetValue(metadata, "raw"));
            var entry = toolWireNamePlan?.Resolve(identity.Name, identity.Namespace);
            var wireName = entry?.WireName
                ?? NamespaceNameToChat(Convert.ToString(NormalizeJsonValue(fields.Name)) ?? string.Empty);
            var description = Convert.ToString(GetValue(metadata, "description")) ?? string.Empty;
            if (entry?.UsesNamespacePrefix == true)
            {
                description = AddWireNameDescriptionContract(description, wireName);
            }

            result.Add(Obj(
                ("name", wireName),
                ("description", description),
                ("input_schema", SanitizeToolSchema(NormalizeJsonValue(fields.Parameters) ?? new Dictionary<string, object?>()))));
        }

        return result;
    }

    private static IList<CanonicalToolDefinition> ReadCanonicalResponsesToolItems(
        object? item, IReadOnlyDictionary<string, object?>? compat)
    {
        if (!TryAsObject(item, out var tool))
        {
            return [];
        }

        var toolType = GetString(tool, "type") ?? "function";
        if (toolType == "namespace")
        {
            var namespaceName = Convert.ToString(GetValue(tool, "name")) ?? string.Empty;
            var namespaceDescription = GetString(tool, "description") ?? string.Empty;
            var result = new List<CanonicalToolDefinition>();
            foreach (var nested in ListValue(tool, "tools"))
            {
                foreach (var nestedTool in ReadCanonicalResponsesToolItems(nested, compat))
                {
                    var bareName = Convert.ToString(NormalizeJsonValue(nestedTool.WireName!.Value.Value)) ?? string.Empty;
                    var name = string.IsNullOrEmpty(namespaceName)
                        ? bareName
                        : $"{namespaceName}{NamespaceSeparator}{bareName}";
                    var metadata = new Dictionary<string, object?>(nestedTool.WireExtensionData!, StringComparer.Ordinal);
                    metadata["namespace"] = namespaceName;
                    if (!string.IsNullOrEmpty(namespaceDescription))
                    {
                        metadata["namespace_description"] = namespaceDescription;
                    }

                    result.Add(CanonicalModelMapper.CreateRequestToolDefinition(name, nestedTool.WireType!.Value.Value,
                        nestedTool.WireInputSchema!.Value.Value, metadata, preserveWireValues: true));
                }
            }

            return result;
        }

        return [NormalizePreparedCanonicalTool(CreatePreparedCanonicalTool(tool, null), compat)];
    }

    /// <summary>
    /// 类型叶声明共用字段、原生 schema 和 MCP 元数据规则；Raw 仅保留协议扩展与快照。
    /// </summary>
    private static CanonicalToolDefinition NormalizePreparedCanonicalTool(
        CanonicalToolDefinition prepared, IReadOnlyDictionary<string, object?>? compat)
    {
        var metadataFields = (Dictionary<string, object?>)prepared.WireExtensionData!;
        var tool = (Dictionary<string, object?>)metadataFields["raw"]!;
        var toolType = prepared.NativeType ?? "function";
        var toolName = Convert.ToString(NormalizeJsonValue(prepared.WireName!.Value.Value)) ?? string.Empty;
        if (toolType == "function")
        {
            var name = NormalizeJsonValue(prepared.WireName!.Value.Value);
            var description = GetValue(metadataFields, "description") ?? string.Empty;
            var parameters = NormalizeJsonValue(prepared.WireInputSchema!.Value.Value) ?? new Dictionary<string, object?>();
            var metadata = Obj(
                ("description", description),
                ("native_type", "function"),
                ("raw", DeepCopy(tool)));
            CopyResponsesToolMetadata(tool, metadata);
            return CanonicalModelMapper.CreateRequestToolDefinition(name, null, parameters, metadata, preserveWireValues: true);
        }

        if (toolType == "mcp")
        {
            return ReadCanonicalResponsesMcpTool(tool);
        }

        if (toolType == "web_search")
        {
            return CanonicalModelMapper.CreateRequestToolDefinition("web_search", null, Obj(
                        ("type", "object"),
                        ("additionalProperties", false),
                        ("properties", Obj(
                            ("query", Obj(
                                ("type", "string"),
                                ("description", "The web search query."))))),
                        ("required", new List<object?> { "query" })), Obj(
                    ("description", GetValue(tool, "description") ?? "Search the web for current information."),
                    ("native_type", "web_search"), ("raw", DeepCopy(tool))), preserveWireValues: true);
        }

        if (toolType == "custom" && IsApplyPatchName(toolName.Replace("-", "_", StringComparison.Ordinal)))
        {
            return WrapNativeTool("apply_patch", tool, compat);
        }

        return WrapNativeTool(toolType, tool, compat);
    }

    private static CanonicalToolDefinition WrapNativeTool(string toolType, Dictionary<string, object?> tool, IReadOnlyDictionary<string, object?>? compat = null)
    {
        var name = Convert.ToString(GetValue(tool, "name"));
        if (string.IsNullOrEmpty(name))
        {
            name = toolType;
        }

        name = name.Replace("-", "_", StringComparison.Ordinal);

        var providedSchema = GetValue(tool, "parameters")
            ?? GetValue(tool, "input_schema")
            ?? GetValue(tool, "schema");

        Dictionary<string, object?> parameters;
        if (toolType is "custom" or "custom_tool")
        {
            // Custom tools carry source text; this schema describes only the function envelope.
            parameters = BuildCustomFreeformParameters(tool);
        }
        else if (TryAsObject(providedSchema, out var explicitSchema) && explicitSchema.Count > 0)
        {
            parameters = explicitSchema;
        }
        else if (toolType is "local_shell" or "shell")
        {
            parameters = Obj(
                ("type", "object"),
                ("properties", Obj(("cmd", Obj(("type", "string"))))),
                ("required", new List<object?> { "cmd" }));
        }
        else if (toolType == "apply_patch")
        {
            parameters = Obj(
                ("type", "object"),
                ("properties", Obj(("patch", Obj(("type", "string"))))),
                ("required", new List<object?> { "patch" }));
        }
        else
        {
            parameters = Obj(
                ("type", "object"),
                ("properties", Obj(("input", Obj(("type", "string"))))),
                ("required", new List<object?> { "input" }),
                ("additionalProperties", false));
        }

        return CanonicalModelMapper.CreateRequestToolDefinition(name, null, parameters, Obj(
            ("description", toolType == "apply_patch"
                ? "Apply file edits using patch text. The patch must start with '*** Begin Patch' and end with '*** End Patch'. Use '*** Add File: <path>' with '+' lines, '*** Update File: <path>' with '@@' context blocks and '+'/'-' lines, or '*** Delete File: <path>'. Use `grep -n` to verify exact content before editing. Context lines must match the file exactly, including leading whitespace; copy actual lines, do not retype from memory. If a patch fails to apply, re-read the exact file content before retrying."
                : GetValue(tool, "description") ?? $"Wrapped Responses tool: {toolType}"),
            ("native_type", toolType),
            ("compat", compat ?? GetValue(tool, "compat") ?? new Dictionary<string, object?>()),
            ("raw", DeepCopy(tool))), preserveWireValues: true);
    }


    private static Dictionary<string, object?> BuildCustomFreeformParameters(Dictionary<string, object?> tool)
    {
        var format = ObjectValue(tool, "format");
        var formatType = GetString(format, "type") ?? string.Empty;
        var inputDescription = "Freeform input for this custom tool.";

        if (formatType == "grammar")
        {
            var syntax = GetString(format, "syntax") ?? "unknown";
            var definition = Convert.ToString(GetValue(format, "definition")) ?? string.Empty;
            const int maxDefinitionChars = 4000;
            var definitionPart = definition.Length > maxDefinitionChars
                ? definition[..maxDefinitionChars] + "\n...[truncated]"
                : definition;
            inputDescription =
                $"Freeform input that must match the tool grammar (syntax={syntax}).\n" +
                $"Grammar definition:\n{definitionPart}";
        }
        else if (formatType == "text")
        {
            inputDescription = "Freeform text input for this custom tool.";
        }

        return Obj(
            ("type", "object"),
            ("properties", Obj(
                ("input", Obj(
                    ("type", "string"),
                    ("description", inputDescription))))),
            ("required", new List<object?> { "input" }),
            ("additionalProperties", false));
    }

    private static Dictionary<string, object?> RewriteApplyPatchToolDescription(Dictionary<string, object?> tool)
        => RewriteApplyPatchToolDescription(GetString(tool, "native_type") ?? string.Empty, tool);

    private static Dictionary<string, object?> RewriteApplyPatchToolDescription(
        string nativeType, Dictionary<string, object?> tool)
    {
        if (nativeType != "apply_patch")
        {
            return tool;
        }

        var compat = ObjectValue(tool, "compat");
        if (!IsTruthy(GetValue(compat, "enable_apply_patch_prompt_compat")))
        {
            return tool;
        }

        var rewritten = new Dictionary<string, object?>(tool, StringComparer.Ordinal);
        rewritten["description"] = string.Join("\n", new[]
        {
            "Apply file edits using patch text only.",
            "Return only the patch payload for this tool call. Do not add explanations, Markdown code fences, JSON wrappers, or command arrays.",
            "The patch must start with '*** Begin Patch' and end with '*** End Patch'.",
            "Do not use unified diff headers such as '---', '+++', or '***************'.",
            "The '@@' line must contain only '@@'. Never add line numbers like '-1,4 +1,8 @@'.",
            "Before editing, use `grep -n` or `rg -n` to verify exact file content and line numbers; never edit based on remembered line numbers.",
            "Context lines in '@@' blocks must match the file exactly, character-for-character, including leading whitespace (spaces vs tabs). Copy actual lines from the file, do not retype from memory.",
            "If a patch fails to apply, re-read the exact file content with `grep -n` or `sed -n` before retrying; do not guess what the file looks like.",
            "Supported operations:",
            "- '*** Add File: <path>' followed by '+' lines.",
            "- '*** Update File: <path>' followed by at least one '@@' block with context, '+' and '-' lines.",
            "- '*** Delete File: <path>'",
            "Correct add-file example:",
            "*** Begin Patch",
            "*** Add File: src/example.txt",
            "+hello",
            "+world",
            "*** End Patch",
            "Correct update-file example:",
            "*** Begin Patch",
            "*** Update File: src/example.txt",
            "@@",
            " old line",
            "-line to replace",
            "+replacement line",
            " another old line",
            "*** End Patch",
            "Correct delete-file example:",
            "*** Begin Patch",
            "*** Delete File: src/obsolete.txt",
            "*** End Patch"
        });
        return rewritten;
    }

    private static void CopyResponsesToolMetadata(Dictionary<string, object?> source, Dictionary<string, object?> target)
    {
        foreach (var field in ResponsesToolMetadataFields)
        {
            if (HasNonNullValue(source, field))
            {
                target[field] = DeepCopy(GetValue(source, field));
            }
        }
    }

    private static List<CanonicalToolDefinition> DedupeCanonicalTools(List<CanonicalToolDefinition> tools)
    {
        var result = new List<CanonicalToolDefinition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in tools)
        {
            var nativeType = tool.NativeType ?? "function";
            var name = Convert.ToString(NormalizeJsonValue(tool.WireName!.Value.Value)) ?? string.Empty;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var metadata = tool.WireExtensionData!;
            metadata.TryGetValue("namespace", out var namespaceValue);
            metadata.TryGetValue("raw", out var raw);
            var identity = CanonicalResponsesToolIdentity(tool.WireName!.Value.Value,
                NormalizeJsonValue(namespaceValue) as string, raw);
            var scope = nativeType == "function" ? "function" : nativeType;
            if (!seen.Add($"{scope}\u001f{ToolIdentityKey(identity.Namespace, identity.Name)}"))
            {
                continue;
            }

            result.Add(tool);
        }

        return result;
    }

}
