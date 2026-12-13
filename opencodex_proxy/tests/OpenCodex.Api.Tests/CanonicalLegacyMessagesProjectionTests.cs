using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalLegacyMessagesProjectionTests
{
    /// <summary>
    /// 旧图按原始 ID 类型关联 MCP 结果，同时保留标量、错误值和高精度参数。
    /// </summary>
    [Fact]
    public void LegacyMcpAssociationsKeepRawIdTypesAndWireValues()
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var response = new CanonicalResponse
        {
            Id = "7", Model = "12", Text = "hello", FinishReason = "stop",
            WireIdentity = new(7, 12, null),
            ToolCalls =
            {
                new CanonicalToolCall
                {
                    Id = "9", WireId = new(9), Name = "lookup", NativeType = "mcp",
                    WireServerName = new(7.5m), WireArguments = new(arguments)
                },
                new CanonicalToolCall
                {
                    Id = "9", Name = "lookup", NativeType = "mcp",
                    ServerName = "weather", WireArguments = new(arguments)
                }
            },
            ToolResults =
            {
                new CanonicalToolResult
                {
                    Id = "9", WireId = new(9), WireOutput = new("forecast"), WireIsError = new(1)
                }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Messages);
        var blocks = Assert.IsType<List<object?>>(wire["content"]).Cast<D>().ToList();
        var calls = blocks.Where(item => item["type"] is "mcp_tool_use").ToList();
        var result = blocks.Single(item => item["type"] is "mcp_tool_result");

        Assert.Equal(7, wire["id"]);
        Assert.Equal(12, wire["model"]);
        Assert.Collection(blocks,
            block => Assert.Equal("text", block["type"]),
            block => Assert.Equal("mcp_tool_use", block["type"]),
            block => Assert.Equal("mcp_tool_result", block["type"]),
            block => Assert.Equal("mcp_tool_use", block["type"]));
        Assert.Equal(9, calls[0]["id"]);
        Assert.Equal("9", calls[1]["id"]);
        Assert.Equal(7.5m, calls[0]["server_name"]);
        Assert.Equal(9, result["tool_use_id"]);
        Assert.Equal(1, result["is_error"]);
        Assert.Same(arguments, calls[0]["input"]);
        Assert.Contains("0.123456789012345678", JsonSerializer.Serialize(wire), StringComparison.Ordinal);
    }

    /// <summary>
    /// 保留已有参数字符串解析与回退，不将非法 JSON 或非对象 JSON 改成异常。
    /// </summary>
    [Theory]
    [InlineData("not-json", """{"input":"not-json"}""")]
    [InlineData("[1,2]", """{"input":[1,2]}""")]
    [InlineData("null", """{"input":null}""")]
    [InlineData("7", """{"input":7}""")]
    public void LegacyArgumentsKeepExistingFallback(string arguments, string expected)
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop",
            ToolCalls =
            {
                new CanonicalToolCall { Id = "call", Name = "lookup", ArgumentText = arguments }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Messages);
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["content"])));

        Assert.True(JsonElement.DeepEquals(
            JsonSerializer.Deserialize<JsonElement>(expected),
            JsonSerializer.SerializeToElement(call["input"])));
    }

    /// <summary>
    /// MCP 重复结果沿用第一个匹配项，不在投影时改成最后一个或合并。
    /// </summary>
    [Fact]
    public void LegacyMcpUsesFirstMatchingResult()
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop",
            ToolCalls =
            {
                new CanonicalToolCall { Id = "call", Name = "lookup", NativeType = "mcp" }
            },
            ToolResults =
            {
                new CanonicalToolResult { Id = "call", WireOutput = new("first") },
                new CanonicalToolResult { Id = "call", WireOutput = new("second") }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Messages);
        var result = Assert.IsType<List<object?>>(wire["content"]).Cast<D>()
            .Single(item => item["type"] is "mcp_tool_result");
        Assert.Equal("first", Assert.IsType<D>(
            Assert.Single(Assert.IsType<List<object?>>(result["content"])))["text"]);
    }

    /// <summary>
    /// 旧图允许空 ID 关联空 ID 的 MCP 结果，不新增必填校验。
    /// </summary>
    [Fact]
    public void LegacyMcpKeepsNullIdAssociation()
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop",
            ToolCalls =
            {
                new CanonicalToolCall { Id = "", WireId = new(null), Name = "lookup", NativeType = "mcp" }
            },
            ToolResults =
            {
                new CanonicalToolResult { Id = "", WireId = new(null), WireOutput = new("forecast") }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Messages);
        var result = Assert.IsType<List<object?>>(wire["content"]).Cast<D>()
            .Single(item => item["type"] is "mcp_tool_result");
        Assert.Null(result["tool_use_id"]);
    }

    /// <summary>
    /// 固定非流式 Messages 的已有内容范围，不借重构新增思考块。
    /// </summary>
    [Fact]
    public void LegacyNonStreamMessagesDoesNotAddThinkingBlocks()
    {
        var response = new CanonicalResponse
        {
            Id = "stable", FinishReason = "stop", Text = "hello", Reasoning = "hidden"
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Messages);
        var block = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["content"])));

        Assert.Equal("text", block["type"]);
        Assert.Equal("hello", block["text"]);
    }
}
