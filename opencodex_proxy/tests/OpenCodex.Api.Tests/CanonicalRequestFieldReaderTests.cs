using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Errors;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalRequestFieldReaderTests
{
    [Fact]
    public void StrictMessagesKeepWirePriorityFieldMaskAndUnknownExtension()
    {
        var message = new CanonicalMessage
        {
            Role = "user", WireRole = new("assistant"), WireContent = new(null),
            WireFields = new HashSet<string>(["role", "content", "vendor"], StringComparer.Ordinal),
            ExtensionData = new() { ["role"] = ProtocolJson.ToElement("system"), ["name"] = ProtocolJson.ToElement(17),
                ["vendor"] = ProtocolJson.ToElement(new D { ["flag"] = true }) },
            WireExtensionData = new D { ["vendor"] = new D { ["flag"] = false }, ["wire_only"] = 17 }
        };
        var snapshot = StrictMessages(message).Single();
        Assert.Equal("assistant", snapshot.Role);
        Assert.Empty(snapshot.Content);
        Assert.Null(snapshot.WireRole);
        Assert.Null(snapshot.Name);
        Assert.Null(snapshot.WireExtensionData);
        Assert.True(snapshot.ExtensionData!["vendor"].GetProperty("flag").GetBoolean());
        Assert.False(snapshot.ExtensionData.ContainsKey("wire_only"));
        Assert.True(snapshot.WireFields!.SetEquals(["role", "content", "vendor"]));
    }

    [Fact]
    public void StrictMessagesValidateWholeBatchCallsBeforeEarlierInvalidRole()
    {
        var invalidRole = new CanonicalMessage { Role = "user", WireRole = new(17), WireContent = new("hello") };
        var invalidCall = new CanonicalMessage { Role = "assistant",
            ToolCalls = [new() { Id = "", Name = "lookup", Arguments = ProtocolJson.ToElement(new D()) }] };
        Assert.Throws<JsonException>(() => StrictMessages(invalidRole));
        var error = Assert.Throws<BadRequestException>(() => StrictMessages(invalidRole, invalidCall));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
    }

    [Fact]
    public void StrictMessagesValidateCallsEvenWhenFinalFieldIsAbsent()
    {
        var message = new CanonicalMessage { Role = "assistant",
            WireFields = new HashSet<string>(["role", "content"], StringComparer.Ordinal),
            ToolCalls = [new() { Id = "", Name = "lookup", Arguments = ProtocolJson.ToElement(new D()) }] };
        var error = Assert.Throws<BadRequestException>(() => StrictMessages(message));
        Assert.Equal("A canonical request tool call requires id, name and arguments.", error.Message);
    }

    [Fact]
    public void StrictMessagesKeepMissingRoleDefaultWithoutReadingMaskedName()
    {
        var message = new CanonicalMessage { Role = "assistant", WireRole = new("system"),
            WireName = new(17), WireContent = new("hello"),
            WireFields = new HashSet<string>(["content"], StringComparer.Ordinal) };
        var snapshot = StrictMessages(message).Single();
        Assert.Equal("user", snapshot.Role);
        Assert.Null(snapshot.Name);
        Assert.Equal("hello", Assert.Single(snapshot.Content).Text);
        Assert.True(snapshot.WireFields!.SetEquals(["content"]));
    }

    private static IList<CanonicalMessage> StrictMessages(params CanonicalMessage[] messages) =>
        CanonicalModelMapper.FromRequestFields("m", messages.ToList(), new List<CanonicalToolDefinition>(), null, new D(),
            ProtocolKind.Messages, preserveWireValues: false).Messages;

    [Theory]
    [InlineData(ProtocolKind.Chat, false)]
    [InlineData(ProtocolKind.Messages, false)]
    [InlineData(ProtocolKind.Responses, false)]
    [InlineData(ProtocolKind.Chat, true)]
    [InlineData(ProtocolKind.Messages, true)]
    [InlineData(ProtocolKind.Responses, true)]
    public void TypedToolFieldsKeepBoundaryNameAndSchema(ProtocolKind source, bool wire)
    {
        var schema = new D { ["ratio"] = 0.123456789012345678m };
        var tool = CanonicalModelMapper.CreateRequestToolDefinition("alpha__lookup", null, schema,
            new D { ["namespace"] = "alpha", ["native_type"] = "function", ["description"] = 17 }, preserveWireValues: true);
        var tools = new List<CanonicalToolDefinition> { tool };
        var request = CanonicalModelMapper.FromRequestFields("m", new List<object?>(), tools, null, new D(), source, wire);

        var actual = Assert.Single(request.Tools);
        Assert.Equal("lookup", actual.Name);
        Assert.Equal("alpha", actual.Namespace);
        Assert.Equal("function", actual.Type);
        Assert.Equal("function", actual.NativeType);
        if (wire)
        {
            Assert.Same(tools, request.Tools);
            Assert.Same(schema, actual.WireInputSchema!.Value.Value);
        }
        else
        {
            Assert.NotSame(tools, request.Tools);
            Assert.NotSame(tool, actual);
            schema["ratio"] = 17;
            Assert.Equal(0.123456789012345678m, actual.InputSchema!.Value.GetProperty("ratio").GetDecimal());
            Assert.Equal(17, actual.ExtensionData!["description"].GetInt32());
        }
        Assert.DoesNotContain("Wire", JsonSerializer.Serialize(request), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyTypedMessageListKeepsBoundary(bool wire)
    {
        var messages = new List<CanonicalMessage>();
        var request = CanonicalModelMapper.FromRequestFields("m", messages, new List<object?>(), null, new D(),
            ProtocolKind.Messages, wire);

        Assert.Empty(request.Messages);
        if (wire) Assert.Same(messages, request.Messages);
        else Assert.NotSame(messages, request.Messages);
        var output = ProtocolConverter.RenderCanonicalChatRequest(request, null, false);
        Assert.Empty(Assert.IsType<List<object?>>(output["messages"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypedWireMessageKeepsAbsentAndNullFields(bool includeCalls)
    {
        var fields = new HashSet<string>(["role", "content"], StringComparer.Ordinal);
        if (includeCalls) fields.Add("tool_calls");
        var message = new CanonicalMessage
        {
            Role = "assistant", WireRole = new("assistant"), WireContent = new(null), WireFields = fields
        };
        var request = CanonicalModelMapper.FromRequestFields("m", new List<CanonicalMessage> { message },
            new List<object?>(), null, new D(), ProtocolKind.Messages, preserveWireValues: true);

        var projected = ProtocolConverter.ProjectCanonicalRequestMessage(Assert.Single(request.Messages));
        Assert.True(projected.ContainsKey("content"));
        Assert.Null(projected["content"]);
        Assert.Equal(includeCalls, projected.ContainsKey("tool_calls"));
        if (includeCalls) Assert.Null(projected["tool_calls"]);
        Assert.False(projected.ContainsKey("reasoning_content"));
        Assert.False(projected.ContainsKey("is_error"));
    }

    /// <summary>
    /// 公开字段是独立快照；内部 wire 路径则保留调用方已交付的类型列表。
    /// </summary>
    [Fact]
    public void PublicTypedMessageFieldsSnapshotContentAndArguments()
    {
        var content = new List<object?> { new D { ["type"] = "text", ["text"] = "before" } };
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var call = new CanonicalToolCall
        {
            Id = "one", Name = "lookup", WireId = new("one"), WireName = new("lookup"),
            WireArguments = new(arguments)
        };
        var message = new CanonicalMessage
        {
            Role = "assistant", WireContent = new(content), ToolCalls = [call]
        };
        var messages = new List<CanonicalMessage> { message };
        var request = CanonicalModelMapper.FromRequestFields("m", messages, new List<object?>(), null, new D(),
            ProtocolKind.Messages, preserveWireValues: false);

        Assert.IsType<D>(content[0])["text"] = "after";
        arguments["ratio"] = 17;
        messages.Clear();

        var snapshot = Assert.Single(request.Messages);
        Assert.Equal("before", Assert.Single(snapshot.Content).Text);
        Assert.Equal(0.123456789012345678m, Assert.Single(snapshot.ToolCalls!).Arguments.GetProperty("ratio").GetDecimal());
        Assert.DoesNotContain("Wire", JsonSerializer.Serialize(request), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypedMessageFieldsKeepBoundaryAndContentShape(bool wire)
    {
        var messages = new List<CanonicalMessage>
        {
            new() { Role = "user", Content = [new() { Type = "text", Text = "hello" }],
                WireContent = new("hello"), WireFields = new HashSet<string>(["role", "content"], StringComparer.Ordinal) }
        };
        var request = CanonicalModelMapper.FromRequestFields("m", messages, new List<object?>(), null, new D(),
            ProtocolKind.Messages, wire);
        Assert.Equal("hello", Assert.Single(Assert.Single(request.Messages).Content).Text);
        if (wire) Assert.Same(messages, request.Messages);
        else
        {
            Assert.NotSame(messages, request.Messages);
            Assert.NotSame(messages[0], request.Messages[0]);
        }
        var output = ProtocolConverter.RenderCanonicalChatRequest(request, null, false);
        var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(output["messages"])));
        Assert.Equal("hello", message["content"]);
    }

    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void FieldsKeepPublicCanonicalContract(ProtocolKind source)
    {
        var request = CanonicalModelMapper.FromRequestFields(
            "m", new List<object?> { new D { ["role"] = "user", ["content"] = "hello" } },
            new List<object?> { new D
                { ["name"] = "lookup", ["parameters"] = new D { ["ratio"] = 0.123456789012345678m } } },
            "auto", new D { ["temperature"] = 0.123456789012345678m }, source,
            extensions: new Dictionary<string, JsonElement> { ["vendor_flag"] = ProtocolJson.ToElement(17) });

        Assert.Equal(source, request.SourceProtocol);
        Assert.Equal("m", request.Model);
        Assert.Equal("hello", Assert.Single(Assert.Single(request.Messages).Content).Text);
        var tool = Assert.Single(request.Tools);
        Assert.Equal("lookup", tool.Name);
        Assert.Equal(0.123456789012345678m, tool.InputSchema!.Value.GetProperty("ratio").GetDecimal());
        Assert.Equal("auto", request.ToolChoice!.Value.GetString());
        Assert.Equal(0.123456789012345678m, request.Parameters!["temperature"].GetDecimal());
        Assert.Equal(17, request.ExtensionData!["vendor_flag"].GetInt32());
        Assert.DoesNotContain("Wire", JsonSerializer.Serialize(request), StringComparison.Ordinal);
    }

    /// <summary>
    /// 三个来源的内部字段读取保持 wire 身份与参数精度，不泄露内部记录。
    /// </summary>
    [Theory]
    [InlineData(ProtocolKind.Chat)]
    [InlineData(ProtocolKind.Messages)]
    [InlineData(ProtocolKind.Responses)]
    public void FieldsKeepLegacyWireAcrossTargets(ProtocolKind source)
    {
        var arguments = new D { ["ratio"] = 0.123456789012345678m };
        var request = CanonicalModelMapper.FromRequestFields(
            7, new List<object?> { new D
            {
                ["role"] = "assistant", ["content"] = "hello",
                ["tool_calls"] = new List<object?> { new D
                    { ["id"] = 9, ["function"] = new D { ["name"] = 12, ["arguments"] = arguments } } }
            } },
            new List<object?>(), null, new D { ["temperature"] = 0.123456789012345678m }, source,
            preserveWireValues: true);
        Assert.Equal(source, request.SourceProtocol);
        foreach (var type in new[] { typeof(CanonicalRequest), typeof(CanonicalMessage), typeof(CanonicalToolCall), typeof(CanonicalToolDefinition) })
            Assert.DoesNotContain(JsonSerializerOptions.Default.GetTypeInfo(type).Properties,
                property => property.Name.StartsWith("Wire", StringComparison.Ordinal));

        foreach (var target in Enum.GetValues<ProtocolKind>())
        {
            var wire = target switch
            {
                ProtocolKind.Chat => ProtocolConverter.RenderCanonicalChatRequest(request, null, false),
                ProtocolKind.Responses => ProtocolConverter.RenderCanonicalResponsesRequest(request, false),
                _ => ProtocolConverter.RenderCanonicalMessagesRequest(request, null, false)
            };
            Assert.Equal(7, wire["model"]);
            Assert.Equal(0.123456789012345678m, wire["temperature"]);
            D call;
            if (target == ProtocolKind.Responses)
            {
                call = Assert.IsType<List<object?>>(wire["input"]).OfType<D>()
                    .Single(item => item.GetValueOrDefault("type") is "function_call");
                Assert.Equal(9, call["call_id"]);
                Assert.Equal(12, call["name"]);
                Assert.Same(arguments, call["arguments"]);
            }
            else
            {
                var message = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(wire["messages"])));
                if (target == ProtocolKind.Chat)
                {
                    call = Assert.IsType<D>(Assert.Single(Assert.IsType<List<object?>>(message["tool_calls"])));
                    var function = Assert.IsType<D>(call["function"]);
                    Assert.Equal(12, function["name"]);
                    Assert.Same(arguments, function["arguments"]);
                }
                else
                {
                    call = Assert.IsType<List<object?>>(message["content"]).OfType<D>()
                        .Single(item => item.GetValueOrDefault("type") is "tool_use");
                    Assert.Equal(12, call["name"]);
                    Assert.Same(arguments, call["input"]);
                }
                Assert.Equal(9, call["id"]);
            }
        }
    }
}
