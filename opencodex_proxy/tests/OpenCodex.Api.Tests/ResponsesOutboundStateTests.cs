using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class ResponsesOutboundStateTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OutputStartsShareIndicesAndAreIdempotent(bool reasoningFirst, bool includeAnnotations)
    {
        var emitter = new ResponsesOutboundEmitter(17, 5);
        var first = reasoningFirst ? emitter.EnsureReasoningStarted("rs") : emitter.EnsureMessageStarted("msg", includeAnnotations);
        var second = reasoningFirst ? emitter.EnsureMessageStarted("msg", includeAnnotations) : emitter.EnsureReasoningStarted("rs");
        var payloads = first.Concat(second).Select(frame => Assert.IsType<D>(frame.Event!.Data)).ToList();

        Assert.Equal(reasoningFirst ? 6 : 5, emitter.MessageOutputIndex);
        Assert.Equal(reasoningFirst ? 5 : 6, emitter.ReasoningOutputIndex);
        Assert.Equal(Enumerable.Range(17, 4), payloads.Select(payload => Convert.ToInt32(payload["sequence_number"])));
        Assert.Equal([5, 5, 6, 6], payloads.Select(payload => Convert.ToInt32(payload["output_index"])));
        Assert.Equal("response.output_item.added", first[0].Type);
        Assert.Equal(reasoningFirst ? "response.reasoning_summary_part.added" : "response.content_part.added", first[1].Type);
        var part = Assert.IsType<D>(Assert.Single(payloads, payload => payload["type"] is "response.content_part.added")["part"]);
        Assert.Equal(includeAnnotations, part.ContainsKey("annotations"));
        Assert.Empty(emitter.EnsureMessageStarted("msg", includeAnnotations));
        Assert.Empty(emitter.EnsureReasoningStarted("rs"));
        Assert.Equal(21, emitter.SequenceNumber);
        Assert.Equal(7, emitter.AllocateOutputIndex());
        var toolFrame = emitter.Emit("response.output_item.added", new D { ["output_index"] = 7 });
        Assert.Equal(21, Assert.IsType<D>(toolFrame.Event!.Data)["sequence_number"]);
        Assert.Equal(22, emitter.SequenceNumber);
    }

    /// <summary>
    /// 两种来源均保持续接初始值、文本帧顺序及唯一终帧，不依赖随机 ID。
    /// </summary>
    [Theory]
    [InlineData("chat", false)]
    [InlineData("chat", true)]
    [InlineData("messages", false)]
    [InlineData("messages", true)]
    public async Task TextStreamKeepsSequenceOutputIndexAndEventOrder(string protocol, bool skipCreated)
    {
        var source = protocol == "chat"
            ? Events(
                Event("""{"id":"chat","model":"m","choices":[{"index":0,"delta":{"content":"hello"},"finish_reason":null}]}"""),
                Event("""{"id":"chat","model":"m","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}"""),
                new SseEvent("message", "[DONE]"))
            : Events(
                Event("""{"type":"message_start","message":{"id":"msg","model":"m","role":"assistant","content":[]}}"""),
                Event("""{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}"""),
                Event("""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"hello"}}"""),
                Event("""{"type":"content_block_stop","index":0}"""),
                Event("""{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":1}}"""),
                Event("""{"type":"message_stop"}"""));
        var result = new ConvertedStreamResult();
        var converted = protocol == "chat"
            ? SseStreamConverter.ChatToResponsesFrames(source, "m", result, null, skipCreated, 17, 5, CancellationToken.None)
            : SseStreamConverter.MessagesToResponsesFrames(source, "m", result, null, skipCreated, 17, 5, CancellationToken.None);
        var frames = new List<SseFrame>();
        await foreach (var frame in converted) frames.Add(frame);
        var payloads = frames.Select(frame => Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data)).ToList();

        var expected = new List<string>
        {
            "response.output_item.added", "response.content_part.added", "response.output_text.delta",
            "response.output_text.done", "response.content_part.done", "response.output_item.done", "response.completed"
        };
        if (!skipCreated) expected.InsertRange(0, ["response.created", "response.in_progress"]);
        Assert.Equal(expected, frames.Select(frame => frame.Type));
        Assert.Equal(Enumerable.Range(17, frames.Count), payloads.Select(payload => Convert.ToInt32(payload["sequence_number"])));
        Assert.All(payloads.Where(payload => payload.ContainsKey("output_index")),
            payload => Assert.Equal(5, payload["output_index"]));
        var contentPart = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(
            Assert.Single(payloads, payload => payload["type"] is "response.content_part.added")["part"]);
        Assert.Equal(protocol == "chat", contentPart.ContainsKey("annotations"));
        Assert.Equal("hello", Assert.Single(payloads, payload => payload["type"] is "response.output_text.delta")["delta"]);
        Assert.Single(frames, frame => frame.IsTerminal);
        Assert.True(frames[^1].IsSuccessfulResponseCompleted);
        Assert.True(result.UpstreamCompleted);
    }

    private static SseEvent Event(string json)
    {
        var payload = Assert.IsType<D>(ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(json)));
        return new SseEvent(payload.GetValueOrDefault("type") as string ?? "message", payload);
    }

    private static async IAsyncEnumerable<SseEvent> Events(params SseEvent[] events)
    {
        foreach (var item in events) yield return item;
        await Task.CompletedTask;
    }
}
