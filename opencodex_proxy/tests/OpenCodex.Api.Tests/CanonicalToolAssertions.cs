using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion.Models;
using Xunit;

namespace OpenCodex.Api.Tests;

internal static class CanonicalToolAssertions
{
    /// <summary>检查类型声明的完整原字段集合和值，不构造另一份实际工具图。</summary>
    internal static void CompleteFields(string expectedJson, IList<CanonicalToolDefinition> actual)
    {
        var expected = JsonNode.Parse(expectedJson)!.AsArray();
        Assert.Equal(expected.Count, actual.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            var fields = expected[index]!.AsObject();
            var tool = actual[index];
            var metadata = tool.WireExtensionData!;
            var keys = new HashSet<string>(["name", "description", "parameters", "native_type"], StringComparer.Ordinal);
            keys.UnionWith(metadata.Keys.Where(key => key is not ("description" or "native_type")));
            Assert.True(keys.SetEquals(fields.Select(field => field.Key)),
                $"Tool {index} keys differ: expected {string.Join(",", fields.Select(field => field.Key))}; actual {string.Join(",", keys)}");
            foreach (var (key, expectedValue) in fields)
            {
                object? value;
                if (key is not ("description" or "native_type") && metadata.TryGetValue(key, out var extension))
                    value = extension;
                else
                    value = key switch
                    {
                        "name" => tool.WireName!.Value.Value,
                        "description" => metadata["description"],
                        "parameters" => tool.WireInputSchema!.Value.Value,
                        "native_type" => tool.NativeType,
                        _ => throw new InvalidOperationException($"Missing metadata field {key}.")
                    };
                Assert.True(JsonNode.DeepEquals(expectedValue, JsonSerializer.SerializeToNode(value)),
                    $"Tool {index} field {key}: expected {expectedValue}; actual {JsonSerializer.Serialize(value)}");
            }
        }
    }
}
