using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalRawComparisonTests
{
    [Theory]
    [InlineData(ProtocolKind.Chat, false)]
    [InlineData(ProtocolKind.Chat, true)]
    [InlineData(ProtocolKind.Messages, false)]
    [InlineData(ProtocolKind.Messages, true)]
    [InlineData(ProtocolKind.Responses, false)]
    [InlineData(ProtocolKind.Responses, true)]
    public void RawComparisonChangesOnlyTypedIdentity(ProtocolKind source, bool changeIdentity)
    {
        var payload = Payload(source);
        var original = JsonSerializer.Serialize(payload);
        var facade = new ProtocolConversionFacade();
        var baseline = facade.ToCanonicalResponse(payload, source);
        var response = new CanonicalResponse
        {
            Id = changeIdentity ? "edited" : baseline.Id, Model = changeIdentity ? "edited_model" : baseline.Model,
            Created = baseline.Created, SourceProtocol = baseline.SourceProtocol,
            Text = baseline.Text, Reasoning = baseline.Reasoning, Refusal = baseline.Refusal, Annotations = baseline.Annotations,
            ToolCalls = baseline.ToolCalls, ToolResults = baseline.ToolResults, Status = baseline.Status,
            FinishReason = baseline.FinishReason, Usage = baseline.Usage, AnthropicThinkingEncrypted = baseline.AnthropicThinkingEncrypted,
            Raw = baseline.Raw, Error = baseline.Error, ExtensionData = baseline.ExtensionData
        };
        var output = facade.ConvertResponse(response, source);
        var expected = Payload(source);
        if (changeIdentity)
        {
            expected["id"] = "edited";
            expected["model"] = "edited_model";
        }
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(output)),
            $"Expected: {JsonSerializer.Serialize(expected)}\nActual: {JsonSerializer.Serialize(output)}");
        Assert.Equal(original, JsonSerializer.Serialize(payload));
    }

    private static D Payload(ProtocolKind source)
    {
        var result = new D { ["id"] = "raw", ["model"] = "client", ["vendor"] = new D { ["flag"] = 17 } };
        switch (source)
        {
            case ProtocolKind.Chat:
                result["created"] = 17;
                result["choices"] = new List<object?> { new D { ["index"] = 0, ["finish_reason"] = "stop", ["vendor"] = 19,
                    ["message"] = new D { ["role"] = "assistant", ["content"] = "hello", ["vendor"] = 23 } } };
                result["usage"] = new D { ["prompt_tokens"] = 3, ["completion_tokens"] = 5, ["total_tokens"] = 8,
                    ["prompt_tokens_details"] = new D { ["cached_tokens"] = 0, ["vendor"] = 29 } };
                break;
            case ProtocolKind.Messages:
                result["type"] = "message";
                result["role"] = "assistant";
                result["stop_reason"] = "end_turn";
                result["content"] = new List<object?> { new D { ["type"] = "text", ["text"] = "hello", ["vendor"] = 23 } };
                result["usage"] = new D { ["input_tokens"] = 3, ["output_tokens"] = 5, ["cache_read_input_tokens"] = 0, ["vendor"] = 29 };
                break;
            default:
                result["created_at"] = 17;
                result["status"] = "completed";
                result["output"] = new List<object?> { new D { ["type"] = "message", ["role"] = "assistant", ["vendor"] = 19,
                    ["content"] = new List<object?> { new D { ["type"] = "output_text", ["text"] = "hello", ["vendor"] = 23 } } } };
                result["usage"] = new D { ["input_tokens"] = 3, ["output_tokens"] = 5, ["total_tokens"] = 8,
                    ["input_tokens_details"] = new D { ["cached_tokens"] = 0, ["vendor"] = 29 } };
                break;
        }
        return result;
    }
}
