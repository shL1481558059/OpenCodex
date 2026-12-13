using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalSystemHistoryTests
{
    public static IEnumerable<object[]> MergeCases()
    {
        yield return [Rows(), Rows()];
        yield return [Rows(Message("system", "")), Rows()];
        yield return [Rows(Message("system", "first"), Message("user", "hello"), Message("system", "second")),
            Rows(Message("system", "first\n\nsecond"), Message("user", "hello"))];
        yield return [Rows(Message("developer", "keep"), Message("system", "system")),
            Rows(Message("system", "system"), Message("developer", "keep"))];
        yield return [Rows(Message("system", 0), Message("user", "hello")), Rows(Message("system", "0"), Message("user", "hello"))];
        yield return [Rows(Message("system", new List<object?> { new D { ["type"] = "text", ["text"] = "text" } })),
            Rows(Message("system", "text"))];
        yield return [Rows(new D { ["role"] = "system", ["content"] = "system", ["vendor"] = 17 }),
            Rows(Message("system", "system"))];
    }

    [Theory]
    [MemberData(nameof(MergeCases))]
    public void MergeKeepsExistingSystemContract(List<object?> input, List<object?> expected)
    {
        var original = JsonSerializer.SerializeToNode(input);
        var actual = ProtocolConverter.MergeSystemMessages(input);
        AssertEqual(expected, actual);
        var typed = CanonicalModelMapper.ReadRequestMessages(input, preserveWireValues: true);
        AssertEqual(actual, Project(ProtocolConverter.MergeCanonicalSystemMessages(typed)));
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(input)));
    }

    [Theory]
    [InlineData("", "", "")]
    [InlineData("", "next", "next")]
    [InlineData("first", "next", "first\n\nnext")]
    [InlineData("next", "next", "next\n\nnext")]
    public void AppendKeepsExistingTextAndDuplicateInstruction(string content, string instruction, string expected)
    {
        var input = Rows(Message("system", content), Message("user", "hello"));
        var output = ProtocolConverter.AppendSystemInstruction(input, instruction);
        var typed = CanonicalModelMapper.ReadRequestMessages(input, preserveWireValues: true);
        var typedOutput = ProtocolConverter.AppendCanonicalSystemInstruction(typed, instruction);
        AssertEqual(output, Project(typedOutput));
        Assert.Equal(expected, Assert.IsType<D>(output[0])["content"]);
        if (instruction.Length == 0)
        {
            Assert.Same(input, output);
            Assert.Same(typed, typedOutput);
        }
    }

    [Fact]
    public void AppendExistingSystemDetachesNestedHistory()
    {
        var input = Rows(Message("system", "first"), Message("user", new List<object?> { new D { ["type"] = "text", ["text"] = "old" } }));
        var output = ProtocolConverter.AppendSystemInstruction(input, "next");
        var body = Assert.IsType<List<object?>>(Assert.IsType<D>(output[1])["content"]);
        Assert.IsType<D>(body[0])["text"] = "changed";
        var original = Assert.IsType<List<object?>>(Assert.IsType<D>(input[1])["content"]);
        Assert.Equal("old", Assert.IsType<D>(original[0])["text"]);
        var typed = CanonicalModelMapper.ReadRequestMessages(input, preserveWireValues: true);
        var typedOutput = Project(ProtocolConverter.AppendCanonicalSystemInstruction(typed, "next"));
        var typedBody = Assert.IsType<List<object?>>(Assert.IsType<D>(typedOutput[1])["content"]);
        Assert.IsType<D>(typedBody[0])["text"] = "changed";
        Assert.Equal("old", Assert.IsType<D>(original[0])["text"]);
    }

    [Fact]
    public void AppendWithoutLeadingSystemKeepsOriginalHistoryReference()
    {
        var first = Message("user", "hello");
        var input = Rows(first);
        var output = ProtocolConverter.AppendSystemInstruction(input, "next");
        Assert.Equal("system", Assert.IsType<D>(output[0])["role"]);
        Assert.Same(first, output[1]);
        var typed = CanonicalModelMapper.ReadRequestMessages(input, preserveWireValues: true);
        var typedOutput = ProtocolConverter.AppendCanonicalSystemInstruction(typed, "next");
        Assert.Same(typed[0], typedOutput[1]);
    }

    [Fact]
    public void AppendWithSystemKeepsOpaqueEntriesAndDetachesObjects()
    {
        var user = Message("user", "hello");
        var input = new List<object?> { Message("system", "first"), null, 17, user };
        var output = ProtocolConverter.AppendSystemInstruction(input, "next");
        Assert.Equal(4, output.Count);
        Assert.Null(output[1]);
        Assert.Equal(17, output[2]);
        Assert.NotSame(user, output[3]);
        Assert.Equal("first\n\nnext", Assert.IsType<D>(output[0])["content"]);
    }

    [Fact]
    public void AppendWithoutSystemKeepsOpaqueAndObjectEntries()
    {
        var user = Message("user", "hello");
        var input = new List<object?> { 17, null, user };
        var output = ProtocolConverter.AppendSystemInstruction(input, "next");
        Assert.Equal(4, output.Count);
        Assert.Equal(17, output[1]);
        Assert.Null(output[2]);
        Assert.Same(user, output[3]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CombinedHistoryKeepsSystemOrderAndPlanMode(bool planMode)
    {
        var input = Rows(Message("system", "first"), Message("user", "hello"), Message("system", "second"));
        var typed = CanonicalModelMapper.ReadRequestMessages(input, preserveWireValues: true);
        var output = Project(ProtocolConverter.NormalizeCanonicalRequestHistory(typed, planMode));
        Assert.Equal(2, output.Count);
        var text = Assert.IsType<string>(Assert.IsType<D>(output[0])["content"]);
        if (planMode)
        {
            Assert.StartsWith("first\n\nsecond\n\n", text, StringComparison.Ordinal);
            Assert.Contains("<proposed_plan>", text, StringComparison.Ordinal);
        }
        else Assert.Equal("first\n\nsecond", text);
        Assert.Equal("hello", Assert.IsType<D>(output[1])["content"]);
    }

    [Fact]
    public void PlanModeKeepsExistingRepeatedAppendBehavior()
    {
        var input = CanonicalModelMapper.ReadRequestMessages(Rows(Message("user", "hello")), preserveWireValues: true);
        var first = ProtocolConverter.NormalizeCanonicalRequestHistory(input, true);
        var once = Assert.IsType<string>(Assert.IsType<D>(Project(first)[0])["content"]);
        var second = ProtocolConverter.NormalizeCanonicalRequestHistory(first, true);
        var twice = Assert.IsType<string>(Assert.IsType<D>(Project(second)[0])["content"]);
        Assert.Equal(once + "\n\n" + once, twice);
    }

    private static D Message(string role, object? content) => new() { ["role"] = role, ["content"] = content };
    private static List<object?> Rows(params D[] messages) => messages.Cast<object?>().ToList();
    private static List<object?> Project(IEnumerable<CanonicalMessage> messages) =>
        messages.Select(ProtocolConverter.ProjectCanonicalRequestMessage).Cast<object?>().ToList();
    private static void AssertEqual(object expected, object actual) =>
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
}
