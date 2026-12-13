using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalFacadeRequestReaderTests
{
    private static readonly ProtocolConversionFacade Facade = new();

    public static IEnumerable<object[]> Pairs()
    {
        foreach (var source in Enum.GetValues<ProtocolKind>())
        foreach (var target in Enum.GetValues<ProtocolKind>()) yield return [source, target];
    }

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void ReadKeepsPublicIdentityAndDetachedSnapshot(ProtocolKind source)
    {
        var payload = Payload(source);
        var original = JsonSerializer.Serialize(payload);
        var legacy = Facade.ToCanonicalRequest(payload, source);
        var request = ProtocolConverter.ReadFacadeCanonicalRequest(payload, source.ToWireValue(), null);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(legacy), JsonSerializer.SerializeToNode(request)),
            $"Expected: {JsonSerializer.Serialize(legacy)}\nActual: {JsonSerializer.Serialize(request)}");
        Assert.Equal(source, request.SourceProtocol);
        Assert.Equal("m", request.Model);
        Assert.Equal("old-text", Assert.Single(request.Messages[0].Content).Text);
        Assert.Equal("lookup", Assert.Single(request.Tools).Name);
        var call = Assert.Single(request.Messages.SelectMany(message => message.ToolCalls ?? []));
        Assert.Equal("call", call.Id);
        Assert.Equal("lookup", call.Name);
        Assert.Equal(source == ProtocolKind.Responses ? "function" : null, call.NativeType);
        using var arguments = JsonDocument.Parse(call.Arguments.GetString()!);
        Assert.Equal("old-call", arguments.RootElement.GetProperty("city").GetString());
        Assert.Equal(17, request.Parameters!["metadata"].GetProperty("tenant").GetInt32());
        Assert.DoesNotContain("Wire", JsonSerializer.Serialize(request), StringComparison.Ordinal);
        Assert.Equal(original, JsonSerializer.Serialize(payload));

        var historyKey = source == ProtocolKind.Responses ? "input" : "messages";
        Assert.IsType<List<object?>>(payload[historyKey]).Clear();
        Assert.Equal("old-text", Assert.Single(request.Messages[0].Content).Text);
        Assert.Equal("call", Assert.Single(request.Messages.SelectMany(message => message.ToolCalls ?? [])).Id);
    }

    /// <summary>
    /// 不经过序列化快照，直接编辑公开字段仍优先于内部原始值及陈旧扩展。
    /// </summary>
    [Theory]
    [MemberData(nameof(Pairs))]
    public void DirectEditsUsePublicFieldsAcrossTargets(ProtocolKind source, ProtocolKind target)
    {
        var payload = Payload(source);
        var original = JsonSerializer.Serialize(payload);
        var request = Facade.ToCanonicalRequest(payload, source);
        request.Messages[0].Content[0] = new() { Type = "text", Text = "fresh-text" };
        var owner = request.Messages.Single(message => message.ToolCalls?.Count > 0);
        var call = Assert.Single(owner.ToolCalls!);
        owner.ToolCalls![0] = new()
        {
            Id = call.Id, Name = call.Name, NativeType = call.NativeType,
            Arguments = ProtocolJson.ToElement(new D { ["city"] = "fresh-call" }),
            ExtensionData = new() { ["function"] = ProtocolJson.ToElement(new D
                { ["name"] = "stale-name", ["arguments"] = "old-call" }) }
        };
        var legacy = Facade.ConvertRequestWithMetadata(request, target, "upstream");
        var typed = ProtocolConverter.ConvertFacadeCanonicalRequest(request, target, "upstream", null);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(legacy.Request), JsonSerializer.SerializeToNode(typed.Request)),
            $"Expected: {JsonSerializer.Serialize(legacy.Request)}\nActual: {JsonSerializer.Serialize(typed.Request)}");
        Assert.True(JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(legacy.ToolCallMappings), JsonSerializer.SerializeToNode(typed.ToolCallMappings)));
        var wire = typed.Request;
        var json = JsonSerializer.Serialize(wire);
        Assert.Equal("upstream", wire["model"]);
        Assert.Contains("fresh-text", json, StringComparison.Ordinal);
        Assert.Contains("fresh-call", json, StringComparison.Ordinal);
        Assert.DoesNotContain("old-text", json, StringComparison.Ordinal);
        Assert.DoesNotContain("old-call", json, StringComparison.Ordinal);
        Assert.DoesNotContain("stale-name", json, StringComparison.Ordinal);
        Assert.Equal(original, JsonSerializer.Serialize(payload));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(17)]
    public void CustomHistoryStillRequiresRawStringInput(object? input)
    {
        var payload = new D
        {
            ["model"] = "m",
            ["tools"] = new List<object?> { new D { ["type"] = "custom", ["name"] = "exec",
                ["format"] = new D { ["type"] = "text" } } },
            ["input"] = new List<object?> { new D
                { ["type"] = "custom_tool_call", ["call_id"] = "custom", ["name"] = "exec", ["input"] = input } }
        };
        var error = Assert.Throws<BadRequestException>(() => Facade.ToCanonicalRequest(payload, ProtocolKind.Responses));
        var direct = Assert.Throws<BadRequestException>(() =>
            ProtocolConverter.ReadFacadeCanonicalRequest(payload, ProtocolConverter.Responses, null));
        Assert.Equal("A custom tool call requires its raw string input.", error.Message);
        Assert.Equal(error.Message, direct.Message);
    }

    private static D Payload(ProtocolKind source)
    {
        var json = source switch
        {
            ProtocolKind.Chat => """
                {"model":"m","metadata":{"tenant":17},"tools":[{"type":"function","function":{"name":"lookup","parameters":{"type":"object","properties":{"city":{"type":"string"}}}}}],"messages":[{"role":"user","content":"old-text"},{"role":"assistant","content":null,"tool_calls":[{"id":"call","type":"function","function":{"name":"lookup","arguments":"{\"city\":\"old-call\"}"}}]},{"role":"tool","tool_call_id":"call","content":"actual-result"}]}
                """,
            ProtocolKind.Messages => """
                {"model":"m","max_tokens":100,"metadata":{"tenant":17},"tools":[{"name":"lookup","input_schema":{"type":"object","properties":{"city":{"type":"string"}}}}],"messages":[{"role":"user","content":[{"type":"text","text":"old-text"}]},{"role":"assistant","content":[{"type":"tool_use","id":"call","name":"lookup","input":{"city":"old-call"}}]},{"role":"user","content":[{"type":"tool_result","tool_use_id":"call","content":"actual-result"}]}]}
                """,
            _ => """
                {"model":"m","metadata":{"tenant":17},"tools":[{"type":"function","name":"lookup","parameters":{"type":"object","properties":{"city":{"type":"string"}}}}],"input":[{"type":"message","role":"user","content":[{"type":"input_text","text":"old-text"}]},{"type":"function_call","call_id":"call","name":"lookup","arguments":"{\"city\":\"old-call\"}"},{"type":"function_call_output","call_id":"call","output":"actual-result"}]}
                """
        };
        return Assert.IsType<D>(ProtocolJson.FromJsonElement(JsonSerializer.Deserialize<JsonElement>(json)));
    }
}
