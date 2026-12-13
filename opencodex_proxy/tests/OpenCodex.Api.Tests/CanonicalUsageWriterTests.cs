using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalUsageWriterTests
{
    /// <summary>
    /// 使用独立预期总量覆盖零值、显式总量、负值和缓存边界。
    /// </summary>
    public static IEnumerable<object[]> UsageCases()
    {
        (int input, int output, int total, int cached, int expectedTotal)[] cases =
        [
            (0, 0, 0, 0, 0),
            (7, 9, 0, 3, 16),
            (7, 9, 42, 0, 42),
            (7, 9, 16, -1, 16),
            (-2, 1, 0, 0, -1),
            (7, 9, 16, 3, 16)
        ];
        foreach (var protocol in Enum.GetValues<ProtocolKind>())
        foreach (var item in cases)
            yield return [protocol, item.input, item.output, item.total, item.cached, item.expectedTotal];
    }

    /// <summary>
    /// 验证强类型写入的完整 JSON 结构，不新增校验或截断负计数。
    /// </summary>
    [Theory]
    [MemberData(nameof(UsageCases))]
    public void TypedUsagePreservesExistingWireRules(
        ProtocolKind protocol, int input, int output, int total, int cached, int expectedTotal)
    {
        var usage = new CanonicalUsage
        {
            InputTokens = input,
            OutputTokens = output,
            TotalTokens = total,
            CachedTokens = cached
        };

        AssertJsonEqual(ExpectedUsage(protocol, input, output, expectedTotal, cached), Render(usage, protocol));
        Assert.Equal(total, usage.TotalTokens);
        Assert.Equal(cached, usage.CachedTokens);
    }

    /// <summary>
    /// 生产类型读取保留数字字符串解析，目标写入保持旧图的计数与出站字段。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void TypedReaderKeepsNumericStringParsing(ProtocolKind protocol)
    {
        var source = new D
        {
            ["id"] = "response_stable",
            ["model"] = "model",
            ["created"] = 123L,
            ["usage"] = new D
            {
                ["input_tokens"] = "7",
                ["output_tokens"] = "9",
                ["total_tokens"] = "0",
                ["prompt_tokens_details"] = new D { ["cached_tokens"] = "3" },
                ["vendor_usage"] = "not forwarded"
            }
        };
        var response = ProtocolConverter.ReadCanonicalChatResponse(source, null, null);
        var wire = ProtocolConverter.FromCanonicalResponse(response, protocol.ToWireValue());

        AssertJsonEqual(ExpectedUsage(protocol, 7, 9, 16, 3), wire["usage"]!);
    }

    /// <summary>
    /// 扩展不能覆盖强类型计数；跨协议 usage 不新增原先不输出的未知字段。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void TypedFieldsRemainAuthoritativeAndInputExtensionsStayUnchanged(ProtocolKind protocol)
    {
        var usage = new CanonicalUsage
        {
            InputTokens = 7,
            OutputTokens = 9,
            TotalTokens = 16,
            CachedTokens = 3,
            ExtensionData = new()
            {
                ["input_tokens"] = JsonSerializer.SerializeToElement(999),
                ["cached_tokens"] = JsonSerializer.SerializeToElement(888),
                ["vendor_usage"] = JsonSerializer.SerializeToElement(new { nested = new[] { 1, 2, 3 } })
            }
        };
        var original = JsonSerializer.Serialize(usage.ExtensionData);
        var wire = Render(usage, protocol);

        AssertJsonEqual(ExpectedUsage(protocol, 7, 9, 16, 3), wire);
        Assert.Equal(original, JsonSerializer.Serialize(usage.ExtensionData));
    }

    /// <summary>
    /// 直接调用共享强类型写入核心，不通过图映射生成实际结果。
    /// </summary>
    private static D Render(CanonicalUsage usage, ProtocolKind protocol) => protocol switch
    {
        ProtocolKind.Chat => ProtocolConverter.CanonicalUsageToChat(usage),
        ProtocolKind.Messages => ProtocolConverter.CanonicalUsageToMessages(usage),
        ProtocolKind.Responses => ProtocolConverter.CanonicalUsageToResponses(usage),
        _ => throw new ArgumentOutOfRangeException(nameof(protocol))
    };

    /// <summary>
    /// 按协议给出独立字段期望，总量来自样本而非待验证的回退实现。
    /// </summary>
    private static D ExpectedUsage(ProtocolKind protocol, int input, int output, int total, int cached)
    {
        var expected = protocol == ProtocolKind.Chat
            ? new D { ["prompt_tokens"] = input, ["completion_tokens"] = output, ["total_tokens"] = total }
            : new D { ["input_tokens"] = input, ["output_tokens"] = output };
        if (protocol == ProtocolKind.Responses)
            expected["total_tokens"] = total;
        if (cached > 0)
        {
            if (protocol == ProtocolKind.Messages)
                expected["cache_read_input_tokens"] = cached;
            else
                expected[protocol == ProtocolKind.Chat ? "prompt_tokens_details" : "input_tokens_details"] =
                    new D { ["cached_tokens"] = cached };
        }
        return expected;
    }

    /// <summary>
    /// 比较完整 JSON 字段和数值，不依赖属性输出顺序。
    /// </summary>
    private static void AssertJsonEqual(object expected, object actual) =>
        Assert.True(JsonElement.DeepEquals(
            JsonSerializer.SerializeToElement(expected),
            JsonSerializer.SerializeToElement(actual)));
}
