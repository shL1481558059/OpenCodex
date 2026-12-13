using System.Runtime.CompilerServices;
using System.Threading.Channels;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Streaming;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalStreamBoundaryTests
{
    private const string Text = "hello 汉😀";

    public static IEnumerable<object[]> Directions()
    {
        foreach (var source in Enum.GetValues<ProtocolKind>())
            foreach (var target in Enum.GetValues<ProtocolKind>())
                if (source != target) yield return [source, target];
    }

    public static IEnumerable<object[]> CompleteCases() =>
        Directions().SelectMany(direction => new[]
        {
            new object[] { direction[0], direction[1], false },
            new object[] { direction[0], direction[1], true }
        });

    [Theory]
    [MemberData(nameof(CompleteCases))]
    public async Task SixDirectionsKeepTextModelTerminalAndOrdinaryMalformedTolerance(
        ProtocolKind source, ProtocolKind target, bool malformed)
    {
        var result = new ConvertedStreamResult();
        var frames = await Collect(Convert(source, target,
            SseStreamConverter.ParseEvents(Lines(Wire(source, malformed)), CancellationToken.None), result, CancellationToken.None));
        Assert.Equal(Text, OutputText(frames, target));
        Assert.Equal(1, frames.Count(frame => SuccessfulTerminal(frame, target)));
        Assert.True(SuccessfulTerminal(frames[^1], target));
        Assert.Equal(target == ProtocolKind.Responses, result.UpstreamCompleted);
        Assert.NotNull(result.UpstreamResponse);
        Assert.True(result.UpstreamResponse.ContainsKey(source switch
        {
            ProtocolKind.Chat => "choices", ProtocolKind.Messages => "content", _ => "output"
        }));
        if (target == ProtocolKind.Responses)
        {
            var response = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(Data(frames[^1])["response"]);
            Assert.Equal("visible", response["model"]);
            Assert.Equal("completed", response["status"]);
        }
        else if (target == ProtocolKind.Chat)
            Assert.All(frames.Where(frame => frame.Event?.Data is IReadOnlyDictionary<string, object?>), frame => Assert.Equal("visible", Data(frame)["model"]));
        else
        {
            var start = frames.Single(frame => Kind(frame) == "message_start");
            Assert.Equal("visible", Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(Data(start)["message"])["model"]);
        }
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public async Task SourceFailureDoesNotBecomeSuccessfulTargetTerminal(ProtocolKind source, ProtocolKind target)
    {
        var result = new ConvertedStreamResult();
        var output = new List<SseFrame>();
        var failure = new UpstreamException("injected source failure");
        async IAsyncEnumerable<SseEvent> Events()
        {
            foreach (var item in Prefix(source)) yield return item;
            await Task.CompletedTask;
            throw failure;
        }
        var actual = await Assert.ThrowsAsync<UpstreamException>(async () =>
        {
            await foreach (var frame in Convert(source, target, Events(), result, CancellationToken.None)) output.Add(frame);
        });
        Assert.Same(failure, actual);
        Assert.DoesNotContain(output, frame => SuccessfulTerminal(frame, target));
        Assert.False(result.UpstreamCompleted);
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public async Task CancellationPropagatesAndDisposesPendingSource(ProtocolKind source, ProtocolKind target)
    {
        using var cancel = new CancellationTokenSource();
        var channel = Channel.CreateUnbounded<SseEvent>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = false;
        var result = new ConvertedStreamResult();
        var output = new List<SseFrame>();
        async IAsyncEnumerable<SseEvent> Observe([EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                entered.TrySetResult();
                await foreach (var item in channel.Reader.ReadAllAsync(token)) yield return item;
            }
            finally { disposed = true; }
        }
        async Task Read()
        {
            await foreach (var frame in Convert(source, target, Observe(), result, cancel.Token)) output.Add(frame);
        }
        var reading = Read();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(disposed);
        Assert.DoesNotContain(output, frame => SuccessfulTerminal(frame, target));
        Assert.False(result.UpstreamCompleted);
    }

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Responses)]
    public async Task MessagesSkipStartDoesNotSkipTextOrNormalStop(ProtocolKind source)
    {
        var frames = await Collect(Convert(source, ProtocolKind.Messages,
            SseStreamConverter.ParseEvents(Lines(Wire(source, false)), CancellationToken.None),
            new ConvertedStreamResult(), CancellationToken.None, skipStart: true));
        Assert.DoesNotContain(frames, frame => Kind(frame) == "message_start");
        Assert.Equal(Text, OutputText(frames, ProtocolKind.Messages));
        Assert.True(SuccessfulTerminal(frames[^1], ProtocolKind.Messages));
    }

    private static IAsyncEnumerable<SseFrame> Convert(ProtocolKind source, ProtocolKind target,
        IAsyncEnumerable<SseEvent> events, ConvertedStreamResult result, CancellationToken token, bool skipStart = false) =>
        (source, target) switch
        {
            (ProtocolKind.Chat, ProtocolKind.Responses) => SseStreamConverter.ChatToResponsesFrames(events, "visible", result, null, false, 0, 0, token),
            (ProtocolKind.Messages, ProtocolKind.Responses) => SseStreamConverter.MessagesToResponsesFrames(events, "visible", result, null, false, 0, 0, token),
            (ProtocolKind.Chat, ProtocolKind.Messages) => SseStreamConverter.ChatToMessagesFrames(events, "visible", result, null, skipStart, token),
            (ProtocolKind.Messages, ProtocolKind.Chat) => SseStreamConverter.MessagesToChatFrames(events, "visible", result, null, true, token),
            (ProtocolKind.Responses, ProtocolKind.Chat) => SseStreamConverter.ResponsesToChatFrames(events, "visible", result, null, token),
            (ProtocolKind.Responses, ProtocolKind.Messages) => SseStreamConverter.ResponsesToMessagesFrames(events, "visible", result, null, skipStart, token),
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };

    private static IReadOnlyDictionary<string, object?> Data(SseFrame frame) =>
        Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(frame.Event!.Data);
    private static string? Kind(SseFrame frame) => frame.Event?.Data is IReadOnlyDictionary<string, object?> data
        ? data.GetValueOrDefault("type") as string : null;
    private static bool SuccessfulTerminal(SseFrame frame, ProtocolKind target) => target switch
    {
        ProtocolKind.Chat => frame.WireText.Contains("[DONE]", StringComparison.Ordinal),
        ProtocolKind.Responses => Kind(frame) == "response.completed",
        _ => Kind(frame) == "message_stop"
    };

    private static string OutputText(IEnumerable<SseFrame> frames, ProtocolKind target)
    {
        var text = new List<string>();
        foreach (var frame in frames.Where(frame => frame.Event?.Data is IReadOnlyDictionary<string, object?>))
        {
            var data = Data(frame);
            if (target == ProtocolKind.Responses && Kind(frame) == "response.output_text.delta")
                text.Add(Assert.IsType<string>(data["delta"]));
            else if (target == ProtocolKind.Messages && Kind(frame) == "content_block_delta"
                && data["delta"] is IReadOnlyDictionary<string, object?> delta && delta.GetValueOrDefault("type") is "text_delta")
                text.Add(Assert.IsType<string>(delta["text"]));
            else if (target == ProtocolKind.Chat && data.GetValueOrDefault("choices") is IEnumerable<object?> choices)
                foreach (var choice in choices.OfType<IReadOnlyDictionary<string, object?>>())
                    if (choice.GetValueOrDefault("delta") is IReadOnlyDictionary<string, object?> chatDelta && chatDelta.GetValueOrDefault("content") is string content)
                        text.Add(content);
        }
        return string.Concat(text);
    }

    private static string Wire(ProtocolKind source, bool malformed)
    {
        var prefix = malformed ? ": heartbeat\n\ndata: not-json\n\ndata: 17\n\n" : "";
        return prefix + (source switch
        {
            ProtocolKind.Chat => Block(new D { ["id"] = "chat", ["model"] = "upstream", ["choices"] = new List<object?> { new D
                { ["index"] = 0, ["delta"] = new D { ["content"] = Text } } } })
                + Block(new D { ["id"] = "chat", ["model"] = "upstream", ["choices"] = new List<object?> { new D
                    { ["index"] = 0, ["delta"] = new D(), ["finish_reason"] = "stop" } },
                    ["usage"] = new D { ["prompt_tokens"] = 3, ["completion_tokens"] = 2, ["total_tokens"] = 5 } }) + "data: [DONE]\n\n",
            ProtocolKind.Messages => Block(new D { ["type"] = "message_start", ["message"] = new D { ["id"] = "msg", ["model"] = "upstream",
                ["role"] = "assistant", ["content"] = new List<object?>(), ["usage"] = new D { ["input_tokens"] = 3, ["output_tokens"] = 0 } } })
                + Block(new D { ["type"] = "content_block_start", ["index"] = 0, ["content_block"] = new D { ["type"] = "text", ["text"] = "" } })
                + Block(new D { ["type"] = "content_block_delta", ["index"] = 0, ["delta"] = new D { ["type"] = "text_delta", ["text"] = Text } })
                + Block(new D { ["type"] = "content_block_stop", ["index"] = 0 })
                + Block(new D { ["type"] = "message_delta", ["delta"] = new D { ["stop_reason"] = "end_turn" }, ["usage"] = new D { ["output_tokens"] = 2 } })
                + Block(new D { ["type"] = "message_stop" }),
            _ => Block(new D { ["type"] = "response.created", ["response"] = new D { ["id"] = "resp", ["model"] = "upstream", ["created_at"] = 123, ["status"] = "in_progress" } })
                + Block(new D { ["type"] = "response.output_text.delta", ["delta"] = Text, ["output_index"] = 0, ["item_id"] = "message" })
                + Block(new D { ["type"] = "response.completed", ["response"] = new D { ["id"] = "resp", ["model"] = "upstream",
                    ["status"] = "completed", ["output"] = new List<object?>(), ["usage"] = new D { ["input_tokens"] = 3, ["output_tokens"] = 2, ["total_tokens"] = 5 } } })
        });
    }

    private static IEnumerable<SseEvent> Prefix(ProtocolKind source)
    {
        var reader = new SseFrameReader();
        foreach (var frame in reader.Feed(Wire(source, false)))
            if (frame.Event is { } item && item.Data is IReadOnlyDictionary<string, object?> data)
            {
                if (source == ProtocolKind.Chat && ((IEnumerable<object?>)data["choices"]!).OfType<D>().Any(choice => choice.ContainsKey("finish_reason"))) yield break;
                if (data.GetValueOrDefault("type") is "message_delta" or "message_stop" or "response.completed") yield break;
                yield return item;
            }
    }

    private static string Block(object data) => "data: " + System.Text.Json.JsonSerializer.Serialize(data) + "\n\n";
    private static async IAsyncEnumerable<string> Lines(string wire)
    {
        yield return wire;
        await Task.CompletedTask;
    }
    private static async Task<List<SseFrame>> Collect(IAsyncEnumerable<SseFrame> frames)
    {
        var result = new List<SseFrame>();
        await foreach (var frame in frames) result.Add(frame);
        return result;
    }
}
