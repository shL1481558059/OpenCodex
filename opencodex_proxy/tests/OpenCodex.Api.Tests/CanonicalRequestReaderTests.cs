using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalRequestReaderTests
{
    /// <summary>
    /// 固定历史修复后的业务字段，不能仅以共享同一内核的两个入口互相对照。
    /// </summary>
    [Fact]
    public void ResponsesReaderKeepsSystemOrderAndToolRound()
    {
        var arguments = "{\"ratio\":0.123456789012345678}";
        var payload = new D
        {
            ["model"] = "m", ["instructions"] = "first",
            ["input"] = new List<object?>
            {
                new D { ["type"] = "message", ["role"] = "system", ["content"] = "second" },
                new D { ["type"] = "message", ["role"] = "user", ["content"] = "hello" },
                new D { ["type"] = "function_call", ["call_id"] = "one", ["name"] = "lookup", ["arguments"] = arguments },
                new D { ["type"] = "function_call_output", ["call_id"] = "one", ["output"] = "result" }
            }
        };
        var original = JsonSerializer.Serialize(payload);
        var request = ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Responses, null, null, null);

        Assert.Equal(4, request.Messages.Count);
        Assert.Equal(["system", "user", "assistant", "tool"], request.Messages.Select(message => message.Role));
        Assert.Equal("first\n\nsecond", Assert.Single(request.Messages[0].Content).Text);
        Assert.Equal("hello", Assert.Single(request.Messages[1].Content).Text);
        var call = Assert.Single(request.Messages[2].ToolCalls!);
        Assert.Equal("one", call.Id);
        Assert.Equal("lookup", call.Name);
        Assert.Equal(arguments, call.WireArguments!.Value.Value);
        Assert.Equal("one", request.Messages[3].ToolCallId);
        Assert.Equal("result", Assert.Single(request.Messages[3].Content).Text);
        Assert.Equal(original, JsonSerializer.Serialize(payload));

        var wire = ProtocolConverter.RenderCanonicalResponsesRequest(request, false);
        var messages = Assert.IsType<List<object?>>(wire["input"]);
        Assert.Equal(4, messages.Count);
        Assert.All(messages, message => Assert.IsType<D>(message));
        Assert.Equal("first\n\nsecond", wire["instructions"]);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 1)]
    [InlineData("hello", 1)]
    public void ResponsesReaderKeepsEmptyAndStringInput(object? input, int count)
    {
        var payload = new D { ["model"] = "m", ["input"] = input };
        var request = ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Responses, null, null, null);

        Assert.Equal(count, request.Messages.Count);
        if (count > 0)
        {
            var message = Assert.Single(request.Messages);
            Assert.Equal("user", message.Role);
            Assert.Equal(input, ProtocolConverter.ProjectCanonicalRequestMessage(message)["content"]);
        }
    }

    /// <summary>
    /// 类型读取由已对照原实现的完整目标快照约束，不再依赖旧请求图适配器。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void DirectReaderKeepsLegacyProjectionAcrossTargets(ProtocolKind source)
    {
        var schema = new D { ["type"] = "object", ["properties"] = new D() };
        var payload = source switch
        {
            ProtocolKind.Chat => new D
            {
                ["messages"] = new List<object?> { new D { ["role"] = "user", ["content"] = "hello" } },
                ["tools"] = new List<object?> { new D { ["type"] = "function",
                    ["function"] = new D { ["name"] = "lookup", ["parameters"] = schema } } }
            },
            ProtocolKind.Messages => new D
            {
                ["system"] = "first",
                ["messages"] = new List<object?> { new D { ["role"] = "user", ["content"] = "hello" } },
                ["tools"] = new List<object?> { new D { ["name"] = "lookup", ["input_schema"] = schema } }
            },
            _ => new D
            {
                ["instructions"] = "first", ["input"] = "hello",
                ["tools"] = new List<object?> { new D { ["type"] = "function", ["name"] = "lookup", ["parameters"] = schema } }
            }
        };
        payload["model"] = "m";
        payload["temperature"] = 0.123456789012345678m;
        payload["metadata"] = new D { ["ratio"] = 0.123456789012345678m };
        var request = ProtocolConverter.ReadCanonicalRequest(payload, source.ToWireValue(), null, null, null);
        Assert.Equal(source, request.SourceProtocol);
        foreach (var target in Enum.GetValues<ProtocolKind>())
        {
            var expected = ExpectedWire(source, target, schema);
            var actual = target switch
            {
                ProtocolKind.Chat => ProtocolConverter.RenderCanonicalChatRequest(request, null, false),
                ProtocolKind.Responses => ProtocolConverter.RenderCanonicalResponsesRequest(request, false),
                _ => ProtocolConverter.RenderCanonicalMessagesRequest(request, null, false)
            };
            Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
                $"{source}->{target}\nExpected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
            Assert.Equal("m", actual["model"]);
            Assert.Equal(0.123456789012345678m, actual["temperature"]);
            Assert.Equal(0.123456789012345678m, Assert.IsType<D>(actual["metadata"])["ratio"]);
        }
    }

    /// <summary>已与原入口对照通过的完整目标快照，保留字段存在性和各目标默认值。</summary>
    private static D ExpectedWire(ProtocolKind source, ProtocolKind target, D schema)
    {
        var sanitizedSchema = new D(schema) { ["required"] = new List<object?>() };
        var result = new D
        {
            ["model"] = "m", ["temperature"] = 0.123456789012345678m,
            ["metadata"] = new D { ["ratio"] = 0.123456789012345678m }
        };
        if (target == ProtocolKind.Chat)
        {
            var messages = new List<object?>();
            if (source != ProtocolKind.Chat) messages.Add(new D { ["role"] = "system", ["content"] = "first" });
            messages.Add(new D { ["role"] = "user", ["content"] = "hello" });
            result["messages"] = messages;
            result["tools"] = new List<object?> { new D { ["type"] = "function", ["function"] = new D
                { ["name"] = "lookup", ["description"] = "", ["parameters"] = sanitizedSchema } } };
        }
        else if (target == ProtocolKind.Messages)
        {
            if (source != ProtocolKind.Chat) result["system"] = "first";
            result["messages"] = new List<object?> { new D { ["role"] = "user", ["content"] = new List<object?>
                { new D { ["type"] = "text", ["text"] = "hello" } } } };
            result["tools"] = new List<object?> { new D { ["name"] = "lookup", ["description"] = "", ["input_schema"] = sanitizedSchema } };
            result["max_tokens"] = 4096;
        }
        else
        {
            if (source != ProtocolKind.Chat) result["instructions"] = "first";
            result["input"] = new List<object?> { new D { ["type"] = "message", ["role"] = "user",
                ["content"] = new List<object?> { new D { ["type"] = "input_text", ["text"] = "hello" } } } };
            var tool = new D { ["type"] = "function", ["name"] = "lookup", ["parameters"] = schema };
            if (source != ProtocolKind.Responses) tool["description"] = "";
            result["tools"] = new List<object?> { tool };
        }
        return result;
    }

    [Fact]
    public void InvalidResponsesInputKeepsExistingRejection()
    {
        var payload = new D { ["input"] = 17 };
        var direct = Assert.Throws<BadRequestException>(() =>
            ProtocolConverter.ReadCanonicalRequest(payload, ProtocolConverter.Responses, null, null, null));
        Assert.Equal("responses input must be a string or list", direct.Message);
    }

    [Fact]
    public void UnknownSourceKeepsExistingRejection()
    {
        var payload = new D();
        var direct = Assert.Throws<BadRequestException>(() =>
            ProtocolConverter.ReadCanonicalRequest(payload, "unknown", null, null, null));
        Assert.Equal("unsupported source protocol: unknown", direct.Message);
    }
}
