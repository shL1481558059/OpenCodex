using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalSseToolStateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterleavedToolsKeepAllocationCompletionAndDeltaOrder(bool skipFirst)
    {
        var source = Source();
        IReadOnlySet<string>? skip = skipFirst ? new HashSet<string>(["tool_b"], StringComparer.Ordinal) : null;
        var result = new ConvertedStreamResult();
        var frames = new List<SseFrame>();
        await foreach (var frame in SseStreamConverter.ChatToResponsesFrames(source, "m", result, skip, true, 17, 5, CancellationToken.None))
            frames.Add(frame);
        var payloads = frames.Select(frame => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data)).ToList();
        Assert.Equal(Enumerable.Range(17, frames.Count), payloads.Select(payload => Convert.ToInt32(payload["sequence_number"])));
        var added = payloads.Where(payload => payload["type"] is "response.output_item.added").ToList();
        var done = payloads.Where(payload => payload["type"] is "response.output_item.done").ToList();

        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "b", "a" }, added.Select(payload => Item(payload)["call_id"] as string));
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "a", "b" }, done.Select(payload => Item(payload)["call_id"] as string));
        Assert.Equal(skipFirst ? new[] { 5 } : new[] { 5, 6 }, added.Select(payload => Convert.ToInt32(payload["output_index"])));
        var itemIds = added.ToDictionary(payload => Item(payload)["call_id"] as string ?? "", payload => Item(payload)["id"]);
        var deltas = payloads.Where(payload => payload["type"] is "response.function_call_arguments.delta").ToList();
        Assert.Equal("{\"a\":1}", string.Concat(deltas.Where(payload => Equals(payload["item_id"], itemIds["a"])).Select(payload => payload["delta"])));
        if (!skipFirst)
            Assert.Equal("{\"b\":2}", string.Concat(deltas.Where(payload => Equals(payload["item_id"], itemIds["b"])).Select(payload => payload["delta"])));
        var terminal = Assert.Single(frames, frame => frame.IsTerminal);
        Assert.True(terminal.IsSuccessfulResponseCompleted);
        Assert.True(result.UpstreamCompleted);
        var response = Assert.IsType<D>(Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(terminal.Event!.Data)["response"]);
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "b", "a" },
            Assert.IsType<List<object?>>(response["output"]).Cast<D>().Select(item => item["call_id"] as string));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MessagesKeepsBufferedToolsAsSeparateClosedBlocks(bool skipFirst)
    {
        IReadOnlySet<string>? skip = skipFirst ? new HashSet<string>(["tool_b"], StringComparer.Ordinal) : null;
        var result = new ConvertedStreamResult();
        var frames = new List<SseFrame>();
        await foreach (var frame in SseStreamConverter.ChatToMessagesFrames(Source(), "m", result, skip, true, CancellationToken.None))
            frames.Add(frame);
        var payloads = frames.Select(frame => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data)).ToList();
        var starts = payloads.Where(payload => payload["type"] is "content_block_start").ToList();
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "a", "b" },
            starts.Select(payload => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(payload["content_block"])["id"] as string));
        var previousStop = -1;
        foreach (var start in starts)
        {
            var index = start["index"];
            var startPosition = payloads.IndexOf(start);
            var stopPosition = payloads.FindIndex(startPosition + 1,
                payload => payload["type"] is "content_block_stop" && Equals(payload["index"], index));
            Assert.True(startPosition > previousStop);
            Assert.True(stopPosition > startPosition);
            previousStop = stopPosition;
            var id = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(start["content_block"])["id"] as string;
            var arguments = string.Concat(payloads.Skip(startPosition + 1).Take(stopPosition - startPosition - 1)
                .Where(payload => payload["type"] is "content_block_delta")
                .Select(payload => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(payload["delta"])["partial_json"]));
            Assert.Equal(id == "a" ? "{\"a\":1}" : "{\"b\":2}", arguments);
        }
        Assert.Equal("message_stop", frames[^1].Type);
        // 旧 Chat→Messages 入口不填充该标志；此处冻结现状，行为修复另列。
        Assert.False(result.UpstreamCompleted);
        var upstream = Assert.IsType<D>(result.UpstreamResponse);
        var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(upstream["choices"])));
        Assert.Equal("tool_calls", choice["finish_reason"]);
        var terminal = Assert.Single(payloads, payload => payload["type"] is "message_delta");
        Assert.Equal("tool_use", Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(terminal["delta"])["stop_reason"]);
    }

    private static IAsyncEnumerable<SseEvent> Source() => Events(
        Event("""{"id":"chat","model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":1,"id":"b","type":"function","function":{"name":"tool_b","arguments":"{\"b\":"}},{"index":0,"id":"a","type":"function","function":{"name":"tool_a","arguments":"{\"a\":"}}]},"finish_reason":null}]}"""),
        Event("""{"id":"chat","model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"function":{"arguments":"1}"}},{"index":1,"function":{"arguments":"2}"}}]},"finish_reason":null}]}"""),
        Event("""{"id":"chat","model":"m","choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":3,"completion_tokens":5,"total_tokens":8}}"""),
        new SseEvent("message", "[DONE]"));

    private static IReadOnlyDictionary<string, object?> Item(IReadOnlyDictionary<string, object?> payload) =>
        Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(payload["item"]);

    private static SseEvent Event(string json) =>
        new("message", ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(json)));

    private static async IAsyncEnumerable<SseEvent> Events(params SseEvent[] events)
    {
        foreach (var item in events) yield return item;
        await Task.CompletedTask;
    }
}
