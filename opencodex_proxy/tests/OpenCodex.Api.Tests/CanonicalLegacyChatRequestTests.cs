using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalLegacyChatRequestTests
{
    [Fact]
    public void ProjectionKeepsExplicitNullToolCalls()
    {
        var expected = new D
        {
            ["model"] = "m",
            ["messages"] = new List<object?> { new D
                { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = null } }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(expected, ProtocolConverter.Chat, null, null, null);
        AssertEquivalent(expected, ProtocolConverter.RenderCanonicalChatRequest(request, null, false));
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(ProtocolConverter.RenderCanonicalChatRequest(request, null, false)["messages"])));
        Assert.True(message.ContainsKey("tool_calls"));
        Assert.Null(message["tool_calls"]);
    }

    [Theory]
    [InlineData("upstream_failure")]
    [InlineData(1)]
    [InlineData(false)]
    public void IgnoredToolErrorFlagsDoNotAddChatValidation(object errorFlag)
    {
        var payload = new D
        {
            ["model"] = "client",
            ["messages"] = new List<object?>
            {
                new D { ["role"] = "user", ["content"] = new List<object?>
                {
                    new D { ["type"] = "tool_result", ["tool_use_id"] = "call",
                        ["content"] = "forecast", ["is_error"] = errorFlag }
                } }
            }
        };
        var expected = new D
        {
            ["model"] = "upstream",
            ["messages"] = new List<object?> { new D
                { ["role"] = "tool", ["tool_call_id"] = "call", ["content"] = "forecast" } }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(
            new D(payload) { ["model"] = "upstream" }, ProtocolConverter.Messages, null, null, null);
        AssertEquivalent(expected, ProtocolConverter.RenderCanonicalChatRequest(request, null, false));
        AssertEquivalent(expected, ProtocolConverter.ConvertRequest(
            payload, ProtocolConverter.Messages, ProtocolConverter.Chat, "upstream"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(12, 9)]
    public void ProjectionKeepsLegacyModelAndRoleValues(object? model, object? role)
    {
        var expected = new D
        {
            ["model"] = model,
            ["messages"] = new List<object?> { new D { ["role"] = role, ["content"] = "hello" } }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(expected, ProtocolConverter.Chat, null, null, null);
        AssertEquivalent(expected, ProtocolConverter.RenderCanonicalChatRequest(
            request, null, false));
    }

    /// <summary>
    /// 固定生产已接受的标量身份，不把数字、空名称或结果关联机械字符串化。
    /// </summary>
    [Theory]
    [InlineData(9, "lookup")]
    [InlineData("call_1", "")]
    [InlineData(9, 12)]
    public void MessagesHistoryKeepsExistingWireIdentity(object id, object name)
    {
        var payload = new D
        {
            ["model"] = "client",
            ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant",
                    ["content"] = new List<object?>
                    {
                        new D { ["type"] = "tool_use", ["id"] = id, ["name"] = name,
                            ["input"] = new D { ["ratio"] = 0.123456789012345678m } }
                    }
                },
                new D
                {
                    ["role"] = "user",
                    ["content"] = new List<object?>
                    {
                        new D { ["type"] = "tool_result", ["tool_use_id"] = id, ["content"] = "forecast" }
                    }
                }
            }
        };
        var expected = new D
        {
            ["model"] = "upstream",
            ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant", ["content"] = new List<object?>(),
                    ["tool_calls"] = new List<object?>
                    {
                        new D { ["id"] = id, ["type"] = "function",
                            ["function"] = new D { ["name"] = name, ["arguments"] = "{\"ratio\":0.123456789012345678}" } }
                    }
                },
                new D { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = "forecast" }
            }
        };
        var actual = ProtocolConverter.ConvertRequest(
            payload, ProtocolConverter.Messages, ProtocolConverter.Chat, "upstream");
        AssertEquivalent(expected, actual);

        var request = ProtocolConverter.ReadCanonicalRequest(
            new D(payload) { ["model"] = "upstream" }, ProtocolConverter.Messages, null, null, null);
        AssertEquivalent(expected, ProtocolConverter.RenderCanonicalChatRequest(
            request, null, false));
    }

    /// <summary>
    /// 固定参数数字精度和已存在的空字段，局部投影不能改变值类型。
    /// </summary>
    [Fact]
    public void ProjectionKeepsParameterPrecisionAndEmptyMessageFields()
    {
        var expected = new D
        {
            ["model"] = "upstream",
            ["temperature"] = 0.123456789012345678m,
            ["messages"] = new List<object?>
            {
                new D { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = new List<object?>() },
                new D { ["role"] = "user", ["content"] = "hello" }
            }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(expected, ProtocolConverter.Chat, null, null, null);
        AssertEquivalent(expected, ProtocolConverter.RenderCanonicalChatRequest(
            request, null, false));
    }

    private static void AssertEquivalent(D expected, D actual) =>
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
}
