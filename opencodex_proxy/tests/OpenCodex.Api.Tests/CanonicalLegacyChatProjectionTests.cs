using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalLegacyChatProjectionTests
{
    /// <summary>
    /// 类型写入保留旧图契约的原始标量与高精度工具参数，不改成字符串或 double。
    /// </summary>
    [Fact]
    public void LegacyChatKeepsRawIdentityAndPreciseToolArgumentValues()
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var response = new CanonicalResponse
        {
            Id = "7",
            Model = "12",
            WireIdentity = new(7, 12, 123.5m),
            Text = "hello",
            FinishReason = "tool_calls",
            ToolCalls =
            {
                new CanonicalToolCall
                {
                    Id = "9",
                    WireId = new(9),
                    Name = "lookup",
                    WireArguments = new(arguments)
                }
            }
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Chat);

        Assert.Equal(7, wire["id"]);
        Assert.Equal(12, wire["model"]);
        Assert.Equal(123.5m, wire["created"]);
        var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["choices"])));
        var message = Assert.IsType<D>(choice["message"]);
        var call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"])));
        Assert.Equal(9, call["id"]);
        var function = Assert.IsType<D>(call["function"]);
        Assert.Equal("lookup", function["name"]);
        Assert.Same(arguments, function["arguments"]);
        Assert.Contains("0.123456789012345678", JsonSerializer.Serialize(wire), StringComparison.Ordinal);
    }

    /// <summary>
    /// 类型写入保留既有正文真值规则，不把空值或原始标量机械字符串化。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(0)]
    [InlineData("")]
    [InlineData("hello")]
    public void LegacyChatKeepsExistingContentTruthiness(object? text)
    {
        var response = new CanonicalResponse
        {
            Id = "stable",
            FinishReason = "stop",
            WireText = new(text)
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Chat);
        var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["choices"])));
        var message = Assert.IsType<D>(choice["message"]);

        Assert.Equal(text is "hello" ? "hello" : null, message["content"]);
    }

    /// <summary>
    /// 数组正文仍保持原始结构与引用，不被类型写入替换成聚合字符串。
    /// </summary>
    [Fact]
    public void LegacyChatKeepsArrayContent()
    {
        var content = new List<object?> { new D { ["type"] = "text", ["text"] = "hello" } };
        var response = new CanonicalResponse
        {
            Id = "stable",
            FinishReason = "stop",
            WireText = new(content)
        };
        var wire = ProtocolConverter.FromCanonicalResponse(response, ProtocolConverter.Chat);
        var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["choices"])));
        var message = Assert.IsType<D>(choice["message"]);

        Assert.Same(content, message["content"]);
    }
}
