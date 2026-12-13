using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalWireIdentityTests
{
    /// <summary>
    /// 内部 wire 身份保持原始标量，公共模型字段和序列化结果不被兼容值覆盖。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void WireIdentityPreservesScalarTypesWithoutChangingPublicModel(ProtocolKind target)
    {
        var response = new CanonicalResponse
        {
            Id = "logical", Model = "logical-model", Created = 123,
            Text = "hello", FinishReason = "stop",
            WireIdentity = new(7, 12, 123.5m)
        };
        var wire = Render(response, target);
        var snapshot = JsonSerializer.SerializeToElement(response);

        Assert.Equal(7, wire["id"]);
        Assert.Equal(12, wire["model"]);
        if (target != ProtocolKind.Messages)
            Assert.Equal(123.5m, wire[target == ProtocolKind.Responses ? "created_at" : "created"]);
        Assert.Equal("logical", snapshot.GetProperty("Id").GetString());
        Assert.Equal("logical-model", snapshot.GetProperty("Model").GetString());
        Assert.False(snapshot.TryGetProperty("WireIdentity", out _));
    }

    /// <summary>
    /// wire 模型显式为空时不回退到逻辑模型，未提供 wire 身份时沿用公开字段。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void WireNullModelRemainsNull(ProtocolKind target)
    {
        var response = new CanonicalResponse
        {
            Id = "logical", Model = "logical-model", FinishReason = "stop",
            WireIdentity = new("wire-id", null, 123)
        };
        var wire = Render(response, target);

        Assert.Equal("wire-id", wire["id"]);
        Assert.Null(wire["model"]);
        if (target != ProtocolKind.Messages)
            Assert.Equal(123, wire[target == ProtocolKind.Responses ? "created_at" : "created"]);
    }

    /// <summary>
    /// 直接调用目标的共享类型写入，不依赖旧图适配。
    /// </summary>
    private static Dictionary<string, object?> Render(CanonicalResponse response, ProtocolKind target) => target switch
    {
        ProtocolKind.Chat => ProtocolConverter.RenderCanonicalChatResponse(response),
        ProtocolKind.Messages => ProtocolConverter.RenderCanonicalMessagesResponse(response),
        ProtocolKind.Responses => ProtocolConverter.RenderCanonicalResponsesResponse(response),
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };
}
