using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalResponsesStreamToolTests
{
    [Theory]
    [InlineData(ProtocolKind.Chat, false)]
    [InlineData(ProtocolKind.Chat, true)]
    [InlineData(ProtocolKind.Messages, false)]
    [InlineData(ProtocolKind.Messages, true)]
    public async Task ToolIdentityIndexAndTerminalArgumentsStayStable(ProtocolKind target, bool streamArguments)
    {
        var result = new ConvertedStreamResult();
        var source = Source(streamArguments);
        var converted = target == ProtocolKind.Chat
            ? SseStreamConverter.ResponsesToChatFrames(source, "client", result, null, CancellationToken.None)
            : SseStreamConverter.ResponsesToMessagesFrames(source, "client", result, null, true, CancellationToken.None);
        var frames = new List<SseFrame>();
        await foreach (var frame in converted) frames.Add(frame);
        var payloads = frames.Where(frame => !frame.IsDone)
            .Select(frame => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data)).ToList();
        if (target == ProtocolKind.Chat)
        {
            var calls = payloads.SelectMany(payload => Assert.IsType<List<object?>>(payload["choices"])).OfType<D>()
                .Select(choice => choice.GetValueOrDefault("delta")).OfType<D>()
                .SelectMany(delta => delta.GetValueOrDefault("tool_calls") as List<object?> ?? []).Cast<D>().ToList();
            var start = Assert.Single(calls, call => call.ContainsKey("id"));
            Assert.Equal("one", start["id"]);
            Assert.Equal("lookup", Assert.IsType<D>(start["function"])["name"]);
            Assert.All(calls, call => Assert.Equal(0, call["index"]));
            Assert.Equal("{\"x\":1}", string.Concat(calls.Select(call => Assert.IsType<D>(call["function"])["arguments"])));
            Assert.True(frames[^1].IsDone);
        }
        else
        {
            var start = Assert.Single(payloads, payload => payload["type"] is "content_block_start");
            var block = Assert.IsType<D>(start["content_block"]);
            Assert.Equal("one", block["id"]);
            Assert.Equal("lookup", block["name"]);
            var deltas = payloads.Where(payload => payload["type"] is "content_block_delta").ToList();
            Assert.All(deltas, delta => Assert.Equal(0, delta["index"]));
            Assert.Equal("{\"x\":1}", string.Concat(deltas.Select(delta => Assert.IsType<D>(delta["delta"])["partial_json"])));
            Assert.Equal("message_stop", frames[^1].Type);
        }
        Assert.Equal("completed", result.UpstreamResponse!["status"]);
        var output = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(result.UpstreamResponse["output"])));
        Assert.Equal("one", output["call_id"]);
        Assert.Equal("{\"x\":1}", output["arguments"]);
    }

    private static async IAsyncEnumerable<SseEvent> Source(bool streamArguments)
    {
        yield return Event("""{"type":"response.created","response":{"id":"resp","model":"upstream","status":"in_progress","output":[]}}""");
        yield return Event("""{"type":"response.output_item.added","output_index":0,"item":{"id":"fc","type":"function_call","status":"in_progress","call_id":"one","name":"lookup","arguments":""}}""");
        if (streamArguments)
        {
            yield return Event("""{"type":"response.function_call_arguments.delta","output_index":0,"item_id":"fc","delta":"{\"x\":"}""");
            yield return Event("""{"type":"response.function_call_arguments.delta","output_index":0,"item_id":"fc","delta":"1}"}""");
        }
        yield return Event("""{"type":"response.output_item.done","output_index":0,"item":{"id":"fc","type":"function_call","status":"completed","call_id":"one","name":"lookup","arguments":"{\"x\":1}"}}""");
        yield return Event("""{"type":"response.completed","response":{"id":"resp","model":"upstream","status":"completed","output":[{"id":"fc","type":"function_call","status":"completed","call_id":"one","name":"lookup","arguments":"{\"x\":1}"}],"usage":{"input_tokens":3,"output_tokens":5,"total_tokens":8}}}""");
        await Task.CompletedTask;
    }

    private static SseEvent Event(string json)
    {
        var payload = Assert.IsType<D>(ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(json)));
        return new SseEvent((string)payload["type"]!, payload);
    }
}
