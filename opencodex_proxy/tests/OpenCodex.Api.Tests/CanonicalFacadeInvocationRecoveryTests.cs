using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using System.Text.Json;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalFacadeInvocationRecoveryTests
{
    [Theory]
    [InlineData("17", typeof(InvalidCastException))]
    [InlineData("[17]", typeof(InvalidCastException))]
    [InlineData("[null]", typeof(NullReferenceException))]
    [InlineData("""[{"id":"one","function":{"name":"lookup","arguments":"{}"}},17]""", typeof(InvalidCastException))]
    public void InvalidChatCallShapeKeepsStrictPublicBoundary(string raw, Type errorType)
    {
        var payload = new D
        {
            ["messages"] = new List<object?> { new D { ["role"] = "assistant", ["content"] = "",
                ["tool_calls"] = ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(raw)) } },
            ["tools"] = new List<object?> { new D { ["type"] = "function", ["function"] = new D
                { ["name"] = "lookup", ["parameters"] = new D() } } }
        };
        Assert.Throws(errorType, () => new ProtocolConversionFacade().ToCanonicalRequest(payload, ProtocolKind.Chat));
    }

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    public void FunctionExtensionAndIdentityKeepPublicContract(ProtocolKind source)
    {
        var payload = source == ProtocolKind.Chat
            ? new D
            {
                ["messages"] = new List<object?> { new D
                {
                    ["role"] = "assistant", ["content"] = "",
                    ["tool_calls"] = new List<object?> { new D { ["id"] = "one",
                        ["function"] = new D { ["name"] = "lookup", ["arguments"] = "{\"x\":1}", ["vendor"] = 17 } } }
                } },
                ["tools"] = new List<object?> { new D { ["type"] = "function",
                    ["function"] = new D { ["name"] = "lookup", ["parameters"] = new D() } } }
            }
            : new D
            {
                ["messages"] = new List<object?> { new D { ["role"] = "assistant",
                    ["content"] = new List<object?> { new D { ["type"] = "tool_use", ["id"] = "one", ["name"] = "lookup",
                        ["input"] = new D { ["x"] = 1 } } } } },
                ["tools"] = new List<object?> { new D { ["name"] = "lookup", ["input_schema"] = new D() } }
            };
        payload["model"] = "m";
        var request = new ProtocolConversionFacade().ToCanonicalRequest(payload, source);
        var call = Assert.Single(Assert.Single(request.Messages, message => message.ToolCalls is { Count: > 0 }).ToolCalls!);
        Assert.Equal("one", call.Id);
        Assert.Equal("lookup", call.Name);
        Assert.Null(call.Namespace);
        Assert.Equal("{\"x\":1}", call.Arguments.GetString());
        if (source == ProtocolKind.Chat) Assert.Equal(17, call.FunctionExtensionData!["vendor"].GetInt32());
    }

    [Fact]
    public void ResponsesCustomKeepsNamespaceAndRawText()
    {
        const string raw = " \nrun(); {\"input\":\"literal\"}\n ";
        var request = new ProtocolConversionFacade().ToCanonicalRequest(ResponsesPayload("custom_tool_call", raw), ProtocolKind.Responses);
        var call = Assert.Single(Assert.Single(request.Messages, message => message.ToolCalls is { Count: > 0 }).ToolCalls!);
        Assert.Equal("one", call.Id);
        Assert.Equal("exec", call.Name);
        Assert.Equal("alpha", call.Namespace);
        Assert.Equal("custom", call.NativeType);
        Assert.Equal(raw, call.Arguments.GetString());
    }

    [Fact]
    public void ResponsesObjectArgumentsKeepSerializedPrecision()
    {
        var payload = ResponsesPayload("function_call", new D { ["ratio"] = 0.123456789012345678m });
        var request = new ProtocolConversionFacade().ToCanonicalRequest(payload, ProtocolKind.Responses);
        var call = Assert.Single(Assert.Single(request.Messages, message => message.ToolCalls is { Count: > 0 }).ToolCalls!);
        Assert.Equal("exec", call.Name);
        Assert.Equal("alpha", call.Namespace);
        Assert.Equal("function", call.NativeType);
        Assert.Equal("{\"ratio\":0.123456789012345678}", call.Arguments.GetString());
    }

    [Fact]
    public void CustomNonStringInputKeepsExistingError()
    {
        var error = Assert.Throws<BadRequestException>(() => new ProtocolConversionFacade()
            .ToCanonicalRequest(ResponsesPayload("custom_tool_call", new D { ["input"] = "not_raw" }), ProtocolKind.Responses));
        Assert.Equal("A custom tool call requires its raw string input.", error.Message);
    }

    [Fact]
    public void DuplicateInputInvocationsAreRejected()
    {
        var payload = ResponsesPayload("function_call", "{}");
        var input = (List<object?>)payload["input"]!;
        input.Add(new D { ["type"] = "function_call", ["call_id"] = "one", ["name"] = "exec", ["arguments"] = "{}" });
        Assert.Throws<ArgumentException>(() => new ProtocolConversionFacade().ToCanonicalRequest(payload, ProtocolKind.Responses));
    }

    private static D ResponsesPayload(string type, object arguments) => new()
    {
        ["model"] = "m",
        ["input"] = new List<object?> { new D { ["type"] = type, ["call_id"] = "one", ["name"] = "exec", ["namespace"] = "alpha",
            [type == "custom_tool_call" ? "input" : "arguments"] = arguments } },
        ["tools"] = new List<object?> { new D { ["type"] = "namespace", ["name"] = "alpha", ["tools"] = new List<object?>
            { new D { ["type"] = type == "custom_tool_call" ? "custom" : "function", ["name"] = "exec",
                ["parameters"] = new D(), ["format"] = new D { ["type"] = "text" } } } } }
    };
}
