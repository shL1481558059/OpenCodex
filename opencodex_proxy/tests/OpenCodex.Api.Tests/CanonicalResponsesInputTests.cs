using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalResponsesInputTests
{
    /// <summary>
    /// 固定输入项生成的完整字段，不以两个共享实现的入口互相对照替代行为契约。
    /// </summary>
    [Theory]
    [InlineData("null", "[]")]
    [InlineData("17", "[]")]
    [InlineData("false", "[]")]
    [InlineData("\"hello\"", """[{"role":"user","content":"hello"}]""")]
    [InlineData("""{"type":"additional_tools","tools":[]}""", "[]")]
    [InlineData("""{"type":"tool_search_call","execution":"server","id":"one","arguments":{}}""", "[]")]
    [InlineData("""{"type":"function_call","call_id":7,"name":"lookup","arguments":{"x":1}}""",
        """[{"role":"assistant","content":"","tool_calls":[{"id":7,"type":"function","function":{"name":"lookup","arguments":"{\"x\":1}"}}]}]""")]
    [InlineData("""{"type":"function_call_output","call_id":7,"output":{"answer":true}}""",
        """[{"role":"tool","tool_call_id":7,"content":"{\"answer\":true}"}]""")]
    [InlineData("""{"type":"function_call_output","output":"orphan"}""", "[]")]
    [InlineData("""{"type":"tool_search_output","call_id":"one","tools":[{"type":"function","name":"lookup"}]}""",
        """[{"role":"tool","tool_call_id":"one","content":"[{\"type\":\"function\",\"name\":\"lookup\"}]"}]""")]
    [InlineData("""{"type":"reasoning","summary":[{"type":"summary_text","text":" think "}]}""",
        """[{"role":"assistant","content":"","reasoning_content":"think"}]""")]
    [InlineData("""{"type":"reasoning","summary":[]}""", "[]")]
    [InlineData("""{"type":"message","role":"developer","content":[{"type":"input_text","text":"hello"}]}""",
        """[{"role":"developer","content":"hello"}]""")]
    [InlineData("""{"type":"message","role":"user","content":[]}""", "[]")]
    [InlineData("""{"type":"future_item"}""", "[]")]
    [InlineData("""{"type":"future_item","tag":17}""",
        """[{"role":"assistant","content":"Responses future_item: {\"type\":\"future_item\",\"tag\":17}"}]""")]
    [InlineData("""{"type":"web_search_call","call_id":"one","action":{"query":"weather"},"opencodex_result":{"answer":17}}""",
        """[{"role":"assistant","content":"","tool_calls":[{"id":"one","type":"function","function":{"name":"web_search","arguments":"{\"query\":\"weather\"}"}}]},{"role":"tool","tool_call_id":"one","content":"{\"answer\":17}"}]""")]
    [InlineData("""{"type":"mcp_call","id":7,"server_label":17,"name":12,"arguments":{"ratio":1},"error":"oops"}""",
        """[{"role":"assistant","content":"","tool_calls":[{"id":7,"type":"function","native_type":"mcp","server_name":17,"function":{"name":12,"arguments":{"ratio":1}}}]},{"role":"tool","tool_call_id":7,"content":"oops","is_error":true,"native_type":"mcp"}]""")]
    public void InputItemKeepsCompleteHistory(string inputJson, string expectedJson)
    {
        var input = ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(inputJson));
        var before = JsonSerializer.Serialize(input);
        var messages = ProtocolConverter.ReadCanonicalResponsesInputItem(input, null)
            .Select(ProtocolConverter.ProjectCanonicalRequestMessage).ToList();

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedJson), JsonSerializer.SerializeToNode(messages)),
            $"Input: {inputJson}\nExpected: {expectedJson}\nActual: {JsonSerializer.Serialize(messages)}");
        Assert.Equal(before, JsonSerializer.Serialize(input));
    }

    [Fact]
    public void McpInputKeepsRawIdentityAndArgumentReference()
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var input = new D
        {
            ["type"] = "mcp_call", ["call_id"] = 7, ["server_label"] = 17, ["name"] = 12, ["arguments"] = arguments
        };
        var messages = ProtocolConverter.ReadCanonicalResponsesInputItem(input, null);
        var message = ProtocolConverter.ProjectCanonicalRequestMessage(Assert.Single(messages));
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"])));
        var function = Assert.IsType<D>(call["function"]);

        Assert.Equal(7, call["id"]);
        Assert.Equal(17, call["server_name"]);
        Assert.Equal(12, function["name"]);
        Assert.Same(arguments, function["arguments"]);
        Assert.Equal(0.123456789012345678m, Assert.IsType<D>(function["arguments"])["ratio"]);
    }

    [Fact]
    public void SignedThinkingKeepsDecodedTextAndEncryptedContent()
    {
        var encrypted = ProtocolConverter.EncodeAnthropicThinkingBlocks(
            [new D { ["type"] = "thinking", ["thinking"] = "decoded", ["signature"] = "sig" }]);
        var input = new D { ["type"] = "reasoning", ["summary"] = "other", ["encrypted_content"] = encrypted };
        var message = ProtocolConverter.ProjectCanonicalRequestMessage(
            Assert.Single(ProtocolConverter.ReadCanonicalResponsesInputItem(input, null)));

        Assert.Equal("decoded", message["reasoning_content"]);
        Assert.Equal(encrypted, message["anthropic_thinking_encrypted"]);
    }
}
