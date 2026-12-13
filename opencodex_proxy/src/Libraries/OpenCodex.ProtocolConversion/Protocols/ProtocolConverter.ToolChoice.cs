using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{

    /// <summary>按原声明计划映射 Chat choice，保留默认值、allowed_tools 与未知值兼容。</summary>
    private static object? ToolChoiceToChat(
        object? toolChoice,
        ToolWireNamePlan? toolWireNamePlan)
    {
        if (toolChoice is string)
        {
            return toolChoice;
        }

        if (TryAsObject(toolChoice, out var toolChoiceObject))
        {
            if (TryResolveToolChoiceWireName(toolChoiceObject, toolWireNamePlan, out var resolvedName))
            {
                return Obj(
                    ("type", "function"),
                    ("function", Obj(("name", resolvedName))));
            }

            if (IsApplyPatchToolChoice(toolChoiceObject))
            {
                return Obj(
                    ("type", "function"),
                    ("function", Obj(("name", "apply_patch"))));
            }

            if (IsWebSearchToolChoice(toolChoiceObject))
            {
                return Obj(
                    ("type", "function"),
                    ("function", Obj(("name", "web_search"))));
            }

            var function = ObjectValue(toolChoiceObject, "function");
            if (HasNonNullValue(function, "name"))
            {
                return toolChoice;
            }

            var type = GetString(toolChoiceObject, "type");
            if (type == "allowed_tools")
            {
                return string.Equals(GetString(toolChoiceObject, "mode"), "required", StringComparison.Ordinal)
                    ? "required"
                    : "auto";
            }

            if (type == "function" && HasNonNullValue(toolChoiceObject, "name"))
            {
                return Obj(
                    ("type", "function"),
                    ("function", Obj(("name", GetValue(toolChoiceObject, "name")))));
            }

            if (type == "custom" && HasNonNullValue(toolChoiceObject, "name"))
            {
                return Obj(
                    ("type", "custom"),
                    ("custom", Obj(("name", GetValue(toolChoiceObject, "name")))));
            }

            if (type is "auto" or "none")
            {
                return type;
            }

            if (type is "required" or "tool" or "any" or "function")
            {
                return "required";
            }
        }

        return toolChoice;
    }

    /// <summary>保持 Responses choice 形态与未知扩展的原深复制语义。</summary>
    private static object? ToolChoiceToResponses(object? toolChoice)
    {
        if (toolChoice is string text)
        {
            return text switch
            {
                "any" or "tool" => "required",
                _ => text
            };
        }

        if (!TryAsObject(toolChoice, out var choice))
        {
            return toolChoice;
        }

        var type = GetString(choice, "type") ?? string.Empty;
        if (type == "tool" && HasNonNullValue(choice, "name"))
        {
            return Obj(("type", "function"), ("name", GetValue(choice, "name")));
        }

        if (type is "function" or "custom")
        {
            var nested = ObjectValue(choice, type);
            var name = GetValue(choice, "name") ?? GetValue(nested, "name");
            if (name is not null)
            {
                return Obj(("type", type), ("name", name));
            }
        }

        if (type is "auto" or "none" or "required")
        {
            return type;
        }

        if (type == "any")
        {
            return "required";
        }

        return DeepCopy(choice);
    }

    /// <summary>保留 Messages 的 auto/any/指定工具规则，不收紧原生或未知 choice。</summary>
    private static object? ToolChoiceToMessages(
        object? toolChoice,
        ToolWireNamePlan? toolWireNamePlan)
    {
        if (toolChoice is string text)
        {
            return text switch
            {
                "none" => Obj(("type", "none")),
                "required" or "any" or "tool" => Obj(("type", "any")),
                _ => Obj(("type", "auto"))
            };
        }

        if (!TryAsObject(toolChoice, out var choice))
        {
            return toolChoice;
        }

        if (TryResolveToolChoiceWireName(choice, toolWireNamePlan, out var resolvedName))
        {
            return Obj(("type", "tool"), ("name", resolvedName));
        }

        if (IsApplyPatchToolChoice(choice))
        {
            return Obj(("type", "tool"), ("name", "apply_patch"));
        }

        if (IsWebSearchToolChoice(choice))
        {
            return Obj(("type", "tool"), ("name", "web_search"));
        }

        var type = GetString(choice, "type") ?? string.Empty;
        if (type == "allowed_tools")
        {
            return string.Equals(GetString(choice, "mode"), "required", StringComparison.Ordinal)
                ? Obj(("type", "any"))
                : Obj(("type", "auto"));
        }

        if (type == "tool" && HasNonNullValue(choice, "name"))
        {
            return DeepCopy(choice);
        }

        if (type is "function" or "custom")
        {
            var nested = ObjectValue(choice, type);
            var name = GetValue(choice, "name") ?? GetValue(nested, "name");
            if (name is not null)
            {
                return Obj(("type", "tool"), ("name", name));
            }
        }

        return type switch
        {
            "none" => Obj(("type", "none")),
            "required" or "any" => Obj(("type", "any")),
            _ => Obj(("type", "auto"))
        };
    }

    private static bool IsApplyPatchToolChoice(Dictionary<string, object?> toolChoiceObject)
    {
        var type = GetString(toolChoiceObject, "type") ?? string.Empty;
        if (type == "apply_patch")
        {
            return true;
        }

        if (type != "custom")
        {
            return false;
        }

        var name = GetString(toolChoiceObject, "name");
        if (string.IsNullOrEmpty(name))
        {
            name = GetString(ObjectValue(toolChoiceObject, "custom"), "name");
        }

        return !string.IsNullOrEmpty(name)
            && IsApplyPatchName(name.Replace("-", "_", StringComparison.Ordinal));
    }

}
