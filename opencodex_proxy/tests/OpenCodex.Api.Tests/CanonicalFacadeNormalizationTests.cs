using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalFacadeNormalizationTests
{
    private static readonly ProtocolConversionFacade Facade = new();

    public static IEnumerable<object[]> Cases()
    {
        foreach (var scenario in new[] { "tools", "orphans", "reasoning", "custom", "mcp", "media", "plan", "parameters" })
        foreach (var target in new[] { ProtocolKind.Chat, ProtocolKind.Messages }) yield return [scenario, target];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void DirectNormalizationKeepsExistingWireAndMapping(string scenario, ProtocolKind target)
    {
        var request = Request(scenario);
        var original = JsonSerializer.Serialize(request);
        var snapshot = CanonicalModelMapper.FromRequestFields(
            "upstream", request.Messages.Select(CanonicalModelMapper.WriteMessage).Cast<object?>().ToList(),
            CanonicalModelMapper.WriteTools(request.Tools), ProtocolJson.ToObject(request.ToolChoice),
            CanonicalModelMapper.WriteParameters(request.Parameters), request.SourceProtocol, preserveWireValues: true);
        if (scenario == "mcp" && target == ProtocolKind.Chat)
        {
            var legacy = Assert.Throws<BadRequestException>(() => Facade.ConvertRequest(request, target, "upstream"));
            var direct = Assert.Throws<BadRequestException>(() => Render());
            Assert.Equal(legacy.Message, direct.Message);
        }
        else
        {
            var legacy = Facade.ConvertRequestWithMetadata(request, target, "upstream");
            var direct = Render();
            Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(legacy.Request), JsonSerializer.SerializeToNode(direct.Request)),
                $"{scenario}->{target}\nExpected: {JsonSerializer.Serialize(legacy.Request)}\nActual: {JsonSerializer.Serialize(direct.Request)}");
            Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(legacy.ToolCallMappings),
                JsonSerializer.SerializeToNode(direct.ToolCallMappings)));
        }
        Assert.Equal(original, JsonSerializer.Serialize(request));

        RequestConversionResult Render()
        {
            var (normalized, plan) = ProtocolConverter.NormalizeFacadeCanonicalRequest(snapshot, target, null);
            Assert.Equal(request.SourceProtocol, normalized.SourceProtocol);
            var wire = target == ProtocolKind.Chat
                ? ProtocolConverter.RenderCanonicalChatRequest(normalized, plan, false)
                : ProtocolConverter.RenderCanonicalMessagesRequest(normalized, plan, true);
            return new RequestConversionResult(wire, plan.Mappings);
        }
    }

    private static CanonicalRequest Request(string scenario)
    {
        var messages = new List<CanonicalMessage>();
        var tools = new List<CanonicalToolDefinition>();
        var parameters = new D { ["metadata"] = new D { ["tenant"] = 17 } };
        JsonElement? choice = null;
        switch (scenario)
        {
            case "tools":
                messages.Add(Text("user", "hello"));
                messages.Add(new() { Role = "assistant", Content = [Part("answer")], ToolCalls = [Call("one"), Call("two")] });
                messages.Add(Result("one", "first"));
                messages.Add(Result("two", "second"));
                break;
            case "orphans":
                messages.Add(Result("orphan", "discard"));
                messages.Add(new() { Role = "assistant", ToolCalls = [Call("missing")] });
                messages.Add(Text("user", "next"));
                break;
            case "reasoning":
                messages.Add(new()
                {
                    Role = "assistant", ReasoningContent = " hidden ",
                    AnthropicThinkingEncrypted = ProtocolConverter.EncodeAnthropicThinkingBlocks(
                        [new D { ["type"] = "thinking", ["thinking"] = "hidden", ["signature"] = "sig" }])
                });
                messages.Add(new() { Role = "assistant", Content = [Part("answer")], ToolCalls = [Call("one")] });
                messages.Add(Result("one", "result"));
                parameters["_ocxp_preserve_thinking_history"] = true;
                parameters["_ocxp_thinking_budget_tokens"] = 17;
                break;
            case "custom":
                tools.Add(Custom("alpha"));
                tools.Add(Custom("beta"));
                messages.Add(new()
                {
                    Role = "assistant",
                    ToolCalls = [new() { Id = "custom", Name = "exec", Namespace = "alpha", NativeType = "custom",
                        Arguments = ProtocolJson.ToElement(" \ntext(); {\"input\":\"literal\"}\n ") }]
                });
                messages.Add(Result("custom", "result"));
                choice = ProtocolJson.ToElement(new D { ["type"] = "custom", ["name"] = "exec", ["namespace"] = "alpha" });
                break;
            case "mcp":
                messages.Add(new()
                {
                    Role = "assistant",
                    ToolCalls = [new() { Id = "mcp", Name = "lookup", NativeType = "mcp", ServerName = "weather",
                        Arguments = ProtocolJson.ToElement(new D { ["city"] = "Shanghai" }) }]
                });
                messages.Add(new()
                {
                    Role = "tool", NativeType = "mcp", ToolCallId = "mcp", IsError = true, Content = [Part("forecast")]
                });
                break;
            case "media":
                messages.Add(new()
                {
                    Role = "user",
                    Content =
                    [
                        Part("inspect"),
                        new() { Type = "image_url", ImageUrl = "https://example.test/image.png", Detail = "original" },
                        new() { Type = "file", ExtensionData = new() { ["file"] = ProtocolJson.ToElement(
                            new D { ["file_id"] = "file", ["filename"] = "notes.md" }) } },
                        new() { Type = "vendor_block", ExtensionData = new() { ["payload"] = ProtocolJson.ToElement(new D { ["flag"] = true }) } }
                    ]
                });
                break;
            case "plan":
                messages.Add(Text("developer", "<proposed_plan>review</proposed_plan>"));
                messages.Add(Text("system", "second"));
                messages.Add(Text("user", "hello"));
                break;
            case "parameters":
                messages.Add(Text("user", "hello"));
                parameters["max_tokens"] = 17;
                parameters["max_output_tokens"] = 19;
                parameters["reasoning_effort"] = "medium";
                parameters["response_format"] = new D { ["type"] = "json_object" };
                parameters["vendor_flag"] = true;
                break;
        }
        return new()
        {
            SourceProtocol = ProtocolKind.Messages, Model = "m", Messages = messages, Tools = tools, ToolChoice = choice,
            Parameters = parameters.ToDictionary(pair => pair.Key, pair => ProtocolJson.ToElement(pair.Value))
        };
    }

    private static CanonicalContentPart Part(string text) => new() { Type = "text", Text = text };
    private static CanonicalMessage Text(string role, string text) => new() { Role = role, Content = [Part(text)] };
    private static CanonicalMessage Result(string id, string text) => new() { Role = "tool", ToolCallId = id, Content = [Part(text)] };
    private static CanonicalToolCall Call(string id) => new()
        { Id = id, Name = "lookup", Arguments = ProtocolJson.ToElement(new D { ["id"] = id }) };
    private static CanonicalToolDefinition Custom(string ns) => new()
    {
        Name = "exec", Namespace = ns, Type = "custom",
        ExtensionData = new() { ["format"] = ProtocolJson.ToElement(new D { ["type"] = "text" }) }
    };
}
