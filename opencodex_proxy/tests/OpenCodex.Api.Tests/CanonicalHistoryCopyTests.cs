using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalHistoryCopyTests
{
    [Fact]
    public void InstructionCopyIsolatesWireContentAndUnknownMetadata()
    {
        var content = new List<object?> { new D { ["type"] = "vendor", ["payload"] = new D { ["value"] = 17 } } };
        var vendor = new D { ["items"] = new List<object?> { new D { ["value"] = 19 } } };
        var source = new CanonicalMessage
        {
            Role = "user", WireContent = new(content),
            WireExtensionData = new D { ["vendor"] = vendor },
            WireFields = new HashSet<string>(["role", "content", "vendor"], StringComparer.Ordinal)
        };
        var copied = Copy(source);
        var copiedContent = Assert.IsType<List<object?>>(copied.WireContent!.Value.Value);
        Assert.NotSame(content, copiedContent);
        var copiedPayload = Assert.IsType<D>(Assert.IsType<D>(Assert.Single(copiedContent))["payload"]);
        copiedPayload["value"] = 23;
        Assert.Equal(17, Assert.IsType<D>(Assert.IsType<D>(Assert.Single(content))["payload"])["value"]);
        var copiedVendor = Assert.IsType<D>(copied.WireExtensionData!["vendor"]);
        Assert.NotSame(vendor, copiedVendor);
        Assert.NotSame(vendor["items"], copiedVendor["items"]);
    }

    [Fact]
    public void CopyKeepsAbsentFieldsAndRawNullRole()
    {
        var source = new CanonicalMessage
        {
            Role = "assistant", WireRole = new(null), WireContent = new("hello"),
            Name = "ignored", ToolCallId = "ignored", ReasoningContent = "ignored",
            WireFields = new HashSet<string>(["content"], StringComparer.Ordinal)
        };
        var copied = Copy(source);
        var projected = ProtocolConverter.ProjectCanonicalRequestMessage(copied);

        Assert.Equal("user", copied.Role);
        Assert.Single(projected);
        Assert.Equal("hello", projected["content"]);
        Assert.Null(copied.Name);
        Assert.Null(copied.ToolCallId);
        Assert.Null(copied.ReasoningContent);
        Assert.False(copied.WireFields!.Contains("role"));
    }

    [Fact]
    public void IgnoredToolCallsStillValidateBeforeCopy()
    {
        var source = new CanonicalMessage
        {
            Role = "user", WireFields = new HashSet<string>(["role", "content"], StringComparer.Ordinal),
            ToolCalls = [new() { Id = "", Name = "", Arguments = default }]
        };
        var error = Assert.Throws<BadRequestException>(() => Copy(source));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
    }

    [Fact]
    public void CopyKeepsRawCallIdentityAndParameterPrecision()
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var request = CanonicalModelMapper.FromRequestFields("m", new List<object?> { new D
        {
            ["role"] = "assistant", ["content"] = "",
            ["tool_calls"] = new List<object?> { new D { ["id"] = 17,
                ["function"] = new D { ["name"] = 19, ["arguments"] = arguments, ["vendor"] = new D { ["flag"] = true } } } }
        } }, new List<object?>(), null, new D(), ProtocolKind.Chat, preserveWireValues: true);
        var copied = Copy(Assert.Single(request.Messages));
        var call = Assert.Single(copied.ToolCalls!);
        var copiedArguments = Assert.IsType<D>(call.WireArguments!.Value.Value);

        Assert.Equal(17, call.WireId!.Value.Value);
        Assert.Equal(19, call.WireName!.Value.Value);
        Assert.NotSame(arguments, copiedArguments);
        Assert.Equal(0.123456789012345678m, copiedArguments["ratio"]);
        copiedArguments["ratio"] = 23;
        Assert.Equal(0.123456789012345678m, arguments["ratio"]);
        Assert.True(Assert.IsType<D>(call.WireFunctionExtensionData!["vendor"])["flag"] is true);
    }

    private static CanonicalMessage Copy(CanonicalMessage source)
    {
        var messages = new List<CanonicalMessage>
        {
            new() { Role = "system", Content = [new() { Type = "text", Text = "base" }] }, source
        };
        var result = ProtocolConverter.AppendCanonicalSystemInstruction(messages, "append");
        Assert.NotSame(messages, result);
        Assert.NotSame(source, result[1]);
        return result[1];
    }
}
