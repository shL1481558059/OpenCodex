using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalMessagesInputTests
{
    /// <summary>
    /// 固定单消息展开字段与顺序，包含显式 null 工具结果 ID。
    /// </summary>
    [Theory]
    [InlineData("""{"role":"user","content":"hello"}""", """[{"role":"user","content":"hello"}]""")]
    [InlineData("""{"content":null}""", """[{"role":"user","content":""}]""")]
    [InlineData("""{"role":"assistant","content":"hello"}""", """[{"role":"assistant","content":"hello"}]""")]
    [InlineData("""{"role":"assistant","content":[]}""", """[{"role":"assistant","content":[]}]""")]
    [InlineData("""{"role":"user","content":[]}""", "[]")]
    [InlineData("""{"role":"assistant","content":[17,{"type":"text","text":"hello"}]}""",
        """[{"role":"assistant","content":"hello"}]""")]
    [InlineData("""{"role":"assistant","content":[{"type":"tool_use","id":7,"name":12,"input":{"x":1}}]}""",
        """[{"role":"assistant","content":[],"tool_calls":[{"id":7,"type":"function","function":{"name":12,"arguments":"{\"x\":1}"}}]}]""")]
    [InlineData("""{"role":"assistant","content":[{"type":"mcp_tool_use","id":7,"name":12,"server_name":null,"input":{"x":1}}]}""",
        """[{"role":"assistant","content":[],"tool_calls":[{"id":7,"type":"function","function":{"name":12,"arguments":"{\"x\":1}"},"native_type":"mcp","server_name":null}]}]""")]
    [InlineData("""{"role":"assistant","content":[{"type":"thinking","thinking":"hidden"}]}""",
        """[{"role":"assistant","content":[],"reasoning_content":"hidden"}]""")]
    [InlineData("""{"role":"user","content":[{"type":"text","text":"before"},{"type":"tool_result","tool_use_id":7,"content":"result","is_error":false},{"type":"text","text":"after"}]}""",
        """[{"role":"user","content":"before"},{"role":"tool","tool_call_id":7,"content":"result","is_error":false},{"role":"user","content":"after"}]""")]
    [InlineData("""{"role":"user","content":[{"type":"tool_result","tool_use_id":null,"content":"result"}]}""",
        """[{"role":"tool","tool_call_id":null,"content":"result"}]""")]
    [InlineData("""{"role":"user","content":[{"type":"mcp_tool_result","content":"result","is_error":true}]}""",
        """[{"role":"tool","tool_call_id":null,"content":"result","is_error":true,"native_type":"mcp"}]""")]
    public void InputMessageKeepsCompleteHistory(string inputJson, string expectedJson)
    {
        var input = Assert.IsType<D>(ProtocolJson.ToObject(JsonSerializer.Deserialize<JsonElement>(inputJson)));
        var before = JsonSerializer.Serialize(input);
        var messages = ProtocolConverter.ReadCanonicalMessagesRequestItem(input)
            .Select(ProtocolConverter.ProjectCanonicalRequestMessage).ToList();

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedJson), JsonSerializer.SerializeToNode(messages)),
            $"Input: {inputJson}\nExpected: {expectedJson}\nActual: {JsonSerializer.Serialize(messages)}");
        Assert.Equal(before, JsonSerializer.Serialize(input));
    }

    [Fact]
    public void AssistantKeepsSignedThinkingTextAndBlocks()
    {
        var thinking = new D { ["type"] = "thinking", ["thinking"] = "hidden", ["signature"] = "sig" };
        var redacted = new D { ["type"] = "redacted_thinking", ["data"] = "opaque" };
        var input = new D
        {
            ["role"] = "assistant",
            ["content"] = new List<object?> { thinking, redacted, new D { ["type"] = "text", ["text"] = "answer" } }
        };
        var before = JsonSerializer.Serialize(input);
        var message = ProtocolConverter.ProjectCanonicalRequestMessage(
            Assert.Single(ProtocolConverter.ReadCanonicalMessagesRequestItem(input)));

        Assert.Equal("answer", message["content"]);
        Assert.Equal("hidden", message["reasoning_content"]);
        Assert.Equal(ProtocolConverter.EncodeAnthropicThinkingBlocks([thinking, redacted]), message["anthropic_thinking_encrypted"]);
        Assert.False(message.ContainsKey("tool_calls"));
        Assert.Equal(before, JsonSerializer.Serialize(input));
    }
}
