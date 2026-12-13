using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalChatOutputTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(17, 17)]
    [InlineData("developer", "system")]
    public void ChatKeepsRawRoleExceptDeveloper(object? role, object? expected)
    {
        var request = new CanonicalRequest
        {
            Model = "m", Messages = [new() { Role = "assistant", WireRole = new(role), WireContent = new("hello") }]
        };
        Assert.Equal(expected, Message(request)["role"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThinkingFieldsKeepRawValuesAndFlag(bool preserveThinking)
    {
        var request = new CanonicalRequest
        {
            Model = "m", WireParameters = new D { ["_ocxp_preserve_thinking_history"] = preserveThinking },
            Messages = [new() { Role = "assistant", WireContent = new("answer"), WireReasoningContent = new(17),
                WireThinkingEncrypted = new("opaque") }]
        };
        var message = Message(request);
        Assert.Equal(preserveThinking, message.ContainsKey("reasoning_content"));
        Assert.Equal(preserveThinking, message.ContainsKey("anthropic_thinking_encrypted"));
        if (preserveThinking)
        {
            Assert.Equal(17, message["reasoning_content"]);
            Assert.Equal("opaque", message["anthropic_thinking_encrypted"]);
        }
    }

    [Fact]
    public void ChatKeepsOnlyPresentMessageFields()
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new()
                {
                    Role = "user", WireContent = new("ignored"),
                    ToolCalls = [new() { Id = "one", Name = "lookup", Arguments = ProtocolJson.ToElement("{}") }],
                    WireFields = new HashSet<string>(["role"], StringComparer.Ordinal)
                }
            ]
        };
        var message = Message(request);
        Assert.Single(message);
        Assert.Equal("user", message["role"]);
    }

    [Fact]
    public void TypedMcpIsRejectedEvenWhenWireFieldIsAbsent()
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new()
                {
                    Role = "assistant", WireFields = new HashSet<string>(["role", "content"], StringComparer.Ordinal),
                    ToolCalls = [new() { Id = "one", Name = "lookup", NativeType = "mcp", Arguments = ProtocolJson.ToElement("{}"),
                        WireFields = new HashSet<string>(["id", "function"], StringComparer.Ordinal) }]
                }
            ]
        };
        var error = Assert.Throws<BadRequestException>(() => Message(request));
        Assert.Equal("native MCP history cannot be represented by Chat Completions; use Responses or Messages protocol", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(17)]
    public void ChatKeepsOpaqueFunctionAndUnknownCallFields(object? function)
    {
        var vendor = new D { ["flag"] = true };
        var payload = new D
        {
            ["model"] = "m", ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant", ["content"] = "",
                    ["tool_calls"] = new List<object?> { new D { ["id"] = 7, ["function"] = function, ["vendor"] = vendor } }
                }
            }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Chat, null, null, null);
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(Message(request)["tool_calls"])));
        Assert.Equal(7, call["id"]);
        Assert.Equal(function, call["function"]);
        Assert.Same(vendor, call["vendor"]);
        Assert.False(call.ContainsKey("type"));
    }

    [Fact]
    public void AbsentCallAndFunctionFieldsKeepTheirShape()
    {
        var call = new CanonicalToolCall
        {
            Id = "typed", Name = "typed", WireId = new(17), WireName = new("lookup"), WireArguments = new("ignored"),
            WireFields = new HashSet<string>(["function"], StringComparer.Ordinal),
            WireFunctionFields = new HashSet<string>(["name"], StringComparer.Ordinal)
        };
        var request = new CanonicalRequest { Model = "m", Messages = [new() { Role = "assistant", ToolCalls = [call] }] };
        var output = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(Message(request)["tool_calls"])));
        Assert.Single(output);
        var function = Assert.IsType<D>(output["function"]);
        Assert.Single(function);
        Assert.Equal("lookup", function["name"]);
    }

    [Fact]
    public void InvalidCallPrecedesMcpRejection()
    {
        var request = new CanonicalRequest
        {
            Model = "m", Messages = [new() { Role = "assistant",
                ToolCalls = [new() { Id = "", Name = "", NativeType = "mcp", Arguments = default }] }]
        };
        var error = Assert.Throws<BadRequestException>(() => Message(request));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
    }

    private static D Message(CanonicalRequest request) => Assert.IsType<D>(Assert.Single(
        Assert.IsType<List<object?>>(ProtocolConverter.RenderCanonicalChatRequest(request, null, false)["messages"])));
}
