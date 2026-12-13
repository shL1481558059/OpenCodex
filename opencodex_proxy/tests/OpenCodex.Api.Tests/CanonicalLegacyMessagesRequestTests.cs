using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalLegacyMessagesRequestTests
{
    /// <summary>
    /// Messages 原样输出 MCP 错误标记，不将旧值转换为布尔值。
    /// </summary>
    [Theory]
    [InlineData("failed")]
    [InlineData(1)]
    [InlineData(false)]
    [InlineData(null)]
    public void McpHistoryKeepsRawIdentityArgumentsAndErrorFlag(object? errorFlag)
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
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
                        ["id"] = 9, ["native_type"] = "mcp", ["server_name"] = 12,
                        ["function"] = new D { ["name"] = "lookup", ["arguments"] = arguments }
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
        var messages = Assert.IsType<List<object?>>(wire["messages"]);
        Assert.Equal(2, messages.Count);
        var call = Block(messages[0], 0);
        Assert.Equal("mcp_tool_use", call["type"]);
        Assert.Equal(9, call["id"]);
        Assert.Equal(12, call["server_name"]);
        Assert.Equal(0.123456789012345678m, Assert.IsType<D>(call["input"])["ratio"]);
        var result = Block(messages[1], 0);
        Assert.Equal("mcp_tool_result", result["type"]);
        Assert.Equal(9, result["tool_use_id"]);
        Assert.Equal(errorFlag ?? false, result["is_error"]);
        Assert.Equal("forecast", result["content"]);
        Assert.Equal(4096, wire["max_tokens"]);
        AssertWire(new D { ["model"] = "m", ["max_tokens"] = 4096, ["messages"] = new List<object?>
        {
            new D { ["role"] = "assistant", ["content"] = new List<object?>
            {
                new D { ["type"] = "mcp_tool_use", ["id"] = 9, ["name"] = "lookup", ["server_name"] = 12, ["input"] = arguments }
            } },
            new D { ["role"] = "user", ["content"] = new List<object?>
                { new D { ["type"] = "mcp_tool_result", ["tool_use_id"] = 9, ["is_error"] = errorFlag ?? false, ["content"] = "forecast" } } }
        } }, wire);
    }

    /// <summary>
    /// 签名块保持顺序，自动预算只在没有原 thinking 配置时写入。
    /// </summary>
    [Theory]
    [InlineData(0, false, 10000)]
    [InlineData(17, false, 17)]
    [InlineData(17, true, 77)]
    public void SignedThinkingKeepsBlockOrderAndBudgetPrecedence(int budget, bool existing, int expectedBudget)
    {
        var thinking = new List<object?>
        {
            new D { ["type"] = "thinking", ["thinking"] = "hidden", ["signature"] = "sig" },
            new D { ["type"] = "redacted_thinking", ["data"] = "opaque" }
        };
        var parameters = new D
        {
            ["_ocxp_preserve_thinking_history"] = true, ["_ocxp_thinking_budget_tokens"] = budget
        };
        if (existing) parameters["thinking"] = new D { ["type"] = "enabled", ["budget_tokens"] = 77 };
        var payload = new D(parameters)
        {
            ["model"] = "m",
            ["messages"] = new List<object?> { new D
            {
                ["role"] = "assistant", ["content"] = "answer",
                ["anthropic_thinking_encrypted"] = ProtocolConverter.EncodeAnthropicThinkingBlocks(thinking)
            } }
        };
        var wire = Convert(payload, preserveExtensions: true);
        var message = Assert.Single(Assert.IsType<List<object?>>(wire["messages"]));
        Assert.Equal("thinking", Block(message, 0)["type"]);
        Assert.Equal("sig", Block(message, 0)["signature"]);
        Assert.Equal("redacted_thinking", Block(message, 1)["type"]);
        Assert.Equal("opaque", Block(message, 1)["data"]);
        Assert.Equal("answer", Block(message, 2)["text"]);
        Assert.Equal(expectedBudget, Assert.IsType<D>(wire["thinking"])["budget_tokens"]);
        Assert.False(wire.ContainsKey("_ocxp_preserve_thinking_history"));
        Assert.Equal(existing, wire.ContainsKey("_ocxp_thinking_budget_tokens"));
        var expected = new D { ["model"] = "m", ["max_tokens"] = 4096,
            ["thinking"] = new D { ["type"] = "enabled", ["budget_tokens"] = expectedBudget },
            ["messages"] = new List<object?> { new D { ["role"] = "assistant",
                ["content"] = new List<object?>(thinking) { new D { ["type"] = "text", ["text"] = "answer" } } } } };
        if (existing) expected["_ocxp_thinking_budget_tokens"] = budget;
        AssertWire(expected, wire);
    }

    [Fact]
    public void UnsignedReasoningFallsBackToTextWithoutRequestingNativeThinking()
    {
        var payload = new D
        {
            ["model"] = "m", ["_ocxp_preserve_thinking_history"] = true,
            ["messages"] = new List<object?> { new D
            {
                ["role"] = "assistant", ["content"] = "answer",
                ["reasoning_content"] = 9, ["anthropic_thinking_encrypted"] = "invalid"
            } }
        };
        var wire = Convert(payload);
        var message = Assert.Single(Assert.IsType<List<object?>>(wire["messages"]));
        Assert.Equal("<previous_thinking>\n9\n</previous_thinking>", Block(message, 0)["text"]);
        Assert.Equal("answer", Block(message, 1)["text"]);
        Assert.False(wire.ContainsKey("thinking"));
        AssertWire(new D { ["model"] = "m", ["max_tokens"] = 4096,
            ["messages"] = new List<object?> { new D { ["role"] = "assistant", ["content"] = new List<object?>
                { new D { ["type"] = "text", ["text"] = "<previous_thinking>\n9\n</previous_thinking>" },
                    new D { ["type"] = "text", ["text"] = "answer" } } } } }, wire);
    }

    [Fact]
    public void ParametersKeepTargetPrecedencePrecisionAndSystemOrder()
    {
        var payload = new D
        {
            ["model"] = null,
            ["temperature"] = 0.123456789012345678m,
            ["max_tokens"] = 17, ["max_output_tokens"] = 19,
            ["stop"] = "left", ["stop_sequences"] = new List<object?> { "right" },
            ["text"] = new D { ["format"] = new D { ["type"] = "json_object" } },
            ["output_config"] = new D { ["format"] = new D { ["type"] = "existing" } },
            ["reasoning"] = new D { ["effort"] = "high" }, ["vendor_flag"] = null,
            ["messages"] = new List<object?>
            {
                new D { ["role"] = "system", ["content"] = "first" },
                new D { ["role"] = "developer", ["content"] = "second" },
                new D { ["role"] = "user", ["content"] = "hello" }
            }
        };
        var wire = Convert(payload, preserveExtensions: true);
        Assert.Null(wire["model"]);
        Assert.Equal(0.123456789012345678m, wire["temperature"]);
        Assert.Equal(17, wire["max_tokens"]);
        Assert.Equal(19, wire["max_output_tokens"]);
        Assert.Equal("right", Assert.Single(Assert.IsType<List<object?>>(wire["stop_sequences"])));
        Assert.Equal("existing", Assert.IsType<D>(Assert.IsType<D>(wire["output_config"])["format"])["type"]);
        Assert.False(wire.ContainsKey("text"));
        Assert.False(wire.ContainsKey("reasoning"));
        Assert.Null(wire["vendor_flag"]);
        Assert.Equal("first\n\nsecond", wire["system"]);
        Assert.Single(Assert.IsType<List<object?>>(wire["messages"]));
        AssertWire(new D { ["model"] = null, ["temperature"] = 0.123456789012345678m,
            ["max_tokens"] = 17, ["max_output_tokens"] = 19, ["stop"] = "left",
            ["stop_sequences"] = new List<object?> { "right" },
            ["output_config"] = new D { ["format"] = new D { ["type"] = "existing" } }, ["vendor_flag"] = null,
            ["system"] = "first\n\nsecond", ["messages"] = new List<object?>
                { new D { ["role"] = "user", ["content"] = new List<object?> { new D { ["type"] = "text", ["text"] = "hello" } } } } }, wire);
    }

    [Fact]
    public void IncompleteFunctionHistoryKeepsDefaultsAndRawArgumentFallback()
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
                    new D { ["id"] = 12, ["function"] = new D { ["name"] = 9, ["arguments"] = "raw" } }
                }
            } }
        };
        var wire = Convert(payload);
        var message = Assert.Single(Assert.IsType<List<object?>>(wire["messages"]));
        Assert.Equal("user", Assert.IsType<D>(message)["role"]);
        Assert.Equal("hello", Block(message, 0)["text"]);
        Assert.Null(Block(message, 1)["id"]);
        Assert.Null(Block(message, 1)["name"]);
        Assert.Empty(Assert.IsType<D>(Block(message, 1)["input"]));
        Assert.Equal(12, Block(message, 2)["id"]);
        Assert.Equal(9, Block(message, 2)["name"]);
        Assert.Equal("raw", Assert.IsType<D>(Block(message, 2)["input"])["input"]);
        AssertWire(new D { ["model"] = "m", ["max_tokens"] = 4096, ["messages"] = new List<object?>
        {
            new D { ["role"] = "user", ["content"] = new List<object?>
            {
                new D { ["type"] = "text", ["text"] = "hello" },
                new D { ["type"] = "tool_use", ["id"] = null, ["name"] = null, ["server_name"] = null, ["input"] = new D() },
                new D { ["type"] = "tool_use", ["id"] = 12, ["name"] = 9, ["server_name"] = null, ["input"] = new D { ["input"] = "raw" } }
            } }
        } }, wire);
    }

    private static D Convert(D payload, bool preserveExtensions = false) =>
        ProtocolConverter.RenderCanonicalMessagesRequest(
            ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Chat, null, null, null), null, preserveExtensions);

    private static void AssertWire(D expected, D actual)
    {
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
    }

    private static D Block(object? message, int index) =>
        Assert.IsType<D>(Assert.IsType<List<object?>>(Assert.IsType<D>(message)["content"])[index]);
}
