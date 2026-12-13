using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalInvalidTargetTests
{
    [Theory]
    [InlineData(ProtocolConverter.Chat, false)]
    [InlineData(ProtocolConverter.Chat, true)]
    [InlineData(ProtocolConverter.Messages, false)]
    [InlineData(ProtocolConverter.Messages, true)]
    [InlineData(ProtocolConverter.Responses, false)]
    [InlineData(ProtocolConverter.Responses, true)]
    public void InvalidTargetKeepsErrorAndInput(string source, bool owned)
    {
        var payload = new D { ["model"] = "client" };
        if (source == ProtocolConverter.Responses) payload["input"] = "hello";
        else payload["messages"] = new List<object?> { new D { ["role"] = "user", ["content"] = "hello" } };
        var before = JsonSerializer.Serialize(payload);
        var error = Assert.Throws<BadRequestException>(() => Convert(payload, source, owned));

        Assert.Equal("unsupported target protocol: invalid", error.Message);
        Assert.Equal(before, JsonSerializer.Serialize(payload));
    }

    [Fact]
    public void InvalidResponsesInputPrecedesInvalidTarget()
    {
        var payload = new D { ["input"] = 17 };
        var error = Assert.Throws<BadRequestException>(() => Convert(payload, ProtocolConverter.Responses, false));
        Assert.Equal("responses input must be a string or list", error.Message);
    }

    [Fact]
    public void InvalidMcpDefinitionPrecedesInvalidTarget()
    {
        var payload = new D
        {
            ["input"] = "hello", ["tools"] = new List<object?> { new D { ["type"] = "mcp" } }
        };
        var error = Assert.Throws<BadRequestException>(() => Convert(payload, ProtocolConverter.Responses, false));
        Assert.Equal("Responses native MCP tool requires server_label", error.Message);
    }

    [Fact]
    public void InvalidSourcePrecedesInvalidTarget()
    {
        var error = Assert.Throws<BadRequestException>(() => Convert(new D(), "unknown", false));
        Assert.Equal("unsupported source protocol: unknown", error.Message);
    }

    [Fact]
    public void PermissiveHistoryDoesNotIntroduceCallValidation()
    {
        var payload = new D
        {
            ["messages"] = new List<object?>
            {
                new D
                {
                    ["role"] = "assistant",
                    ["tool_calls"] = new List<object?> { new D { ["id"] = "one", ["function"] = new D() } }
                }
            }
        };
        var error = Assert.Throws<BadRequestException>(() => Convert(payload, ProtocolConverter.Chat, false));
        Assert.Equal("unsupported target protocol: invalid", error.Message);
    }

    private static RequestConversionResult Convert(D payload, string source, bool owned) => owned
        ? ProtocolConverter.ConvertOwnedRequestWithMetadata(payload, source, "invalid", "upstream")
        : ProtocolConverter.ConvertRequestWithMetadata(payload, source, "invalid", "upstream");
}
