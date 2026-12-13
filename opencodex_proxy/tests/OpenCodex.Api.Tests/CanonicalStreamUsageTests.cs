using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalStreamUsageTests
{
    [Theory]
    [InlineData(ProtocolKind.Messages, false)]
    [InlineData(ProtocolKind.Messages, true)]
    [InlineData(ProtocolKind.Responses, false)]
    [InlineData(ProtocolKind.Responses, true)]
    public async Task ChatUsageKeepsCountsOnlyAndZeroEmissionRule(ProtocolKind source, bool zero)
    {
        var usage = new D
        {
            ["input_tokens"] = zero ? 0 : 3, ["output_tokens"] = zero ? 0 : 5,
            ["input_tokens_details"] = new D { ["cached_tokens"] = 17 },
            ["cache_creation_input_tokens"] = 2, ["cache_read_input_tokens"] = 4
        };
        var events = source == ProtocolKind.Messages
            ? Events(new SseEvent("message_start", new D { ["type"] = "message_start", ["message"] = new D
                { ["id"] = "msg", ["role"] = "assistant", ["model"] = "m", ["content"] = new List<object?>(), ["usage"] = usage } }),
                new SseEvent("message_delta", new D { ["type"] = "message_delta", ["delta"] = new D { ["stop_reason"] = "end_turn" } }),
                new SseEvent("message_stop", new D { ["type"] = "message_stop" }))
            : Events(new SseEvent("response.completed", new D { ["type"] = "response.completed", ["response"] = new D
                { ["id"] = "resp", ["model"] = "m", ["status"] = "completed", ["output"] = new List<object?>(), ["usage"] = usage } }));
        var result = new ConvertedStreamResult();
        var converted = source == ProtocolKind.Messages
            ? SseStreamConverter.MessagesToChatFrames(events, "m", result, null, true, CancellationToken.None)
            : SseStreamConverter.ResponsesToChatFrames(events, "m", result, null, CancellationToken.None);
        var frames = new List<SseFrame>();
        await foreach (var frame in converted) frames.Add(frame);
        var usages = frames.Where(frame => !frame.IsDone)
            .Select(frame => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data))
            .Where(payload => payload.ContainsKey("usage")).ToList();
        if (source == ProtocolKind.Responses && zero) Assert.Empty(usages);
        else
        {
            var actual = Assert.IsType<D>(Assert.Single(usages)["usage"]);
            Assert.Equal(zero ? 0 : 3, actual["prompt_tokens"]);
            Assert.Equal(zero ? 0 : 5, actual["completion_tokens"]);
            Assert.Equal(zero ? 0 : 8, actual["total_tokens"]);
            Assert.Equal(3, actual.Count);
        }
        Assert.True(frames[^1].IsDone);
    }

    [Theory]
    [InlineData(ProtocolKind.Chat, """{"prompt_tokens":3,"completion_tokens":5,"total_tokens":999}""",
        """{"input_tokens":3,"output_tokens":5,"total_tokens":8}""")]
    [InlineData(ProtocolKind.Chat, """{"prompt_tokens":3,"completion_tokens":5,"prompt_tokens_details":{"cached_tokens":0,"vendor":17}}""",
        """{"input_tokens":3,"output_tokens":5,"total_tokens":8,"input_tokens_details":{"cached_tokens":0}}""")]
    [InlineData(ProtocolKind.Chat, """{"input_tokens_details":{"cached_tokens":0,"vendor":17}}""",
        """{"input_tokens":0,"output_tokens":0,"total_tokens":0,"input_tokens_details":{"cached_tokens":0,"vendor":17}}""")]
    [InlineData(ProtocolKind.Chat, """{"completion_tokens_details":{"reasoning_tokens":0,"vendor":17}}""",
        """{"input_tokens":0,"output_tokens":0,"total_tokens":0,"output_tokens_details":{"reasoning_tokens":0}}""")]
    [InlineData(ProtocolKind.Chat, """{"prompt_tokens_details":{},"input_tokens_details":{"cached_tokens":-2,"vendor":17}}""",
        """{"input_tokens":0,"output_tokens":0,"total_tokens":0,"input_tokens_details":{"cached_tokens":-2,"vendor":17}}""")]
    [InlineData(ProtocolKind.Messages, """{"input_tokens":3,"output_tokens":5,"cache_creation_input_tokens":2,"cache_read_input_tokens":4}""",
        """{"input_tokens":9,"output_tokens":5,"total_tokens":14,"input_tokens_details":{"cached_tokens":6}}""")]
    [InlineData(ProtocolKind.Messages, "{}", """{"input_tokens":0,"output_tokens":0,"total_tokens":0,"input_tokens_details":{"cached_tokens":0}}""")]
    [InlineData(ProtocolKind.Messages, """{"input_tokens":"3","output_tokens":"5","cache_creation_input_tokens":"2","cache_read_input_tokens":"4"}""",
        """{"input_tokens":9,"output_tokens":5,"total_tokens":14,"input_tokens_details":{"cached_tokens":6}}""")]
    [InlineData(ProtocolKind.Messages, """{"input_tokens":-1,"output_tokens":2,"cache_creation_input_tokens":-3,"cache_read_input_tokens":1}""",
        """{"input_tokens":-3,"output_tokens":2,"total_tokens":-1,"input_tokens_details":{"cached_tokens":-2}}""")]
    public async Task StreamingUsageKeepsFullCountsAndDetails(ProtocolKind source, string usageJson, string expectedJson)
    {
        var usage = Assert.IsType<D>(ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(usageJson)));
        var before = JsonSerializer.Serialize(usage);
        var events = source == ProtocolKind.Chat
            ? Events(new SseEvent("message", new D
                {
                    ["id"] = "chat", ["model"] = "m", ["usage"] = usage,
                    ["choices"] = new List<object?> { new D { ["index"] = 0, ["delta"] = new D(), ["finish_reason"] = "stop" } }
                }), new SseEvent("message", "[DONE]"))
            : Events(new SseEvent("message_start", new D
                {
                    ["type"] = "message_start", ["message"] = new D
                        { ["id"] = "msg", ["model"] = "m", ["role"] = "assistant", ["content"] = new List<object?>(), ["usage"] = usage }
                }), new SseEvent("message_delta", new D
                { ["type"] = "message_delta", ["delta"] = new D { ["stop_reason"] = "end_turn" } }),
                new SseEvent("message_stop", new D { ["type"] = "message_stop" }));
        var result = new ConvertedStreamResult();
        var converted = source == ProtocolKind.Chat
            ? SseStreamConverter.ChatToResponsesFrames(events, "m", result, null, true, 0, 0, CancellationToken.None)
            : SseStreamConverter.MessagesToResponsesFrames(events, "m", result, null, true, 0, 0, CancellationToken.None);
        var frames = new List<SseFrame>();
        await foreach (var frame in converted) frames.Add(frame);
        var response = Assert.IsType<D>(Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(frames, frame => frame.IsTerminal).Event!.Data)["response"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedJson), JsonSerializer.SerializeToNode(response["usage"])),
            $"Expected: {expectedJson}\nActual: {JsonSerializer.Serialize(response["usage"])}");
        Assert.Equal(before, JsonSerializer.Serialize(usage));
    }

    private static async IAsyncEnumerable<SseEvent> Events(params SseEvent[] events)
    {
        foreach (var item in events) yield return item;
        await Task.CompletedTask;
    }
}
