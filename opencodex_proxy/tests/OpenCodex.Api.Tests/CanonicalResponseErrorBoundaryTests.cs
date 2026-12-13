using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalResponseErrorBoundaryTests
{
    [Theory]
    [InlineData("chat", false)]
    [InlineData("chat", true)]
    [InlineData("messages", false)]
    [InlineData("messages", true)]
    [InlineData("responses", false)]
    [InlineData("responses", true)]
    public void InvalidUpstreamKeepsExistingError(string client, bool owned)
    {
        var payload = new D { ["model"] = "client", ["vendor"] = 17 };
        var before = JsonSerializer.Serialize(payload);
        var error = Assert.Throws<BadRequestException>(() => Convert(payload, client, "invalid", owned));
        Assert.Equal("unsupported upstream protocol: invalid", error.Message);
        Assert.Equal(before, JsonSerializer.Serialize(payload));
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("messages")]
    [InlineData("responses")]
    public void InvalidClientKeepsExistingError(string upstream)
    {
        var error = Assert.Throws<BadRequestException>(() => Convert(new D(), "invalid", upstream, false));
        Assert.Equal("unsupported response protocol: invalid", error.Message);
    }

    [Fact]
    public void SameUnknownProtocolStillUsesExistingPassthrough()
    {
        var payload = new D { ["model"] = "client", ["vendor"] = new D { ["flag"] = 17 } };
        var result = Convert(payload, "invalid", "invalid", false);
        Assert.Equal("restored", result["model"]);
        Assert.Equal(17, Assert.IsType<D>(result["vendor"])["flag"]);
        Assert.Equal("client", payload["model"]);
    }

    [Fact]
    public void InvalidFacadeSourceKeepsProtocolParameterName()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ProtocolConversionFacade()
            .ToCanonicalResponse(new D(), (ProtocolKind)999));
        Assert.Equal("protocol", error.ParamName);
    }

    [Fact]
    public void InvalidFacadeTargetKeepsProtocolParameterName()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ProtocolConversionFacade()
            .ConvertResponse(new CanonicalResponse { Id = "one", FinishReason = "stop" }, (ProtocolKind)999));
        Assert.Equal("protocol", error.ParamName);
    }

    [Fact]
    public void ResponseProjectionValidationPrecedesInvalidFacadeTarget()
    {
        var document = JsonDocument.Parse("{}");
        var expired = document.RootElement;
        document.Dispose();
        var response = new CanonicalResponse { Id = "one", FinishReason = "stop", Annotations = [expired] };
        Assert.Throws<ObjectDisposedException>(() => new ProtocolConversionFacade().ConvertResponse(response, (ProtocolKind)999));
    }

    [Fact]
    public void InvalidRawSourceKeepsProtocolParameterName()
    {
        var response = new CanonicalResponse
        {
            Id = "one", FinishReason = "stop", SourceProtocol = (ProtocolKind)999, Raw = ProtocolJson.ToElement(new D())
        };
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ProtocolConversionFacade()
            .ConvertResponse(response, (ProtocolKind)999));
        Assert.Equal("protocol", error.ParamName);
    }

    private static D Convert(D payload, string client, string upstream, bool owned) => owned
        ? ProtocolConverter.ConvertOwnedResponse(payload, client, upstream, "restored")
        : ProtocolConverter.ConvertResponse(payload, client, upstream, "restored");
}
