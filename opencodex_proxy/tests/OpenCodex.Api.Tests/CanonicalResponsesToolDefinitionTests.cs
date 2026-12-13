using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalResponsesToolDefinitionTests
{
    [Theory]
    [InlineData("{}", "[]")]
    [InlineData("""{"tools":[null,17,false]}""", "[]")]
    [InlineData("""{"tools":[{"type":"function","name":"lookup","description":"desc","parameters":{"type":"object"},"strict":false}]}""",
        """[{"name":"lookup","description":"desc","parameters":{"type":"object"},"native_type":"function","raw":{"type":"function","name":"lookup","description":"desc","parameters":{"type":"object"},"strict":false},"strict":false}]""")]
    [InlineData("""{"tools":[{"name":17}]}""",
        """[{"name":17,"description":"","parameters":{},"native_type":"function","raw":{"name":17}}]""")]
    [InlineData("""{"tools":[{"type":"function","name":""}]}""", "[]")]
    [InlineData("""{"tools":[{"type":"namespace","name":"alpha","description":"group","tools":[{"type":"function","name":"lookup","parameters":{}}]}]}""",
        """[{"name":"alpha__lookup","description":"","parameters":{},"native_type":"function","raw":{"type":"function","name":"lookup","parameters":{}},"namespace":"alpha","namespace_description":"group"}]""")]
    [InlineData("""{"tools":[{"type":"namespace","name":"alpha","tools":[{"type":"namespace","name":"beta","tools":[{"type":"function","name":"lookup"}]}]}]}""",
        """[{"name":"alpha__beta__lookup","description":"","parameters":{},"native_type":"function","raw":{"type":"function","name":"lookup"},"namespace":"alpha"}]""")]
    [InlineData("""{"tools":[{"type":"function","name":"lookup","description":"first"},{"type":"function","name":"lookup","description":"second"}]}""",
        """[{"name":"lookup","description":"first","parameters":{},"native_type":"function","raw":{"type":"function","name":"lookup","description":"first"}}]""")]
    [InlineData("""{"tools":[{"type":"function","name":"lookup"}],"input":[{"type":"additional_tools","tools":[{"type":"function","name":"lookup","description":"second"},{"type":"function","name":"extra"}]}]}""",
        """[{"name":"lookup","description":"","parameters":{},"native_type":"function","raw":{"type":"function","name":"lookup"}},{"name":"extra","description":"","parameters":{},"native_type":"function","raw":{"type":"function","name":"extra"}}]""")]
    [InlineData("""{"input":[{"type":"tool_search_output","tools":[{"type":"function","name":"extra"}]}]}""",
        """[{"name":"extra","description":"","parameters":{},"native_type":"function","raw":{"type":"function","name":"extra"}}]""")]
    [InlineData("""{"tools":[{"type":"mcp","server_label":"weather","server_url":"https://mcp.test","require_approval":false}]}""",
        """[{"name":"weather","description":"","parameters":{},"native_type":"mcp","mcp_kind":"remote","mcp_dialect":"responses","server_label":"weather","raw":{"type":"mcp","server_label":"weather","server_url":"https://mcp.test","require_approval":false},"server_url":"https://mcp.test","require_approval":false}]""")]
    [InlineData("""{"tools":[{"type":"custom","name":"exec-tool","format":{"type":"text"}}]}""",
        """[{"name":"exec_tool","description":"Wrapped Responses tool: custom","parameters":{"type":"object","properties":{"input":{"type":"string","description":"Freeform text input for this custom tool."}},"required":["input"],"additionalProperties":false},"native_type":"custom","compat":{},"raw":{"type":"custom","name":"exec-tool","format":{"type":"text"}}}]""")]
    [InlineData("""{"tools":[{"type":"function","name":"lookup","strict":null,"defer_loading":false,"allowed_callers":[]}]}""",
        """[{"name":"lookup","description":"","parameters":{},"native_type":"function","raw":{"type":"function","name":"lookup","strict":null,"defer_loading":false,"allowed_callers":[]},"defer_loading":false,"allowed_callers":[]}]""")]
    public void ResponsesDeclarationsKeepCompleteShape(string inputJson, string expectedJson)
    {
        var input = Assert.IsType<D>(ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(inputJson)));
        var before = JsonSerializer.Serialize(input);
        var tools = ProtocolConverter.ReadCanonicalResponsesRequestTools(input, null);

        CanonicalToolAssertions.CompleteFields(expectedJson, tools);
        Assert.Equal(before, JsonSerializer.Serialize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(17)]
    public void McpLabelKeepsExistingError(object? label)
    {
        var input = new D { ["tools"] = new List<object?> { new D { ["type"] = "mcp", ["server_label"] = label } } };
        var error = Assert.Throws<BadRequestException>(() => ProtocolConverter.ReadCanonicalResponsesRequestTools(input, null));
        Assert.Equal("Responses native MCP tool requires server_label", error.Message);
    }

    [Fact]
    public void FunctionSchemaReferenceAndRawSnapshotStayDistinct()
    {
        var schema = new D { ["ratio"] = 0.123456789012345678m };
        var declaration = new D { ["type"] = "function", ["name"] = "lookup", ["parameters"] = schema };
        var input = new D { ["tools"] = new List<object?> { declaration } };
        var tool = Assert.Single(ProtocolConverter.ReadCanonicalResponsesRequestTools(input, null));
        var raw = Assert.IsType<D>(tool.WireExtensionData!["raw"]);

        Assert.Same(schema, tool.WireInputSchema!.Value.Value);
        Assert.NotSame(declaration, raw);
        Assert.NotSame(schema, raw["parameters"]);
        Assert.Equal(0.123456789012345678m, Assert.IsType<D>(raw["parameters"])["ratio"]);
    }

    [Fact]
    public void NativeShellKeepsNameAndCommandSchema()
    {
        var input = new D { ["tools"] = new List<object?> { new D { ["type"] = "local_shell", ["name"] = "run-cmd" } } };
        var tool = Assert.Single(ProtocolConverter.ReadCanonicalResponsesRequestTools(input, null));
        var schema = Assert.IsType<D>(tool.WireInputSchema!.Value.Value);
        Assert.Equal("run_cmd", tool.WireName!.Value.Value);
        Assert.Equal("local_shell", tool.NativeType);
        Assert.Equal("cmd", Assert.Single(Assert.IsType<List<object?>>(schema["required"])));
        Assert.Equal("string", Assert.IsType<D>(Assert.IsType<D>(schema["properties"])["cmd"])["type"]);
    }
}
