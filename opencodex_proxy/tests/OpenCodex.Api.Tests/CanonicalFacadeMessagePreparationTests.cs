using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalFacadeMessagePreparationTests
{
    [Fact]
    public void InvalidTargetPrecedesContentRead()
    {
        var document = JsonDocument.Parse("\"text\"");
        var rawType = document.RootElement;
        document.Dispose();
        var request = new CanonicalRequest
        {
            Model = "m", SourceProtocol = ProtocolKind.Chat,
            Messages = [new() { Role = "user", Content = [new() { Type = "text", WirePart = new(new D { ["type"] = rawType }) }] }]
        };
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ProtocolConversionFacade().ConvertRequest(request, (ProtocolKind)999, "upstream"));
    }

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void PublicMessageFieldsIgnoreWireCacheAndKeepInput(ProtocolKind target)
    {
        var request = new CanonicalRequest
        {
            Model = "client", SourceProtocol = ProtocolKind.Chat,
            Messages =
            [
                new()
                {
                    Role = "user", Name = "public", Content = [new() { Type = "text", Text = "edited" }],
                    WireRole = new("assistant"), WireName = new("cached"), WireContent = new("cached"),
                    WireFields = new HashSet<string>(["role"], StringComparer.Ordinal),
                    ExtensionData = new() { ["vendor_flag"] = ProtocolJson.ToElement(17) }
                }
            ]
        };
        var before = JsonSerializer.Serialize(request);
        var facade = new ProtocolConversionFacade();
        var output = facade.ConvertRequest(request, target, "upstream");
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(
            output[target == ProtocolKind.Responses ? "input" : "messages"])));
        Assert.Equal("user", message["role"]);
        var part = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["content"])));
        Assert.Equal("edited", part["text"]);
        if (target == ProtocolKind.Chat)
        {
            Assert.Equal("public", message["name"]);
            Assert.Equal(17, message["vendor_flag"]);
        }
        Assert.Equal(before, JsonSerializer.Serialize(request));
    }

    [Fact]
    public void AllMessageCallValidationPrecedesWireContentRead()
    {
        var document = JsonDocument.Parse("\"text\"");
        var rawType = document.RootElement;
        document.Dispose();
        var request = new CanonicalRequest
        {
            Model = "m", SourceProtocol = ProtocolKind.Chat,
            Messages =
            [
                new() { Role = "user", Content = [new() { Type = "text", WirePart = new(new D { ["type"] = rawType }) }] },
                new() { Role = "assistant", ToolCalls = [new() { Id = "", Name = "", Arguments = default }] }
            ]
        };
        var error = Assert.Throws<BadRequestException>(() => new ProtocolConversionFacade()
            .ConvertRequest(request, ProtocolKind.Responses, "upstream"));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
    }
}
