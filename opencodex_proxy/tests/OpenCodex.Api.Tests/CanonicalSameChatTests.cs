using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalSameChatTests
{
    [Fact]
    public void SameChatPreservesFieldsOmittedByOrdinaryChatWriter()
    {
        var request = new CanonicalRequest
        {
            Model = "client", SourceProtocol = ProtocolKind.Chat,
            Messages = [new() { Role = "developer", Content = [new() { Type = "text", Text = "hello" }],
                ReasoningContent = "hidden", AnthropicThinkingEncrypted = "opaque", IsError = true,
                ExtensionData = new() { ["vendor"] = ProtocolJson.ToElement(new D { ["flag"] = true }) } }]
        };
        var before = JsonSerializer.Serialize(request);
        var result = new ProtocolConversionFacade().ConvertRequest(request, ProtocolKind.Chat, "upstream");
        var message = Message(result);
        Assert.Equal("developer", message["role"]);
        Assert.Equal("hidden", message["reasoning_content"]);
        Assert.Equal("opaque", message["anthropic_thinking_encrypted"]);
        Assert.Equal(true, message["is_error"]);
        Assert.True(Assert.IsType<D>(message["vendor"])["flag"] is true);
        Assert.Equal(before, JsonSerializer.Serialize(request));
    }

    [Fact]
    public void SameChatUsesWireNameForDeclaredNamespaceAlias()
    {
        var request = new CanonicalRequest
        {
            Model = "m", SourceProtocol = ProtocolKind.Chat,
            Tools =
            [
                new() { Name = "lookup", Namespace = "alpha", InputSchema = ProtocolJson.ToElement(new D()),
                    ExtensionData = new() { ["raw"] = ProtocolJson.ToElement(new D { ["type"] = "function", ["name"] = "lookup" }) } },
                new() { Name = "lookup", Namespace = "beta", InputSchema = ProtocolJson.ToElement(new D()),
                    ExtensionData = new() { ["raw"] = ProtocolJson.ToElement(new D { ["type"] = "function", ["name"] = "lookup" }) } }
            ],
            Messages = [new() { Role = "assistant", ToolCalls = [new() { Id = "one", Name = "alpha.lookup",
                Arguments = ProtocolJson.ToElement("{\"x\":1}"), FunctionExtensionData = new() { ["vendor"] = ProtocolJson.ToElement(17) } }] }]
        };
        var result = new ProtocolConversionFacade().ConvertRequest(request, ProtocolKind.Chat, "upstream");
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(Message(result)["tool_calls"])));
        var function = Assert.IsType<D>(call["function"]);
        Assert.Equal("alpha__lookup", function["name"]);
        Assert.Equal("{\"x\":1}", function["arguments"]);
        Assert.Equal(17, function["vendor"]);
    }

    [Fact]
    public void NamePlanErrorPrecedesStrictContentRead()
    {
        var document = JsonDocument.Parse("\"text\"");
        var raw = document.RootElement;
        document.Dispose();
        var request = new CanonicalRequest
        {
            Model = "m", SourceProtocol = ProtocolKind.Chat,
            Tools = [new() { Name = "lookup", Type = "function" }, new() { Name = "lookup", Type = "custom" }],
            Messages = [new() { Role = "user", Content = [new() { Type = "text", WirePart = new(new D { ["type"] = raw }) }] }]
        };
        var error = Assert.Throws<BadRequestException>(() => new ProtocolConversionFacade()
            .ConvertRequest(request, ProtocolKind.Chat, "upstream"));
        Assert.Contains("Duplicate tool identity", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StrictFunctionFieldsRemainRequired()
    {
        var request = new CanonicalRequest
        {
            Model = "m", SourceProtocol = ProtocolKind.Chat,
            Messages = [new() { Role = "assistant", ToolCalls = [new()
            {
                Id = "one", Name = "lookup", Arguments = ProtocolJson.ToElement("{}"),
                WireFunction = new(new D { ["name"] = "lookup" })
            }] }]
        };
        Assert.Throws<KeyNotFoundException>(() => new ProtocolConversionFacade()
            .ConvertRequest(request, ProtocolKind.Chat, "upstream"));
    }

    [Fact]
    public void SameChatMissingCallsUseExistingEmptyListShape()
    {
        var request = new CanonicalRequest { Model = "m", SourceProtocol = ProtocolKind.Chat,
            Messages = [new() { Role = "user", Content = [new() { Type = "text", Text = "hello" }] }] };
        var result = new ProtocolConversionFacade().ConvertRequest(request, ProtocolKind.Chat, "upstream");
        Assert.Empty(Assert.IsType<List<object?>>(Message(result)["tool_calls"]));
    }

    private static D Message(D result) => Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(result["messages"])));
}
