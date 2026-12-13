using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalLegacyResponsesRequestTests
{
    [Fact]
    public void ProjectionDoesNotValidateIgnoredMessageName()
    {
        var payload = new D
        {
            ["model"] = "m",
            ["messages"] = new List<object?> { new D
                { ["role"] = "user", ["content"] = "hello", ["name"] = 17 } }
        };
        var wire = Convert(payload);
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["input"])));
        Assert.Equal("user", message["role"]);
        var content = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));
        Assert.Equal("hello", content["text"]);
        Assert.False(message.ContainsKey("name"));
        AssertWire(new D { ["model"] = "m", ["input"] = new List<object?> { new D
            { ["type"] = "message", ["role"] = "user", ["content"] = new List<object?>
                { new D { ["type"] = "input_text", ["text"] = "hello" } } } } }, wire);
    }

    [Fact]
    public void ProjectionKeepsPermissiveFunctionHistory()
    {
        var payload = new D
        {
            ["model"] = "m",
            ["messages"] = new List<object?> { new D
            {
                ["role"] = 9, ["content"] = "hello",
                ["tool_calls"] = new List<object?>
                {
                    null, 42, new D(),
                    new D { ["id"] = 12, ["function"] = new D
                        { ["name"] = 9, ["arguments"] = 0.123456789012345678m } }
                }
            } }
        };
        var wire = Convert(payload);
        var input = Assert.IsType<List<object?>>(wire["input"]);
        Assert.Equal(3, input.Count);
        Assert.Equal("user", Assert.IsType<D>(input[0])["role"]);
        var missing = Assert.IsType<D>(input[1]);
        Assert.Null(missing["call_id"]);
        Assert.Equal("", missing["name"]);
        Assert.Equal("{}", missing["arguments"]);
        var scalar = Assert.IsType<D>(input[2]);
        Assert.Equal(12, scalar["call_id"]);
        Assert.Equal(9, scalar["name"]);
        Assert.Equal(0.123456789012345678m, scalar["arguments"]);
        AssertWire(new D { ["model"] = "m", ["input"] = new List<object?>
        {
            new D { ["type"] = "message", ["role"] = "user", ["content"] = new List<object?> { new D { ["type"] = "input_text", ["text"] = "hello" } } },
            new D { ["type"] = "function_call", ["call_id"] = null, ["name"] = "", ["arguments"] = "{}" },
            new D { ["type"] = "function_call", ["call_id"] = 12, ["name"] = 9, ["arguments"] = 0.123456789012345678m }
        } }, wire);
    }

    /// <summary>
    /// 冻结 MCP 结果的旧 truthiness 与原始身份，不新增错误标记的布尔校验。
    /// </summary>
    [Theory]
    [InlineData("failed", true)]
    [InlineData(1, true)]
    [InlineData(false, false)]
    [InlineData("", false)]
    public void McpResultsKeepWireIdentityAndErrorTruthiness(object errorFlag, bool isError)
    {
        var payload = new D
        {
            ["model"] = "m",
            ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant", ["content"] = "",
                    ["tool_calls"] = new List<object?> { new D
                    {
                        ["id"] = 9, ["type"] = "function", ["native_type"] = "mcp", ["server_name"] = 12,
                        ["function"] = new D { ["name"] = "lookup", ["arguments"] = "{\"ratio\":0.123456789012345678}" }
                    } }
                },
                new D
                {
                    ["role"] = "tool", ["native_type"] = "mcp", ["tool_call_id"] = 9,
                    ["content"] = "forecast", ["is_error"] = errorFlag
                }
            }
        };
        var wire = Convert(payload);
        var input = Assert.IsType<List<object?>>(wire["input"]);
        Assert.Equal(2, input.Count);
        var message = Assert.IsType<D>(input[0]);
        Assert.Equal("message", message["type"]);
        var content = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));
        Assert.Equal("output_text", content["type"]);
        Assert.Equal("", content["text"]);
        var call = Assert.IsType<D>(input[1]);
        Assert.Equal("mcp_call", call["type"]);
        Assert.Equal(9, call["id"]);
        Assert.Equal(12, call["server_label"]);
        Assert.Equal("{\"ratio\":0.123456789012345678}", call["arguments"]);
        Assert.Equal(isError ? "failed" : "completed", call["status"]);
        Assert.Equal("forecast", call[isError ? "error" : "output"]);
        Assert.False(call.ContainsKey(isError ? "output" : "error"));
        AssertWire(new D { ["model"] = "m", ["input"] = new List<object?>
        {
            new D { ["type"] = "message", ["role"] = "assistant", ["content"] = new List<object?> { new D { ["type"] = "output_text", ["text"] = "" } } },
            new D { ["type"] = "mcp_call", ["id"] = 9, ["server_label"] = 12, ["name"] = "lookup",
                ["arguments"] = "{\"ratio\":0.123456789012345678}", ["status"] = isError ? "failed" : "completed",
                [isError ? "error" : "output"] = "forecast" }
        } }, wire);
    }

    [Fact]
    public void ParametersKeepPrecisionAndExistingTargetPrecedence()
    {
        var payload = new D
        {
            ["model"] = null, ["messages"] = new List<object?>(),
            ["temperature"] = 0.123456789012345678m,
            ["max_tokens"] = 17, ["max_output_tokens"] = 19,
            ["reasoning_effort"] = "low", ["reasoning"] = new D { ["effort"] = "high" },
            ["vendor_flag"] = null
        };
        var wire = Convert(payload, preserveExtensions: true);

        Assert.Null(wire["model"]);
        Assert.Equal(0.123456789012345678m, wire["temperature"]);
        Assert.Equal(17, wire["max_tokens"]);
        Assert.Equal(19, wire["max_output_tokens"]);
        Assert.Equal("high", Assert.IsType<D>(wire["reasoning"])["effort"]);
        Assert.True(wire.ContainsKey("vendor_flag"));
        Assert.Null(wire["vendor_flag"]);
        Assert.Empty(Assert.IsType<List<object?>>(wire["input"]));
        AssertWire(new D
        {
            ["model"] = null, ["temperature"] = 0.123456789012345678m,
            ["max_tokens"] = 17, ["max_output_tokens"] = 19, ["reasoning_effort"] = "low",
            ["reasoning"] = new D { ["effort"] = "high" }, ["vendor_flag"] = null, ["input"] = new List<object?>()
        }, wire);
    }

    private static D Convert(D payload, bool preserveExtensions = false) =>
        ProtocolConverter.RenderCanonicalResponsesRequest(
            ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Chat, null, null, null), preserveExtensions);

    private static void AssertWire(D expected, D actual)
    {
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
    }
}
