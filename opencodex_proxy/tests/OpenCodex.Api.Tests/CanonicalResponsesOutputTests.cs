using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalResponsesOutputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidCallPrecedesExpiredWireContent(bool sameMessage)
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
        var legacy = Assert.Throws<BadRequestException>(() =>
            messages.Select(ProtocolConverter.ProjectCanonicalRequestMessage).ToList());
        var request = new CanonicalRequest { Model = "m", Messages = messages };
        var direct = Assert.Throws<BadRequestException>(() => ProtocolConverter.RenderCanonicalResponsesRequest(request, false));
        Assert.Equal(legacy.Message, direct.Message);
    }

    [Fact]
    public void DuplicateMcpResultsPrecedeExpiredWireContent()
    {
        var document = JsonDocument.Parse("\"expired\"");
        var raw = document.RootElement;
        document.Dispose();
        var messages = new List<CanonicalMessage>
        {
            new() { Role = "user", WireContent = new(raw) }, McpResult("one"), McpResult("one")
        };
        Assert.Equal(3, messages.Select(ProtocolConverter.ProjectCanonicalRequestMessage).ToList().Count);
        var request = new CanonicalRequest { Model = "m", Messages = messages };
        Assert.Throws<ArgumentException>(() => ProtocolConverter.RenderCanonicalResponsesRequest(request, false));
    }

    [Theory]
    [InlineData("system")]
    [InlineData("user")]
    [InlineData("tool")]
    public void InvalidCallPrecedesDuplicateMcpResultsEvenForIgnoredMessage(string role)
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new() { Role = role, ToolCalls = [new() { Id = "", Name = "", Arguments = default }] },
                McpResult("one"), McpResult("one")
            ]
        };
        var error = Assert.Throws<BadRequestException>(() => ProtocolConverter.RenderCanonicalResponsesRequest(request, false));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
    }

    [Fact]
    public void DuplicateMcpResultsAreRejectedBeforeWriting()
    {
        var request = new CanonicalRequest { Model = "m", Messages = [McpResult("one"), McpResult("one")] };
        Assert.Throws<ArgumentException>(() => ProtocolConverter.RenderCanonicalResponsesRequest(request, false));
    }

    [Fact]
    public void AbsentMessageFieldsOverrideTypedValues()
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new()
                {
                    Role = "assistant", WireRole = new("assistant"), WireContent = new("ignored"),
                    Content = [new() { Type = "text", Text = "typed" }],
                    ReasoningContent = "hidden", ToolCalls = [ValidCall()],
                    WireFields = new HashSet<string>(["content"], StringComparer.Ordinal)
                }
            ]
        };
        var message = Assert.IsType<D>(Assert.Single(Input(request)));
        Assert.Equal("user", message["role"]);
        Assert.Equal("ignored", ContentText(message));
    }

    [Fact]
    public void AbsentContentDoesNotUseRawOrTypedContent()
    {
        var request = new CanonicalRequest
        {
            Model = "m",
            Messages =
            [
                new()
                {
                    Role = "assistant", WireContent = new("ignored"), Content = [new() { Type = "text", Text = "typed" }],
                    WireFields = new HashSet<string>(["role"], StringComparer.Ordinal)
                }
            ]
        };
        var message = Assert.IsType<D>(Assert.Single(Input(request)));
        Assert.Equal("assistant", message["role"]);
        Assert.Equal("", ContentText(message));
    }

    [Fact]
    public void AbsentInvocationFieldsKeepExistingDefaults()
    {
        var call = new CanonicalToolCall
        {
            Id = "typed", Name = "typed", WireId = new(17), WireName = new("lookup"), WireArguments = new("ignored"),
            WireFields = new HashSet<string>(["function"], StringComparer.Ordinal),
            WireFunctionFields = new HashSet<string>(["name"], StringComparer.Ordinal)
        };
        var request = new CanonicalRequest { Model = "m", Messages = [new() { Role = "assistant", ToolCalls = [call] }] };
        var invocation = Assert.IsType<D>(Input(request)[1]);

        Assert.Null(invocation["call_id"]);
        Assert.Equal("lookup", invocation["name"]);
        Assert.Equal("{}", invocation["arguments"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(17)]
    [InlineData(false)]
    public void OpaqueFunctionKeepsEmptyInvocationFields(object? function)
    {
        var payload = new D
        {
            ["model"] = "m", ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant", ["content"] = "",
                    ["tool_calls"] = new List<object?> { new D { ["id"] = "one", ["function"] = function } }
                }
            }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Chat, null, null, null);
        var invocation = Assert.IsType<D>(Input(request)[1]);

        Assert.Equal("one", invocation["call_id"]);
        Assert.Equal("", invocation["name"]);
        Assert.Equal("{}", invocation["arguments"]);
    }

    [Fact]
    public void GenericFunctionDictionaryKeepsRawNameAndArgumentPrecision()
    {
        var function = new SortedDictionary<string, object?>
        {
            ["name"] = 12, ["arguments"] = 0.123456789012345678m
        };
        var payload = new D
        {
            ["model"] = "m", ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant", ["content"] = "",
                    ["tool_calls"] = new List<object?> { new D { ["id"] = 17, ["function"] = function } }
                }
            }
        };
        var request = ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Chat, null, null, null);
        var invocation = Assert.IsType<D>(Input(request)[1]);

        Assert.Equal(17, invocation["call_id"]);
        Assert.Equal(12, invocation["name"]);
        Assert.Equal(0.123456789012345678m, invocation["arguments"]);
        Assert.Equal(2, function.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void McpServerTypedValuePrecedesExtensionFallback(bool typedServer)
    {
        var call = new CanonicalToolCall
        {
            Id = "one", Name = "lookup", NativeType = "mcp", ServerName = typedServer ? "typed" : null,
            Arguments = ProtocolJson.ToElement("{}"),
            ExtensionData = new() { ["server_name"] = ProtocolJson.ToElement(17) }
        };
        var request = new CanonicalRequest { Model = "m", Messages = [new() { Role = "assistant", ToolCalls = [call] }, McpResult("one")] };
        var invocation = Assert.IsType<D>(Input(request)[1]);

        Assert.Equal(typedServer ? "typed" : (object)17, invocation["server_label"]);
        Assert.Equal("result", invocation["output"]);
        Assert.Equal("completed", invocation["status"]);
    }

    private static CanonicalToolCall ValidCall() => new()
    {
        Id = "one", Name = "lookup", Arguments = JsonSerializer.SerializeToElement(new D())
    };

    private static CanonicalMessage McpResult(string id) => new()
    {
        Role = "tool", NativeType = "mcp", ToolCallId = id, Content = [new() { Type = "text", Text = "result" }]
    };

    private static List<object?> Input(CanonicalRequest request) =>
        Assert.IsType<List<object?>>(ProtocolConverter.RenderCanonicalResponsesRequest(request, false)["input"]);

    private static string? ContentText(D message) =>
        Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])))["text"] as string;
}
