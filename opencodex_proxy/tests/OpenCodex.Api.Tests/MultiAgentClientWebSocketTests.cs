using System.Text.Json;
using OpenCodex.ProtocolConversion;
using OpenCodex.Core.Services.MultiAgent;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;
using static OpenCodex.Api.Tests.MultiAgentApiTestContext;
using static OpenCodex.Api.Tests.MultiAgentClientResponseTests;

namespace OpenCodex.Api.Tests;

public sealed class MultiAgentClientWebSocketTests
{
    [Fact]
    public async Task RepeatedCreatesDoNotReuseTheConnectionHeadersTurnIdentity()
    {
        using var root = Root(ctx => Stream(ctx, Events(Terminal(Message("DONE")))));
        root.Http.Request.Headers["x-codex-turn-metadata"] = """{"thread_id":"root-thread","agent_name":"/root","turn_id":"connection-turn"}""";
        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        try
        {
            var create = ClientRequest();
            create["type"] = "response.create";
            socket.ClientSend(create);
            var first = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            socket.ClientSend(create);
            var second = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            Assert.Equal(2, root.FakeEndpoint.Calls.Count);
            Assert.NotEqual(first["id"], second["id"]);
        }
        finally { socket.ClientClose(); await operation; }
    }

    [Fact]
    public async Task WebSocketPrewarmDoesNotCallModelAndRemainsAvailableAsContinuation()
    {
        var calls = 0;
        using var root = Root(ctx =>
        {
            calls++;
            return Stream(ctx, Events(Terminal(Message("DONE"))));
        });
        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        try
        {
            var prewarm = ClientRequest();
            prewarm["type"] = "response.create";
            prewarm["generate"] = false;
            prewarm["input"] = new List<object?>();
            socket.ClientSend(prewarm);

            var created = (D)(await socket.Until("response.created", root.Lifetime.Token))["response"]!;
            var warm = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            Assert.StartsWith("resp_ocx_warm_", (string)created["id"]!, StringComparison.Ordinal);
            Assert.Equal(created["id"], warm["id"]);
            Assert.Empty(Output(warm));
            Assert.Equal(0, calls);
            Assert.Empty(root.FakeEndpoint.Calls);

            var actual = ClientRequest();
            actual["type"] = "response.create";
            actual["previous_response_id"] = warm["id"];
            socket.ClientSend(actual);

            var completed = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            Assert.Contains("DONE", JsonSerializer.Serialize(completed));
            Assert.Equal(1, calls);
            Assert.DoesNotContain("generate", root.FakeEndpoint.Calls.Single().Payload!.Keys);
            Assert.Contains("root task", JsonSerializer.Serialize(root.FakeEndpoint.Calls.Single().Payload!["input"]));
        }
        finally { socket.ClientClose(); await operation; }
    }

    [Fact]
    public async Task ResponsesUpstreamPublishesAnonymousToolSearchWithoutDeclaredIdentityValidation()
    {
        var call = new D
        {
            ["id"] = "search-item",
            ["type"] = "tool_search_call",
            ["status"] = "completed",
            ["call_id"] = "search-call",
            ["execution"] = "client",
            ["arguments"] = new D { ["query"] = "browser" }
        };
        using var root = Root(async ctx =>
        {
            await Stream(ctx, Events(
                new D { ["type"] = "response.output_item.added", ["output_index"] = 0, ["item"] = call },
                new D { ["type"] = "response.output_item.done", ["output_index"] = 0, ["item"] = call },
                Terminal(call)));
            return new ProxyEndpointResult(200, null, true, ProtocolConverter.Responses);
        });
        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        try
        {
            var create = ClientRequest();
            create["type"] = "response.create";
            create["tools"] = new List<object?> { new D { ["type"] = "tool_search", ["execution"] = "client" } };
            socket.ClientSend(create);

            var completed = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            var output = Assert.Single(Output(completed));
            Assert.Equal("tool_search_call", output["type"]);
            Assert.False(output.ContainsKey("name"));
            Assert.DoesNotContain(socket.Sent, item => Type(item) == "response.failed");
        }
        finally { socket.ClientClose(); await operation; }
    }

    [Fact]
    public async Task WebSocketNativeToolsWithoutIdentityCannotSilentlyBecomeLegacyAgents()
    {
        using var context = new MultiAgentApiTestContext(ctx => Stream(ctx, Events(Terminal(Message("unexpected legacy")))));
        var socket = context.Socket();
        var operation = context.Service.ResponsesWebSocket();
        var create = ClientRequest();
        create["type"] = "response.create";
        socket.ClientSend(create);
        try
        {
            var first = await socket.Outgoing.Reader.ReadAsync(context.Lifetime.Token);
            Assert.Equal("error", Type(first));
            Assert.Contains("thread", JsonSerializer.Serialize(first), StringComparison.OrdinalIgnoreCase);
            Assert.Empty(context.FakeEndpoint.Calls);
        }
        finally
        {
            socket.ClientClose();
            await operation;
        }
    }

