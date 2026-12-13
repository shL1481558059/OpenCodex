using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

[Collection("Protocol performance")]
public sealed class CanonicalLegacyArgumentAllocationTests
{
    /// <summary>
    /// 请求归一化之后只投影结构，不再复制大参数、扩展或 schema 的 JSON DOM。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat, "arguments")]
    [InlineData(ProtocolKind.Chat, "parameters")]
    [InlineData(ProtocolKind.Chat, "schema")]
    [InlineData(ProtocolKind.Responses, "arguments")]
    [InlineData(ProtocolKind.Responses, "parameters")]
    [InlineData(ProtocolKind.Responses, "schema")]
    [InlineData(ProtocolKind.Messages, "arguments")]
    [InlineData(ProtocolKind.Messages, "parameters")]
    [InlineData(ProtocolKind.Messages, "schema")]
    public void RequestProjectionAvoidsRedundantJsonDomCopies(ProtocolKind target, string location)
    {
        var text = new string('x', 500_000);
        var messages = new List<CanonicalMessage>();
        var parameters = new D();
        var tools = new List<CanonicalToolDefinition>();
        if (location == "arguments")
        {
            messages.Add(new CanonicalMessage
            {
                Role = "assistant", WireContent = new(""),
                WireFields = new HashSet<string>(["role", "content", "tool_calls"], StringComparer.Ordinal),
                ToolCalls = [new CanonicalToolCall
                {
                    Id = "call", Name = "lookup", WireId = new("call"), WireName = new("lookup"),
                    WireType = new("function"), WireArguments = new(target == ProtocolKind.Messages ? "{\"text\":\"" + text + "\"}" : text),
                    WireFields = new HashSet<string>(["id", "type", "function"], StringComparer.Ordinal),
                    WireFunctionFields = new HashSet<string>(["name", "arguments"], StringComparer.Ordinal)
                }]
            });
        }
        else if (location == "parameters")
        {
            parameters["metadata"] = new D { ["text"] = text };
        }
        else
        {
            tools.Add(CanonicalModelMapper.CreateRequestToolDefinition("lookup", "function",
                new D { ["type"] = "object", ["description"] = text }, new D(), preserveWireValues: true));
        }
        var request = new CanonicalRequest { Model = "m", WireModel = new("m"),
            SourceProtocol = ProtocolKind.Messages, Messages = messages, Tools = tools, WireParameters = parameters };
        for (var index = 0; index < 2; index++) _ = Project();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var wire = Project();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var budget = 64 * 1024L + (target == ProtocolKind.Messages && location == "arguments" ? text.Length * 2L : 0);
        Assert.True(allocated <= budget,
            $"{target} request {location} projection allocated {allocated:N0} bytes; budget is {budget:N0} bytes.");
        object? projected;
        if (location == "arguments" && target == ProtocolKind.Messages)
        {
            var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["messages"])));
            var call = Assert.IsType<List<object?>>(message["content"]).OfType<D>()
                .Single(item => item.GetValueOrDefault("type") is "tool_use");
            projected = Assert.IsType<D>(call["input"])["text"];
        }
        else if (location == "arguments" && target == ProtocolKind.Responses)
        {
            var call = Assert.IsType<List<object?>>(wire["input"]).OfType<D>()
                .Single(item => item.GetValueOrDefault("type") is "function_call");
            projected = call["arguments"];
        }
        else if (location == "arguments")
        {
            var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["messages"])));
            var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"])));
            projected = Assert.IsType<D>(call["function"])["arguments"];
        }
        else if (location == "parameters")
        {
            projected = Assert.IsType<D>(wire["metadata"])["text"];
        }
        else
        {
            var tool = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["tools"])));
            var declaration = target == ProtocolKind.Chat ? Assert.IsType<D>(tool["function"]) : tool;
            var schemaKey = target == ProtocolKind.Messages ? "input_schema" : "parameters";
            projected = Assert.IsType<D>(declaration[schemaKey])["description"];
        }
        if (target == ProtocolKind.Messages && location == "arguments") Assert.Equal(text, projected);
        else Assert.Same(text, projected);
        GC.KeepAlive(wire);

        D Project()
        {
            return target switch
            {
                ProtocolKind.Chat => ProtocolConverter.RenderCanonicalChatRequest(request, null, preserveExtensions: false),
                ProtocolKind.Responses => ProtocolConverter.RenderCanonicalResponsesRequest(request, preserveExtensions: false),
                _ => ProtocolConverter.RenderCanonicalMessagesRequest(request, null, preserveExtensions: false)
            };
        }
    }

    /// <summary>
    /// 文本参数保留原引用；Messages 只承担一次必要解析，不为投影复制整段 JSON 字符串。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void LongArgumentsAvoidRedundantJsonDomCopies(ProtocolKind target)
    {
        const int length = 500_000;
        var arguments = "{\"text\":\"" + new string('x', length) + "\"}";
        var response = new CanonicalResponse
        {
            Id = "stable", Model = "m", Created = 123L, FinishReason = "stop",
            ToolCalls =
            {
                new CanonicalToolCall { Id = "call", Name = "lookup", ArgumentText = arguments }
            }
        };
        for (var index = 0; index < 2; index++)
            _ = ProtocolConverter.FromCanonicalResponse(response, target.ToWireValue());
        var before = GC.GetAllocatedBytesForCurrentThread();
        var wire = ProtocolConverter.FromCanonicalResponse(response, target.ToWireValue());
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var budget = 64 * 1024L + (target == ProtocolKind.Messages ? length * 2L : 0);

        Assert.True(allocated <= budget,
            $"{target} allocated {allocated:N0} bytes; budget is {budget:N0} bytes for reused argument text.");
        if (target == ProtocolKind.Messages)
        {
            var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["content"])));
            Assert.Equal(length, Assert.IsType<string>(Assert.IsType<D>(call["input"])["text"]).Length);
        }
        else if (target == ProtocolKind.Responses)
        {
            var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["output"])));
            Assert.Same(arguments, call["arguments"]);
        }
        else
        {
            var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["choices"])));
            var message = Assert.IsType<D>(choice["message"]);
            var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"])));
            Assert.Same(arguments, Assert.IsType<D>(call["function"])["arguments"]);
        }
        GC.KeepAlive(wire);
    }
}
