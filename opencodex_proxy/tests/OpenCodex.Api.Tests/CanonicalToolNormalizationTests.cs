using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalToolNormalizationTests
{
    [Fact]
    public void NamespaceGroupsFollowFlatToolsAndUseLastDescription()
    {
        var request = Request(
            Function("alpha__one", "alpha", "first"),
            Function("flat"),
            Function("alpha__two", "alpha", "last"));
        var before = JsonSerializer.Serialize(CanonicalModelMapper.WriteTools(request.Tools));
        var tools = Normalize(request);

        Assert.Equal(["flat", "alpha__one", "alpha__two"], tools.Select(tool => tool.WireName!.Value.Value));
        Assert.All(tools.Skip(1), tool => Assert.Equal("last", tool.WireExtensionData!["namespace_description"]));
        Assert.Equal(before, JsonSerializer.Serialize(CanonicalModelMapper.WriteTools(request.Tools)));
    }

    [Fact]
    public void FlatFunctionUsesExistingRawDeclaration()
    {
        var tool = Function("canonical");
        tool["description"] = "root";
        tool["parameters"] = new D { ["root"] = true };
        tool["raw"] = new D
        {
            ["type"] = "function", ["name"] = "raw_name", ["description"] = "raw",
            ["parameters"] = new D { ["raw"] = true }, ["vendor"] = 17
        };
        var normalized = Assert.Single(Normalize(Request(tool)));

        Assert.Equal("raw_name", normalized.WireName!.Value.Value);
        Assert.True(Assert.IsType<D>(normalized.WireInputSchema!.Value.Value)["raw"] is true);
        Assert.Equal("raw", normalized.WireExtensionData!["description"]);
        Assert.Equal(17, Assert.IsType<D>(normalized.WireExtensionData["raw"])["vendor"]);
    }

    [Fact]
    public void NamespacedFunctionUsesCanonicalFieldsInsteadOfRawType()
    {
        var tool = Function("alpha__run", "alpha");
        tool["parameters"] = new D { ["root"] = true };
        tool["raw"] = new D { ["type"] = "custom", ["name"] = "run", ["format"] = new D { ["type"] = "text" } };
        var normalized = Assert.Single(Normalize(Request(tool)));

        Assert.Equal("function", normalized.NativeType);
        Assert.Equal("alpha__run", normalized.WireName!.Value.Value);
        Assert.True(Assert.IsType<D>(normalized.WireInputSchema!.Value.Value)["root"] is true);
        Assert.Equal("function", Assert.IsType<D>(normalized.WireExtensionData!["raw"])["type"]);
    }

    [Fact]
    public void CustomNamespaceKeepsRawIdentityAndWrappedName()
    {
        var request = Request(new D
        {
            ["name"] = "alpha__exec-tool", ["namespace"] = "alpha", ["native_type"] = "custom",
            ["parameters"] = new D(), ["description"] = "root",
            ["raw"] = new D { ["type"] = "custom", ["name"] = "exec-tool", ["format"] = new D { ["type"] = "text" } }
        });
        var normalized = Assert.Single(Normalize(request));

        Assert.Equal("alpha__exec_tool", normalized.WireName!.Value.Value);
        Assert.Equal("alpha", normalized.Namespace);
        Assert.Equal("custom", normalized.NativeType);
        Assert.Equal("exec-tool", Assert.IsType<D>(normalized.WireExtensionData!["raw"])["name"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateRawMcpErrorFollowsDuplicateCallCheck(bool duplicateCalls)
    {
        var tool = Function("mcp_tool");
        tool["raw"] = new D { ["type"] = "mcp" };
        var request = Request(tool, duplicateCalls);

        if (duplicateCalls) Assert.Throws<ArgumentException>(() => Normalize(request));
        else
        {
            var error = Assert.Throws<BadRequestException>(() => Normalize(request));
            Assert.Equal("Responses native MCP tool requires server_label", error.Message);
        }
    }

    [Fact]
    public void EarlyMcpConversionErrorPrecedesDuplicateCallCheck()
    {
        var request = Request(new D
        {
            ["name"] = "weather", ["description"] = "", ["parameters"] = new D(), ["native_type"] = "mcp",
            ["mcp_kind"] = "remote", ["mcp_dialect"] = "anthropic", ["server_label"] = "weather"
        }, duplicateCalls: true);
        var error = Assert.Throws<BadRequestException>(() => Normalize(request));
        Assert.Contains("Responses MCP conversion requires server_label and one of", error.Message, StringComparison.Ordinal);
    }

    private static IList<CanonicalToolDefinition> Normalize(CanonicalRequest request) =>
        ProtocolConverter.NormalizeFacadeCanonicalRequest(request, ProtocolKind.Messages, null).Request.Tools;

    private static CanonicalRequest Request(params D[] tools) => CanonicalModelMapper.FromRequestFields(
        "m", new List<object?>(), tools.Cast<object?>().ToList(), null, new D(), ProtocolKind.Chat, preserveWireValues: true);

    private static CanonicalRequest Request(D tool, bool duplicateCalls)
    {
        var calls = duplicateCalls ? new List<object?>
        {
            new D { ["id"] = "same", ["function"] = new D { ["name"] = "lookup", ["arguments"] = "{}" } },
            new D { ["id"] = "same", ["function"] = new D { ["name"] = "lookup", ["arguments"] = "{}" } }
        } : new List<object?>();
        return CanonicalModelMapper.FromRequestFields("m",
            new List<object?> { new D { ["role"] = "assistant", ["content"] = "", ["tool_calls"] = calls } },
            new List<object?> { tool }, null, new D(), ProtocolKind.Chat, preserveWireValues: true);
    }

    private static D Function(string name, string? ns = null, string? groupDescription = null)
    {
        var tool = new D { ["name"] = name, ["description"] = "", ["parameters"] = new D(), ["native_type"] = "function" };
        if (ns is not null) tool["namespace"] = ns;
        if (groupDescription is not null) tool["namespace_description"] = groupDescription;
        return tool;
    }
}
