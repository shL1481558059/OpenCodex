using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalLegacyResponsesProjectionTests
{
    /// <summary>
    /// 固定内容顺序、原始标量、MCP ID 类型关联、旧错误 truthiness 和引用精度。
    /// </summary>
    [Fact]
    public void LegacyResponsesKeepsContentOrderAndRawMcpValues()
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var annotations = new List<object?> { new D { ["type"] = "vendor", ["ratio"] = 0.123456789012345678m } };
        var response = new CanonicalResponse
        {
            Id = "7", Model = "12", WireIdentity = new(7, 12, 123.5m), FinishReason = "stop",
            Reasoning = "hidden", AnthropicThinkingEncrypted = "encrypted",
            Text = "hello", Refusal = "no", WireAnnotations = annotations,
            ToolCalls =
            {
                new CanonicalToolCall
                {
                    Id = "9", WireId = new(9), Name = "7", WireName = new(7), NativeType = "mcp",
                    WireServerName = new(7.5m), WireArguments = new(arguments)
                },
                new CanonicalToolCall
                {
                    Id = "9", Name = "lookup", NativeType = "mcp", WireArguments = new(arguments)
                }
            },
            ToolResults =
            {
                new CanonicalToolResult
                {
                    Id = "9", WireId = new(9), WireOutput = new(arguments), WireIsError = new("false")
                }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Responses);
        var output = Assert.IsType<List<object?>>(wire["output"]).Cast<D>().ToList();

        Assert.Equal(7, wire["id"]);
        Assert.Equal(12, wire["model"]);
        Assert.Equal(123.5m, wire["created_at"]);
        Assert.Collection(output,
            item => Assert.Equal("reasoning", item["type"]),
            item => Assert.Equal("message", item["type"]),
            item => Assert.Equal("message", item["type"]),
            item => Assert.Equal("mcp_call", item["type"]),
            item => Assert.Equal("mcp_call", item["type"]));
        Assert.Equal("encrypted", output[0]["encrypted_content"]);
        Assert.StartsWith("rs_", Assert.IsType<string>(output[0]["id"]));
        Assert.StartsWith("msg_", Assert.IsType<string>(output[1]["id"]));
        Assert.Equal(9, output[3]["id"]);
        Assert.Equal("9", output[4]["id"]);
        Assert.Equal(7, output[3]["name"]);
        Assert.Equal(7.5m, output[3]["server_label"]);
        Assert.Same(arguments, output[3]["arguments"]);
        Assert.Same(arguments, output[3]["error"]);
        Assert.False(output[4].ContainsKey("output"));
        Assert.False(output[4].ContainsKey("error"));
        var text = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(output[1]["content"])));
        var copied = Assert.IsType<List<object?>>(text["annotations"]);
        Assert.NotSame(annotations, copied);
        Assert.Equal(0.123456789012345678m, Assert.IsType<D>(Assert.Single(copied))["ratio"]);
    }

    /// <summary>
    /// 普通函数参数的 JSON 字符串保留 decimal 精度与原始 call_id 类型。
    /// </summary>
    [Fact]
    public void LegacyFunctionArgumentsKeepPrecision()
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop",
            ToolCalls =
            {
                new CanonicalToolCall
                {
                    Id = "9", WireId = new(9), Name = "lookup",
                    WireArguments = new(new D { ["ratio"] = 0.123456789012345678m })
                }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Responses);
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["output"])));

        Assert.Equal(9, call["call_id"]);
        Assert.StartsWith("fc_", Assert.IsType<string>(call["id"]));
        Assert.Contains("0.123456789012345678", Assert.IsType<string>(call["arguments"]), StringComparison.Ordinal);
    }

    /// <summary>
    /// failed 不删除已有输出，既有 incomplete details 也不会因状态覆盖而消失。
    /// </summary>
    [Theory]
    [InlineData("length", "max_output_tokens")]
    [InlineData("content_filter", "content_filter")]
    [InlineData("stop", null)]
    public void LegacyFailedResponseKeepsOutputAndIncompleteDetails(string finish, string? reason)
    {
        var response = new CanonicalResponse
        {
            Id = "stable", Text = "hello", Status = "failed",
            FinishReason = finish, WireError = new(new D { ["message"] = "failed" })
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Responses);

        Assert.Equal("failed", wire["status"]);
        Assert.Equal("failed", Assert.IsType<D>(wire["error"])["message"]);
        Assert.Single(Assert.IsType<List<object?>>(wire["output"]));
        if (reason is null)
            Assert.False(wire.ContainsKey("incomplete_details"));
        else
            Assert.Equal(reason, Assert.IsType<D>(wire["incomplete_details"])["reason"]);
    }

    /// <summary>
    /// MCP 缺失 ID 先生成身份，不能因此把空 ID 的结果误关联到该调用。
    /// </summary>
    [Fact]
    public void LegacyMcpGeneratedIdDoesNotMatchNullResultId()
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop",
            ToolCalls = { new CanonicalToolCall { Id = "", WireId = new(null), Name = "lookup", NativeType = "mcp" } },
            ToolResults = { new CanonicalToolResult { Id = "", WireId = new(null), WireOutput = new("forecast") } }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Responses);
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["output"])));

        Assert.StartsWith("mcp_", Assert.IsType<string>(call["id"]));
        Assert.False(call.ContainsKey("output"));
        Assert.False(call.ContainsKey("error"));
    }

    /// <summary>
    /// 普通函数缺失 call_id 的既有行为不同于 MCP，不额外生成调用身份。
    /// </summary>
    [Fact]
    public void LegacyFunctionKeepsNullCallId()
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop",
            ToolCalls = { new CanonicalToolCall { Id = "", WireId = new(null), Name = "lookup" } }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Responses);
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["output"])));

        Assert.Null(call["call_id"]);
        Assert.StartsWith("fc_", Assert.IsType<string>(call["id"]));
    }
}
