using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class ResponsesToolChoiceTests
{
    /// <summary>
    /// allowed_tools 与未知选择保留全部字段，并隔离嵌套容器。
    /// </summary>
    [Theory]
    [InlineData("allowed_tools")]
    [InlineData("vendor_choice")]
    public void UnrecognizedChoiceKeepsFieldsAndDeepCopy(string type)
    {
        var nested = new D { ["name"] = "lookup", ["ratio"] = 0.123456789012345678m };
        var choices = new List<object?> { nested };
        var choice = new D { ["type"] = type, ["mode"] = "required", ["tools"] = choices, ["vendor_flag"] = null };
        var expected = JsonSerializer.Serialize(choice);
        var request = CanonicalModelMapper.FromRequestFields("m", new List<CanonicalMessage>(),
            new List<object?>(), choice, new D(), ProtocolKind.Chat, preserveWireValues: true);

        var output = ProtocolConverter.RenderCanonicalResponsesRequest(request, preserveExtensions: true);
        var actual = Assert.IsType<D>(output["tool_choice"]);
        Assert.Equal(expected, JsonSerializer.Serialize(actual));
        Assert.NotSame(choice, actual);
        var actualChoices = Assert.IsType<List<object?>>(actual["tools"]);
        Assert.NotSame(choices, actualChoices);
        var actualNested = Assert.IsType<D>(Assert.Single(actualChoices));
        Assert.NotSame(nested, actualNested);
        actualNested["name"] = "changed";
        Assert.Equal("lookup", nested["name"]);
    }
}
