using OpenCodex.ProtocolConversion.Models;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalToolOutputFieldsTests
{
    /// <summary>固定公开类型读取与原局部工具字段往返的完整 JSON 与严格字段规则。</summary>
    [Theory]
    [InlineData("function", false)]
    [InlineData("function", true)]
    [InlineData("custom", false)]
    [InlineData("custom", true)]
    public void StrictTypedReadKeepsLocalFieldContract(string type, bool wire)
    {
        var schema = new D { ["ratio"] = 0.123456789012345678m };
        var metadata = new D { ["description"] = "desc", ["vendor"] = new D { ["flag"] = true } };
        var tool = wire
            ? CanonicalModelMapper.CreateRequestToolDefinition("alpha__nested__lookup", type, schema,
                new D(metadata) { ["namespace"] = "alpha", ["native_type"] = type }, preserveWireValues: true)
            : new CanonicalToolDefinition { Name = "nested__lookup", Namespace = "alpha", Type = type,
                InputSchema = ProtocolJson.ToElement(schema),
                ExtensionData = metadata.ToDictionary(pair => pair.Key, pair => ProtocolJson.ToElement(pair.Value)) };
        var expected = Assert.Single(CanonicalModelMapper.ReadTools(
            CanonicalModelMapper.WriteTools(new List<CanonicalToolDefinition> { tool }), preserveWireValues: false));
        var actual = Assert.Single(CanonicalModelMapper.ReadTools(
            new List<CanonicalToolDefinition> { tool }, preserveWireValues: false));
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)));
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(Output(expected)), JsonSerializer.SerializeToNode(Output(actual))));
        Assert.Equal("nested__lookup", actual.Name);
        Assert.Equal("alpha", actual.Namespace);
        Assert.Null(actual.WireName);
        Assert.Null(actual.WireInputSchema);
        Assert.True(actual.InputSchema.HasValue);
        Assert.True(actual.ExtensionData!["vendor"].GetProperty("flag").GetBoolean());
    }

    /// <summary>精确保持旧声明字段往返的身份/元数据，移除生产往返后仍用类型准备。</summary>
    [Theory]
    [InlineData("function", false)]
    [InlineData("function", true)]
    [InlineData("custom", false)]
    [InlineData("custom", true)]
    public void DirectPreparationKeepsLegacyPlanFields(string type, bool wire)
    {
        var schema = new D { ["ratio"] = 0.123456789012345678m };
        var metadata = new D { ["description"] = "desc", ["vendor"] = new D { ["flag"] = true } };
        var tool = wire
            ? CanonicalModelMapper.CreateRequestToolDefinition("alpha__nested__lookup", type, schema,
                new D(metadata) { ["namespace"] = "alpha", ["native_type"] = type }, preserveWireValues: true)
            : new CanonicalToolDefinition { Name = "nested__lookup", Namespace = "alpha", Type = type,
                InputSchema = ProtocolJson.ToElement(schema),
                ExtensionData = metadata.ToDictionary(pair => pair.Key, pair => ProtocolJson.ToElement(pair.Value)) };
        var legacy = Assert.Single(CanonicalModelMapper.ReadTools(
            CanonicalModelMapper.WriteTools(new List<CanonicalToolDefinition> { tool }), preserveWireValues: true));
        var prepared = CanonicalModelMapper.PrepareFacadeToolDefinition(tool);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(Output(legacy)), JsonSerializer.SerializeToNode(Output(prepared))));
        Assert.Equal(legacy.Name, prepared.Name);
        Assert.Equal(legacy.Namespace, prepared.Namespace);
        Assert.Equal(legacy.NativeType, prepared.NativeType);
        Assert.Equal(legacy.WireName, prepared.WireName);
        if (wire) Assert.Same(schema, prepared.WireInputSchema!.Value.Value);
    }

    [Theory]
    [InlineData("function", false)]
    [InlineData("function", true)]
    [InlineData("custom", false)]
    [InlineData("custom", true)]
    public void FacadeToolPreparationKeepsCompleteOutput(string type, bool hasRaw)
    {
        var extensions = new Dictionary<string, JsonElement>
        {
            ["description"] = ProtocolJson.ToElement("edited"), ["vendor"] = ProtocolJson.ToElement(new D { ["flag"] = true })
        };
        if (hasRaw) extensions["raw"] = ProtocolJson.ToElement(new D { ["name"] = "old", ["type"] = "old" });
        var tool = new CanonicalToolDefinition
        {
            Name = "lookup", Namespace = "alpha", Type = type, ExtensionData = extensions,
            InputSchema = ProtocolJson.ToElement(new D { ["ratio"] = 0.123456789012345678m })
        };
        var expected = Output(tool);
        var prepared = CanonicalModelMapper.PrepareFacadeToolDefinition(tool);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(Output(prepared))));
        Assert.NotSame(tool, prepared);
        Assert.Equal("lookup", prepared.Name);
        Assert.Equal("alpha", prepared.Namespace);
        Assert.DoesNotContain("Wire", JsonSerializer.Serialize(prepared), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("function", false)]
    [InlineData("function", true)]
    [InlineData("custom", false)]
    [InlineData("custom", true)]
    public void PublicFieldsKeepAuthorityOverRaw(string type, bool hasRaw)
    {
        var schema = ProtocolJson.ToElement(new D { ["ratio"] = 0.123456789012345678m });
        var raw = ProtocolJson.ToElement(new D
        {
            ["name"] = "old", ["type"] = "old_type", ["parameters"] = new D { ["old"] = true }, ["vendor"] = 17
        });
        var extensions = new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["description"] = ProtocolJson.ToElement("edited"), ["strict"] = ProtocolJson.ToElement(false)
        };
        if (hasRaw) extensions["raw"] = raw;
        var tool = new CanonicalToolDefinition
        {
            Name = "lookup", Type = type, Namespace = "alpha", InputSchema = schema, ExtensionData = extensions
        };
        var output = Output(tool);

        Assert.Equal("alpha__lookup", output["name"]);
        Assert.Equal(type, output["type"]);
        Assert.Equal(type, output["native_type"]);
        Assert.Equal(0.12345678901234568d, Assert.IsType<double>(Assert.IsType<D>(output["parameters"])["ratio"]));
        Assert.Equal(hasRaw || type != "function", output.ContainsKey("raw"));
        if (output.TryGetValue("raw", out var rawValue))
        {
            var declaration = Assert.IsType<D>(rawValue);
            Assert.Equal("lookup", declaration["name"]);
            Assert.Equal(type, declaration["type"]);
            Assert.Equal("edited", declaration["description"]);
            Assert.Equal(false, declaration["strict"]);
            if (type == "function")
                Assert.Equal(0.12345678901234568d, Assert.IsType<double>(Assert.IsType<D>(declaration["parameters"])["ratio"]));
            else if (hasRaw) Assert.True(Assert.IsType<D>(declaration["parameters"])["old"] is true);
            if (hasRaw) Assert.Equal(17, declaration["vendor"]);
        }
        Assert.Equal("old", raw.GetProperty("name").GetString());
        Assert.Equal("old_type", raw.GetProperty("type").GetString());
    }

    [Fact]
    public void WireMetadataKeepsStructuralOverridesAndRawReference()
    {
        var raw = new D { ["type"] = "vendor", ["name"] = "raw" };
        var tool = new CanonicalToolDefinition
        {
            Name = "typed", Type = "function", Namespace = "typed_namespace", NativeType = "function",
            WireName = new("wire"), WireType = new("function"), WireInputSchema = new(new D()),
            WireExtensionData = new D
            {
                ["name"] = 17, ["type"] = "custom", ["namespace"] = false,
                ["native_type"] = "mcp", ["parameters"] = false, ["raw"] = raw
            }
        };
        var output = Output(tool);

        Assert.Equal(17, output["name"]);
        Assert.Equal("custom", output["type"]);
        Assert.Equal(false, output["namespace"]);
        Assert.Equal("mcp", output["native_type"]);
        Assert.Equal(false, output["parameters"]);
        Assert.Same(raw, output["raw"]);
        Assert.Equal("raw", raw["name"]);
    }

    [Fact]
    public void PublicExtensionsCannotOverrideStructuralFields()
    {
        var tool = new CanonicalToolDefinition
        {
            Name = "lookup", Type = "function", Namespace = "alpha", NativeType = "function",
            InputSchema = ProtocolJson.ToElement(new D()),
            ExtensionData = new()
            {
                ["name"] = ProtocolJson.ToElement("ignored"), ["type"] = ProtocolJson.ToElement("ignored"),
                ["namespace"] = ProtocolJson.ToElement("ignored"), ["native_type"] = ProtocolJson.ToElement("ignored"),
                ["parameters"] = ProtocolJson.ToElement(false)
            }
        };
        var output = Output(tool);

        Assert.Equal("alpha__lookup", output["name"]);
        Assert.Equal("function", output["type"]);
        Assert.Equal("alpha", output["namespace"]);
        Assert.Equal("function", output["native_type"]);
        Assert.Empty(Assert.IsType<D>(output["parameters"]));
    }

    [Fact]
    public void ExplicitNullWireFieldsDoNotUsePublicDefaults()
    {
        var tool = new CanonicalToolDefinition
        {
            Name = "typed", Type = "function", InputSchema = ProtocolJson.ToElement(new D()),
            WireName = new(null), WireType = new(null), WireInputSchema = new(null)
        };
        var output = Output(tool);
        Assert.Null(output["name"]);
        Assert.Null(output["type"]);
        Assert.Null(output["parameters"]);
        Assert.Equal("function", output["native_type"]);
    }

    private static D Output(CanonicalToolDefinition tool) =>
        Assert.IsType<D>(Assert.Single(CanonicalModelMapper.WriteTools(new List<CanonicalToolDefinition> { tool })));
}
