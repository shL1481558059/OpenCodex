using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Models;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalMigrationContractTests
{
    private static readonly ProtocolConversionFacade Facade = new();

    /// <summary>
    /// 列出六个跨协议方向，不将已有同协议无损测试重复纳入迁移矩阵。
    /// </summary>
    public static IEnumerable<object[]> CrossProtocolPairs()
    {
        foreach (var source in Enum.GetValues<ProtocolKind>())
        foreach (var target in Enum.GetValues<ProtocolKind>())
            if (source != target)
                yield return [source, target];
    }

    /// <summary>
    /// 对照两类请求入口的完整出站结构，并固定工具映射与输入隔离契约。
    /// </summary>
    [Theory]
    [MemberData(nameof(CrossProtocolPairs))]
    public void RequestEntriesPreserveEquivalentWireAndTheirMappingContracts(
        ProtocolKind source, ProtocolKind target)
    {
        var payload = RequestPayload(source);
        var original = JsonSerializer.SerializeToNode(payload);
        var legacy = ProtocolConverter.ConvertRequestWithMetadata(
            payload, source.ToWireValue(), target.ToWireValue(), "upstream-model");
        var canonical = Facade.ToCanonicalRequest(payload, source);
        var typed = Facade.ConvertRequestWithMetadata(canonical, target, "upstream-model");

        AssertRequestContract(legacy.Request, target);
        AssertRequestContract(typed.Request, target);
        AssertEquivalent(
            legacy.Request,
            NormalizeRequestEntryDifferences(legacy.Request, typed.Request, source, target));
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(payload)));

        if (source == ProtocolKind.Responses)
            Assert.Equal("lookup", Assert.Single(legacy.ToolCallMappings!).Value.ResponsesName);
        else
            Assert.Null(legacy.ToolCallMappings);

        if (target == ProtocolKind.Responses)
            Assert.Null(typed.ToolCallMappings);
        else
            Assert.Equal("lookup", Assert.Single(typed.ToolCallMappings!).Value.ResponsesName);

        typed.Request["model"] = "changed";
        var historyKey = target == ProtocolKind.Responses ? "input" : "messages";
        Assert.IsType<List<object?>>(typed.Request[historyKey]).Clear();
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(payload)));
        Assert.NotEmpty(canonical.Messages);
        AssertRequestContract(legacy.Request, target);
    }

    /// <summary>
    /// 固定六方向响应的正文、函数调用、usage 和输入隔离，只规范化新生成的输出项 ID。
    /// </summary>
    [Theory]
    [MemberData(nameof(CrossProtocolPairs))]
    public void ResponseEntriesPreserveEquivalentWireAndUsage(
        ProtocolKind source, ProtocolKind target)
    {
        var payload = ResponsePayload(source);
        var original = JsonSerializer.SerializeToNode(payload);
        var earliestCreated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var legacy = ProtocolConverter.ConvertResponse(
            payload, sourceProtocol: target.ToWireValue(), targetProtocol: source.ToWireValue(),
            originalModel: "client-model");
        var canonical = Facade.ToCanonicalResponse(payload, source, "client-model");
        var typed = Facade.ConvertResponse(canonical, target);

        AssertResponseContract(legacy, target);
        AssertResponseContract(typed, target);
        AssertEquivalentResponses(legacy, typed, source, target, earliestCreated);

        typed["model"] = "changed";
        Assert.IsType<D>(typed["usage"])["input_tokens"] = -1;
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(payload)));
        Assert.Equal(7, canonical.Usage.InputTokens);
        AssertResponseContract(legacy, target);
    }

    /// <summary>
    /// 固定失败响应的跨协议形状，不借强类型迁移收紧或改写错误。
    /// </summary>
    [Theory]
    [MemberData(nameof(CrossProtocolPairs))]
    public void FailedResponseEntriesPreserveEquivalentErrors(
        ProtocolKind source, ProtocolKind target)
    {
        var payload = ResponsePayload(source);
        payload.Remove("choices");
        payload.Remove("content");
        payload.Remove("output");
        payload.Remove("stop_reason");
        payload["status"] = "failed";
        payload["error"] = new D { ["type"] = "upstream_error", ["message"] = "failed" };
        var original = JsonSerializer.SerializeToNode(payload);
        var earliestCreated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var legacy = ProtocolConverter.ConvertResponse(
            payload, target.ToWireValue(), source.ToWireValue(), "client-model");
        var typed = Facade.ConvertResponse(
            Facade.ToCanonicalResponse(payload, source, "client-model"), target);

        Assert.Equal("failed", Assert.IsType<D>(typed["error"])["message"]);
        AssertEquivalentResponses(legacy, typed, source, target, earliestCreated);
        Assert.True(JsonNode.DeepEquals(original, JsonSerializer.SerializeToNode(payload)));
    }

    /// <summary>
    /// 保留失败响应携带工具输出时的既有入口差异，不将门面的拒绝规则传播到生产入口。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    public void PartialFailedToolResponseKeepsExistingFacadeRejection(ProtocolKind source)
    {
        var payload = ResponsePayload(source);
        payload["status"] = "failed";
        payload["error"] = new D { ["type"] = "upstream_error", ["message"] = "failed" };
        var legacy = ProtocolConverter.ConvertResponse(
            payload, ProtocolConverter.Responses, source.ToWireValue(), "client-model");
        var canonical = Facade.ToCanonicalResponse(payload, source, "client-model");

        Assert.Equal("failed", legacy["status"]);
        Assert.Equal("failed", Assert.IsType<D>(legacy["error"])["message"]);
        var error = Assert.Throws<BadRequestException>(
            () => Facade.ConvertResponse(canonical, ProtocolKind.Responses));
        Assert.Equal("Changing a response to failed requires an explicit error.", error.Message);
    }

    /// <summary>
    /// 独立断言两处既有空内容形状，再仅在对照快照中替换已确认的边界差异。
    /// </summary>
    private static JsonNode NormalizeRequestEntryDifferences(
        D legacy, D typed, ProtocolKind source, ProtocolKind target)
    {
        var expected = JsonSerializer.SerializeToNode(legacy)!;
        var actual = JsonSerializer.SerializeToNode(typed)!;
        if (source == ProtocolKind.Messages && target == ProtocolKind.Chat)
        {
            var left = expected["messages"]!.AsArray().Single(item =>
                item!["role"]!.GetValue<string>() == "assistant")!;
            var right = actual["messages"]!.AsArray().Single(item =>
                item!["role"]!.GetValue<string>() == "assistant")!;
            Assert.Empty(left["content"]!.AsArray());
            Assert.Equal(string.Empty, right["content"]!.GetValue<string>());
            right["content"] = left["content"]!.DeepClone();
        }
        else if (source == ProtocolKind.Chat && target == ProtocolKind.Responses)
        {
            var left = expected["input"]!.AsArray().Single(item =>
                item!["type"]?.GetValue<string>() == "message"
                && item["role"]!.GetValue<string>() == "assistant")!;
            var right = actual["input"]!.AsArray().Single(item =>
                item!["type"]?.GetValue<string>() == "message"
                && item["role"]!.GetValue<string>() == "assistant")!;
            var content = Assert.Single(left["content"]!.AsArray())!;
            Assert.Equal("output_text", content["type"]!.GetValue<string>());
            Assert.Equal(string.Empty, content["text"]!.GetValue<string>());
            Assert.Empty(right["content"]!.AsArray());
            right["content"] = left["content"]!.DeepClone();
        }
        return actual;
    }

    /// <summary>
    /// 固定 Messages 的创建值策略差异，其他响应字段继续完整比较。
    /// </summary>
    private static void AssertEquivalentResponses(
        D legacy, D typed, ProtocolKind source, ProtocolKind target, long earliestCreated)
    {
        var expected = NormalizeGeneratedOutputIds(legacy, target);
        var actual = NormalizeGeneratedOutputIds(typed, target);
        if (source == ProtocolKind.Messages && target != ProtocolKind.Messages)
        {
            var field = target == ProtocolKind.Responses ? "created_at" : "created";
            if (expected[field] is { } created)
            {
                Assert.InRange(created.GetValue<long>(), earliestCreated,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                Assert.Equal(123, actual[field]!.GetValue<long>());
                actual[field] = created.DeepClone();
            }
            else
            {
                Assert.Null(actual[field]);
            }
        }
        AssertEquivalent(expected, actual);
    }

    /// <summary>
    /// 使用独立字段期望检查请求，避免只靠两个仍共享旧内核的入口互相验证。
    /// </summary>
    private static void AssertRequestContract(D request, ProtocolKind target)
    {
        Assert.Equal("upstream-model", request["model"]);
        var tokens = target == ProtocolKind.Responses ? "max_output_tokens" : "max_tokens";
        Assert.Equal(64, request[tokens]);
        var tools = Assert.IsType<List<object?>>(request["tools"]);
        var declaration = Assert.IsType<D>(Assert.Single(tools));
        if (target == ProtocolKind.Chat)
            declaration = Assert.IsType<D>(declaration["function"]);
        Assert.Equal("lookup", declaration["name"]);
        var schema = Assert.IsType<D>(
            declaration[target == ProtocolKind.Messages ? "input_schema" : "parameters"]);
        Assert.Equal("object", schema["type"]);
        Assert.Equal("string", Assert.IsType<D>(
            Assert.IsType<D>(schema["properties"])["city"])["type"]);

        var history = Assert.IsType<List<object?>>(
            request[target == ProtocolKind.Responses ? "input" : "messages"]);
        if (target == ProtocolKind.Chat)
        {
            var assistant = history.Cast<D>().Single(item => item["role"] is "assistant");
            AssertInvocation(Assert.IsType<D>(
                Assert.Single(Assert.IsType<List<object?>>(assistant["tool_calls"]))), target);
            var result = history.Cast<D>().Single(item => item["role"] is "tool");
            Assert.Equal("call_lookup", result["tool_call_id"]);
            Assert.Equal("forecast", result["content"]);
        }
        else if (target == ProtocolKind.Responses)
        {
            AssertInvocation(history.Cast<D>().Single(
                item => item.GetValueOrDefault("type") is "function_call"), target);
            var result = history.Cast<D>().Single(
                item => item.GetValueOrDefault("type") is "function_call_output");
            Assert.Equal("call_lookup", result["call_id"]);
            Assert.Equal("forecast", result["output"]);
        }
        else
        {
            var blocks = history.Cast<D>().SelectMany(item =>
                Assert.IsType<List<object?>>(item["content"]).Cast<D>()).ToList();
            AssertInvocation(blocks.Single(item => item["type"] is "tool_use"), target);
            var result = blocks.Single(item => item["type"] is "tool_result");
            Assert.Equal("call_lookup", result["tool_use_id"]);
            Assert.Equal("forecast", result["content"]);
        }
    }

    /// <summary>
    /// 检查目标协议中的调用身份与参数，不规范化客户端提供的 call ID。
    /// </summary>
    private static void AssertInvocation(D call, ProtocolKind target)
    {
        Assert.Equal("call_lookup", call[target == ProtocolKind.Responses ? "call_id" : "id"]);
        var function = target == ProtocolKind.Chat ? Assert.IsType<D>(call["function"]) : call;
        Assert.Equal("lookup", function["name"]);
        var input = target == ProtocolKind.Messages
            ? Assert.IsType<D>(function["input"])
            : Payload(Assert.IsType<string>(function["arguments"]));
        Assert.Equal("Shanghai", input["city"]);
    }

    /// <summary>
    /// 使用独立期望固定响应的目标形状和 token 数量。
    /// </summary>
    private static void AssertResponseContract(D response, ProtocolKind target)
    {
        Assert.Equal("response_stable", response["id"]);
        Assert.Equal("client-model", response["model"]);
        var usage = Assert.IsType<D>(response["usage"]);
        Assert.Equal(7, usage[target == ProtocolKind.Chat ? "prompt_tokens" : "input_tokens"]);
        Assert.Equal(9, usage[target == ProtocolKind.Chat ? "completion_tokens" : "output_tokens"]);
        if (target != ProtocolKind.Messages)
            Assert.Equal(16, usage["total_tokens"]);
        if (target == ProtocolKind.Messages)
            Assert.Equal(3, usage["cache_read_input_tokens"]);
        else
            Assert.Equal(3, Assert.IsType<D>(
                usage[target == ProtocolKind.Chat ? "prompt_tokens_details" : "input_tokens_details"])["cached_tokens"]);

        if (target == ProtocolKind.Chat)
        {
            var choice = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(response["choices"])));
            Assert.Equal("tool_calls", choice["finish_reason"]);
            var message = Assert.IsType<D>(choice["message"]);
            Assert.Equal("hello", message["content"]);
            AssertInvocation(Assert.IsType<D>(
                Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"]))), target);
        }
        else
        {
            var items = Assert.IsType<List<object?>>(
                response[target == ProtocolKind.Responses ? "output" : "content"]).Cast<D>().ToList();
            AssertInvocation(items.Single(item => item["type"] is "function_call" or "tool_use"), target);
            if (target == ProtocolKind.Responses)
            {
                Assert.Equal("completed", response["status"]);
                var message = items.Single(item => item["type"] is "message");
                Assert.Equal("hello", Assert.IsType<D>(
                    Assert.Single(Assert.IsType<List<object?>>(message["content"])))["text"]);
            }
            else
            {
                Assert.Equal("tool_use", response["stop_reason"]);
                Assert.Equal("hello", items.Single(item => item["type"] is "text")["text"]);
            }
        }
    }

    /// <summary>
    /// 仅替换 Responses 新生成的输出项 ID，先验证前缀与唯一性，保留 call_id 等关联字段。
    /// </summary>
    private static JsonNode NormalizeGeneratedOutputIds(D response, ProtocolKind target)
    {
        var snapshot = JsonSerializer.SerializeToNode(response)!;
        if (target != ProtocolKind.Responses)
            return snapshot;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var output = snapshot["output"]!.AsArray();
        for (var index = 0; index < output.Count; index++)
        {
            var item = output[index]!;
            var type = item["type"]!.GetValue<string>();
            var prefix = type switch
            {
                "message" => "msg_",
                "function_call" => "fc_",
                _ => throw new InvalidOperationException($"Unexpected fixture output: {type}")
            };
            var id = item["id"]!.GetValue<string>();
            Assert.StartsWith(prefix, id);
            Assert.True(ids.Add(id), "Generated output IDs must be unique.");
            item["id"] = $"generated_{index}_{type}";
        }
        return snapshot;
    }

    /// <summary>
    /// 按完整 JSON 结构比较结果，忽略对象属性顺序，不忽略字段或数组顺序。
    /// </summary>
    private static void AssertEquivalent(object expected, object actual)
    {
        var left = expected as JsonNode ?? JsonSerializer.SerializeToNode(expected);
        var right = actual as JsonNode ?? JsonSerializer.SerializeToNode(actual);
        Assert.True(JsonNode.DeepEquals(left, right),
            $"Expected: {left!.ToJsonString()}\nActual: {right!.ToJsonString()}");
    }

    /// <summary>
    /// 将独立 JSON 样本解析为协议边界对象，不从待迁移转换器生成样本。
    /// </summary>
    private static D Payload(string json) =>
        (D)ProtocolJson.FromJsonElement(JsonSerializer.Deserialize<JsonElement>(json))!;

    /// <summary>
    /// 为三个来源协议提供相同业务含义的参数、声明、调用和工具结果。
    /// </summary>
    private static D RequestPayload(ProtocolKind source) => Payload(source switch
    {
        ProtocolKind.Chat => """
            {"model":"source-model","max_tokens":64,"temperature":0.2,"messages":[{"role":"user","content":"hello"},{"role":"assistant","content":null,"tool_calls":[{"id":"call_lookup","type":"function","function":{"name":"lookup","arguments":"{\"city\":\"Shanghai\"}"}}]},{"role":"tool","tool_call_id":"call_lookup","content":"forecast"}],"tools":[{"type":"function","function":{"name":"lookup","parameters":{"type":"object","properties":{"city":{"type":"string"}}}}}]}
            """,
        ProtocolKind.Messages => """
            {"model":"source-model","max_tokens":64,"temperature":0.2,"messages":[{"role":"user","content":[{"type":"text","text":"hello"}]},{"role":"assistant","content":[{"type":"tool_use","id":"call_lookup","name":"lookup","input":{"city":"Shanghai"}}]},{"role":"user","content":[{"type":"tool_result","tool_use_id":"call_lookup","content":"forecast"}]}],"tools":[{"name":"lookup","input_schema":{"type":"object","properties":{"city":{"type":"string"}}}}]}
            """,
        ProtocolKind.Responses => """
            {"model":"source-model","max_output_tokens":64,"temperature":0.2,"input":[{"role":"user","content":[{"type":"input_text","text":"hello"}]},{"type":"function_call","call_id":"call_lookup","name":"lookup","arguments":"{\"city\":\"Shanghai\"}"},{"type":"function_call_output","call_id":"call_lookup","output":"forecast"}],"tools":[{"type":"function","name":"lookup","parameters":{"type":"object","properties":{"city":{"type":"string"}}}}]}
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    });

    /// <summary>
    /// 为三个来源协议提供相同正文、调用和 usage，固定输入中的模型、响应 ID 与创建值。
    /// </summary>
    private static D ResponsePayload(ProtocolKind source) => Payload(source switch
    {
        ProtocolKind.Chat => """
            {"id":"response_stable","model":"upstream-model","created":123,"choices":[{"index":0,"message":{"role":"assistant","content":"hello","tool_calls":[{"id":"call_lookup","type":"function","function":{"name":"lookup","arguments":"{\"city\":\"Shanghai\"}"}}]},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":7,"completion_tokens":9,"total_tokens":16,"prompt_tokens_details":{"cached_tokens":3}}}
            """,
        ProtocolKind.Messages => """
            {"id":"response_stable","model":"upstream-model","created":123,"type":"message","role":"assistant","content":[{"type":"text","text":"hello"},{"type":"tool_use","id":"call_lookup","name":"lookup","input":{"city":"Shanghai"}}],"stop_reason":"tool_use","usage":{"input_tokens":7,"output_tokens":9,"cache_read_input_tokens":3,"cache_creation_input_tokens":0}}
            """,
        ProtocolKind.Responses => """
            {"id":"response_stable","model":"upstream-model","created_at":123,"status":"completed","output":[{"id":"message_original","type":"message","role":"assistant","content":[{"type":"output_text","text":"hello"}]},{"id":"function_original","type":"function_call","call_id":"call_lookup","name":"lookup","arguments":"{\"city\":\"Shanghai\"}"}],"usage":{"input_tokens":7,"output_tokens":9,"total_tokens":16,"input_tokens_details":{"cached_tokens":3}}}
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    });
}
