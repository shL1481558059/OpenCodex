using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalWireMcpResultTests
{
    /// <summary>
    /// wire ID 按原始类型匹配，保留 MCP 服务器和结果精度，目标各自处理旧错误值。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void WireMcpResultKeepsIdentityTypesAndPrecision(ProtocolKind target)
    {
        var output = new D { ["ratio"] = 0.123456789012345678m };
        var response = new CanonicalResponse
        {
            Id = "response", FinishReason = "tool_calls",
            ToolCalls =
            [
                new()
                {
                    Id = "logical-call", Name = "lookup", NativeType = "mcp", ServerName = "logical-server",
                    Arguments = JsonSerializer.SerializeToElement("{}"),
                    WireId = new(9), WireServerName = new(7.5m)
                },
                new()
                {
                    Id = "logical-call", Name = "lookup", NativeType = "mcp",
                    Arguments = JsonSerializer.SerializeToElement("{}"), WireId = new("9")
                }
            ],
            ToolResults =
            [
                new()
                {
                    Id = "logical-call", Output = JsonSerializer.SerializeToElement("logical-output"),
                    WireId = new(9), WireOutput = new(output), WireIsError = new(1)
                }
            ]
        };
        var wire = Render(response, target);
        var items = Assert.IsType<List<object?>>(wire[target == ProtocolKind.Messages ? "content" : "output"]).Cast<D>().ToList();
        if (target == ProtocolKind.Messages)
        {
            var calls = items.Where(item => item["type"] is "mcp_tool_use").ToList();
            Assert.Equal(7.5m, calls[0]["server_name"]);
            var result = items.Single(item => item["type"] is "mcp_tool_result");
            Assert.Equal(9, result["tool_use_id"]);
            Assert.Equal(1, result["is_error"]);
            Assert.Contains("0.123456789012345678",
                Assert.IsType<string>(Assert.IsType<D>(
                    Assert.Single(Assert.IsType<List<object?>>(result["content"])))["text"]), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(9, items[0]["id"]);
            Assert.Equal("9", items[1]["id"]);
            Assert.Equal(7.5m, items[0]["server_label"]);
            Assert.Same(output, items[0]["error"]);
            Assert.False(items[1].ContainsKey("output"));
            Assert.False(items[1].ContainsKey("error"));
        }
        var snapshot = JsonSerializer.SerializeToElement(response.ToolResults[0]);
        Assert.False(snapshot.TryGetProperty("WireId", out _));
        Assert.False(snapshot.TryGetProperty("WireOutput", out _));
        Assert.False(snapshot.TryGetProperty("WireIsError", out _));
    }

    /// <summary>
    /// Messages 可匹配空 ID，Responses 先生成缺失 MCP 身份后不匹配空结果。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void WireNullMcpIdentityKeepsTargetAssociationRule(ProtocolKind target)
    {
        var response = new CanonicalResponse
        {
            Id = "response", FinishReason = "tool_calls",
            ToolCalls =
            [
                new()
                {
                    Id = "logical-call", Name = "lookup", NativeType = "mcp",
                    Arguments = JsonSerializer.SerializeToElement("{}"), WireId = new(null)
                }
            ],
            ToolResults =
            [
                new()
                {
                    Id = "logical-call", Output = JsonSerializer.SerializeToElement("forecast"), WireId = new(null)
                }
            ]
        };
        var wire = Render(response, target);
        var items = Assert.IsType<List<object?>>(wire[target == ProtocolKind.Messages ? "content" : "output"]).Cast<D>().ToList();
        if (target == ProtocolKind.Messages)
            Assert.Null(items.Single(item => item["type"] is "mcp_tool_result")["tool_use_id"]);
        else
        {
            var call = Assert.Single(items);
            Assert.StartsWith("mcp_", Assert.IsType<string>(call["id"]));
            Assert.False(call.ContainsKey("output"));
        }
    }

    /// <summary>
    /// 直接验证共享类型写入，不通过旧图生产适配。
    /// </summary>
    private static D Render(CanonicalResponse response, ProtocolKind target) =>
        target == ProtocolKind.Messages
            ? ProtocolConverter.RenderCanonicalMessagesResponse(response)
            : ProtocolConverter.RenderCanonicalResponsesResponse(response);
}