    [Fact]
    public async Task WebSocketToolResultUsesNextCreateAndSharesNativeIdentityWithHttpChild()
    {
        var calls = 0;
        using var root = Root(ctx => Stream(ctx, Events(Terminal(++calls == 1
            ? Spawn("spawn_a", "audit", "gpt-6-luna", "audit source") : Message("PARENT DONE")))));
        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        try
        {
            var create = ClientRequest();
            create["type"] = "response.create";
            socket.ClientSend(create);
            var first = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            var tool = Output(first).Single();
            Assert.Equal("collaboration", tool["namespace"]);
            Assert.Equal("spawn_agent", tool["name"]);
            using var child = Child(root, "audit", "child-thread", ctx => Stream(ctx, Events(Terminal(Message("CHILD DONE")))));
            child.CatalogEnabled = false;
            var childResponse = await Complete(child, ClientRequest("gpt-6-luna", "audit source"));
            Assert.Contains("CHILD DONE", JsonSerializer.Serialize(childResponse));
            var next = Continue(first, SpawnResult(tool, "/root/audit"));
            next["type"] = "response.create";
            socket.ClientSend(next);
            var completed = await socket.Until("response.completed", root.Lifetime.Token);
            Assert.Contains("PARENT DONE", JsonSerializer.Serialize(completed));
            Assert.NotNull(await root.NativeStore.TryGetAsync(root.Key, "child-thread", root.Lifetime.Token));
            Assert.Null(await root.ClientStore.TryGetAsync(root.Key, "root-thread", "child-thread", root.Lifetime.Token));
            Assert.Equal("gpt-6-luna", child.FakeEndpoint.Calls.Single().Payload!["model"]);
            Assert.Equal(2, root.FakeEndpoint.Calls.Count);
        }
        finally { socket.ClientClose(); await operation; }
    }

    [Fact]
    public async Task NativeWebSocketRejectsLegacyInjectionInsteadOfStartingAServerLoop()
    {
        using var root = Root(ctx => Stream(ctx, Events(Terminal(Message("DONE")))));
        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        var create = ClientRequest();
        create["type"] = "response.create";
        socket.ClientSend(create);
        await socket.Until("response.completed", root.Lifetime.Token);
        socket.ClientSend(new D { ["type"] = "response.inject", ["response_id"] = "anything", ["input"] = new List<object?>() });
        var error = await socket.Until("error", root.Lifetime.Token);
        Assert.Contains("next response.create", JsonSerializer.Serialize(error));
        await operation;
        Assert.Single(root.FakeEndpoint.Calls);
    }

