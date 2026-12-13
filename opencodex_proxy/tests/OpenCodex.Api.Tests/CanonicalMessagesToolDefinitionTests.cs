using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalMessagesToolDefinitionTests
{
    [Theory]
    [InlineData("null", "[]")]
    [InlineData("[]", "[]")]
    [InlineData("[null,17,false]", "[]")]
    [InlineData("""[{"name":"lookup","description":"desc","input_schema":{"type":"object"}}]""",
        """[{"name":"lookup","description":"desc","parameters":{"type":"object"},"native_type":"function"}]""")]
    [InlineData("""[{"name":17,"description":false,"input_schema":17}]""",
        """[{"name":17,"description":false,"parameters":17,"native_type":"function"}]""")]
    [InlineData("""[{"name":"lookup"},{"name":"lookup"}]""",
        """[{"name":"lookup","description":"","parameters":{},"native_type":"function"},{"name":"lookup","description":"","parameters":{},"native_type":"function"}]""")]
    [InlineData("""[{"name":"alpha__lookup"}]""",
        """[{"name":"alpha__lookup","description":"","parameters":{},"native_type":"function"}]""")]
    [InlineData("""[{"type":"mcp_toolset","mcp_server_name":"weather","default_config":{"enabled":false},"configs":{"lookup":{"enabled":true}}}]""",
        """[{"name":"weather","description":"","parameters":{},"native_type":"mcp","mcp_kind":"remote","mcp_dialect":"anthropic","mcp_server_name":"weather","server_label":"weather","raw":{"type":"mcp_toolset","mcp_server_name":"weather","default_config":{"enabled":false},"configs":{"lookup":{"enabled":true}}},"default_config":{"enabled":false},"configs":{"lookup":{"enabled":true}}}]""")]
    [InlineData("""[{"type":"mcp_toolset"}]""",
        """[{"name":"","description":"","parameters":{},"native_type":"mcp","mcp_kind":"remote","mcp_dialect":"anthropic","mcp_server_name":"","server_label":"","raw":{"type":"mcp_toolset"}}]""")]
    public void MessagesDeclarationsKeepCompleteShape(string inputJson, string expectedJson)
    {
        var input = ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(inputJson));
        var before = JsonSerializer.Serialize(input);
        var tools = ProtocolConverter.ReadCanonicalMessagesRequestTools(input, null);

        CanonicalToolAssertions.CompleteFields(expectedJson, tools);
        Assert.Equal(before, JsonSerializer.Serialize(input));
    }

    [Theory]
    [InlineData("weather", true)]
    [InlineData("Weather", false)]
    public void ServerMatchingKeepsLastValueOrdinalAndConfiguration(string serverName, bool matches)
    {
        var toolset = new D { ["type"] = "mcp_toolset", ["mcp_server_name"] = "weather" };
        var server = new D
        {
            ["name"] = serverName, ["url"] = "new", ["authorization_token"] = "token", ["vendor"] = 17,
            ["tool_configuration"] = new D { ["enabled"] = false, ["allowed_tools"] = new List<object?> { "lookup" } }
        };
        var servers = new List<object?> { null, 17, new D { ["name"] = serverName, ["url"] = "old" }, server };
        var before = JsonSerializer.Serialize(servers);
        var tool = Assert.Single(ProtocolConverter.ReadCanonicalMessagesRequestTools(
            new List<object?> { toolset }, servers));
        var metadata = tool.WireExtensionData!;

        Assert.Equal(matches, metadata.ContainsKey("mcp_server"));
        if (matches)
        {
            Assert.Equal("new", metadata["server_url"]);
            Assert.Equal("token", metadata["authorization"]);
            Assert.Equal(false, metadata["mcp_server_enabled"]);
            Assert.Equal("lookup", Assert.Single(Assert.IsType<List<object?>>(metadata["allowed_tools"])));
            Assert.NotSame(server, metadata["mcp_server"]);
            Assert.Equal(17, Assert.IsType<D>(metadata["mcp_server"])["vendor"]);
        }
        Assert.Equal(before, JsonSerializer.Serialize(servers));
    }

    [Fact]
    public void OrdinarySchemaIsIsolatedAndKeepsPrecision()
    {
        var schema = new D { ["ratio"] = 0.123456789012345678m };
        var input = new List<object?> { new D { ["name"] = "lookup", ["input_schema"] = schema } };
        var tool = Assert.Single(ProtocolConverter.ReadCanonicalMessagesRequestTools(input, null));
        var actual = Assert.IsType<D>(tool.WireInputSchema!.Value.Value);

        Assert.NotSame(schema, actual);
        Assert.Equal(0.123456789012345678m, actual["ratio"]);
        schema["ratio"] = 17;
        Assert.Equal(0.123456789012345678m, actual["ratio"]);
    }
}
