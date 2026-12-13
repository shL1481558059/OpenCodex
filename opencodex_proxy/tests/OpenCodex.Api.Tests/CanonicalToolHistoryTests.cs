using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

[Collection("Protocol performance")]
public sealed class CanonicalToolHistoryTests
{
    public static IEnumerable<object[]> Cases()
    {
        yield return [Rows(Thought("before"), Text("answer"), Invoke("one"), Result("one"))];
        yield return [Rows(Text("answer"), Thought("after"), Text("next", "user"))];
        yield return [Rows(Thought("drop"), Text("user", "user"))];
        yield return [Rows(Text("user", "user"), Thought("drop"))];
        yield return [Rows(Invoke("one", "first"), Invoke("two", "discarded"), Result("one"), Result("two"))];
        yield return [Rows(Text("answer"), Invoke("one", "reason"), Result("one"))];
        yield return [Rows(Result("orphan"), Invoke("one"), Result("one"))];
        yield return [Rows(Invoke("one"), Invoke("two"), Result("one"))];
        yield return [Rows(Invoke("one"), Text("boundary", "user"), Result("one"))];
        yield return [Rows(Invoke("one"), Invoke("two"), Result("one"), Result("one"))];
        yield return [Rows(Invoke("one"), Invoke("one"))];
        yield return [Rows(Invoke(9), Result("9"))];
        yield return [Rows(Invoke(null), Result("none"))];
        yield return [Rows(Thought("a", Signed("a")), Thought("b", Signed("b")), Invoke("one"), Result("one"))];
        yield return [Rows(Text("answer", thinking: "invalid"), Thought("source", Signed("source")))];
        yield return [Rows(Text("answer", thinking: Signed("target")), Thought("source", "invalid"))];
        yield return [Rows(new D { ["role"] = "assistant", ["content"] = "answer",
            ["vendor"] = new D { ["ratio"] = 0.123456789012345678m } }, Invoke("one"), Result("one"))];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TypedHistoryKeepsFullLegacyResult(List<object?> input)
    {
        var original = JsonSerializer.SerializeToNode(input);
        var legacy = ProtocolConverter.NormalizeChatToolHistory(input);
        var typed = Normalize(input);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(legacy), JsonSerializer.SerializeToNode(typed)),
            $"Expected: {JsonSerializer.Serialize(legacy)}\nActual: {JsonSerializer.Serialize(typed)}");
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(input)));
    }

    [Fact]
    public void LargeUnknownMessageExtensionAvoidsJsonDomCopies()
    {
        var text = new string('x', 500_000);
        var input = Rows(new D { ["role"] = "assistant", ["content"] = "answer",
            ["vendor"] = new D { ["text"] = text } }, Invoke("one"), Result("one"));
        for (var index = 0; index < 2; index++) _ = Normalize(input);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var output = Normalize(input);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated <= 64 * 1024L, $"History normalization allocated {allocated:N0} bytes.");
        var message = Assert.IsType<D>(output[0]);
        Assert.Same(text, Assert.IsType<D>(message["vendor"])["text"]);
        GC.KeepAlive(output);
    }

    private static List<object?> Normalize(List<object?> input)
    {
        var request = CanonicalModelMapper.FromRequestFields("m", input, new List<object?>(), null, new D(),
            null, preserveWireValues: true);
        return ProtocolConverter.NormalizeCanonicalToolHistory(request.Messages)
            .Select(ProtocolConverter.ProjectCanonicalRequestMessage).Cast<object?>().ToList();
    }

    private static List<object?> Rows(params D[] messages) => messages.Cast<object?>().ToList();
    private static D Text(string text, string role = "assistant", string? thinking = null)
    {
        var message = new D { ["role"] = role, ["content"] = text };
        if (thinking is not null) message["anthropic_thinking_encrypted"] = thinking;
        return message;
    }
    private static D Thought(string text, string? thinking = null)
    {
        var message = Text("", thinking: thinking);
        message["reasoning_content"] = text;
        return message;
    }
    private static D Invoke(object? id, string? reasoning = null)
    {
        var message = new D
        {
            ["role"] = "assistant", ["content"] = "",
            ["tool_calls"] = new List<object?> { new D
                { ["id"] = id, ["type"] = "function", ["function"] = new D { ["name"] = "lookup", ["arguments"] = "{}" } } }
        };
        if (reasoning is not null) message["reasoning_content"] = reasoning;
        return message;
    }
    private static D Result(string id) => new() { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = "result" };
    private static string Signed(string text) => ProtocolConverter.EncodeAnthropicThinkingBlocks(
        [new D { ["type"] = "thinking", ["thinking"] = text, ["signature"] = "sig" }]);
}
