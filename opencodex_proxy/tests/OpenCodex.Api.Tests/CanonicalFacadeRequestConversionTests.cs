using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalFacadeRequestConversionTests
{
    private static readonly ProtocolConversionFacade Facade = new();

    public static IEnumerable<object?[]> ModelCases()
    {
        foreach (var source in new ProtocolKind?[] { null, ProtocolKind.Chat, ProtocolKind.Messages, ProtocolKind.Responses })
        foreach (var target in Enum.GetValues<ProtocolKind>()) yield return [source, target];
    }

    /// <summary>
    /// 固定旧门面对 null 上游模型的目标差异，不趁入口迁移统一默认值。
    /// </summary>
    [Theory]
    [MemberData(nameof(ModelCases))]
    public void NullUpstreamModelKeepsExistingTargetBehavior(ProtocolKind? source, ProtocolKind target)
    {
        var request = new CanonicalRequest { SourceProtocol = source, Model = "m" };
        var wire = Facade.ConvertRequest(request, target, null!);
        AssertEquivalent(wire, ProtocolConverter.ConvertFacadeCanonicalRequest(request, target, null!, null).Request);
        if (target == ProtocolKind.Chat) Assert.Equal("", wire["model"]);
        else Assert.Null(wire["model"]);
    }

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void NullRoleKeepsPublicDefault(ProtocolKind target)
    {
        var request = new CanonicalRequest
        {
            SourceProtocol = ProtocolKind.Chat, Model = "m",
            Messages = [new() { Role = null!, Content = [new() { Type = "text", Text = "hello" }] }]
        };
        var wire = Facade.ConvertRequest(request, target, "upstream");
        AssertEquivalent(wire, ProtocolConverter.ConvertFacadeCanonicalRequest(request, target, "upstream", null).Request);
        var key = target == ProtocolKind.Responses ? "input" : "messages";
        var message = Assert.IsType<Dictionary<string, object?>>(Assert.Single(Assert.IsType<List<object?>>(wire[key])));
        Assert.Equal("user", message["role"]);
    }

    [Fact]
    public void ResponsesToChatFacadeKeepsDeveloperFollowUpAfterExistingHistoryByDefault()
    {
        var request = ResponsesRequestWithDeveloperFollowUp();

        var wire = Facade.ConvertRequest(request, ProtocolKind.Chat, "upstream");

        var messages = Assert.IsType<List<object?>>(wire["messages"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        Assert.Equal(3, messages.Count);
        Assert.Equal(("system", "base system"), (messages[0]["role"], messages[0]["content"]));
        Assert.Equal(("user", "existing conversation"), (messages[1]["role"], messages[1]["content"]));
        Assert.Equal(("developer", "follow-up direction"), (messages[2]["role"], messages[2]["content"]));
    }

    [Fact]
    public void ResponsesToChatFacadeMapsDeveloperToSystemWhenConfigured()
    {
        var request = ResponsesRequestWithDeveloperFollowUp();

        var wire = Facade.ConvertRequest(request, ProtocolKind.Chat, "upstream",
            new Dictionary<string, object?> { ["map_developer_to_system"] = true });

        var messages = Assert.IsType<List<object?>>(wire["messages"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        Assert.Equal(2, messages.Count);
        Assert.Equal(("system", "base system\n\nfollow-up direction"), (messages[0]["role"], messages[0]["content"]));
        Assert.Equal(("user", "existing conversation"), (messages[1]["role"], messages[1]["content"]));
    }

    [Fact]
    public void SameChatFacadeMapsDeveloperWhenConfiguredWithoutLeakingCompatField()
    {
        var request = new CanonicalRequest
        {
            SourceProtocol = ProtocolKind.Chat,
            Model = "local",
            Messages = [new() { Role = "developer", Content = [new() { Type = "text", Text = "guidance" }] }]
        };

        var wire = Facade.ConvertRequest(request, ProtocolKind.Chat, "upstream",
            new Dictionary<string, object?> { ["map_developer_to_system"] = true });

        var message = Assert.IsType<Dictionary<string, object?>>(
            Assert.Single(Assert.IsType<List<object?>>(wire["messages"])));
        Assert.Equal("system", message["role"]);
        Assert.False(wire.ContainsKey("_ocxp_map_developer_to_system"));
    }

    private static CanonicalRequest ResponsesRequestWithDeveloperFollowUp() => new()
    {
        SourceProtocol = ProtocolKind.Responses,
        Model = "local",
        Messages =
        [
            new() { Role = "system", Content = [new() { Type = "text", Text = "base system" }] },
            new() { Role = "user", Content = [new() { Type = "text", Text = "existing conversation" }] },
            new() { Role = "developer", Content = [new() { Type = "text", Text = "follow-up direction" }] }
        ]
    };

    [Fact]
    public void InvalidInvocationIsRejectedBeforeInvalidSourceProtocol()
    {
        var error = Assert.Throws<BadRequestException>(() =>
            Facade.ConvertRequest(InvalidInvocation((ProtocolKind)99), ProtocolKind.Chat, "upstream"));
        var typed = Assert.Throws<BadRequestException>(() =>
            ProtocolConverter.ConvertFacadeCanonicalRequest(InvalidInvocation((ProtocolKind)99), ProtocolKind.Chat, "upstream", null));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
        Assert.Equal(error.Message, typed.Message);
    }

    [Fact]
    public void InvalidInvocationIsRejectedBeforeInvalidTargetProtocol()
    {
        var error = Assert.Throws<BadRequestException>(() =>
            Facade.ConvertRequest(InvalidInvocation(ProtocolKind.Chat), (ProtocolKind)99, "upstream"));
        var typed = Assert.Throws<BadRequestException>(() =>
            ProtocolConverter.ConvertFacadeCanonicalRequest(InvalidInvocation(ProtocolKind.Chat), (ProtocolKind)99, "upstream", null));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
        Assert.Equal(error.Message, typed.Message);
    }

    private static CanonicalRequest InvalidInvocation(ProtocolKind source) => new()
    {
        SourceProtocol = source, Model = "m",
        Messages = [new()
        {
            Role = "assistant",
            ToolCalls = [new() { Id = "", Name = "lookup", Arguments = ProtocolJson.ToElement(new Dictionary<string, object?>()) }]
        }]
    };

    private static void AssertEquivalent(Dictionary<string, object?> expected, Dictionary<string, object?> actual) =>
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
}
