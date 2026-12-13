using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalNativeToolMetadataTests
{
    private static readonly ProtocolConversionFacade Facade = new();

    /// <summary>
    /// 原生 MCP 调用经过 Canonical 序列化和跨协议转换后仍保留服务器与结果关联。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void NativeMcpMetadataSurvivesCanonicalSnapshot(ProtocolKind source)
    {
        var payload = source == ProtocolKind.Responses
            ? Payload("""
                {"id":"response_native","model":"m","created_at":123,"status":"completed","output":[{"type":"mcp_call","id":"call_native","name":"lookup","server_label":"weather","arguments":"{\"city\":\"Shanghai\"}","output":"forecast"}],"usage":{"input_tokens":7,"output_tokens":9}}
                """)
            : Payload("""
                {"id":"response_native","type":"message","role":"assistant","model":"m","content":[{"type":"mcp_tool_use","id":"call_native","name":"lookup","server_name":"weather","input":{"city":"Shanghai"}},{"type":"mcp_tool_result","tool_use_id":"call_native","is_error":false,"content":[{"type":"text","text":"forecast"}]}],"stop_reason":"tool_use","usage":{"input_tokens":7,"output_tokens":9}}
                """);
        var response = Facade.ToCanonicalResponse(payload, source);
        Assert.Equal("weather", Assert.Single(response.ToolCalls).ServerName);
        var snapshot = JsonSerializer.Deserialize<CanonicalResponse>(JsonSerializer.Serialize(response))!;
        var target = source == ProtocolKind.Responses ? ProtocolKind.Messages : ProtocolKind.Responses;
        var wire = Facade.ConvertResponse(snapshot, target);

        AssertNativeWire(wire, target, "weather", false);
    }

    /// <summary>
    /// 显式服务器名优先于旧扩展，序列化往返后仍保持同一事实来源。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void TypedServerNameOverridesStaleExtension(ProtocolKind target)
    {
        var response = new CanonicalResponse
        {
            Id = "response_native",
            Model = "m",
            FinishReason = "tool_calls",
            ToolCalls =
            [
                new()
                {
                    Id = "call_native",
                    Name = "lookup",
                    NativeType = "mcp",
                    ServerName = "current-server",
                    Arguments = JsonSerializer.SerializeToElement(new { city = "Shanghai" }),
                    ExtensionData = new() { ["server_name"] = JsonSerializer.SerializeToElement("stale-server") }
                }
            ],
            ToolResults =
            [
                new()
                {
                    Id = "call_native", NativeType = "mcp", IsError = false,
                    Output = JsonSerializer.SerializeToElement("forecast")
                }
            ]
        };
        var snapshot = JsonSerializer.Deserialize<CanonicalResponse>(JsonSerializer.Serialize(response))!;

        AssertNativeWire(Facade.ConvertResponse(snapshot, target), target, "current-server", false);
    }

    /// <summary>
    /// 保留旧调用方仅通过扩展提供 server_name 的契约，包括原先接受的非字符串值。
    /// </summary>
    [Theory]
    [InlineData("weather")]
    [InlineData(7)]
    public void ExtensionOnlyServerMetadataKeepsExistingWireValue(object server)
    {
        var response = new CanonicalResponse
        {
            Id = "response_native",
            Model = "m",
            FinishReason = "tool_calls",
            ToolCalls =
            [
                new()
                {
                    Id = "call_native",
                    Name = "lookup",
                    NativeType = "mcp",
                    Arguments = JsonSerializer.SerializeToElement(new { city = "Shanghai" }),
                    ExtensionData = new() { ["server_name"] = JsonSerializer.SerializeToElement(server) }
                }
            ],
            ToolResults =
            [
                new()
                {
                    Id = "call_native",
                    NativeType = "mcp",
                    IsError = true,
                    Output = JsonSerializer.SerializeToElement("forecast")
                }
            ]
        };

        AssertNativeWire(Facade.ConvertResponse(response, ProtocolKind.Messages),
            ProtocolKind.Messages, server, true);
        AssertNativeWire(Facade.ConvertResponse(response, ProtocolKind.Responses),
            ProtocolKind.Responses, server, true);
    }

    /// <summary>
    /// 按两个目标协议独立检查调用身份、服务器字段、参数及成功或失败结果。
    /// </summary>
    private static void AssertNativeWire(D wire, ProtocolKind target, object server, bool failed)
    {
        if (target == ProtocolKind.Messages)
        {
            var blocks = Assert.IsType<List<object?>>(wire["content"]).Cast<D>().ToList();
            var call = blocks.Single(item => item["type"] is "mcp_tool_use");
            Assert.Equal("call_native", call["id"]);
            Assert.Equal("lookup", call["name"]);
            Assert.Equal(server, call["server_name"]);
            Assert.Equal("Shanghai", Assert.IsType<D>(call["input"])["city"]);
            var result = blocks.Single(item => item["type"] is "mcp_tool_result");
            Assert.Equal("call_native", result["tool_use_id"]);
            Assert.Equal(failed, result["is_error"]);
            Assert.Equal("forecast", Assert.IsType<D>(
                Assert.Single(Assert.IsType<List<object?>>(result["content"])))["text"]);
        }
        else
        {
            var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["output"])));
            Assert.Equal("mcp_call", call["type"]);
            Assert.Equal("call_native", call["id"]);
            Assert.Equal("lookup", call["name"]);
            Assert.Equal(server, call["server_label"]);
            Assert.Equal("forecast", call[failed ? "error" : "output"]);
        }
    }

    /// <summary>
    /// 使用独立协议样本构造边界对象，不从转换实现生成预期。
    /// </summary>
    private static D Payload(string json) =>
        (D)ProtocolJson.FromJsonElement(JsonSerializer.Deserialize<JsonElement>(json))!;
}
