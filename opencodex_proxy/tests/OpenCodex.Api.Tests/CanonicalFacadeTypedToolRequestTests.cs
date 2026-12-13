using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalFacadeTypedToolRequestTests
{
    private static readonly ProtocolConversionFacade Facade = new();

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void NamespacedCustomKeepsRawInputAndMapping(ProtocolKind target)
    {
        const string raw = " \ntext(\"source\"); {\"input\":\"literal\"}\n ";
        var payload = new D
        {
            ["model"] = "m",
            ["tools"] = new List<object?>
            {
                Namespace("alpha"), Namespace("beta")
            },
            ["tool_choice"] = new D { ["type"] = "custom", ["name"] = "exec", ["namespace"] = "alpha" },
            ["input"] = new List<object?>
            {
                new D { ["type"] = "custom_tool_call", ["call_id"] = "custom", ["name"] = "exec",
                    ["namespace"] = "alpha", ["input"] = raw },
                new D { ["type"] = "custom_tool_call_output", ["call_id"] = "custom", ["output"] = "result" }
            }
        };
        var request = Facade.ToCanonicalRequest(payload, ProtocolKind.Responses);
        var result = Compare(request, target);
        if (target == ProtocolKind.Responses)
        {
            var call = Items(result.Request, "input").Single(item => item.GetValueOrDefault("type") is "custom_tool_call");
            Assert.Equal("exec", call["name"]);
            Assert.Equal("alpha", call["namespace"]);
            Assert.Equal(raw, call["input"]);
            Assert.False(call.ContainsKey("arguments"));
        }
        else
        {
            var mapping = result.ToolCallMappings!["alpha__exec"];
            Assert.Equal("custom", mapping.NativeType);
            Assert.Equal("alpha", mapping.Namespace);
            if (target == ProtocolKind.Chat)
            {
                var call = Items(result.Request, "messages").SelectMany(message => Items(message, "tool_calls")).Single();
                var function = Assert.IsType<D>(call["function"]);
                Assert.Equal("alpha__exec", function["name"]);
                using var arguments = JsonDocument.Parse(Assert.IsType<string>(function["arguments"]));
                Assert.Equal(raw, arguments.RootElement.GetProperty("input").GetString());
            }
            else
            {
                var call = Items(result.Request, "messages").SelectMany(message => Items(message, "content"))
                    .Single(item => item.GetValueOrDefault("type") is "tool_use");
                Assert.Equal("alpha__exec", call["name"]);
                Assert.Equal(raw, Assert.IsType<D>(call["input"])["input"]);
            }
        }
    }

    [Theory]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void NativeMcpKeepsServerExtensionAndResult(ProtocolKind target)
    {
        var request = Facade.ToCanonicalRequest(McpPayload(), ProtocolKind.Responses);
        var result = Compare(request, target);
        var call = target == ProtocolKind.Responses
            ? Items(result.Request, "input").Single(item => item.GetValueOrDefault("type") is "mcp_call")
            : Items(result.Request, "messages").SelectMany(message => Items(message, "content"))
                .Single(item => item.GetValueOrDefault("type") is "mcp_tool_use");
        Assert.Equal("mcp", call["id"]);
        Assert.Equal(12, call[target == ProtocolKind.Responses ? "server_label" : "server_name"]);
        Assert.Contains("forecast", JsonSerializer.Serialize(result.Request), StringComparison.Ordinal);
    }

    [Fact]
    public void NativeMcpChatRejectionKeepsExistingMessage()
    {
        var request = Facade.ToCanonicalRequest(McpPayload(), ProtocolKind.Responses);
        var legacy = Assert.Throws<BadRequestException>(() => Facade.ConvertRequest(request, ProtocolKind.Chat, "upstream"));
        var typed = Assert.Throws<BadRequestException>(() =>
            ProtocolConverter.ConvertFacadeCanonicalRequest(request, ProtocolKind.Chat, "upstream", null));
        Assert.Equal("native MCP history cannot be represented by Chat Completions; use Responses or Messages protocol", legacy.Message);
        Assert.Equal(legacy.Message, typed.Message);
    }

    private static RequestConversionResult Compare(CanonicalRequest request, ProtocolKind target)
    {
        var legacy = Facade.ConvertRequestWithMetadata(request, target, "upstream");
        var typed = ProtocolConverter.ConvertFacadeCanonicalRequest(request, target, "upstream", null);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(legacy.Request), JsonSerializer.SerializeToNode(typed.Request)),
            $"Expected: {JsonSerializer.Serialize(legacy.Request)}\nActual: {JsonSerializer.Serialize(typed.Request)}");
        Assert.True(JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(legacy.ToolCallMappings), JsonSerializer.SerializeToNode(typed.ToolCallMappings)));
        return typed;
    }

    private static IEnumerable<D> Items(D value, string key) =>
        value.TryGetValue(key, out var items) && items is List<object?> list ? list.OfType<D>() : [];

    private static D Namespace(string name) => new()
    {
        ["type"] = "namespace", ["name"] = name,
        ["tools"] = new List<object?> { new D { ["type"] = "custom", ["name"] = "exec",
            ["format"] = new D { ["type"] = "text" } } }
    };

    private static D McpPayload() => new()
    {
        ["model"] = "m",
        ["input"] = new List<object?> { new D
        {
            ["type"] = "mcp_call", ["id"] = "mcp", ["name"] = "lookup", ["server_label"] = 12,
            ["arguments"] = "{\"city\":\"Shanghai\"}", ["output"] = "forecast"
        } }
    };
}
