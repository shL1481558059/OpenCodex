using System.Text.Json;
using OpenCodex.Core.Errors;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Streaming;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.Core.Services.WebSearch;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.Domain.WebSearch;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Proxy;
using OpenCodex.CoreBase.Services.Proxy;
using OpenCodex.CoreBase.Services.WebSearch;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class ProxyEndpointServiceTests : IDisposable
{
    private readonly string _auditDirectory = Path.Combine(Path.GetTempPath(), "opencodex-endpoint-fixture-" + Guid.NewGuid().ToString("N"));
    private readonly ProxyAuditSpool _auditSpool;
    private readonly HashSet<StubProxyLogService> _ownedLogs = [];

    public ProxyEndpointServiceTests()
    {
        _auditSpool = new ProxyAuditSpool(new() { Directory = _auditDirectory });
    }

    public void Dispose()
    {
        foreach (var logs in _ownedLogs) logs.Dispose();
        _auditSpool.Dispose();
        if (Directory.Exists(_auditDirectory)) Directory.Delete(_auditDirectory, recursive: true);
    }

    [Fact]
    public async Task ProxyAsync_CapturesUpstreamBodyThroughAuditSpool()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opencodex-endpoint-spool-" + Guid.NewGuid().ToString("N"));
        var spool = new ProxyAuditSpool(new ProxyAuditSpoolOptions
        {
            Directory = directory,
            MemoryThresholdBytes = 0,
            MaxBodyBytes = 4 * 1024 * 1024,
            MaxTotalBytes = 16 * 1024 * 1024,
            MaxFiles = 8,
            OrphanAgeSeconds = 60
        });
        var logs = new StubProxyLogService();
        var channel = CreateChannel("spool", 0);
        var service = CreateService(
            new ChannelCapacityService(),
            new StubProxyRouteService([CreateRoute(channel, "model", "upstream")]),
            logs: logs,
            auditSpool: spool);

        try
        {
            await service.ProxyAsync(CreateChatContext(CreateChatPayload("model")));

            var processing = Assert.Single(logs.ProcessingContexts);
            var body = Assert.IsType<ProxyLogBodyHandle>(processing.UpstreamRequestBody);
            var snapshot = body.ReadSnapshot();
            Assert.Null(snapshot.Utf8);
            Assert.NotNull(snapshot.Spool);
            body.Dispose();
        }
        finally
        {
            logs.Dispose();
            spool.Dispose();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProxyAsync_PublishedToolThenStreamFailure_LogsFailureAndNeverReplays(bool hasFailedTerminal)
    {
        var logs = new StubProxyLogService();
        var upstream = new FailedTerminalUpstreamClient(hasFailedTerminal);
        var webSearch = new StubWebSearchToolExecutor();
        var streams = new ProxyStreamService(upstream, logs, webSearch, WebSearchTestStore.Create(), _auditSpool);
        var breaker = new ChannelCircuitBreakerService(1, TimeSpan.FromSeconds(30), 1, null, () => DateTimeOffset.UtcNow);
        var primary = CreateChannel("primary", 0, type: ProtocolConverter.Responses);
        var secondary = CreateChannel("secondary", 1, type: ProtocolConverter.Responses);
        primary["circuit_break_duration_seconds"] = 30;
        var service = CreateService(new ChannelCapacityService(), new StubProxyRouteService(
            [CreateRoute(primary, "model", "upstream"), CreateRoute(secondary, "model", "upstream")]),
            breaker: breaker, streams: streams, logs: logs, webSearch: webSearch);
        var writer = new RecordingProxyStreamWriter();
        var context = new ProxyEndpointContext(
            ProtocolConverter.Responses,
            new Dictionary<string, object?> { ["model"] = "model", ["input"] = "run the tool", ["stream"] = true },
            new ProxyRequestMetadata("POST", "/v1/responses", null, new Dictionary<string, string>()),
            writer, CancellationToken.None);

        await Assert.ThrowsAsync<UpstreamException>(() => service.ProxyAsync(context));

        Assert.Equal(1, upstream.Calls);
        Assert.Contains(writer.WrittenLines, line => line.Contains("external_tool", StringComparison.Ordinal));
        Assert.DoesNotContain(writer.WrittenLines, line => line.Contains("response.completed", StringComparison.Ordinal));
        Assert.Equal(ChannelHealthStatus.Open, await breaker.GetHealthStatusAsync("admin", "primary", true));
        var attempt = Assert.Single(logs.WrittenLogs);
        Assert.Equal(502, attempt.StatusCode);
        Assert.NotNull(attempt.Error);
    }

    private sealed class FailedTerminalUpstreamClient(bool hasFailedTerminal) : IUpstreamClient
    {
        public int Calls { get; private set; }

        public Task<Dictionary<string, object?>> PostJsonAsync(IReadOnlyDictionary<string, object?> channel,
            IReadOnlyDictionary<string, object?> payload, int defaultTimeout, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<string> StreamJsonAsync(IReadOnlyDictionary<string, object?> channel,
            IReadOnlyDictionary<string, object?> payload, int defaultTimeout,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            yield return """data: {"type":"response.output_item.done","item":{"type":"function_call","name":"external_tool","call_id":"call_external","arguments":"{}"}}""";
            yield return "";
            if (hasFailedTerminal)
            {
                yield return """data: {"type":"response.failed","response":{"id":"failed","status":"failed","error":{"type":"server_error","message":"upstream failed after the tool"}}}""";
                yield return "";
            }
            await Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProxyAsync_WebSearch_PreparesOnlyAndDoesNotReplayExecutedTools(bool executed)
    {
        var executor = new StubWebSearchToolExecutor(WebSearchModes.Simulate);
        var attempts = new List<string>();
        var first = CreateChannel("first", 0);
        var second = CreateChannel("second", 1);
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            attempts.Add(context.ChannelId);
            Assert.NotNull(context.BuiltinTools);
            var tool = Assert.IsType<Dictionary<string, object?>>(Assert.Single(WebSearchPayload.ListValue(context.UpstreamRequest, "tools")));
            Assert.Equal(WebSearchRequestPolicy.ToolName, WebSearchPayload.ObjectValue(tool, "function")["name"]);
            Assert.Equal("web_search", Assert.IsType<Dictionary<string, object?>>(
                Assert.Single(WebSearchPayload.ListValue(context.OriginalPayload, "tools")))["type"]);
            if (context.ChannelId == "first")
            {
                context.BuiltinTools.HasExecuted = executed;
                throw new UpstreamException("upstream unavailable", ProxyHttpStatus.ServiceUnavailable);
            }
            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(new ChannelCapacityService(),
            new StubProxyRouteService([CreateRoute(first, "model", "upstream"), CreateRoute(second, "model", "upstream")]),
            nonStreams: nonStreams, webSearch: executor);
        var request = CreateResponsesContext("model", new Dictionary<string, string>());
        request.Payload!["tools"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "web_search" } };

        var result = await service.ProxyAsync(request);

        Assert.Equal(executed ? 502 : 200, result.StatusCode);
        Assert.Equal(executed ? 1 : 2, attempts.Count);
        Assert.Equal(0, executor.Calls);
    }

    [Theory]
    [InlineData(ProtocolConverter.Chat, false)]
    [InlineData(ProtocolConverter.Chat, true)]
    [InlineData(ProtocolConverter.Messages, false)]
    [InlineData(ProtocolConverter.Messages, true)]
    public async Task ProxyAsync_CarriesDistinctToolContractForEachRouteAttempt(string protocol, bool stream)
    {
        var contracts = new List<IReadOnlyDictionary<string, ResponsesToolCallMapping>>();
        var bodyVersions = new List<ProxyLogBodyHandles>();
        void Observe(IReadOnlyDictionary<string, ResponsesToolCallMapping>? contract)
        {
            Assert.NotNull(contract);
            Assert.Equal("a__b", contract["a__b"].ResponsesName);
            contracts.Add(contract);
            if (contracts.Count == 1) throw new UpstreamException("retry this channel", ProxyHttpStatus.ServiceUnavailable);
        }
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            bodyVersions.Add(Assert.IsType<ProxyLogBodyHandles>(context.RequestMetadata.LogBodies));
            Observe(context.ToolCallMappings);
            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var streams = new StubProxyStreamService(context =>
        {
            bodyVersions.Add(Assert.IsType<ProxyLogBodyHandles>(context.RequestMetadata.LogBodies));
            Observe(context.ToolCallMappings);
            return Task.CompletedTask;
        });
        var first = CreateChannel("plan-first", 0, type: protocol);
        var second = CreateChannel("plan-second", 1, type: protocol);
        var service = CreateService(new ChannelCapacityService(), new StubProxyRouteService(
            [CreateRoute(first, "model", "upstream"), CreateRoute(second, "model", "upstream")]),
            nonStreams: nonStreams, streams: streams);
        var request = CreateResponsesContext("model", new Dictionary<string, string>());
        request.Payload!["stream"] = stream;
        request.Payload["tools"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "function", ["name"] = "a__b",
                ["parameters"] = new Dictionary<string, object?> { ["type"] = "object" }
            }
        };

        var result = await service.ProxyAsync(request);

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(2, contracts.Count);
        Assert.NotSame(contracts[0], contracts[1]);
        Assert.Same(bodyVersions[0].Headers, bodyVersions[1].Headers);
        Assert.Same(bodyVersions[0].Request, bodyVersions[1].Request);
        Assert.NotSame(bodyVersions[0].UpstreamRequest, bodyVersions[1].UpstreamRequest);
    }

    [Fact]
    public async Task ProxyAsync_CancelledPreparedAttempt_IsFinalizedInsteadOfLeftQueued()
    {
        using var stop = new CancellationTokenSource();
        var logs = new StubProxyLogService();
        var nonStreams = new StubProxyNonStreamService(_ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });
        var channel = CreateChannel("cancelled-attempt", 0);
        var service = CreateService(new ChannelCapacityService(), new StubProxyRouteService(
            [CreateRoute(channel, "model", "upstream")]), nonStreams: nonStreams, logs: logs);
        var request = new ProxyEndpointContext(ProtocolConverter.Responses,
            new Dictionary<string, object?> { ["model"] = "model", ["input"] = "hello" },
            new ProxyRequestMetadata("POST", "/v1/responses", null, new Dictionary<string, string>()),
            new StubProxyStreamWriter(), stop.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ProxyAsync(request));

        var attempt = Assert.Single(logs.WrittenLogs);
        Assert.Equal(ProxyRequestTypes.Attempt, attempt.RequestType);
        Assert.Equal(499, attempt.StatusCode);
        Assert.Equal(logs.QueuedLogId, attempt.ParentRequestLogId);
    }

    [Fact]
    public void ApplyResponsesPassthroughHeaders_MergesOpenAiBetaValues()
    {
        var channel = CreateChannel("beta", 0, type: ProtocolConverter.Responses);
        channel["baseurl"] = "https://api.openai.com/v1";
        channel["headers"] = new Dictionary<string, object?>
        {
            ["OpenAI-Beta"] = "assistants=v2"
        };
        var route = CreateRoute(channel, "model", "upstream");
        var metadata = new ProxyRequestMetadata(
            "POST",
            "/v1/responses",
            null,
            new Dictionary<string, string>
            {
                ["OpenAI-Beta"] = "responses_multi_agent=v1"
            });

        var result = ProxyEndpointService.ApplyResponsesPassthroughHeaders(
            route,
            ProtocolConverter.Responses,
            ProtocolConverter.Responses,
            metadata);

        var headers = Assert.IsType<Dictionary<string, object?>>(result.Channel["headers"]);
        Assert.Equal(
            "assistants=v2, responses_multi_agent=v1",
            headers["OpenAI-Beta"]);
    }

    [Fact]
    public void ApplyResponsesPassthroughHeaders_DowngradeDoesNotInjectOpenAiBeta()
    {
        var channel = CreateChannel("downgrade", 0, type: ProtocolConverter.Responses);
        channel["baseurl"] = "https://example.com/v1";
        var route = CreateRoute(channel, "model", "upstream");
        var metadata = new ProxyRequestMetadata(
            "POST",
            "/v1/responses",
            null,
            new Dictionary<string, string>
            {
                ["OpenAI-Beta"] = "responses_multi_agent=v1"
            });

        var result = ProxyEndpointService.ApplyResponsesPassthroughHeaders(
            route,
            ProtocolConverter.Responses,
            ProtocolConverter.Responses,
            metadata,
            MultiAgentV2Action.Downgrade);

        var headers = Assert.IsType<Dictionary<string, object?>>(result.Channel["headers"]);
        Assert.DoesNotContain("OpenAI-Beta", headers.Keys, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProxyAsync_MultiAgentV2OnThirdPartyResponses_PassesThroughToUpstream()
    {
        var calls = 0;
        var channel = CreateChannel("third-party", 0, type: ProtocolConverter.Responses);
        channel["baseurl"] = "https://example.com/v1";
        var nonStreams = new StubProxyNonStreamService(_ =>
        {
            calls++;
            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            new ChannelCapacityService(),
            new StubProxyRouteService([CreateRoute(channel, "gpt-5.6-terra", "upstream")]),
            nonStreams: nonStreams);
        var request = CreateResponsesContext("gpt-5.6-terra", new Dictionary<string, string>());
        request.Payload!["multi_agent"] = new Dictionary<string, object?>
        {
            ["enabled"] = true
        };

        var result = await service.ProxyAsync(request);

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ProxyAsync_MultiAgentV2OnChatWithDowngrade_RewritesBeforeConversion()
    {
        var channel = CreateChannel(
            "chat-downgrade",
            0,
            type: ProtocolConverter.Chat,
            compat: new Dictionary<string, object?>
            {
                [MultiAgentV2Policy.CompatKey] = "downgrade"
            });
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            new ChannelCapacityService(),
            new StubProxyRouteService([CreateRoute(channel, "gpt-5.6-terra", "upstream")]),
            nonStreams: nonStreams);
        var request = CreateResponsesContext("gpt-5.6-terra", new Dictionary<string, string>());
        request.Payload!["multi_agent"] = new Dictionary<string, object?>
        {
            ["enabled"] = true
        };
        request.Payload!["input"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "agent_message",
                ["content"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "input_text",
                        ["text"] = "result text"
                    }
                }
            }
        };

        var result = await service.ProxyAsync(request);

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        Assert.False(nonStreams.LastContext!.Payload.ContainsKey("multi_agent"));
        var messages = Assert.IsType<List<object?>>(nonStreams.LastContext.UpstreamRequest["messages"]);
        var message = Assert.IsType<Dictionary<string, object?>>(Assert.Single(messages));
        Assert.Equal("user", message["role"]);
        Assert.Equal("result text", message["content"]);
    }

    [Fact]
    public async Task ProxyAsync_MultiAgentV2OnChatWithoutCompat_DowngradesByDefault()
    {
        var channel = CreateChannel("chat-default", 0, type: ProtocolConverter.Chat);
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            new ChannelCapacityService(),
            new StubProxyRouteService([CreateRoute(channel, "gpt-5.6-terra", "upstream")]),
            nonStreams: nonStreams);
        var request = CreateResponsesContext("gpt-5.6-terra", new Dictionary<string, string>());
        request.Payload!["multi_agent"] = new Dictionary<string, object?>
        {
            ["enabled"] = true
        };
        request.Payload!["input"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "agent_message",
                ["content"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "encrypted_content",
                        ["encrypted_content"] = "task text"
                    }
                }
            }
        };

        var result = await service.ProxyAsync(request);

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        Assert.False(nonStreams.LastContext!.Payload.ContainsKey("multi_agent"));
        var messages = Assert.IsType<List<object?>>(nonStreams.LastContext.UpstreamRequest["messages"]);
        var message = Assert.IsType<Dictionary<string, object?>>(Assert.Single(messages));
        Assert.Equal("user", message["role"]);
        Assert.Equal("task text", message["content"]);
    }

    [Fact]
    public async Task ProxyAsync_RepeatedSubAgentTurns_InjectRepeatGuardReminder()
    {
        var channel = CreateChannel("chat-repeat-guard", 0, type: ProtocolConverter.Chat);
        var payloads = new List<Dictionary<string, object?>>();
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            payloads.Add(context.Payload);
            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            new ChannelCapacityService(),
            new StubProxyRouteService([CreateRoute(channel, "gpt-5.6-terra", "upstream")]),
            nonStreams: nonStreams);

        for (var turn = 1; turn <= MultiAgentRepeatGuard.TurnLimit + 1; turn++)
        {
            var request = CreateResponsesContext(
                "gpt-5.6-terra",
                new Dictionary<string, string> { ["session-id"] = "session-repeat-guard" });
            request.Payload!["input"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "agent_message",
                    ["id"] = "amsg_repeat",
                    ["author"] = "/root",
                    ["recipient"] = "/root/researcher",
                    ["content"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["type"] = "encrypted_content",
                            ["encrypted_content"] = "task payload"
                        }
                    }
                }
            };

            var result = await service.ProxyAsync(request);

            Assert.Equal(200, result.StatusCode);
        }

        Assert.Equal(MultiAgentRepeatGuard.TurnLimit + 1, payloads.Count);
        Assert.False(payloads[^2].ContainsKey("instructions"));
        var reminder = Convert.ToString(payloads[^1]["instructions"]) ?? string.Empty;
        Assert.Contains("multi_agent_repeat_guard", reminder);
        Assert.Contains("/root/researcher", reminder);
    }

    [Fact]
    public async Task ProxyAsync_SamePriorityPrefersLessBusyChannel()
    {
        var capacity = new ChannelCapacityService();
        var busyChannel = CreateChannel("busy", priority: 1);
        var idleChannel = CreateChannel("idle", priority: 1);
        using var busyLease = await capacity.TryAcquireAsync("admin", busyChannel);

        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(busyChannel, "shared-model", "upstream-busy"),
                CreateRoute(idleChannel, "shared-model", "upstream-idle")
            ]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        Assert.Equal("idle", nonStreams.LastContext!.ChannelId);
        Assert.Equal("upstream-idle", nonStreams.LastContext.UpstreamModel);
        Assert.Equal(1, capacity.GetActiveRequests("admin", "busy"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "idle"));
    }

    [Fact]
    public async Task ProxyAsync_AllCandidatesAtCapacity_ReturnsTooManyRequests()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        using var primaryLease = await capacity.TryAcquireAsync("admin", primary);
        using var secondaryLease = await capacity.TryAcquireAsync("admin", secondary);

        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]));

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(429, result.StatusCode);
        Assert.Equal(1, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(1, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_StickyKeyRoutesToPreviouslyRememberedChannel()
    {
        var capacity = new ChannelCapacityService();
        var affinity = new ChannelAffinityService();
        var first = CreateChannel("first", priority: 1);
        var second = CreateChannel("second", priority: 1);
        // 预置亲和映射：该 sticky key 此前命中 "second"。
        await affinity.RememberAsync("admin", "cache-key-1", "second");

        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(first, "shared-model", "upstream-first"),
                CreateRoute(second, "shared-model", "upstream-second")
            ]),
            affinity: affinity,
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(
            CreateChatContext(CreateChatPayload("shared-model", "cache-key-1")));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        Assert.Equal("second", nonStreams.LastContext!.ChannelId);
    }

    [Fact]
    public async Task ProxyAsync_StickyPreferredChannelAtCapacity_FallsBackToOtherChannel()
    {
        var capacity = new ChannelCapacityService();
        var affinity = new ChannelAffinityService();
        var preferred = CreateChannel("preferred", priority: 1, capacity: 1);
        var fallback = CreateChannel("fallback", priority: 1);
        // 偏好渠道已被占满，软粘应回退到其他渠道而非报 429。
        using var preferredLease = await capacity.TryAcquireAsync("admin", preferred);
        await affinity.RememberAsync("admin", "cache-key-2", "preferred");

        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(preferred, "shared-model", "upstream-preferred"),
                CreateRoute(fallback, "shared-model", "upstream-fallback")
            ]),
            affinity: affinity,
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(
            CreateChatContext(CreateChatPayload("shared-model", "cache-key-2")));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        Assert.Equal("fallback", nonStreams.LastContext!.ChannelId);
        // 回退后亲和映射应更新为实际命中的渠道。
        Assert.Equal("fallback", await affinity.GetPreferredChannelIdAsync("admin", "cache-key-2"));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamSuccess_ReleasesCapacity()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("nonstream-success", priority: 0, capacity: 1);
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: new StubProxyNonStreamService(_ =>
                Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }))));

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "nonstream-success"));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamFailure_ReleasesCapacity()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("nonstream-failure", priority: 0, capacity: 1);
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: new StubProxyNonStreamService(_ =>
                throw new UpstreamException("upstream failed")));

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(502, result.StatusCode);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "nonstream-failure"));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamRetryableFailure_FailsOverToNextChannel()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException("primary unavailable", ProxyHttpStatus.BadGateway);
            }

            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Equal("secondary", nonStreams.LastContext!.ChannelId);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamRetryableFailure_WritesAttemptChildLogs()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var logs = new StubProxyLogService();
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException(
                    "primary unavailable",
                    ProxyHttpStatus.BadGateway,
                    body: new Dictionary<string, object?>
                    {
                        ["error"] = new Dictionary<string, object?>
                        {
                            ["type"] = "rate_limit_exceeded",
                            ["message"] = "primary unavailable"
                        }
                    });
            }

            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            nonStreams: nonStreams,
            logs: logs);

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        var attemptLogs = logs.WrittenLogs
            .Where(item => item.RequestType == ProxyRequestTypes.Attempt)
            .ToList();
        Assert.Collection(
            attemptLogs,
            first =>
            {
                Assert.Equal(logs.QueuedLogId, first.ParentRequestLogId);
                Assert.Equal("primary", first.ChannelId);
                Assert.Equal(ProxyHttpStatus.BadGateway, first.StatusCode);
                Assert.Equal("primary unavailable", first.Error);
                var details = Assert.IsType<Dictionary<string, object?>>(first.ResponsePayload);
                Assert.Equal(1, Assert.IsType<int>(details["route_attempt_number"]));
                Assert.Equal(0, Assert.IsType<int>(details["route_retry_number"]));
                Assert.True(Assert.IsType<bool>(details["failover_eligible"]));
                Assert.Equal("failed", Assert.IsType<string>(details["outcome"]));
                Assert.NotNull(first.UpstreamResponse);
                var upstreamError = Assert.IsType<Dictionary<string, object?>>(first.UpstreamResponse);
                Assert.Equal("error", Assert.Single(upstreamError).Key);
            },
            second =>
            {
                Assert.Equal(logs.QueuedLogId, second.ParentRequestLogId);
                Assert.Equal("secondary", second.ChannelId);
                Assert.Equal(ProxyHttpStatus.Ok, second.StatusCode);
                Assert.Null(second.Error);
                Assert.Null(second.UpstreamResponse);
                var details = Assert.IsType<Dictionary<string, object?>>(second.ResponsePayload);
                Assert.Equal(2, Assert.IsType<int>(details["route_attempt_number"]));
                Assert.Equal(1, Assert.IsType<int>(details["route_retry_number"]));
                Assert.False(Assert.IsType<bool>(details["failover_eligible"]));
                Assert.Equal("success", Assert.IsType<string>(details["outcome"]));
            });
    }

    /// <summary>
    /// 后一候选准备失败不清空请求级最后已准备信息，单次日志仅记录该 attempt 已生成的字段。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProxyAsync_LaterPreparationFailurePreservesLastPreparedRequest(bool stream)
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", 0, capacity: 1);
        var secondary = CreateChannel("secondary", 1, capacity: 1, type: "unsupported");
        var logs = new StubProxyLogService();
        Dictionary<string, object?>? preparedRequest = null;
        var calls = 0;
        var failure = new UpstreamException("primary unavailable", ProxyHttpStatus.BadGateway);
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            calls++;
            preparedRequest = context.UpstreamRequest;
            throw failure;
        });
        var streams = new StubProxyStreamService(context =>
        {
            calls++;
            preparedRequest = context.UpstreamRequest;
            throw failure;
        });
        var service = CreateService(capacity, new StubProxyRouteService(
        [
            CreateRoute(primary, "shared-model", "upstream-primary"),
            CreateRoute(secondary, "shared-model", "upstream-secondary")
        ]), nonStreams: nonStreams, streams: streams, logs: logs);
        var payload = CreateChatPayload("shared-model");
        payload["stream"] = stream;
        var original = JsonSerializer.Serialize(payload);

        var result = await service.ProxyAsync(CreateChatContext(payload));

        Assert.Equal(400, result.StatusCode);
        Assert.Equal("unsupported", result.UpstreamProtocol);
        Assert.Equal(1, calls);
        Assert.Equal(original, JsonSerializer.Serialize(payload));
        var main = Assert.Single(logs.CompletedMainLogs);
        Assert.Same(preparedRequest, main.UpstreamRequest);
        Assert.Equal("upstream-primary", main.UpstreamRequest!["model"]);
        Assert.Equal("secondary", main.ChannelId);
        Assert.Equal("unsupported", main.ChannelType);
        Assert.Equal("upstream-secondary", main.UpstreamModel);
        Assert.Equal(400, main.StatusCode);
        var attempts = logs.WrittenLogs.Where(log => log.RequestType == ProxyRequestTypes.Attempt).ToList();
        Assert.Collection(attempts,
            first =>
            {
                Assert.Same(preparedRequest, first.UpstreamRequest);
                Assert.Equal(logs.QueuedLogId, first.ParentRequestLogId);
                Assert.Equal(502, first.StatusCode);
                Assert.True(Assert.IsType<bool>(Assert.IsType<Dictionary<string, object?>>(first.ResponsePayload)["failover_eligible"]));
            },
            second =>
            {
                Assert.Null(second.UpstreamRequest);
                Assert.Equal("unsupported", second.ChannelType);
                Assert.Equal("upstream-secondary", second.UpstreamModel);
                Assert.Equal(logs.QueuedLogId, second.ParentRequestLogId);
                Assert.Equal(400, second.StatusCode);
                Assert.False(Assert.IsType<bool>(Assert.IsType<Dictionary<string, object?>>(second.ResponsePayload)["failover_eligible"]));
            });
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamUpstreamBadRequest_FailsOverToNextChannel()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException("primary rejected payload", ProxyHttpStatus.BadRequest);
            }

            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Equal("secondary", nonStreams.LastContext!.ChannelId);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamFailureResult_FailsOverToNextChannel()
    {
        var capacity = new ChannelCapacityService();
        var breaker = new ChannelCircuitBreakerService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            attempts.Add(context.ChannelId);
            return context.ChannelId == "primary"
                ? Task.FromResult(new ProxyNonStreamResult(
                    ProxyHttpStatus.BadGateway,
                    new { error = true },
                    new UpstreamException("primary unavailable", ProxyHttpStatus.BadGateway)))
                : Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            breaker: breaker,
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Equal(ChannelHealthStatus.Healthy, await breaker.GetHealthStatusAsync("admin", "secondary", enabled: true));
    }

    [Fact]
    public async Task ProxyAsync_NonStreamBadRequest_DoesNotFailOver()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            nonStreams: new StubProxyNonStreamService(context =>
            {
                attempts.Add(context.ChannelId);
                throw new BadRequestException("bad payload");
            }));

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(400, result.StatusCode);
        Assert.Equal(["primary"], attempts);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_StreamSuccess_ReleasesCapacity()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("stream-success", priority: 0, capacity: 1);
        var streams = new StubProxyStreamService(_ => Task.CompletedTask);
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var result = await service.ProxyAsync(CreateChatContext(payload));

        Assert.Equal(200, result.StatusCode);
        Assert.True(result.IsEmpty);
        Assert.Equal(ProtocolConverter.Chat, result.UpstreamProtocol);
        Assert.NotNull(streams.LastContext);
        Assert.Equal("stream-success", streams.LastContext!.ChannelId);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "stream-success"));
    }

    [Fact]
    public async Task ProxyAsync_StreamFailure_ReleasesCapacity()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("stream-failure", priority: 0, capacity: 1);
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            streams: new StubProxyStreamService(_ => throw new UpstreamException("stream failed")));

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var result = await service.ProxyAsync(CreateChatContext(payload));

        Assert.Equal(502, result.StatusCode);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "stream-failure"));
    }

    [Fact]
    public async Task ProxyAsync_StreamRetryableFailureBeforeFirstByte_FailsOverToNextChannel()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(async context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException("stream timeout", ProxyHttpStatus.GatewayTimeout);
            }

            await context.StreamWriter.WriteLinesAsync(
                ToAsyncEnumerable("data: {\"type\":\"response.created\"}\n\n"),
                static _ => true,
                static () => 1,
                CancellationToken.None);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();
        var result = await service.ProxyAsync(CreateChatContext(payload, writer));

        Assert.Equal(200, result.StatusCode);
        Assert.True(result.IsEmpty);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Single(writer.WrittenLines);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_StreamUpstreamBadRequestBeforeFirstByte_FailsOverToNextChannel()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(async context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException("primary rejected stream payload", ProxyHttpStatus.BadRequest);
            }

            await context.StreamWriter.WriteLinesAsync(
                ToAsyncEnumerable("data: {\"type\":\"response.created\"}\n\n"),
                static _ => true,
                static () => 1,
                CancellationToken.None);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();
        var result = await service.ProxyAsync(CreateChatContext(payload, writer));

        Assert.Equal(200, result.StatusCode);
        Assert.True(result.IsEmpty);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Single(writer.WrittenLines);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_StreamRetryableFailureAfterFirstByte_DoesNotFailOver()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(async context =>
        {
            attempts.Add(context.ChannelId);
            await context.StreamWriter.WriteLinesAsync(
                ToAsyncEnumerable("data: {\"type\":\"response.created\"}\n\n"),
                static _ => true,
                static () => 1,
                CancellationToken.None);
            throw new UpstreamException("stream dropped", ProxyHttpStatus.BadGateway);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();

        await Assert.ThrowsAsync<UpstreamException>(() => service.ProxyAsync(CreateChatContext(payload, writer)));

        Assert.Equal(["primary"], attempts);
        Assert.Single(writer.WrittenLines);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_EmptySkeletonStream_ThrowsRetryableUpstreamAndFailsOver()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(async context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException(
                    "upstream stream produced no content",
                    ProxyHttpStatus.BadGateway,
                    channelId: "primary");
            }

            await context.StreamWriter.WriteLinesAsync(
                ToAsyncEnumerable(
                    "event: response.created",
                    """
                    data: {"type":"response.created","response":{"id":"r2","status":"in_progress"}}
                    """,
                    "",
                    "event: response.completed",
                    """
                    data: {"type":"response.completed","response":{"id":"r2","status":"completed"}}
                    """,
                    "",
                    "data: [DONE]",
                    ""),
                static _ => true,
                static () => 1,
                CancellationToken.None);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();
        var result = await service.ProxyAsync(CreateChatContext(payload, writer));

        Assert.Equal(200, result.StatusCode);
        Assert.True(result.IsEmpty);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Contains(writer.WrittenLines, line => line.Contains("response.completed", StringComparison.Ordinal));
        Assert.DoesNotContain(writer.WrittenLines, line => line.Contains("upstream stream produced no content", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProxyAsync_ResponsesToChat_SkeletonOnlyThen429_DoesNotReplayResponseIdentity()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(async context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                await context.StreamWriter.WriteLinesAsync(
                    ToAsyncEnumerable(
                        "event: response.created\ndata: {\"type\":\"response.created\",\"response\":{\"id\":\"r1\",\"status\":\"in_progress\"}}\n\n",
                        "",
                        "event: response.in_progress\ndata: {\"type\":\"response.in_progress\",\"response\":{\"id\":\"r1\",\"status\":\"in_progress\"}}\n\n"),
                    static _ => true,
                    static () => 1,
                    CancellationToken.None);
                throw new UpstreamException(
                    "upstream returned HTTP 429",
                    ProxyHttpStatus.TooManyRequests);
            }

            await context.StreamWriter.WriteLinesAsync(
                ToAsyncEnumerable(
                    "event: response.output_item.added\ndata: {}\n\n"),
                static _ => true,
                static () => 1,
                CancellationToken.None);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["model"] = "shared-model",
            ["input"] = "ping",
            ["stream"] = true
        };
        var writer = new RecordingProxyStreamWriter();
        var failure = await Assert.ThrowsAsync<UpstreamException>(()=>service.ProxyAsync(
            new ProxyEndpointContext(
                ProtocolConverter.Responses,
                payload,
                new ProxyRequestMetadata(
                    "POST",
                    "/v1/responses",
                    null,
                    new Dictionary<string, string>()),
                writer,
                CancellationToken.None)));

        Assert.Equal(429,failure.StatusCode);
        Assert.Equal(["primary"],attempts);
        Assert.DoesNotContain(writer.WrittenLines,line=>line.Contains("response.output_item.added",StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProxyAsync_StreamAllCandidatesFail_DoesNotPrepareSseAndReturnsJsonError()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(context =>
        {
            attempts.Add(context.ChannelId);
            throw new UpstreamException("upstream returned HTTP 503", ProxyHttpStatus.ServiceUnavailable);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();
        var result = await service.ProxyAsync(CreateChatContext(payload, writer));

        // UpstreamException 统一返回 502 给客户端，不暴露上游状态码
        Assert.Equal(502, result.StatusCode);
        Assert.False(result.IsEmpty);
        Assert.False(writer.PrepareSseCalled);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Equal(0, capacity.GetActiveRequests("admin", "primary"));
        Assert.Equal(0, capacity.GetActiveRequests("admin", "secondary"));
    }

    [Fact]
    public async Task ProxyAsync_StreamFailoverSuccess_PrepareSseOnlyCalledAfterFailoverSucceeds()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(async context =>
        {
            attempts.Add(context.ChannelId);
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException("upstream returned HTTP 429", ProxyHttpStatus.TooManyRequests);
            }

            await context.StreamWriter.WriteLinesAsync(
                ToAsyncEnumerable("data: {\"type\":\"response.created\"}\n\n"),
                static _ => true,
                static () => 1,
                CancellationToken.None);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();
        var result = await service.ProxyAsync(CreateChatContext(payload, writer));

        Assert.Equal(200, result.StatusCode);
        Assert.True(writer.PrepareSseCalled);
        Assert.Equal(["primary", "secondary"], attempts);
        Assert.Single(writer.WrittenLines);
    }

    [Fact]
    public async Task ProxyAsync_StreamAllCandidatesFailWith429_DoesNotPrepareSseAndReturns502()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, capacity: 1);
        var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        var attempts = new List<string>();
        var streams = new StubProxyStreamService(context =>
        {
            attempts.Add(context.ChannelId);
            throw new UpstreamException("upstream returned HTTP 429", ProxyHttpStatus.TooManyRequests);
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            streams: streams);

        var payload = CreateChatPayload("shared-model");
        payload["stream"] = true;
        var writer = new RecordingProxyStreamWriter();
        var result = await service.ProxyAsync(CreateChatContext(payload, writer));

        // UpstreamException 统一返回 502 给客户端，不暴露上游状态码
        Assert.Equal(502, result.StatusCode);
        Assert.False(result.IsEmpty);
        Assert.False(writer.PrepareSseCalled);
        Assert.Equal(["primary", "secondary"], attempts);
    }

    [Fact]
    public async Task ProxyAsync_OpenCircuit_SkipsPrimaryChannel()
    {
        var capacity = new ChannelCapacityService();
        var now = DateTimeOffset.UtcNow;
       var breaker = new ChannelCircuitBreakerService(
           failureThreshold: 1,
           openDuration: TimeSpan.FromSeconds(30),
           halfOpenMaxProbeRequests: 1,
            redis: null,
           clock: () => now);
       var primary = CreateChannel("primary", priority: 0, capacity: 1);
       var secondary = CreateChannel("secondary", priority: 1, capacity: 1);
        primary["circuit_break_duration_seconds"] = 30;
        secondary["circuit_break_duration_seconds"] = 30;
        await breaker.RecordFailureAsync("admin", "primary", new UpstreamException("down", ProxyHttpStatus.BadGateway));

       var attempts = new List<string>();
       var nonStreams = new StubProxyNonStreamService(context =>
       {
           attempts.Add(context.ChannelId);
           return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
       });
       var service = CreateService(
           capacity,
           new StubProxyRouteService(
           [
               CreateRoute(primary, "shared-model", "upstream-primary"),
               CreateRoute(secondary, "shared-model", "upstream-secondary")
           ]),
           breaker: breaker,
           nonStreams: nonStreams);

       var result = await service.ProxyAsync(CreateChatContext("shared-model"));

       Assert.Equal(200, result.StatusCode);
       Assert.Equal(["secondary"], attempts);
   }

   [Fact]
   public async Task ProxyAsync_HalfOpenProbeSuccess_ClosesCircuit()
   {
       var capacity = new ChannelCapacityService();
       var now = DateTimeOffset.UtcNow;
       var breaker = new ChannelCircuitBreakerService(
           failureThreshold: 1,
           openDuration: TimeSpan.FromSeconds(10),
           halfOpenMaxProbeRequests: 1,
            redis: null,
           clock: () => now);
       var primary = CreateChannel("primary", priority: 0, capacity: 1);
        await breaker.RecordFailureAsync("admin", "primary", new UpstreamException("down", ProxyHttpStatus.BadGateway));
       now = now.AddSeconds(11);

       var nonStreams = new StubProxyNonStreamService(_ =>
           Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
       var service = CreateService(
           capacity,
           new StubProxyRouteService([CreateRoute(primary, "shared-model", "upstream-primary")]),
           breaker: breaker,
           nonStreams: nonStreams);

       var result = await service.ProxyAsync(CreateChatContext("shared-model"));

       Assert.Equal(200, result.StatusCode);
        Assert.Equal(ChannelHealthStatus.Healthy, await breaker.GetHealthStatusAsync("admin", "primary", enabled: true));
   }

    [Fact]
    public async Task ProxyAsync_ResponsesPassthrough_CopiesCodexHeadersToUpstreamChannel()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("responses", priority: 0);
        channel["type"] = ProtocolConverter.Responses;
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateResponsesContext(
            "shared-model",
            new Dictionary<string, string>
            {
                ["User-Agent"] = "Codex Desktop/0.140.0-alpha.2",
                ["x-oai-attestation"] = "attestation-token",
                ["x-codex-turn-metadata"] = "turn-metadata",
                ["x-codex-window-id"] = "window-id",
                ["x-client-request-id"] = "request-id",
                ["originator"] = "Codex Desktop",
                ["session-id"] = "session-id",
                ["thread-id"] = "thread-id",
                ["Authorization"] = "Bearer proxy-key"
            }));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(ProtocolConverter.Responses, result.UpstreamProtocol);
        Assert.NotNull(nonStreams.LastContext);
        var headers = Assert.IsType<Dictionary<string, object?>>(nonStreams.LastContext!.Route.Channel["headers"]);
        Assert.Equal("Codex Desktop/0.140.0-alpha.2", headers["User-Agent"]);
        Assert.Equal("attestation-token", headers["x-oai-attestation"]);
        Assert.Equal("turn-metadata", headers["x-codex-turn-metadata"]);
        Assert.Equal("window-id", headers["x-codex-window-id"]);
        Assert.Equal("request-id", headers["x-client-request-id"]);
        Assert.Equal("Codex Desktop", headers["originator"]);
        Assert.Equal("session-id", headers["session-id"]);
        Assert.Equal("thread-id", headers["thread-id"]);
        Assert.False(headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task ProxyAsync_ResponsesPassthrough_AddsDefaultCodexHeadersWhenMissing()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("responses", priority: 0);
        channel["type"] = ProtocolConverter.Responses;
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateResponsesContext(
            "shared-model",
            new Dictionary<string, string>
            {
                ["User-Agent"] = "Mozilla/5.0"
            }));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        var headers = Assert.IsType<Dictionary<string, object?>>(nonStreams.LastContext!.Route.Channel["headers"]);
        Assert.Contains("Codex Desktop", Assert.IsType<string>(headers["User-Agent"]));
        Assert.Equal("test-attestation", headers["x-oai-attestation"]);
        Assert.Equal("Codex Desktop", headers["originator"]);
        Assert.Equal("test-window", headers["x-codex-window-id"]);
        Assert.Equal("test-request", headers["x-client-request-id"]);
        Assert.Equal("test-session", headers["session-id"]);
        Assert.Equal("test-thread", headers["thread-id"]);
    }

    [Fact]
    public async Task ProxyAsync_ResponsesToChat_DoesNotCopyCodexHeaders()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("chat", priority: 0);
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateResponsesContext(
            "shared-model",
            new Dictionary<string, string>
            {
                ["User-Agent"] = "Codex Desktop/0.140.0-alpha.2",
                ["x-oai-attestation"] = "attestation-token"
            }));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        Assert.False(nonStreams.LastContext!.Route.Channel.ContainsKey("headers"));
    }

    [Fact]
    public async Task ProxyAsync_ResponsesPassthrough_DoesNotReplaceConfiguredHeaders()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("responses", priority: 0);
        channel["type"] = ProtocolConverter.Responses;
        channel["headers"] = new Dictionary<string, object?>
        {
            ["User-Agent"] = "configured-agent",
            ["x-oai-attestation"] = "configured-attestation"
        };
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateResponsesContext(
            "shared-model",
            new Dictionary<string, string>
            {
                ["User-Agent"] = "Codex Desktop/0.140.0-alpha.2",
                ["x-oai-attestation"] = "attestation-token",
                ["thread-id"] = "thread-id"
            }));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
        var headers = Assert.IsType<Dictionary<string, object?>>(nonStreams.LastContext!.Route.Channel["headers"]);
        Assert.Equal("configured-agent", headers["User-Agent"]);
       Assert.Equal("configured-attestation", headers["x-oai-attestation"]);
       Assert.Equal("thread-id", headers["thread-id"]);
   }

    [Fact]
    public async Task ProxyAsync_SessionHeaderTemplate_ReusesResolvedSessionAcrossFailover()
    {
        var capacity = new ChannelCapacityService();
        var primary = CreateChannel("primary", priority: 0, type: ProtocolConverter.Responses);
        var secondary = CreateChannel("secondary", priority: 1, type: ProtocolConverter.Responses);
        primary["headers"] = new Dictionary<string, object?>
        {
            ["x-opencode-session"] = "opencode-{{session_id}}"
        };
        secondary["headers"] = new Dictionary<string, object?>
        {
            ["x-opencode-session"] = "opencode-{{session_id}}"
        };
        var observedSessionIds = new List<string?>();
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            var headers = Assert.IsType<Dictionary<string, object?>>(
                context.Route.Channel["headers"]);
            observedSessionIds.Add(Assert.IsType<string>(headers["x-opencode-session"]));
            if (context.ChannelId == "primary")
            {
                throw new UpstreamException("primary unavailable", ProxyHttpStatus.BadGateway);
            }

            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService(
            [
                CreateRoute(primary, "shared-model", "upstream-primary"),
                CreateRoute(secondary, "shared-model", "upstream-secondary")
            ]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateResponsesContext(
            "shared-model",
            new Dictionary<string, string>
            {
                ["thread-id"] = "thread-42"
            }));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(["opencode-thread-42", "opencode-thread-42"], observedSessionIds);
    }

    [Fact]
    public async Task ProxyAsync_SessionHeaderTemplate_NoIdentityUsesRandomSessionWithoutMutatingRoute()
    {
        var capacity = new ChannelCapacityService();
        var channel = CreateChannel("random-session", priority: 0);
        var configuredHeaders = new Dictionary<string, object?>
        {
            ["x-opencode-session"] = "{{session_id}}"
        };
        channel["headers"] = configuredHeaders;
        string? observedSessionId = null;
        var nonStreams = new StubProxyNonStreamService(context =>
        {
            var headers = Assert.IsType<Dictionary<string, object?>>(
                context.Route.Channel["headers"]);
            observedSessionId = Assert.IsType<string>(headers["x-opencode-session"]);
            return Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }));
        });
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "shared-model", "upstream")]),
            nonStreams: nonStreams);

        var result = await service.ProxyAsync(CreateChatContext("shared-model"));

        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(observedSessionId);
        Assert.Matches("^ses_[0-9a-f]{32}$", observedSessionId);
        Assert.Equal("{{session_id}}", configuredHeaders["x-opencode-session"]);
    }

    [Fact]
    public async Task ProxyAsync_ProbeInterception_IsNotHandledAtServiceLayer()
    {
        var capacity = new ChannelCapacityService();
        var compat = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["intercept_probe_requests"] = true
        };
        var channel = CreateChannel("probe-channel", priority: 0, type: ProtocolConverter.Messages, compat: compat);
        var nonStreams = new StubProxyNonStreamService(_ =>
            Task.FromResult(new ProxyNonStreamResult(200, new { ok = true })));
        var service = CreateService(
            capacity,
            new StubProxyRouteService([CreateRoute(channel, "claude-opus-5", "upstream-claude")]),
            nonStreams: nonStreams);

        var payload = CreateMessagesPayload("claude-opus-5", maxTokens: 4096);
        var result = await service.ProxyAsync(CreateMessagesContext(payload));

        // 控制器层已负责拦截，服务层即使看到旧渠道字段也应继续转发。
        Assert.Equal(200, result.StatusCode);
        Assert.NotNull(nonStreams.LastContext);
    }

    private ProxyEndpointService CreateService(
        IChannelCapacityService capacity,
        IProxyRouteService routes,
        IChannelCircuitBreakerService? breaker = null,
        IChannelAffinityService? affinity = null,
        IProxyNonStreamService? nonStreams = null,
        IProxyStreamService? streams = null,
        IProxyLogService? logs = null,
        IWebSearchToolExecutor? webSearch = null,
        ProxyAuditSpool? auditSpool = null)
    {
        var logService = logs ?? new StubProxyLogService();
        if (logService is StubProxyLogService stubLogs) _ownedLogs.Add(stubLogs);
        return new ProxyEndpointService(
            logService,
            new StubProxyRequestService(),
            new StubProxyIdentityContext(),
            routes,
            capacity,
            breaker ?? new ChannelCircuitBreakerService(),
            affinity ?? new ChannelAffinityService(),
            new StubProxyImageFallbackService(),
            nonStreams ?? new StubProxyNonStreamService(_ =>
                Task.FromResult(new ProxyNonStreamResult(200, new { ok = true }))),
            streams ?? new StubProxyStreamService(_ => Task.CompletedTask),
            webSearch ?? new StubWebSearchToolExecutor(),
            WebSearchTestStore.Create(),
            new MultiAgentRepeatGuard(),
            auditSpool ?? _auditSpool);
    }

    private static ProxyEndpointContext CreateChatContext(string model)
    {
        return CreateChatContext(CreateChatPayload(model));
    }

    private static ProxyEndpointContext CreateChatContext(Dictionary<string, object?> payload)
    {
        return CreateChatContext(payload, new StubProxyStreamWriter());
    }

    private static ProxyEndpointContext CreateChatContext(
        Dictionary<string, object?> payload,
        IProxyStreamWriter streamWriter)
    {
        return new ProxyEndpointContext(
            ProtocolConverter.Chat,
            payload,
            new ProxyRequestMetadata("POST", "/v1/chat/completions", null, new Dictionary<string, string>()),
            streamWriter,
            CancellationToken.None);
    }

    private static ProxyEndpointContext CreateResponsesContext(
        string model,
        IReadOnlyDictionary<string, string> headers)
    {
        return new ProxyEndpointContext(
            ProtocolConverter.Responses,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["model"] = model,
                ["input"] = "ping"
            },
            new ProxyRequestMetadata("POST", "/v1/responses", null, headers),
            new StubProxyStreamWriter(),
            CancellationToken.None);
    }

    private static Dictionary<string, object?> CreateChatPayload(string model)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["model"] = model,
            ["messages"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "user",
                    ["content"] = "ping"
                }
            }
        };
    }

    private static Dictionary<string, object?> CreateChatPayload(string model, string promptCacheKey)
    {
        var payload = CreateChatPayload(model);
        payload["prompt_cache_key"] = promptCacheKey;
        return payload;
    }

    private static ProxyEndpointContext CreateMessagesContext(Dictionary<string, object?> payload)
    {
        return new ProxyEndpointContext(
            ProtocolConverter.Messages,
            payload,
            new ProxyRequestMetadata("POST", "/v1/messages", null, new Dictionary<string, string>()),
            new StubProxyStreamWriter(),
            CancellationToken.None);
    }

    private static Dictionary<string, object?> CreateMessagesPayload(string model, int maxTokens = 4096)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["model"] = model,
            ["max_tokens"] = maxTokens,
            ["messages"] = new List<object?>
            {
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["role"] = "user",
                    ["content"] = "ping"
                }
            }
        };
    }

    private static Dictionary<string, object?> CreateChannel(
        string id,
        int priority,
        int? capacity = null,
        string? type = null,
        Dictionary<string, object?>? compat = null)
    {
        var channel = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id,
            ["name"] = id,
            ["type"] = type ?? ProtocolConverter.Chat,
            ["priority"] = priority,
            ["position"] = 0,
            ["compat"] = compat ?? new Dictionary<string, object?>()
        };
        if (capacity.HasValue)
        {
            channel["capacity"] = capacity.Value;
        }

        return channel;
    }

    private static ProxyRouteDto CreateRoute(
        Dictionary<string, object?> channel,
        string model,
        string upstreamModel)
    {
        return new ProxyRouteDto(
            channel,
            model,
            upstreamModel,
            supportsImage: false,
            matchedModelMapping: true);
    }

    private sealed class StubProxyRouteService : IProxyRouteService
    {
        private readonly IReadOnlyList<ProxyRouteDto> _candidates;

        public StubProxyRouteService(IReadOnlyList<ProxyRouteDto> candidates)
        {
            _candidates = candidates;
        }

        public Task<IReadOnlyList<ProxyRouteDto>> ListRouteCandidatesAsync(
            string ownerUsername,
            string? model)
        {
            return Task.FromResult(_candidates);
        }

        public Task<VisionTransferRoutesDto> ListVisionTransferRoutesAsync(string ownerUsername)
        {
            return Task.FromResult(VisionTransferRoutesDto.NotConfigured());
        }

        public Task<IReadOnlyList<ProxyModelCapabilityDto>> ListModelCapabilitiesAsync(string ownerUsername)
        {
            return Task.FromResult<IReadOnlyList<ProxyModelCapabilityDto>>([]);
        }
    }

    private sealed class StubProxyRequestService : IProxyRequestService
    {
        public ProxyRequestState StartRequest()
        {
            return new ProxyRequestState("req-1", 120);
        }
    }

    private sealed class StubProxyIdentityContext : IProxyIdentityContext
    {
        private static readonly ProxyIdentity Identity = new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "admin",
            "superadmin");

        public bool IsAuthenticated => true;

        public ProxyIdentity? Current => Identity;

        public ProxyIdentity RequireIdentity()
        {
            return Identity;
        }
    }

    private sealed class StubProxyImageFallbackService : IProxyImageFallbackService
    {
        public Task<ProxyImageFallbackResult> RewriteAsync(ProxyImageFallbackContext context)
        {
            return Task.FromResult(new ProxyImageFallbackResult(context.Payload, usedOcr: false));
        }
    }

    private sealed class StubProxyNonStreamService : IProxyNonStreamService
    {
        private readonly Func<ProxyNonStreamContext, Task<ProxyNonStreamResult>> _handler;

        public StubProxyNonStreamService(Func<ProxyNonStreamContext, Task<ProxyNonStreamResult>> handler)
        {
            _handler = handler;
        }

        public ProxyNonStreamContext? LastContext { get; private set; }

        public Task<ProxyNonStreamResult> SendAsync(ProxyNonStreamContext context)
        {
            LastContext = context;
            return _handler(context);
        }
    }

    private sealed class StubProxyStreamService : IProxyStreamService
    {
        private readonly Func<ProxyStreamContext, Task> _handler;

        public StubProxyStreamService(Func<ProxyStreamContext, Task> handler)
        {
            _handler = handler;
        }

        public ProxyStreamContext? LastContext { get; private set; }

        public Task StreamAsync(ProxyStreamContext context)
        {
            LastContext = context;
            return _handler(context);
        }
    }

    private sealed class StubWebSearchToolExecutor(string mode = WebSearchModes.Convert) : IWebSearchToolExecutor
    {
        public int Calls { get; private set; }
        public string CurrentMode()
        {
            return mode;
        }

        public Task<WebSearchToolResult> ExecuteAsync(string callId, string arguments, CancellationToken cancellationToken)
        {
            Calls++;
            throw new NotSupportedException();
        }
    }

    private sealed class RecordingProxyStreamWriter : IProxyStreamWriter
    {
        public bool PrepareSseCalled { get; private set; }

        public List<string> WrittenLines { get; } = [];

        public void PrepareSse()
        {
            PrepareSseCalled = true;
        }

        public async Task<StreamWriteMetrics> WriteLinesAsync(
            IAsyncEnumerable<string> lines,
            Func<string, bool> countsForTtft,
            Func<int> elapsedMilliseconds,
            CancellationToken cancellationToken = default)
        {
            if (!PrepareSseCalled)
            {
                PrepareSse();
            }

            await foreach (var line in lines.WithCancellation(cancellationToken))
            {
                WrittenLines.Add(line);
            }

            return new StreamWriteMetrics();
        }
    }

    private static async IAsyncEnumerable<string> ToAsyncEnumerable(params string[] lines)
    {
        foreach (var line in lines)
        {
            yield return line;
            await Task.Yield();
        }
    }

    private sealed class StubProxyLogService : IProxyLogService, IDisposable
    {
        private readonly HashSet<ProxyLogBodyHandle> _bodies = [];

        private void Own(ProxyLogBodyHandle? body)
        {
            if (body is not null) _bodies.Add(body);
        }

        public void Dispose()
        {
            foreach (var body in _bodies) body.Dispose();
            _bodies.Clear();
        }

        public Guid QueuedLogId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");

        public List<ProxyLogContext> WrittenLogs { get; } = [];
        public List<ProxyLogContext> CompletedMainLogs { get; } = [];

        public List<ProxyRequestLogProcessingContext> ProcessingContexts { get; } = [];

        public Guid CreateQueuedLog(ProxyRequestLogQueuedContext context)
        {
            Own(context.BodyHandles?.Headers);
            Own(context.BodyHandles?.Request);
            Own(context.BodyHandles?.UpstreamRequest);
            return context.RequestType == ProxyRequestTypes.Attempt ? Guid.NewGuid() : QueuedLogId;
        }

        public void MarkProcessing(Guid requestLogId, ProxyRequestLogProcessingContext context)
        {
            Own(context.UpstreamRequestBody);
            ProcessingContexts.Add(context);
        }

        public Task CompleteLogAsync(Guid requestLogId, ProxyLogContext context, ProxyRequestMetadata request)
        {
            Own(context.UpstreamRequestBody);
            if (context.RequestType == ProxyRequestTypes.Attempt) WrittenLogs.Add(context);
            if (context.RequestType == ProxyRequestTypes.Main) CompletedMainLogs.Add(context);
            return Task.CompletedTask;
        }

        public Task<Guid> WriteLogAsync(ProxyLogContext context, ProxyRequestMetadata request)
        {
            Own(context.UpstreamRequestBody);
            WrittenLogs.Add(context);
            return Task.FromResult(Guid.NewGuid());
        }

        public Task<Guid> WriteLogAsync(ProxyRequestLogContext context)
        {
            return Task.FromResult(Guid.Empty);
        }
    }

    private sealed class StubProxyStreamWriter : IProxyStreamWriter
    {
        public void PrepareSse()
        {
        }

        public Task<StreamWriteMetrics> WriteLinesAsync(
            IAsyncEnumerable<string> lines,
            Func<string, bool> countsForTtft,
            Func<int> elapsedMilliseconds,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new StreamWriteMetrics());
        }
    }
}
