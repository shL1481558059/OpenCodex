using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalMessagesOutputTests
{
    [Fact]
    public void NonMcpResultDoesNotReadIsErrorWireValue()
    {
        var document = JsonDocument.Parse("true");
        var rawError = document.RootElement;
        document.Dispose();
        var resultMessage = new CanonicalMessage
        {
            Role = "tool", ToolCallId = "one", WireIsError = new(rawError),
            Content = [new() { Type = "text", Text = "result" }]
        };
        Assert.Equal("tool", ProtocolConverter.ProjectCanonicalRequestMessage(resultMessage)["role"]);
        var request = new CanonicalRequest { Model = "m", Messages = [resultMessage] };
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(Messages(request, false)["messages"])));
        var result = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));

        Assert.Equal("tool_result", result["type"]);
        Assert.Null(result["is_error"]);
        Assert.Equal("result", result["content"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MessagesKeepsFlatInvocationFallbackWithoutChangingResponses(bool nestedFunction)
    {
        var payload = new D
        {
            ["model"] = "m", ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant", ["content"] = "",
                    ["tool_calls"] = new List<object?>
                    {
                        new D
                        {
                            ["id"] = "one", ["name"] = "flat", ["arguments"] = "{\"flat\":true}",
                            ["function"] = nestedFunction ? new D { ["name"] = "nested", ["arguments"] = "{\"nested\":true}" } : null
                        }
                    }
                }
            }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Chat, null, null, null);
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(Messages(request, false)["messages"])));
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));
        Assert.Equal(nestedFunction ? "nested" : "flat", call["name"]);
        Assert.True(Assert.IsType<D>(call["input"])[nestedFunction ? "nested" : "flat"] is true);

        var responses = ProtocolConverter.RenderCanonicalResponsesRequest(request, false);
        var invocation = Assert.IsType<D>(Assert.IsType<List<object?>>(responses["input"])[1]);
        Assert.Equal(nestedFunction ? "nested" : "", invocation["name"]);
        Assert.Equal(nestedFunction ? "{\"nested\":true}" : "{}", invocation["arguments"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MessagesKeepsPerMessageValidationOrder(bool sameMessage)
    {
        var document = JsonDocument.Parse("\"expired\"");
        var raw = document.RootElement;
        document.Dispose();
        var message = new CanonicalMessage
        {
            Role = "user", WireContent = new(raw),
            ToolCalls = sameMessage ? [new() { Id = "", Name = "", Arguments = default }] : null
        };
        var messages = new List<CanonicalMessage> { message };
        if (!sameMessage)
            messages.Add(new() { Role = "assistant", ToolCalls = [new() { Id = "", Name = "", Arguments = default }] });
        var request = new CanonicalRequest { Model = "m", Messages = messages };

        if (sameMessage) Assert.Throws<BadRequestException>(() => Messages(request, false));
        else Assert.Throws<ObjectDisposedException>(() => Messages(request, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbsentMessageFieldsDoNotInjectCallsOrThinking(bool preserveThinking)
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new()
                {
                    Role = "assistant", ReasoningContent = "hidden", WireContent = new("hello"),
                    ToolCalls = [new() { Id = "one", Name = "lookup", Arguments = ProtocolJson.ToElement("{}") }],
                    WireFields = new HashSet<string>(["content"], StringComparer.Ordinal)
                }
            ]
        };
        var output = Messages(request, preserveThinking);
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(output["messages"])));
        var part = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));
        Assert.Equal("user", message["role"]);
        Assert.Equal("text", part["type"]);
        Assert.Equal("hello", part["text"]);
        Assert.False(output.ContainsKey("thinking"));
    }

    [Fact]
    public void AbsentResultFieldsDoNotUseTypedMcpOrId()
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new()
                {
                    Role = "tool", ToolCallId = "typed", WireToolCallId = new(17), NativeType = "mcp", IsError = true,
                    WireContent = new("result"), WireFields = new HashSet<string>(["role", "content"], StringComparer.Ordinal)
                }
            ]
        };
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(Messages(request, false)["messages"])));
        var result = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));
        Assert.Equal("tool_result", result["type"]);
        Assert.Null(result["tool_use_id"]);
        Assert.Null(result["is_error"]);
        Assert.Equal("result", result["content"]);
    }

    private static D Messages(CanonicalRequest request, bool preserveThinking)
    {
        var parameters = new D { ["_ocxp_preserve_thinking_history"] = preserveThinking };
        var withParameters = new CanonicalRequest
        {
            Model = request.Model, Messages = request.Messages, WireParameters = parameters
        };
        return ProtocolConverter.RenderCanonicalMessagesRequest(withParameters, null, false);
    }
}
