using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

[Collection("Protocol performance")]
public sealed class CanonicalContentNormalizationTests
{
    public static IEnumerable<object[]> LegacyCases()
    {
        yield return [false, "False"];
        yield return [new D { ["text"] = "scalar" }, "{\"text\":\"scalar\"}"];
        yield return [Blocks(new D { ["type"] = "file", ["file"] = new D { ["file_id"] = null, ["filename"] = "notes.md" } }),
            Blocks(new D { ["type"] = "file", ["file"] = new D { ["filename"] = "notes.md" } })];
    }

    [Theory]
    [MemberData(nameof(LegacyCases))]
    public void ExistingHistoryConfirmsPrimitiveAndNullFieldContract(object input, object expected)
    {
        var request = CanonicalModelMapper.FromRequestFields(
            "m", Blocks(new D { ["role"] = "user", ["content"] = input }),
            new List<object?>(), null, new D(), ProtocolKind.Messages, preserveWireValues: true);
        var (normalized, _) = ProtocolConverter.NormalizeFacadeCanonicalRequest(request, ProtocolKind.Messages, null);
        var content = Assert.Single(normalized.Messages).WireContent!.Value.Value;
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(content)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(content)}");
    }

    public static IEnumerable<object?[]> Cases()
    {
        yield return [null, ""];
        yield return ["hello", "hello"];
        yield return ["", ""];
        yield return [17, "17"];
        yield return [false, "False"];
        yield return [new D { ["text"] = "scalar" }, "{\"text\":\"scalar\"}"];
        yield return [new List<object?>(), new List<object?>()];
        yield return [new List<object?> { 17, null, "ignored" }, new List<object?>()];
        yield return [Blocks(new D { ["type"] = "text", ["text"] = 17 }), 17];
        yield return [Blocks(new D { ["type"] = "text" }), ""];
        yield return [Blocks(new D { ["type"] = "input_text", ["text"] = "hello", ["vendor"] = 9 }), "hello"];
        yield return [Blocks(new D { ["type"] = "output_text", ["text"] = "hello" }), "hello"];
        yield return [Blocks(new D { ["type"] = "text", ["text"] = "a" }, new D { ["type"] = "text", ["text"] = "b" }),
            Blocks(new D { ["type"] = "text", ["text"] = "a" }, new D { ["type"] = "text", ["text"] = "b" })];
        yield return [Blocks(new D { ["type"] = "image_url", ["image_url"] = new D
                { ["url"] = "image", ["detail"] = "original", ["vendor"] = 9 }, ["vendor"] = 17 }),
            Blocks(new D { ["type"] = "image_url", ["image_url"] = new D { ["url"] = "image", ["detail"] = "high" } })];
        yield return [Blocks(new D { ["type"] = "input_image", ["image_url"] = "image", ["detail"] = "original" }),
            Blocks(new D { ["type"] = "image_url", ["image_url"] = new D { ["url"] = "image", ["detail"] = "high" } })];
        yield return [Blocks(new D { ["type"] = "image_url", ["image_url"] = "not-an-object" }),
            Blocks(new D { ["type"] = "image_url", ["image_url"] = new D { ["url"] = "" } })];
        yield return [Blocks(new D { ["type"] = "file", ["file"] = new D
                { ["file_id"] = null, ["filename"] = "notes.md", ["vendor"] = 9 } }),
            Blocks(new D { ["type"] = "file", ["file"] = new D { ["filename"] = "notes.md" } })];
        yield return [Blocks(new D { ["type"] = "input_file", ["file_data"] = "data", ["file_url"] = "url", ["vendor"] = 9 }),
            Blocks(new D { ["type"] = "file", ["file"] = new D { ["file_data"] = "data", ["file_url"] = "url" } })];
        yield return [Blocks(new D { ["type"] = "vendor", ["payload"] = new D { ["ratio"] = 0.123456789012345678m } }),
            Blocks(new D { ["type"] = "vendor", ["payload"] = new D { ["ratio"] = 0.123456789012345678m } })];
        yield return [Blocks(new D { ["type"] = null, ["payload"] = 17 }), Blocks(new D { ["type"] = null, ["payload"] = 17 })];
        yield return [Blocks(new D { ["type"] = 9, ["payload"] = 17 }), Blocks(new D { ["type"] = 9, ["payload"] = 17 })];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TypedNormalizationKeepsExistingContentContract(object? input, object? expected)
    {
        var original = JsonSerializer.SerializeToNode(input);
        var parts = ProtocolConverter.ReadWireCanonicalContent(input);
        var actual = ProtocolConverter.NormalizeCanonicalHistoryContent(parts);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(actual)}");
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(input)));
    }

    [Fact]
    public void WireReaderPopulatesTypedFieldsWithoutJsonDomExtensions()
    {
        var raw = new D { ["type"] = "image_url", ["image_url"] = new D { ["url"] = "image", ["detail"] = "high" },
            ["vendor"] = new D { ["flag"] = true } };
        var part = Assert.Single(ProtocolConverter.ReadWireCanonicalContent(Blocks(raw)));
        Assert.Equal("image_url", part.Type);
        Assert.Equal("image", part.ImageUrl);
        Assert.Equal("high", part.Detail);
        Assert.Null(part.ExtensionData);
        Assert.Same(raw, part.WirePart!.Value.Value);
        Assert.DoesNotContain(JsonSerializerOptions.Default.GetTypeInfo(typeof(CanonicalContentPart)).Properties,
            property => property.Name.StartsWith("Wire", StringComparison.Ordinal));
    }

    [Fact]
    public void LargeUnknownPayloadAvoidsJsonDomCopies()
    {
        var text = new string('x', 500_000);
        var input = Blocks(new D { ["type"] = "vendor", ["payload"] = new D { ["text"] = text } });
        for (var index = 0; index < 2; index++) _ = Normalize();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var output = Normalize();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated <= 64 * 1024L, $"Content normalization allocated {allocated:N0} bytes.");
        var block = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(output)));
        Assert.Same(text, Assert.IsType<D>(block["payload"])["text"]);
        GC.KeepAlive(output);

        object? Normalize() => ProtocolConverter.NormalizeCanonicalHistoryContent(ProtocolConverter.ReadWireCanonicalContent(input));
    }

    private static List<object?> Blocks(params D[] blocks) => blocks.Cast<object?>().ToList();
}
