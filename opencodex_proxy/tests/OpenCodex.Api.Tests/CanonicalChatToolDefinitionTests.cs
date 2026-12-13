using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalChatToolDefinitionTests
{
    [Theory]
    [InlineData("null", "[]")]
    [InlineData("[]", "[]")]
    [InlineData("{}", "[]")]
    [InlineData("\"value\"", "[]")]
    [InlineData("[null,17,false]", "[]")]
    [InlineData("""[{"type":"function","function":{"name":"lookup","description":"desc","parameters":{"type":"object"}}}]""",
        """[{"name":"lookup","description":"desc","parameters":{"type":"object"},"native_type":"function"}]""")]
    [InlineData("""[{"name":"alpha.lookup","parameters":{}}]""",
        """[{"name":"alpha__lookup","description":"","parameters":{},"native_type":"function","namespace":"alpha"}]""")]
    [InlineData("""[{"name":"alpha__lookup"}]""",
        """[{"name":"alpha__lookup","description":"","parameters":{},"native_type":"function","namespace":"alpha"}]""")]
    [InlineData("""[{"name":17,"description":false,"parameters":17}]""",
        """[{"name":"17","description":false,"parameters":17,"native_type":"function"}]""")]
    [InlineData("""[{"type":"function","function":17}]""",
        """[{"name":"","description":"","parameters":{},"native_type":"function"}]""")]
    [InlineData("""[{"name":"lookup"},{"name":"lookup"}]""",
        """[{"name":"lookup","description":"","parameters":{},"native_type":"function"},{"name":"lookup","description":"","parameters":{},"native_type":"function"}]""")]
    public void ChatDeclarationsKeepCompleteShape(string inputJson, string expectedJson)
    {
        var input = ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(inputJson));
        var before = JsonSerializer.Serialize(input);
        var tools = ProtocolConverter.ReadCanonicalChatRequestTools(input, null);

        CanonicalToolAssertions.CompleteFields(expectedJson, tools);
        Assert.Equal(before, JsonSerializer.Serialize(input));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyPatchPromptKeepsFlagAndCompatIsolation(bool enabled)
    {
        var compat = new D { ["enable_apply_patch_prompt_compat"] = enabled };
        var input = new List<object?> { new D { ["name"] = "apply-patch", ["description"] = "original" } };
        var tool = Assert.Single(ProtocolConverter.ReadCanonicalChatRequestTools(input, compat));
        var metadata = tool.WireExtensionData!;

        Assert.Equal("apply-patch", tool.WireName!.Value.Value);
        Assert.Equal("apply_patch", tool.NativeType);
        Assert.NotSame(compat, metadata["compat"]);
        Assert.Equal(enabled, Assert.IsType<D>(metadata["compat"])["enable_apply_patch_prompt_compat"]);
        if (enabled)
        {
            var description = Assert.IsType<string>(metadata["description"]);
            Assert.StartsWith("Apply file edits using patch text only.", description);
            Assert.Contains("The '@@' line must contain only '@@'.", description, StringComparison.Ordinal);
        }
        else Assert.Equal("original", metadata["description"]);
        Assert.Equal("original", Assert.IsType<D>(Assert.Single(input))["description"]);
    }

    [Fact]
    public void ParametersKeepReferenceAndPrecision()
    {
        var schema = new D { ["ratio"] = 0.123456789012345678m };
        var input = new List<object?> { new D { ["name"] = "lookup", ["parameters"] = schema } };
        var tool = Assert.Single(ProtocolConverter.ReadCanonicalChatRequestTools(input, null));

        Assert.Same(schema, tool.WireInputSchema!.Value.Value);
        Assert.Equal(0.123456789012345678m, Assert.IsType<D>(tool.WireInputSchema!.Value.Value)["ratio"]);
    }
}
