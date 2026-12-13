using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalWireResponseValueTests
{
    /// <summary>
    /// wire 错误保留 decimal 精度并隔离输出修改，公开模型仍序列化其原字段。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void ErrorKeepsWirePrecisionAndIsolation(ProtocolKind target)
    {
        var error = new D { ["ratio"] = 0.123456789012345678m };
        var response = new CanonicalResponse
        {
            Id = "response", FinishReason = "stop", Status = "failed",
            Error = JsonSerializer.SerializeToElement(new { logical = true }),
            WireError = new(error)
        };
        var wire = Render(response, target);
        var result = Assert.IsType<D>(wire["error"]);
        var snapshot = JsonSerializer.SerializeToElement(response);

        Assert.NotSame(error, result);
        Assert.Equal(0.123456789012345678m, result["ratio"]);
        result["ratio"] = 0;
        Assert.Equal(0.123456789012345678m, error["ratio"]);
        Assert.False(snapshot.TryGetProperty("WireError", out _));
        Assert.True(snapshot.GetProperty("Error").GetProperty("logical").GetBoolean());
    }

    /// <summary>
    /// wire 引用保持已接受的标量类型，不把内部数据加入公共 Canonical 序列化。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Responses)]
    public void AnnotationKeepsWireScalarTypes(ProtocolKind target)
    {
        var response = new CanonicalResponse
        {
            Id = "response", FinishReason = "stop", Text = "hello",
            WireAnnotations =
            [
                new D
                {
                    ["type"] = "url_citation", ["url"] = "https://example.test",
                    ["title"] = 7, ["start_index"] = 0.5m, ["end_index"] = 1
                }
            ]
        };
        var wire = Render(response, target);
        D message;
        if (target == ProtocolKind.Chat)
        {
            var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["choices"])));
            message = Assert.IsType<D>(choice["message"]);
        }
        else
        {
            var item = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["output"])));
            message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(item["content"])));
        }
        var annotation = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["annotations"])));
        var citation = target == ProtocolKind.Chat ? Assert.IsType<D>(annotation["url_citation"]) : annotation;

        Assert.Equal(7, citation["title"]);
        Assert.Equal(0.5m, citation["start_index"]);
        Assert.False(JsonSerializer.SerializeToElement(response).TryGetProperty("WireAnnotations", out _));
    }

    /// <summary>
    /// 直接验证目标协议的共享类型写入核心。
    /// </summary>
    private static D Render(CanonicalResponse response, ProtocolKind target) => target switch
    {
        ProtocolKind.Chat => ProtocolConverter.RenderCanonicalChatResponse(response),
        ProtocolKind.Messages => ProtocolConverter.RenderCanonicalMessagesResponse(response),
        ProtocolKind.Responses => ProtocolConverter.RenderCanonicalResponsesResponse(response),
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };
}
