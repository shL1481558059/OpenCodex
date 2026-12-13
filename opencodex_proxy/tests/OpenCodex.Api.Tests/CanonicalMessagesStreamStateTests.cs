using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalMessagesStreamStateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChatToolsKeepArrivalIndexesAndDeltaTargets(bool skipFirst)
    {
        var frames = await CollectChat(Events(
            Event("""{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"b","name":"tool_b","input":{}}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"a","name":"tool_a","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"a\":1}"}}"""),
            Event("""{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"b\":2}"}}"""),
            Event("""{"type":"message_delta","delta":{"stop_reason":"tool_use"}}"""),
            Event("""{"type":"message_stop"}""")), skipFirst ? new HashSet<string>(["tool_b"], StringComparer.Ordinal) : null);
        var calls = ChatCalls(frames);
        var starts = calls.Where(call => call.ContainsKey("id")).ToList();
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "b", "a" }, starts.Select(call => call["id"] as string));
        Assert.Equal(skipFirst ? new[] { 0 } : new[] { 0, 1 }, starts.Select(call => Convert.ToInt32(call["index"])));
        foreach (var start in starts)
        {
            var arguments = string.Concat(calls.Where(call => Equals(call["index"], start["index"]))
                .Select(call => Assert.IsType<D>(call["function"])["arguments"]));
            Assert.Equal(start["id"] is "a" ? "{\"a\":1}" : "{\"b\":2}", arguments);
        }
        Assert.Equal("tool_calls", Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(
            Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frames[^2].Event!.Data)["choices"])))["finish_reason"]);
        Assert.True(frames[^1].IsDone);
    }

    [Fact]
    public async Task ChatRepeatedStartAllocatesNewIndex()
    {
        var calls = ChatCalls(await CollectChat(Events(
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"first","name":"first","input":{}}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"second","name":"second","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"x\":1}"}}"""),
            Event("""{"type":"message_delta","delta":{"stop_reason":"tool_use"}}"""),
            Event("""{"type":"message_stop"}"""))));
        Assert.Equal(new[] { 0, 1 }, calls.Where(call => call.ContainsKey("id")).Select(call => Convert.ToInt32(call["index"])));
        Assert.Equal(1, calls[^1]["index"]);
        Assert.Equal("{\"x\":1}", Assert.IsType<D>(calls[^1]["function"])["arguments"]);
    }

    [Fact]
    public async Task ChatInputDeltaWithoutStartKeepsIndexFallback()
    {
        var calls = ChatCalls(await CollectChat(Events(
            Event("""{"type":"content_block_delta","index":9,"delta":{"type":"input_json_delta","partial_json":"{\"x\":1}"}}"""),
            Event("""{"type":"message_delta","delta":{"stop_reason":"tool_use"}}"""),
            Event("""{"type":"message_stop"}"""))));
        var call = Assert.Single(calls);
        Assert.Equal(0, call["index"]);
        Assert.Equal("{\"x\":1}", Assert.IsType<D>(call["function"])["arguments"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToolsKeepArrivalAllocationAndSourceIndexCompletion(bool skipFirst)
    {
        var source = Events(
            Event("""{"type":"message_start","message":{"id":"msg","model":"m","role":"assistant","content":[],"usage":{"input_tokens":3}}}"""),
            Event("""{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"b","name":"tool_b","input":{}}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"a","name":"tool_a","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"a\":"}}"""),
            Event("""{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"b\":"}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"1}"}}"""),
            Event("""{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"2}"}}"""),
            Event("""{"type":"message_delta","delta":{"stop_reason":"tool_use"},"usage":{"output_tokens":7}}"""),
            Event("""{"type":"message_stop"}"""));
        var result = new ConvertedStreamResult();
        var frames = await Collect(source, result, skipFirst ? new HashSet<string>(["tool_b"], StringComparer.Ordinal) : null);
        var payloads = Payloads(frames);
        var added = payloads.Where(payload => payload["type"] is "response.output_item.added").ToList();
        var done = payloads.Where(payload => payload["type"] is "response.output_item.done").ToList();
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "b", "a" },
            added.Select(payload => Item(payload)["call_id"] as string));
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "a", "b" }, done.Select(payload => Item(payload)["call_id"] as string));
        Assert.Equal(skipFirst ? new[] { 5 } : new[] { 5, 6 }, added.Select(payload => Convert.ToInt32(payload["output_index"])));
        Assert.Equal(Enumerable.Range(17, frames.Count), payloads.Select(payload => Convert.ToInt32(payload["sequence_number"])));
        var response = Response(frames);
        Assert.Equal(skipFirst ? new[] { "a" } : new[] { "a", "b" },
            Assert.IsType<List<object?>>(response["output"]).Cast<D>().Select(item => item["call_id"] as string));
        var usage = Assert.IsType<D>(response["usage"]);
        Assert.Equal(3, usage["input_tokens"]);
        Assert.Equal(7, usage["output_tokens"]);
        Assert.True(result.UpstreamCompleted);
        Assert.All(done, payload => Assert.Equal(Item(payload)["call_id"] is "a" ? "{\"a\":1}" : "{\"b\":2}", Item(payload)["arguments"]));
    }

    [Fact]
    public async Task RepeatedStartKeepsBufferAndOutputState()
    {
        var frames = await Collect(Events(
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"first","name":"first","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"x\":"}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"second","name":"second","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"1}"}}"""),
            Event("""{"type":"message_delta","delta":{"stop_reason":"tool_use"}}"""),
            Event("""{"type":"message_stop"}""")), new ConvertedStreamResult());
        var payloads = Payloads(frames);
        Assert.Equal("first", Item(Assert.Single(payloads, payload => payload["type"] is "response.output_item.added"))["call_id"]);
        var done = Assert.Single(payloads, payload => payload["type"] is "response.output_item.done");
        Assert.Equal("second", Item(done)["call_id"]);
        Assert.Equal("{\"x\":1}", Item(done)["arguments"]);
        Assert.Equal(5, done["output_index"]);
    }

    [Fact]
    public async Task InputDeltaWithoutStartKeepsExistingFallback()
    {
        var frames = await Collect(Events(
            Event("""{"type":"content_block_delta","index":9,"delta":{"type":"input_json_delta","partial_json":"{\"x\":1}"}}"""),
            Event("""{"type":"message_delta","delta":{"stop_reason":"tool_use"}}"""),
            Event("""{"type":"message_stop"}""")), new ConvertedStreamResult());
        var delta = Assert.Single(Payloads(frames), payload => payload["type"] is "response.function_call_arguments.delta");
        Assert.Equal("{\"x\":1}", delta["delta"]);
        Assert.Equal(5, delta["output_index"]);
        Assert.Empty(Assert.IsType<List<object?>>(Response(frames)["output"]));
    }

    private static async Task<List<SseFrame>> Collect(IAsyncEnumerable<SseEvent> source, ConvertedStreamResult result,
        IReadOnlySet<string>? skip = null)
    {
        var frames = new List<SseFrame>();
        await foreach (var frame in SseStreamConverter.MessagesToResponsesFrames(source, "m", result, skip, true, 17, 5, CancellationToken.None))
            frames.Add(frame);
        return frames;
    }

    private static async Task<List<SseFrame>> CollectChat(IAsyncEnumerable<SseEvent> source, IReadOnlySet<string>? skip = null)
    {
        var frames = new List<SseFrame>();
        await foreach (var frame in SseStreamConverter.MessagesToChatFrames(source, "m", new ConvertedStreamResult(),
            skip, false, CancellationToken.None)) frames.Add(frame);
        return frames;
    }

    private static List<D> ChatCalls(List<SseFrame> frames) => frames.Where(frame => !frame.IsDone)
        .SelectMany(frame => Assert.IsType<List<object?>>(Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data)["choices"]))
        .OfType<D>().Select(choice => choice.GetValueOrDefault("delta")).OfType<D>()
        .SelectMany(delta => delta.GetValueOrDefault("tool_calls") as List<object?> ?? []).Cast<D>().ToList();

    private static List<IReadOnlyDictionary<string, object?>> Payloads(List<SseFrame> frames) =>
        frames.Select(frame => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data)).ToList();

    private static IReadOnlyDictionary<string, object?> Item(IReadOnlyDictionary<string, object?> payload) =>
        Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(payload["item"]);

    private static D Response(List<SseFrame> frames) => Assert.IsType<D>(
        Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(Assert.Single(frames, frame => frame.IsTerminal).Event!.Data)["response"]);

    private static SseEvent Event(string json)
    {
        var payload = Assert.IsType<D>(ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(json)));
        return new SseEvent((string)payload["type"]!, payload);
    }

    private static async IAsyncEnumerable<SseEvent> Events(params SseEvent[] events)
    {
        foreach (var item in events) yield return item;
        await Task.CompletedTask;
    }
}
