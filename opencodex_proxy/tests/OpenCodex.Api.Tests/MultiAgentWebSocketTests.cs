using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.DTOs.Proxy;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;
using static OpenCodex.Api.Tests.MultiAgentApiTestContext;

namespace OpenCodex.Api.Tests;

public sealed class MultiAgentWebSocketTests
{
    [Fact]
    public async Task NativeResponsesRouteKeepsPassthroughWhenSimulationIsEnabled()
    {
        using var test = new MultiAgentApiTestContext(ctx => Stream(ctx, Events(Terminal(Message("native")))));
        test.RouteCandidates =
        [
            new ProxyRouteDto(new D { ["id"] = Guid.NewGuid().ToString(), ["type"] = "responses" },
                "fake", "mapped-fake", false, true)
        ];
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        await socket.Until("response.completed", test.Lifetime.Token);
        socket.ClientClose();
        await operation;

        Assert.Empty(test.CatalogCalls);
        Assert.DoesNotContain(socket.Sent, item => Type(item) == "response.created");
        Assert.Single(test.FakeEndpoint.Calls);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CreateUsesChannelSimulationBeforeGlobal(bool globalEnabled, bool channelEnabled)
    {
        using var test = new MultiAgentApiTestContext(ctx => Stream(ctx, Events(Terminal(Message("done")))));
        test.CatalogEnabled = globalEnabled;
        test.ChannelCatalogEnabled = channelEnabled;
        var channelId = Guid.NewGuid();
        test.RouteCandidates =
        [
            new ProxyRouteDto(new D { ["id"] = channelId.ToString(), ["type"] = "chat" },
                "fake", "mapped-fake", false, true)
        ];
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        await socket.Until("response.completed", test.Lifetime.Token);
        socket.ClientClose();
        await operation;

        Assert.Equal((channelId, "fake", "mapped-fake"), Assert.Single(test.CatalogCalls));
        Assert.Equal(channelEnabled, socket.Sent.Any(item => Type(item) == "response.created"));
    }

    private static D Create() { var request = Request(); request["type"] = "response.create"; return request; }
    private static D Injection(string response, string call) => new()
    {
        ["type"] = "response.inject", ["response_id"] = response,
        ["input"] = new List<object?> { new D { ["type"] = "function_call_output", ["call_id"] = call, ["output"] = "42" } }
    };

    [Fact]
    public async Task ToolInjectionAcknowledgesThenCompletionRejectsLaterAndUnknownResponses()
    {
        var calls = 0;
        using var test = new MultiAgentApiTestContext(ctx =>
        {
            if (++calls == 1)
                return Stream(ctx, Events(Terminal(new D { ["type"] = "function_call", ["id"] = "tool", ["name"] = "lookup", ["call_id"] = "up_call", ["arguments"] = "{}" })));
            Assert.Contains("42", WebSearchPayload.JsonDumps(ctx.Payload!["input"]));
            return Stream(ctx, Events(Terminal(Message("VERIFIED:42"))));
        });
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        var created = await socket.Until("response.created", test.Lifetime.Token);
        var responseId = (string)((D)created["response"]!)["id"]!;
        var done = await socket.Until("response.output_item.done", test.Lifetime.Token);
        var callId = (string)((D)done["item"]!)["call_id"]!;
        var injection = Injection(responseId, callId);
        socket.ClientSend(injection);
        var ack = await socket.Until("response.inject.created", test.Lifetime.Token);
        Assert.Equal(responseId, ack["response_id"]);
        await socket.Until("response.completed", test.Lifetime.Token);
        socket.ClientSend(injection);
        var late = await socket.Until("response.inject.failed", test.Lifetime.Token);
        Assert.Equal("response_already_completed", ((D)late["error"]!)["code"]);
        Assert.Equal(WebSearchPayload.JsonDumps(injection["input"]), WebSearchPayload.JsonDumps(late["input"]));
        socket.ClientSend(Injection("unknown", callId));
        var unknown = await socket.Until("response.inject.failed", test.Lifetime.Token);
        Assert.Equal("response_not_found", ((D)unknown["error"]!)["code"]);
        socket.ClientClose();
        await operation;
        Assert.Single(socket.Sent, e => Type(e) == "response.completed");
        var sequence = socket.Sent.Where(e => e.ContainsKey("sequence_number")).Select(e => Convert.ToInt64(e["sequence_number"])).ToArray();
        Assert.True(sequence.Zip(sequence.Skip(1)).All(pair => pair.First < pair.Second));
    }

    [Fact]
    public async Task InjectionByteQuotaRejectsWithoutExecutionAndNextSmallInputStillSucceeds()
    {
        var calls=0;
        var config=new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["MultiAgent:Streaming:MaxPendingInjectionBytes"]="1024",["MultiAgent:Streaming:MaxPendingInjections"]="1" }).Build();
        using var test=new MultiAgentApiTestContext(ctx=>++calls==1
            ?Stream(ctx,Events(Terminal(new D{["type"]="function_call",["id"]="tool",["name"]="lookup",["call_id"]="up",["arguments"]="{}"})))
            :Stream(ctx,Events(Terminal(Message("accepted small input")))),configuration:config);
        var socket=test.Socket();var operation=test.Service.ResponsesWebSocket();socket.ClientSend(Create());
        var created=await socket.Until("response.created",test.Lifetime.Token);var response=(string)((D)created["response"]!)["id"]!;
        var tool=await socket.Until("response.output_item.done",test.Lifetime.Token);var call=(string)((D)tool["item"]!)["call_id"]!;
        var large=Injection(response,call);((D)((List<object?>)large["input"]!)[0]!)["output"]=new string('x',4096);socket.ClientSend(large);
        var rejected=await socket.Until("response.inject.failed",test.Lifetime.Token);Assert.Equal("queue_limit_exceeded",((D)rejected["error"]!)["code"]);Assert.Equal(1,calls);
        socket.ClientSend(Injection(response,call));await socket.Until("response.inject.created",test.Lifetime.Token);await socket.Until("response.completed",test.Lifetime.Token);
        Assert.Equal(2,calls);socket.ClientClose();await operation;
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{\"type\":\"response.inject\",\"response_id\":\"x\",\"input\":[]}")]
    [InlineData("{\"type\":\"response.inject\",\"response_id\":\"x\",\"input\":[{\"type\":\"function_call_output\"}]}")]
    [InlineData("{\"type\":\"unknown\"}")]
    public async Task InvalidSchemaReturnsErrorAndCloses(string input)
    {
        using var test = new MultiAgentApiTestContext(_ => throw new Exception("must not call"));
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientRaw(input);
        Assert.Equal(400L, Convert.ToInt64((await socket.Until("error", test.Lifetime.Token))["status"]));
        await operation;
        Assert.NotEqual(System.Net.WebSockets.WebSocketState.Open, socket.State);
        Assert.Empty(test.FakeEndpoint.Calls);
    }

    [Fact]
    public async Task DisconnectCancelsActiveModel()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = new MultiAgentApiTestContext(async ctx =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, ctx.CancellationToken); }
            catch (OperationCanceledException) { cancelled.SetResult(); throw; }
            throw new Exception("unreachable");
        });
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        await started.Task.WaitAsync(test.Lifetime.Token);
        socket.ClientClose();
        await cancelled.Task.WaitAsync(test.Lifetime.Token);
        await operation;
        Assert.DoesNotContain(socket.Sent, e => Type(e) == "response.completed");
    }

    [Fact]
    public async Task ConcurrentCreateIsRejectedWithoutCancellingTheExistingModel()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = new MultiAgentApiTestContext(async ctx =>
        {
            started.TrySetResult();
            using var registration = ctx.CancellationToken.Register(() => cancelled.TrySetResult());
            await Task.Delay(Timeout.Infinite, ctx.CancellationToken);
            throw new Exception("unreachable");
        });
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        await started.Task.WaitAsync(test.Lifetime.Token);
        socket.ClientSend(Create());
        var error = await socket.Until("error", test.Lifetime.Token);
        Assert.Contains("Only one response", (string)((D)error["error"]!)["message"]!);
        Assert.False(operation.IsCompleted);
        Assert.False(cancelled.Task.IsCompleted);
        socket.ClientClose();
        await cancelled.Task.WaitAsync(test.Lifetime.Token);
        await operation;
        Assert.Single(test.FakeEndpoint.Calls);
    }

    /// <summary>
    /// 非法中断命令不改变活动响应，连接随后仍可接受有效中断并释放模型。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectedInterruptKeepsConnectionAndActiveResponse(bool invalidMode)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = new MultiAgentApiTestContext(async ctx =>
        {
            started.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ctx.CancellationToken); }
            catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            throw new InvalidOperationException("An interrupted model cannot complete.");
        });
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        try
        {
            socket.ClientSend(Create());
            var created = (D)(await socket.Until("response.created", test.Lifetime.Token))["response"]!;
            var responseId = (string)created["id"]!;
            await started.Task.WaitAsync(test.Lifetime.Token);
            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt",
                ["response_id"] = invalidMode ? responseId : "unknown-response",
                ["mode"] = invalidMode ? "invalid-mode" : "discard_partial_items"
            });
            var rejected = await socket.Until("response.interrupt.failed", test.Lifetime.Token);
            Assert.Equal(invalidMode ? "invalid_request" : "response_not_found", ((D)rejected["error"]!)["code"]);
            Assert.Equal(System.Net.WebSockets.WebSocketState.Open, socket.State);
            Assert.False(cancelled.Task.IsCompleted);
            Assert.False(operation.IsCompleted);
            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt", ["response_id"] = responseId, ["mode"] = "discard_partial_items"
            });
            var accepted = await socket.Until("response.interrupt.accepted", test.Lifetime.Token);
            Assert.Equal(responseId, accepted["response_id"]);
            await cancelled.Task.WaitAsync(test.Lifetime.Token);
            var incomplete = (D)(await socket.Until("response.incomplete", test.Lifetime.Token))["response"]!;
            Assert.Equal(responseId, incomplete["id"]);
            Assert.Equal("interrupted", ((D)incomplete["incomplete_details"]!)["reason"]);
        }
        finally
        {
            socket.ClientClose();
            await operation;
        }
        Assert.Single(test.FakeEndpoint.Calls);
        Assert.DoesNotContain(socket.Sent, item => Type(item) is "response.completed" or "response.failed");
        Assert.Single(socket.Sent, item => Type(item) == "response.incomplete");
    }

    [Fact]
    public async Task InterruptCancelsServerAgentResponseAndAllowsNextCreate()
    {
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = new MultiAgentApiTestContext(async ctx =>
        {
            if (Interlocked.Increment(ref calls) > 1)
                return await Stream(ctx, Events(Terminal(Message("NEXT"))));

            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ctx.CancellationToken);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }
            throw new InvalidOperationException("The interrupted model request cannot complete.");
        });
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        try
        {
            socket.ClientSend(Create());
            var created = (D)(await socket.Until("response.created", test.Lifetime.Token))["response"]!;
            var responseId = (string)created["id"]!;
            await started.Task.WaitAsync(test.Lifetime.Token);

            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt",
                ["response_id"] = responseId,
                ["mode"] = "discard_partial_items"
            });

            using var interruptTimeout = CancellationTokenSource.CreateLinkedTokenSource(test.Lifetime.Token);
            interruptTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            var accepted = await socket.Until("response.interrupt.accepted", interruptTimeout.Token);
            Assert.Equal(responseId, accepted["response_id"]);
            await cancelled.Task.WaitAsync(interruptTimeout.Token);
            var incomplete = await socket.Until("response.incomplete", interruptTimeout.Token);
            var interruptedResponse = JsonDictionaryValue.Object(
                incomplete, "response", WebSearchPayload.DeepCopyObject);
            Assert.Equal(responseId, interruptedResponse["id"]);
            Assert.Equal("incomplete", interruptedResponse["status"]);
            Assert.Equal(
                "interrupted",
                JsonDictionaryValue.String(
                    JsonDictionaryValue.Object(
                        interruptedResponse, "incomplete_details", WebSearchPayload.DeepCopyObject),
                    "reason"));
            var interruptEvents = socket.Sent
                .Where(item => Type(item) is "response.interrupt.accepted" or "response.incomplete")
                .Select(Type)
                .ToArray();
            Assert.Equal(
                ["response.interrupt.accepted", "response.incomplete"],
                interruptEvents);
            Assert.Equal(System.Net.WebSockets.WebSocketState.Open, socket.State);

            while (socket.Outgoing.Reader.TryRead(out _)) { }
            socket.ClientSend(Create());
            var completed = (D)(await socket.Until("response.completed", test.Lifetime.Token))["response"]!;
            Assert.Contains("NEXT", System.Text.Json.JsonSerializer.Serialize(completed));
            Assert.Equal(2, calls);
        }
        finally
        {
            socket.ClientClose();
            await operation;
        }
    }

    [Fact]
    public async Task CatalogDisabledModelUsesGenericWebSocket()
    {
        using var test = new MultiAgentApiTestContext(
            ctx => Stream(ctx, Events(Terminal(Message("GENERIC")))));
        test.CatalogEnabled = false;
        var socket = test.Socket();
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        await socket.Until("response.completed", test.Lifetime.Token);
        socket.ClientClose();
        await operation;
        Assert.Single(test.FakeEndpoint.Calls);
    }

    [Fact]
    public async Task ConcurrentCreateCannotSilentlyDropAnAlreadyQueuedInjection()
    {
        var releaseToolEvent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var test = new MultiAgentApiTestContext(ctx => Stream(ctx, Events(Terminal(new D
        {
            ["type"] = "function_call", ["name"] = "lookup", ["id"] = "tool", ["call_id"] = "up", ["arguments"] = "{}"
        }))));
        var socket = test.Socket();
        socket.OnServerSend = async (item, ct) =>
        {
            if (Type(item) == "response.output_item.done" && Type((D)item["item"]!) == "function_call")
                await releaseToolEvent.Task.WaitAsync(ct);
        };
        var operation = test.Service.ResponsesWebSocket();
        socket.ClientSend(Create());
        await socket.Received.Reader.ReadAsync(test.Lifetime.Token);
        var created = await socket.Until("response.created", test.Lifetime.Token);
        var id = (string)((D)created["response"]!)["id"]!;
        var tool = await socket.Until("response.output_item.done", test.Lifetime.Token);
        socket.ClientSend(Injection(id, (string)((D)tool["item"]!)["call_id"]!));
        socket.ClientSend(Create());
        Assert.Equal("response.inject", Type(await socket.Received.Reader.ReadAsync(test.Lifetime.Token)));
        Assert.Equal("response.create", Type(await socket.Received.Reader.ReadAsync(test.Lifetime.Token)));
        releaseToolEvent.SetResult();
        D acknowledgement;
        do { acknowledgement = await socket.Outgoing.Reader.ReadAsync(test.Lifetime.Token); }
        while (Type(acknowledgement) is not ("response.inject.created" or "response.inject.failed"));
        Assert.Equal(id, JsonDictionaryValue.String(acknowledgement, "response_id"));
        Assert.False(operation.IsCompleted);
        socket.ClientClose();
        await operation;
    }
}