    [Fact]
    public async Task NativeWebSocketInterruptCancelsActiveResponseAndKeepsConnectionOpen()
    {
        var calls = 0;
        var modelStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var modelCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var root = Root(async ctx =>
        {
            if (Interlocked.Increment(ref calls) > 1)
                return await Stream(ctx, Events(Terminal(Message("NEXT"))));

            async IAsyncEnumerable<D> Waiting(
                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
            {
                yield return new D
                {
                    ["type"] = "response.created",
                    ["response"] = new D
                    {
                        ["id"] = "resp_interrupt",
                        ["object"] = "response",
                        ["status"] = "in_progress",
                        ["model"] = "fake",
                        ["output"] = new List<object?>()
                    }
                };
                modelStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                catch (OperationCanceledException)
                {
                    modelCancelled.TrySetResult();
                    throw;
                }
            }

            return await Stream(ctx, Waiting(ctx.CancellationToken));
        });
        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        try
        {
            var create = ClientRequest();
            create["type"] = "response.create";
            socket.ClientSend(create);
            var created = (D)(await socket.Until("response.created", root.Lifetime.Token))["response"]!;
            var responseId = (string)created["id"]!;
            await modelStarted.Task.WaitAsync(root.Lifetime.Token);

            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt",
                ["response_id"] = responseId,
                ["mode"] = "discard_partial_items"
            });

            using var interruptTimeout = CancellationTokenSource.CreateLinkedTokenSource(root.Lifetime.Token);
            interruptTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            var accepted = await socket.Until("response.interrupt.accepted", interruptTimeout.Token);
            Assert.Equal(responseId, accepted["response_id"]);
            await modelCancelled.Task.WaitAsync(interruptTimeout.Token);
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
            Assert.Equal(System.Net.WebSockets.WebSocketState.Open, socket.State);
            Assert.DoesNotContain(socket.Sent, item => Type(item) is "error" or "response.failed");

            while (socket.Outgoing.Reader.TryRead(out _)) { }
            socket.ClientSend(create);
            var completed = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            Assert.Contains("NEXT", JsonSerializer.Serialize(completed));

            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt",
                ["response_id"] = responseId,
                ["mode"] = "discard_partial_items"
            });
            var completedInterrupt = await socket.Until("response.interrupt.accepted", interruptTimeout.Token);
            Assert.Equal(responseId, completedInterrupt["response_id"]);

            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt",
                ["response_id"] = "missing",
                ["mode"] = "discard_partial_items"
            });
            var missing = await socket.Until("response.interrupt.failed", interruptTimeout.Token);
            Assert.Equal("missing", missing["response_id"]);
            Assert.Equal("response_not_found",
                JsonDictionaryValue.String(JsonDictionaryValue.Object(missing, "error", WebSearchPayload.DeepCopyObject), "code"));
            Assert.Equal(System.Net.WebSockets.WebSocketState.Open, socket.State);
            Assert.Equal(2, calls);
        }
        finally
        {
            socket.ClientClose();
            await operation;
        }
    }

    [Fact]
    public async Task NativeWebSocketInterruptDuringToolArgumentsCanContinueWithPreviousResponseId()
    {
        const string interruptedResponseId = "resp_disconnected_tool_stream";
        const string partialArguments = "partially emitted tool arguments";
        var modelStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;

        async IAsyncEnumerable<D> InterruptedStream(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return new D
            {
                ["type"] = "response.created",
                ["response"] = new D
                {
                    ["id"] = interruptedResponseId,
                    ["object"] = "response",
                    ["status"] = "in_progress",
                    ["model"] = "fake",
                    ["output"] = new List<object?>()
                }
            };
            yield return new D
            {
                ["type"] = "response.custom_tool_call_input.delta",
                ["output_index"] = 0,
                ["item_id"] = "unfinished-call",
                ["delta"] = partialArguments
            };
            await Task.Yield();
            modelStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }

        using var root = Root(async ctx =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                return await Stream(ctx, InterruptedStream(ctx.CancellationToken));
            return await Stream(ctx, Events(Terminal(Message("FOLLOWUP COMPLETED"))));
        });

        var socket = root.Socket();
        var operation = root.Service.ResponsesWebSocket();
        try
        {
            var create = ClientRequest();
            create["type"] = "response.create";
            socket.ClientSend(create);
            var created = (D)(await socket.Until("response.created", root.Lifetime.Token))["response"]!;
            Assert.Equal(interruptedResponseId, created["id"]);
            await modelStarted.Task.WaitAsync(root.Lifetime.Token);

            socket.ClientSend(new D
            {
                ["type"] = "response.interrupt",
                ["response_id"] = interruptedResponseId,
                ["mode"] = "discard_partial_items"
            });
            var accepted = await socket.Until("response.interrupt.accepted", root.Lifetime.Token);
            Assert.Equal(interruptedResponseId, accepted["response_id"]);
            var incomplete = (D)(await socket.Until("response.incomplete", root.Lifetime.Token))["response"]!;
            Assert.Equal(interruptedResponseId, incomplete["id"]);
            Assert.Equal("incomplete", incomplete["status"]);
            Assert.Equal("interrupted",
                JsonDictionaryValue.String(JsonDictionaryValue.Object(incomplete, "incomplete_details", WebSearchPayload.DeepCopyObject), "reason"));

            var followup = Continue(new D { ["id"] = interruptedResponseId }, new D
            {
                ["type"] = "message",
                ["role"] = "user",
                ["content"] = "also check the other class libraries"
            });
            followup["type"] = "response.create";
            socket.ClientSend(followup);

            var completed = (D)(await socket.Until("response.completed", root.Lifetime.Token))["response"]!;
            Assert.Equal("completed", completed["status"]);
            Assert.Contains("FOLLOWUP COMPLETED", JsonSerializer.Serialize(completed));
            Assert.Equal(2, calls);

            var continuationPayload = Assert.IsType<D>(root.FakeEndpoint.Calls.Last().Payload);
            var continuationInput = WebSearchPayload.JsonDumps(continuationPayload["input"]);
            Assert.Contains("root task", continuationInput, StringComparison.Ordinal);
            Assert.Contains("also check the other class libraries", continuationInput, StringComparison.Ordinal);
            Assert.DoesNotContain(partialArguments, continuationInput, StringComparison.Ordinal);
            Assert.DoesNotContain("unfinished-call", continuationInput, StringComparison.Ordinal);
            Assert.DoesNotContain("previous_response_id", continuationPayload.Keys);
        }
        finally
        {
            socket.ClientClose();
            await operation;
        }
    }

    [Fact]
    public async Task HttpSpawnAllowsBoundWebSocketChildWhoseModelHasNoCatalogFlag()
    {
        using var root = Root(ctx => Stream(ctx, Events(Terminal(Spawn("spawn_a", "audit", "child-model", "audit")))));
        await Complete(root, ClientRequest());
        using var child = Child(root, "audit", "child-thread", ctx => Stream(ctx, Events(Terminal(Message("WS CHILD DONE")))));
        child.CatalogEnabled = false;
        var socket = child.Socket();
        var operation = child.Service.ResponsesWebSocket();
        var create = ClientRequest("child-model", "audit");
        create["type"] = "response.create";
        socket.ClientSend(create);
        var completed = await socket.Until("response.completed", child.Lifetime.Token);
        Assert.Contains("WS CHILD DONE", JsonSerializer.Serialize(completed));
        Assert.Equal("child-model", child.FakeEndpoint.Calls.Single().Payload!["model"]);
        Assert.DoesNotContain(socket.Sent, item => Type(item) == "error");
        socket.ClientClose();
        await operation;
    }
}
