using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{

    internal static IReadOnlyDictionary<string, ResponsesToolCallMapping> BuildResponsesToolCallMappings(
        Dictionary<string, object?> payload)
    {
        return BuildResponsesToolWireNamePlan(payload).Mappings;
    }

    internal static ToolWireNamePlan BuildResponsesToolWireNamePlan(
        Dictionary<string, object?> payload,
        IReadOnlyDictionary<string, object?>? compat = null)
    {
        return BuildResponsesToolWireNamePlan(ReadCanonicalResponsesRequestTools(payload, compat));
    }

    /// <summary>
    /// 规划直接读取协议生成的类型声明；原始名称和元数据保持既有 wire 身份规则。
    /// </summary>
    private static ToolWireNamePlan BuildResponsesToolWireNamePlan(IList<CanonicalToolDefinition> canonicalTools)
    {
        var tools = canonicalTools
            .Where(tool => NormalizeJsonValue(tool.WireName!.Value.Value) is not null
                && !(CanonicalToolMetadata(tool, "native_type") is "mcp" && CanonicalToolMetadata(tool, "mcp_kind") is "remote"))
            .ToList();
        var identities = tools
            .Select(tool => (Tool: tool, Identity: CanonicalResponsesToolIdentity(
                tool.WireName!.Value.Value, CanonicalToolMetadata(tool, "namespace") as string, CanonicalToolMetadata(tool, "raw"))))
            .ToList();
        var bareNameCounts = identities
            .GroupBy(item => item.Identity.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var entries = new Dictionary<string, ToolWireNameEntry>(StringComparer.Ordinal);
        var mappings = new Dictionary<string, ResponsesToolCallMapping>(StringComparer.Ordinal);
        var wireOwners = new Dictionary<string, (string? Namespace, string Name)>(StringComparer.Ordinal);
        foreach (var (tool, identity) in identities)
        {
            var hasCollision = bareNameCounts[identity.Name] > 1;
            var usesNamespacePrefix = hasCollision && !string.IsNullOrEmpty(identity.Namespace);
            var wireName = usesNamespacePrefix
                ? $"{identity.Namespace}{NamespaceSeparator}{identity.Name}"
                : identity.Name;
            var identityKey = ToolIdentityKey(identity.Namespace, identity.Name);
            if (entries.ContainsKey(identityKey))
            {
                throw new BadRequestException(
                    $"Duplicate tool identity `{FormatToolIdentity(identity.Namespace, identity.Name)}` is ambiguous.");
            }

            if (wireOwners.TryGetValue(wireName, out var existingWireOwner)
                && existingWireOwner != (identity.Namespace, identity.Name))
            {
                throw new BadRequestException(
                    $"Tools `{FormatToolIdentity(existingWireOwner.Namespace, existingWireOwner.Name)}` and " +
                    $"`{FormatToolIdentity(identity.Namespace, identity.Name)}` resolve to the same wire name `{wireName}`.");
            }

            var nativeType = (CanonicalToolMetadata(tool, "native_type") as string ?? "function")
                .Replace("-", "_", StringComparison.Ordinal);
            var entry = new ToolWireNameEntry
            {
                WireName = wireName,
                ResponsesName = identity.Name,
                Namespace = identity.Namespace,
                UsesNamespacePrefix = usesNamespacePrefix
            };
            entries[identityKey] = entry;
            wireOwners[wireName] = (identity.Namespace, identity.Name);
            mappings[wireName] = new ResponsesToolCallMapping
            {
                ChatName = wireName,
                NativeType = nativeType,
                ResponsesName = identity.Name,
                Namespace = identity.Namespace
            };
        }

        RegisterDeclaredToolInboundAliases(entries, mappings, wireOwners);
        return new ToolWireNamePlan(entries, mappings);
    }

    private static object? CanonicalToolMetadata(CanonicalToolDefinition tool, string field) =>
        tool.WireExtensionData!.TryGetValue(field, out var value) ? NormalizeJsonValue(value) : null;

    /// <summary>按声明身份登记既有入站别名，不扩展兼容别名集合。</summary>
    private static void RegisterDeclaredToolInboundAliases(
        Dictionary<string, ToolWireNameEntry> entries,
        Dictionary<string, ResponsesToolCallMapping> mappings,
        Dictionary<string, (string? Namespace, string Name)> wireOwners)
    {
        var aliasOwners = new Dictionary<string, (string? Namespace, string Name)>(StringComparer.Ordinal);
        foreach (var entry in entries.Values)
        {
            if (string.IsNullOrEmpty(entry.Namespace))
            {
                continue;
            }

            var aliases = new[]
            {
                $"{entry.Namespace}{LegacyNamespaceSeparator}{entry.ResponsesName}",
                $"{entry.Namespace}{NamespaceSeparator}{entry.ResponsesName}"
            };
            foreach (var alias in aliases)
            {
                if (string.Equals(alias, entry.WireName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (wireOwners.ContainsKey(alias))
                {
                    // An exact declared wire or literal name always wins over a generated alias.
                    continue;
                }

                var owner = (entry.Namespace, entry.ResponsesName);
                if (aliasOwners.TryGetValue(alias, out var existing) && existing != owner)
                {
                    aliasOwners.Remove(alias);
                    mappings[alias] = new ResponsesToolCallMapping { IsAmbiguous = true };
                    continue;
                }

                if (mappings.TryGetValue(alias, out var occupied) && occupied.IsAmbiguous)
                {
                    continue;
                }

                aliasOwners[alias] = owner;
                var exact = mappings[entry.WireName];
                mappings[alias] = new ResponsesToolCallMapping
                {
                    ChatName = entry.WireName,
                    NativeType = exact.NativeType,
                    ResponsesName = entry.ResponsesName,
                    Namespace = entry.Namespace
                };
            }
        }
    }

    /// <summary>声明叶名可包含分隔符，raw 声明保持优先，不启发式切分名称。</summary>
    private static (string Name, string? Namespace) CanonicalResponsesToolIdentity(
        object? nameValue, string? namespaceName, object? raw)
    {
        var name = NormalizeJsonValue(nameValue) as string ?? string.Empty;
        var ns = namespaceName;
        if (TryAsObject(raw, out var declaration))
        {
            // A declared leaf may itself contain separators; never split it heuristically.
            var leaf = GetString(declaration, "name") ?? name;
            if (!string.IsNullOrEmpty(ns)) ns = name[..^(NamespaceSeparator.Length + leaf.Length)];
            name = leaf;
        }
        return (name, ns);
    }

    /// <summary>优先解析精确声明身份；未声明 choice 沿用原拒绝语义。</summary>
    private static bool TryResolveToolChoiceWireName(
        Dictionary<string, object?> toolChoice,
        ToolWireNamePlan? toolWireNamePlan,
        out string wireName)
    {
        wireName = string.Empty;
        if (toolWireNamePlan is null)
        {
            return false;
        }

        var type = GetString(toolChoice, "type") ?? string.Empty;
        var nested = type is "function" or "custom"
            ? ObjectValue(toolChoice, type)
            : new Dictionary<string, object?>(StringComparer.Ordinal);
        var responseName = GetString(toolChoice, "name") ?? GetString(nested, "name");
        if (string.IsNullOrEmpty(responseName))
        {
            return false;
        }

        var namespaceName = GetString(toolChoice, "namespace") ?? GetString(nested, "namespace");
        // Declared leaf names may contain separators; aliases must not shadow exact identities.
        if (toolWireNamePlan.TryResolveInbound(responseName, namespaceName, out var entry))
        {
            wireName = entry.WireName;
            return true;
        }

        throw new BadRequestException(
            $"tool_choice references undeclared tool `{FormatToolIdentity(namespaceName, responseName)}`.");
    }

    private static string AddWireNameDescriptionContract(string description, string wireName)
    {
        var contract = $"""
            Top-level callable tool name: `{wireName}`.
            You must return exactly this name in function.name.
            Any tool or method names mentioned inside this description are nested operations of this tool and are not top-level tool names.
            """;
        return string.IsNullOrEmpty(description)
            ? contract
            : $"{contract}\n\n{description}";
    }

}
