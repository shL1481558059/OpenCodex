using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalWireToolValueTests
{
    /// <summary>
    /// 生产工具值直接写出并保持精度；公开模型字段和序列化契约不被内部值覆盖。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void PreservesWireCallValuesWithoutIntermediateGraph(ProtocolKind target)
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var call = new CanonicalToolCall
        {
            Id = "logical-call", Name = "logical-name", Namespace = "space",
            Arguments = JsonSerializer.SerializeToElement(new { logical = true }),
            WireId = new(7), WireName = new(12), WireArguments = new(arguments)
        };
        var response = new CanonicalResponse
        {
            Id = "response", FinishReason = "tool_calls", ToolCalls = [call]
        };
        var outputCall = RenderCall(response, target);
        var snapshot = JsonSerializer.SerializeToElement(call);

        Assert.Equal(7, outputCall[target == ProtocolKind.Responses ? "call_id" : "id"]);
        if (target == ProtocolKind.Chat)
        {
            var function = Assert.IsType<D>(outputCall["function"]);
            Assert.Equal("space__12", function["name"]);
            Assert.Same(arguments, function["arguments"]);
        }
        else if (target == ProtocolKind.Messages)
        {
            Assert.Equal("space__12", outputCall["name"]);
            Assert.Same(arguments, outputCall["input"]);
        }
        else
        {
            Assert.Equal("12", outputCall["name"]);
            Assert.Equal("space", outputCall["namespace"]);
            Assert.Contains("0.123456789012345678",
                Assert.IsType<string>(outputCall["arguments"]), StringComparison.Ordinal);
        }
        Assert.Equal("logical-call", snapshot.GetProperty("Id").GetString());
        Assert.False(snapshot.TryGetProperty("WireId", out _));
        Assert.False(snapshot.TryGetProperty("WireName", out _));
        Assert.False(snapshot.TryGetProperty("WireArguments", out _));
    }

    /// <summary>
    /// 内部显式空 ID 不回退到逻辑 ID，参数空值仍沿用现有默认对象字符串。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void WireNullIdRemainsNull(ProtocolKind target)
    {
        var response = new CanonicalResponse
        {
            Id = "response", FinishReason = "tool_calls",
            ToolCalls =
            [
                new()
                {
                    Id = "logical-call", Name = "lookup",
                    Arguments = JsonSerializer.SerializeToElement(new { logical = true }),
                    WireId = new(null), WireArguments = new(null)
                }
            ]
        };
        var call = RenderCall(response, target);
        Assert.Null(call[target == ProtocolKind.Responses ? "call_id" : "id"]);
        if (target == ProtocolKind.Messages)
            Assert.Empty(Assert.IsType<D>(call["input"]));
        else
            Assert.Equal("{}", target == ProtocolKind.Chat
                ? Assert.IsType<D>(call["function"])["arguments"] : call["arguments"]);
    }

    /// <summary>
    /// 返回目标协议的唯一调用项，直接验证共享类型写入而非旧图适配。
    /// </summary>
    private static D RenderCall(CanonicalResponse response, ProtocolKind target)
    {
        var wire = target switch
        {
            ProtocolKind.Chat => ProtocolConverter.RenderCanonicalChatResponse(response),
            ProtocolKind.Messages => ProtocolConverter.RenderCanonicalMessagesResponse(response),
            ProtocolKind.Responses => ProtocolConverter.RenderCanonicalResponsesResponse(response),
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        if (target == ProtocolKind.Chat)
        {
            var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["choices"])));
            var message = Assert.IsType<D>(choice["message"]);
            return Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"])));
        }
        return Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(
            wire[target == ProtocolKind.Messages ? "content" : "output"])));
    }
}
