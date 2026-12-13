using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using OpenCodex.Core.Domain;
using OpenCodex.Core.Services;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Data;
using OpenCodex.CoreBase.Domain;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.Services;
using OpenCodex.Data;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class ProxyLogServiceTests : IDisposable
{
    private readonly string _auditDirectory = Path.Combine(Path.GetTempPath(), "opencodex-log-fixture-" + Guid.NewGuid().ToString("N"));
    private readonly ProxyAuditSpool _auditSpool;

    public ProxyLogServiceTests()
    {
        _auditSpool = new ProxyAuditSpool(new() { Directory = _auditDirectory });
    }

    public void Dispose()
    {
        _auditSpool.Dispose();
        if (Directory.Exists(_auditDirectory)) Directory.Delete(_auditDirectory, recursive: true);
    }

    private static readonly Guid TestApiKeyId = Guid.Parse("55555555-5555-5555-5555-555555555501");
    private static readonly Guid TestChannelId = Guid.Parse("66666666-6666-6666-6666-666666666601");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WebSearchLog_UsesAggregateUsageWithoutChangingLastResponse(bool completeQueued)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }
        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        var lastResponse = new Dictionary<string, object?>
        {
            ["usage"] = new Dictionary<string, object?> { ["input_tokens"] = 2, ["output_tokens"] = 3 }
        };
        var logContext = new ProxyLogContext(
            "req-aggregate", "admin", null, new Dictionary<string, object?>(), new Dictionary<string, object?>(),
            lastResponse, new Dictionary<string, object?>(), null, "model", "upstream",
            TestChannelId.ToString(), "messages", true, 1, 200, 10, null, new Dictionary<string, object?>())
        {
            AggregatedUsage = new Dictionary<string, object?>
            {
                ["input_tokens"] = 20,
                ["cache_creation_input_tokens"] = 4,
                ["cache_read_input_tokens"] = 6,
                ["output_tokens"] = 30
            }
        };
        var metadata = new ProxyRequestMetadata("POST", "/v1/responses", null, new Dictionary<string, string>());
        if (completeQueued)
        {
            var id = service.CreateQueuedLog(new ProxyRequestLogQueuedContext(
                "req-aggregate", "admin", null, new Dictionary<string, object?>(), "model", true,
                "POST", "/v1/responses", null, new Dictionary<string, string>()));
            await service.CompleteLogAsync(id, logContext, metadata);
        }
        else
        {
            await service.WriteLogAsync(logContext, metadata);
        }

        using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = db.RequestLogs.Single();
        Assert.Equal(30, log.InputTokens);
        Assert.Equal(30, log.OutputTokens);
        Assert.Equal(4, log.CacheWriteTokens);
        Assert.Equal(6, log.CacheReadTokens);
        Assert.Equal(10, log.CachedTokens);
        Assert.Equal(2, ((Dictionary<string, object?>)lastResponse["usage"]!)["input_tokens"]);
    }

    /// <summary>
    /// 完成排队日志与直接写入共享业务字段，但前者必须保留创建和处理时间。
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task CompletedLog_PreservesCommonFieldsAndLifecycleOwnership(
        bool completeQueued, bool failed, bool preserveMissingModel)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
            SeedPeakOffPeakModel(bootstrap, "phase-model", "UTC");
        }
        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = "phase-model", ["previous_response_id"] = "previous"
        };
        var upstreamRequest = new Dictionary<string, object?> { ["model"] = "upstream-model" };
        var metadata = new ProxyRequestMetadata("POST", "/v1/messages", "127.0.0.1",
            new Dictionary<string, string> { ["thread-id"] = "thread-log" });
        var parentId = service.CreateQueuedLog(new ProxyRequestLogQueuedContext(
            "req-parent", "admin", null, payload, "phase-model", false,
            metadata.Method, metadata.Path, metadata.ClientIp, metadata.Headers));
        var status = failed ? 502 : 200;
        var error = failed ? "upstream failed" : null;
        var context = new ProxyLogContext(
            "req-fields", "admin", TestApiKeyId, payload, upstreamRequest,
            new Dictionary<string, object?>
            {
                ["model"] = "returned-model",
                ["usage"] = new Dictionary<string, object?>
                {
                    ["input_tokens"] = 1000, ["cache_creation_input_tokens"] = 100,
                    ["cache_read_input_tokens"] = 200, ["output_tokens"] = 50
                }
            },
            new Dictionary<string, object?> { ["id"] = "result" }, null,
            preserveMissingModel ? null : "phase-model",
            preserveMissingModel ? "phase-model" : "upstream-model", TestChannelId.ToString(), "messages",
            true, 17, status, 41, error, null, ProxyRequestTypes.Attempt, parentId);
        double? queuedCreated = null;
        double? queuedProcessing = null;
        if (completeQueued)
        {
            var id = service.CreateQueuedLog(new ProxyRequestLogQueuedContext(
                preserveMissingModel ? "req-historical" : "req-fields",
                "admin", TestApiKeyId, payload, "phase-model", true,
                metadata.Method, metadata.Path, metadata.ClientIp, metadata.Headers,
                ProxyRequestTypes.Attempt, parentId));
            service.MarkProcessing(id, new ProxyRequestLogProcessingContext(
                "admin", TestApiKeyId, upstreamRequest, "phase-model", "upstream-model",
                TestChannelId.ToString(), "messages", true));
            using (var before = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
            {
                var queued = before.RequestLogs.AsNoTracking().Single(item => item.Id == id);
                queuedCreated = queued.CreatedAt;
                queuedProcessing = queued.ProcessingStartedAt;
            }
            await service.CompleteLogAsync(id, context, metadata);
        }
        else
        {
            await service.WriteLogAsync(context, metadata);
        }

        using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = db.RequestLogs.AsNoTracking().Single(item => item.RequestType == ProxyRequestTypes.Attempt);
        Assert.Equal(completeQueued && preserveMissingModel ? "req-historical" : "req-fields", log.RequestId);
        Assert.Equal(db.Users.Single(item => item.Username == "admin").Id, log.OwnerUserId);
        Assert.Equal(TestApiKeyId, log.ApiKeyId);
        Assert.Equal(preserveMissingModel && !completeQueued ? null : "phase-model", log.Model);
        Assert.Equal(preserveMissingModel ? "phase-model" : "upstream-model", log.UpstreamModel);
        Assert.Equal("returned-model", log.UpstreamResponseModel);
        Assert.Equal(TestChannelId, log.ChannelId);
        Assert.Equal(ProxyRequestTypes.Attempt, log.RequestType);
        Assert.Equal(parentId, log.ParentRequestLogId);
        Assert.True(log.IsStream);
        Assert.Equal(17, log.TtftMs);
        Assert.Equal(41, log.DurationMs);
        Assert.Equal(status, log.StatusCode);
        Assert.Equal(error, log.Error);
        Assert.Equal(failed ? ProxyRequestLifecycleStatus.Failed : ProxyRequestLifecycleStatus.Success, log.LifecycleStatus);
        Assert.Equal(1300, log.InputTokens);
        Assert.Equal(300, log.CachedTokens);
        Assert.Equal(100, log.CacheWriteTokens);
        Assert.Equal(200, log.CacheReadTokens);
        Assert.Equal(50, log.OutputTokens);
        Assert.Equal(0.0005d, log.Cost);
        Assert.Equal("USD", log.CostCurrency);
        Assert.Equal(db.ModelInfos.Single().Id, log.PricingModelInfoId);
        Assert.Equal(db.ModelPricingPlans.Single().Id, log.PricingPlanId);
        Assert.Equal(PricingPhases.OffPeak, log.PricingPhase);
        Assert.NotNull(log.PricingSnapshotJson);
        Assert.Equal("POST", log.Method);
        Assert.Equal("/v1/messages", log.Path);
        Assert.Equal("127.0.0.1", log.ClientIp);
        Assert.Equal("thread:thread-log", log.ConversationKey);
        Assert.Equal("previous", log.PreviousResponseId);
        Assert.NotNull(log.CompletedAt);
        if (completeQueued)
        {
            Assert.Equal(queuedCreated, log.CreatedAt);
            Assert.Equal(queuedProcessing, log.ProcessingStartedAt);
        }
        else
        {
            Assert.NotNull(log.CreatedAt);
            Assert.NotNull(log.ProcessingStartedAt);
        }
        var content = new LogContentStore(db).Read(log.Id);
        Assert.Contains("upstream-model", content.Get(RequestLogContentSlot.UpstreamRequestBody), StringComparison.Ordinal);
        Assert.Contains("result", content.Get(RequestLogContentSlot.ResponseBody), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteLog_PreservesNestedMcpAuthorizationTokens()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        await service.WriteLogAsync(new ProxyRequestLogContext(
            requestId: "req-mcp-redaction",
            ownerUsername: "admin",
            apiKeyId: null,
            payload: new Dictionary<string, object?>
            {
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["type"] = "mcp", ["authorization"] = "openai-secret" }
                },
                ["mcp_servers"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["authorization_token"] = "anthropic-secret" }
                }
            },
            upstreamRequest: new Dictionary<string, object?>
            {
                ["headers"] = new Dictionary<string, object?> { ["Authorization"] = "Bearer nested-secret" }
            },
            upstreamResponse: new Dictionary<string, object?>(),
            responsePayload: new Dictionary<string, object?>(),
            errorResponse: null,
            requestModel: "gpt",
            upstreamModel: "claude",
            channelId: TestChannelId.ToString(),
            channelType: "messages",
            isStream: false,
            ttftMs: null,
            statusCode: 200,
            durationMs: 1,
            error: null,
            webSearchDetails: null,
            method: "POST",
            path: "/v1/messages",
            clientIp: "127.0.0.1",
            requestHeaders: new Dictionary<string, string> { ["authorization"] = "Bearer client-secret" }));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        context.Database.Migrate();
        var logId = context.RequestLogs.Single().Id;
        var content = new LogContentStore(context).Read(logId);
        var combined = $"{content.Get(RequestLogContentSlot.RequestHeaders)}\n"
            + $"{content.Get(RequestLogContentSlot.RequestBody)}\n"
            + content.Get(RequestLogContentSlot.UpstreamRequestBody);
        Assert.Contains("openai-secret", combined, StringComparison.Ordinal);
        Assert.Contains("anthropic-secret", combined, StringComparison.Ordinal);
        Assert.Contains("nested-secret", combined, StringComparison.Ordinal);
        Assert.Contains("client-secret", combined, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteLog_PreservesNestedImageDataInObjectsAndArrays()
    {
        var payload = new Dictionary<string, object?>
        {
            ["input"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["content"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["image_url"] = "data:image/png;base64,request-secret"
                        }
                    }
                }
            },
            ["nested"] = new Dictionary<string, object?> { ["b64_json"] = "request-b64-secret" }
        };

        var detail = await WriteImageLogAsync(payload: payload);

        var requestBody = detail.Get(RequestLogContentSlot.RequestBody);
        Assert.Contains("request-secret", requestBody, StringComparison.Ordinal);
        Assert.Contains("request-b64-secret", requestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteLog_PreservesImageDataInUpstreamErrorResponse()
    {
        var errorResponse = new Dictionary<string, object?>
        {
            ["error"] = new Dictionary<string, object?>
            {
                ["preview"] = "data:image/jpeg;base64,error-secret",
                ["details"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["b64_json"] = "error-b64-secret" }
                }
            }
        };

        var detail = await WriteImageLogAsync(errorResponse: errorResponse, statusCode: 502, error: "upstream failed");

        var responseBody = detail.Get(RequestLogContentSlot.ResponseBody);
        Assert.Contains("error-secret", responseBody, StringComparison.Ordinal);
        Assert.Contains("error-b64-secret", responseBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteLog_DoesNotModifyClientResponseWhileSanitizingStoredLog()
    {
        var responsePayload = new Dictionary<string, object?>
        {
            ["data"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["b64_json"] = "client-b64-secret",
                    ["url"] = "data:image/webp;base64,client-data-secret"
                }
            }
        };

        var detail = await WriteImageLogAsync(responsePayload: responsePayload);

        var originalItem = Assert.IsType<Dictionary<string, object?>>(
            Assert.Single(Assert.IsType<List<object?>>(responsePayload["data"])));
        Assert.Equal("client-b64-secret", originalItem["b64_json"]);
        Assert.Equal("data:image/webp;base64,client-data-secret", originalItem["url"]);
        var storedResponse = detail.Get(RequestLogContentSlot.ResponseBody);
        Assert.Contains("client-b64-secret", storedResponse, StringComparison.Ordinal);
        Assert.Contains("client-data-secret", storedResponse, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteLog_PreservesLongBase64SentinelWithoutMutatingSource()
    {
        var sentinel = new string('Z', 128 * 1024);
        var dataUri = $"data:image/png;base64,{sentinel}";
        var payload = new Dictionary<string, object?> { ["image_url"] = dataUri };

        var detail = await WriteImageLogAsync(payload: payload);

        Assert.Equal(dataUri, payload["image_url"]);
        Assert.Contains(sentinel, detail.Get(RequestLogContentSlot.RequestBody), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteLog_PreservesBinaryByteValues()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var payload = new Dictionary<string, object?> { ["bytes"] = bytes };

        var detail = await WriteImageLogAsync(payload: payload);

        Assert.Contains("AQIDBA==", detail.Get(RequestLogContentSlot.RequestBody), StringComparison.Ordinal);
        Assert.Same(bytes, payload["bytes"]);
    }

    [Fact]
    public async Task WriteLog_DoesNotPersistDetailedStreamTimings()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-log-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);

        await service.WriteLogAsync(new ProxyRequestLogContext(
            requestId: "req-stream-1",
            ownerUsername: "admin",
            apiKeyId: null,
            payload: new Dictionary<string, object?> { ["model"] = "gpt-5" },
            upstreamRequest: new Dictionary<string, object?> { ["stream"] = true },
            upstreamResponse: new Dictionary<string, object?>
            {
                ["model"] = "gpt-5",
                ["usage"] = new Dictionary<string, object?>
                {
                    ["input_tokens"] = 1,
                    ["output_tokens"] = 2
                }
            },
            responsePayload: new Dictionary<string, object?> { ["id"] = "resp-1" },
            errorResponse: null,
            requestModel: "gpt-5",
            upstreamModel: "gpt-5",
            channelId: TestChannelId.ToString(),
            channelType: "responses",
            isStream: true,
            ttftMs: 120,
            statusCode: 200,
            durationMs: 350,
            error: null,
            webSearchDetails: null,
            method: "POST",
            path: "/v1/responses",
            clientIp: "127.0.0.1",
            requestHeaders: new Dictionary<string, string>()));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        context.Database.Migrate();
        var log = context.RequestLogs.Single();
        var references = context.RequestLogContentRefs
            .Where(reference => reference.RequestLogId == log.Id)
            .ToList();
        Assert.Equal(120, log.TtftMs);
        Assert.Equal(5, references.Count);
        Assert.DoesNotContain(
            context.LogContentBlocks.AsNoTracking(),
            block => block.Compression == LogContentCodec.RawCodec
                && System.Text.Encoding.UTF8.GetString(block.Data).Contains(
                    "first_output_text_delta_ms",
                    StringComparison.Ordinal));
    }

    [Fact]
    public async Task WriteLog_PreservesRawRequestBodyAndIndexesConversationMetadata()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-log-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        const string rawBody = "{\n  \"model\": \"gpt-5\",\n  \"value\": 1.00,\n  \"previous_response_id\": \"resp-parent\"\n}";
        var headers = new Dictionary<string, string>
        {
            ["x-codex-turn-metadata"] = "{\"session_id\":\"session-1\",\"thread_id\":\"thread-1\","
                + "\"turn_id\":\"turn-7\",\"window_id\":\"window-2\"}"
        };
        var service = CreateService(dbPath);
        await service.WriteLogAsync(
            new ProxyLogContext(
                RequestId: "req-raw-body",
                OwnerUsername: "admin",
                ApiKeyId: null,
                Payload: new Dictionary<string, object?>
                {
                    ["model"] = "gpt-5",
                    ["value"] = 1d,
                    ["previous_response_id"] = "resp-parent"
                },
                UpstreamRequest: new Dictionary<string, object?>(),
                UpstreamResponse: new Dictionary<string, object?>(),
                ResponsePayload: new Dictionary<string, object?>(),
                ErrorResponse: null,
                RequestModel: "gpt-5",
                UpstreamModel: "gpt-5",
                ChannelId: TestChannelId.ToString(),
                ChannelType: "responses",
                IsStream: false,
                TtftMs: null,
                StatusCode: 200,
                DurationMs: 1,
                Error: null,
                WebSearchDetails: null),
            new ProxyRequestMetadata(
                "POST",
                "/v1/responses",
                "127.0.0.1",
                headers,
                System.Text.Encoding.UTF8.GetBytes(rawBody)));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = context.RequestLogs.Single();
        var content = new LogContentStore(context).Read(log.Id);
        Assert.Equal(rawBody, content.Get(RequestLogContentSlot.RequestBody));
        Assert.Equal("thread:thread-1", log.ConversationKey);
        Assert.Equal("turn-7", log.ConversationTurnId);
        Assert.Equal("window-2", log.ConversationWindowId);
        Assert.Equal("resp-parent", log.PreviousResponseId);
    }

    [Fact]
    public async Task WriteLog_IndexesClaudeCodeSessionHeaderAsConversationKey()
    {
        // Claude Code CLI 直连 /v1/messages 时只携带 X-Claude-Code-Session-Id,
        // 不带 x-codex-turn-metadata / thread-id / session-id 头,请求体也没有 prompt_cache_key。
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-log-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var headers = new Dictionary<string, string>
        {
            ["X-Claude-Code-Session-Id"] = "claude-session-42"
        };
        var service = CreateService(dbPath);
        await service.WriteLogAsync(
            new ProxyLogContext(
                RequestId: "req-claude",
                OwnerUsername: "admin",
                ApiKeyId: null,
                Payload: new Dictionary<string, object?>
                {
                    ["model"] = "claude-sonnet-4",
                    ["messages"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["role"] = "user",
                            ["content"] = "hello"
                        }
                    }
                },
                UpstreamRequest: new Dictionary<string, object?>(),
                UpstreamResponse: new Dictionary<string, object?>(),
                ResponsePayload: new Dictionary<string, object?>(),
                ErrorResponse: null,
                RequestModel: "claude-sonnet-4",
                UpstreamModel: "claude-sonnet-4",
                ChannelId: TestChannelId.ToString(),
                ChannelType: "messages",
                IsStream: false,
                TtftMs: null,
                StatusCode: 200,
                DurationMs: 1,
                Error: null,
                WebSearchDetails: null),
            new ProxyRequestMetadata(
                "POST",
                "/v1/messages",
                "127.0.0.1",
                headers,
                null));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = context.RequestLogs.Single();
        Assert.Equal("session:claude-session-42", log.ConversationKey);
    }

    [Fact]
    public async Task WriteLog_IndexesCopilotInteractionIdAsSessionAndTurn()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-log-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        const string interactionId = "6e55489b-a9f3-4bf1-abc5-69dfdf5f3108";
        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = "GitHubCopilotChat/0.65.0",
            ["x-interaction-id"] = interactionId,
            ["x-client-request-id"] = "request-1"
        };
        var service = CreateService(dbPath);
        await service.WriteLogAsync(
            new ProxyLogContext(
                RequestId: "req-copilot",
                OwnerUsername: "admin",
                ApiKeyId: null,
                Payload: new Dictionary<string, object?>
                {
                    ["model"] = "gpt-5"
                },
                UpstreamRequest: new Dictionary<string, object?>(),
                UpstreamResponse: new Dictionary<string, object?>(),
                ResponsePayload: new Dictionary<string, object?>(),
                ErrorResponse: null,
                RequestModel: "gpt-5",
                UpstreamModel: "gpt-5",
                ChannelId: TestChannelId.ToString(),
                ChannelType: "chat",
                IsStream: false,
                TtftMs: null,
                StatusCode: 200,
                DurationMs: 1,
                Error: null,
                WebSearchDetails: null),
            new ProxyRequestMetadata(
                "POST",
                "/v1/chat/completions",
                "127.0.0.1",
                headers,
                null));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = context.RequestLogs.Single();
        Assert.Equal($"session:{interactionId}", log.ConversationKey);
        Assert.Equal(interactionId, log.ConversationTurnId);
    }

    [Fact]
    public async Task WriteLog_UsesXConversationIdAsLowestPriorityConversationKey()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = "gpt-5"
        };

        // 已有 thread-id 时,x-conversation-id 不覆盖高优先级来源。
        var headers = new Dictionary<string, string>
        {
            ["thread-id"] = "thread-9",
            ["x-conversation-id"] = "conv-1"
        };
        await service.WriteLogAsync(
            new ProxyLogContext(
                RequestId: "req-conv-priority",
                OwnerUsername: "admin",
                ApiKeyId: null,
                Payload: payload,
                UpstreamRequest: new Dictionary<string, object?>(),
                UpstreamResponse: new Dictionary<string, object?>(),
                ResponsePayload: new Dictionary<string, object?>(),
                ErrorResponse: null,
                RequestModel: "gpt-5",
                UpstreamModel: "gpt-5",
                ChannelId: TestChannelId.ToString(),
                ChannelType: "responses",
                IsStream: false,
                TtftMs: null,
                StatusCode: 200,
                DurationMs: 1,
                Error: null,
                WebSearchDetails: null),
            new ProxyRequestMetadata(
                "POST",
                "/v1/responses",
                "127.0.0.1",
                headers,
                null));

        using var priorityContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var priorityLog = priorityContext.RequestLogs.Single();
        Assert.Equal("thread:thread-9", priorityLog.ConversationKey);

        // 仅有 x-conversation-id 时作为最低优先级兜底。
        using var fallbackBootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        await fallbackBootstrap.Database.MigrateAsync();

        var fallbackHeaders = new Dictionary<string, string>
        {
            ["x-conversation-id"] = "conv-2"
        };
        await service.WriteLogAsync(
            new ProxyLogContext(
                RequestId: "req-conv-fallback",
                OwnerUsername: "admin",
                ApiKeyId: null,
                Payload: payload,
                UpstreamRequest: new Dictionary<string, object?>(),
                UpstreamResponse: new Dictionary<string, object?>(),
                ResponsePayload: new Dictionary<string, object?>(),
                ErrorResponse: null,
                RequestModel: "gpt-5",
                UpstreamModel: "gpt-5",
                ChannelId: TestChannelId.ToString(),
                ChannelType: "responses",
                IsStream: false,
                TtftMs: null,
                StatusCode: 200,
                DurationMs: 1,
                Error: null,
                WebSearchDetails: null),
            new ProxyRequestMetadata(
                "POST",
                "/v1/responses",
                "127.0.0.1",
                fallbackHeaders,
                null));

        using var fallbackContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var fallbackLog = fallbackContext.RequestLogs.Single(log => log.RequestId == "req-conv-fallback");
        Assert.Equal("conversation:conv-2", fallbackLog.ConversationKey);
    }

    [Fact]
    public async Task BodyHandles_ShareOriginalAuditAcrossLifecycleAndAttemptButVersionChangedRounds()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}")) bootstrap.Database.Migrate();
        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        var headers = new Dictionary<string, string> { ["x-test"] = "original-header" };
        var nested = new Dictionary<string, object?> { ["text"] = "original-body" };
        var payload = new Dictionary<string, object?> { ["model"] = "model", ["input"] = nested };
        var upstream = new Dictionary<string, object?> { ["model"] = "upstream", ["input"] = new List<object?> { "first-round" } };
        var bodies = new ProxyLogBodyHandles(ProxyLogBodyHandle.CaptureJson(headers), ProxyLogBodyHandle.CaptureJson(payload), ProxyLogBodyHandle.CaptureJson(upstream));
        var metadata = new ProxyRequestMetadata("POST", "/v1/responses", null, headers) { LogBodies = bodies };
        var id = service.CreateQueuedLog(new ProxyRequestLogQueuedContext("req-handles", "admin", null,
            payload, "model", false, "POST", "/v1/responses", null, headers) { BodyHandles = bodies });
        service.MarkProcessing(id, new ProxyRequestLogProcessingContext("admin", null, upstream, "model", "upstream", null, "responses", false)
            { UpstreamRequestBody = bodies.UpstreamRequest });
        Assert.Null(bodies.Request!.ReadSnapshot().Utf8);
        Assert.Null(bodies.UpstreamRequest!.ReadSnapshot().Utf8);

        // Snapshot ownership, not dictionary reference equality, determines the audit version.
        headers["x-test"] = "later-header";
        nested["text"] = "later-body";
        var attempt = service.CreateQueuedLog(new ProxyRequestLogQueuedContext("req-handles", "admin", null,
            payload, "model", false, "POST", "/v1/responses", null, headers, ProxyRequestTypes.Attempt, id)
            { BodyHandles = bodies, PreparedUpstreamModel = "upstream", PreparedChannelId = TestChannelId.ToString() });
        using (var processingDb = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            var prepared = processingDb.RequestLogs.Single(x => x.Id == attempt);
            Assert.Equal(ProxyRequestLifecycleStatus.Processing, prepared.LifecycleStatus);
            Assert.NotNull(prepared.ProcessingStartedAt);
            Assert.Equal("upstream", prepared.UpstreamModel);
            Assert.Equal(TestChannelId, prepared.ChannelId);
        }
        upstream["input"] = new List<object?> { "second-round" };
        var secondRound = ProxyLogBodyHandle.CaptureJson(upstream);
        await service.CompleteLogAsync(id, new ProxyLogContext("req-handles", "admin", null, payload,
            upstream, null, new Dictionary<string, object?>(), null, "model", "upstream", null, "responses",
            false, null, 200, 1, null, null) { UpstreamRequestBody = secondRound }, metadata);
        await service.CompleteLogAsync(attempt, new ProxyLogContext("req-handles", "admin", null, payload,
            upstream, null, new Dictionary<string, object?>(), null, "model", "upstream", null, "responses",
            false, null, 200, 1, null, null, ProxyRequestTypes.Attempt, id), metadata);

        using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(db);
        Assert.Contains("original-header", store.Read(id).Get(RequestLogContentSlot.RequestHeaders));
        Assert.Contains("original-body", store.Read(id).Get(RequestLogContentSlot.RequestBody));
        Assert.Contains("original-body", store.Read(attempt).Get(RequestLogContentSlot.RequestBody));
        Assert.Contains("first-round", store.Read(attempt).Get(RequestLogContentSlot.UpstreamRequestBody));
        Assert.Contains("second-round", store.Read(id).Get(RequestLogContentSlot.UpstreamRequestBody));
        var requestRefs = db.RequestLogContentRefs.Where(x => (x.RequestLogId == id || x.RequestLogId == attempt) && x.Slot == RequestLogContentSlot.RequestBody).ToList();
        Assert.Equal(2, requestRefs.Count);
        Assert.Single(requestRefs.Select(x => x.ManifestId).Distinct());
        Assert.Equal(1, bodies.Headers!.HashComputations);
        Assert.Equal(1, bodies.Request.HashComputations);
        Assert.Equal(1, bodies.UpstreamRequest.HashComputations);
        Assert.Equal(1, secondRound.HashComputations);
        Assert.Null(secondRound.ReadSnapshot().Utf8);
    }

    [Fact]
    public async Task LifecycleMethods_PersistStatusesAndContentSlots()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-log-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);

        var requestLogId = service.CreateQueuedLog(new ProxyRequestLogQueuedContext(
            requestId: "req-lifecycle-1",
            ownerUsername: "admin",
            apiKeyId: null,
            payload: new Dictionary<string, object?> { ["model"] = "gpt-5" },
            requestModel: "gpt-5",
            isStream: true,
            method: "POST",
            path: "/v1/responses",
            clientIp: "127.0.0.1",
            requestHeaders: new Dictionary<string, string>()));

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            var queued = context.RequestLogs
                .Single(item => item.Id == requestLogId);
            var queuedContent = new LogContentStore(context).Read(requestLogId);
            Assert.Equal(ProxyRequestLifecycleStatus.Queued, queued.LifecycleStatus);
            Assert.Null(queued.ProcessingStartedAt);
            Assert.Null(queued.CompletedAt);
            Assert.Contains(
                "\"model\":\"gpt-5\"",
                queuedContent.Get(RequestLogContentSlot.RequestBody),
                StringComparison.Ordinal);
        }

        service.MarkProcessing(requestLogId, new ProxyRequestLogProcessingContext(
            ownerUsername: "admin",
            apiKeyId: TestApiKeyId,
            upstreamRequest: new Dictionary<string, object?> { ["stream"] = true, ["model"] = "upstream-gpt-5" },
            requestModel: "gpt-5",
            upstreamModel: "upstream-gpt-5",
            channelId: TestChannelId.ToString(),
            channelType: "responses",
            isStream: true));

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            var processing = context.RequestLogs
                .Single(item => item.Id == requestLogId);
            var processingContent = new LogContentStore(context).Read(requestLogId);
            Assert.Equal(ProxyRequestLifecycleStatus.Processing, processing.LifecycleStatus);
            Assert.NotNull(processing.ProcessingStartedAt);
            Assert.Equal(TestApiKeyId, processing.ApiKeyId);
            Assert.Equal(TestChannelId, processing.ChannelId);
            Assert.Contains(
                "\"stream\":true",
                processingContent.Get(RequestLogContentSlot.UpstreamRequestBody),
                StringComparison.Ordinal);
        }

        await service.CompleteLogAsync(
            requestLogId,
            new ProxyLogContext(
                RequestId: "req-lifecycle-1",
                OwnerUsername: "admin",
                ApiKeyId: TestApiKeyId,
                Payload: new Dictionary<string, object?> { ["model"] = "gpt-5" },
                UpstreamRequest: new Dictionary<string, object?> { ["stream"] = true, ["model"] = "upstream-gpt-5" },
                UpstreamResponse: new Dictionary<string, object?>
                {
                    ["model"] = "upstream-gpt-5",
                    ["usage"] = new Dictionary<string, object?>
                    {
                        ["input_tokens"] = 2,
                        ["output_tokens"] = 3
                    }
                },
                ResponsePayload: new Dictionary<string, object?> { ["id"] = "resp-1" },
                ErrorResponse: null,
                RequestModel: "gpt-5",
                UpstreamModel: "upstream-gpt-5",
                ChannelId: TestChannelId.ToString(),
                ChannelType: "responses",
                IsStream: true,
                TtftMs: 88,
                StatusCode: 200,
                DurationMs: 320,
                Error: null,
                WebSearchDetails: null),
            new ProxyRequestMetadata("POST", "/v1/responses", "127.0.0.1", new Dictionary<string, string>()));

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            var completed = context.RequestLogs
                .Single(item => item.Id == requestLogId);
            var completedContent = new LogContentStore(context).Read(requestLogId);
            Assert.Equal(ProxyRequestLifecycleStatus.Success, completed.LifecycleStatus);
            Assert.NotNull(completed.CompletedAt);
            Assert.Equal(88, completed.TtftMs);
            Assert.Equal(320, completed.DurationMs);
            Assert.Equal(2, completed.InputTokens);
            Assert.Equal(3, completed.OutputTokens);
            Assert.Contains(
                "\"id\":\"resp-1\"",
                completedContent.Get(RequestLogContentSlot.ResponseBody),
                StringComparison.Ordinal);
            var storedSlots = context.RequestLogContentRefs
                .Where(reference => reference.RequestLogId == requestLogId)
                .Select(reference => (short)reference.Slot)
                .ToList();
            Assert.DoesNotContain((short)8, storedSlots);
        }
    }

    [Theory]
    [InlineData(200, null, ProxyRequestLifecycleStatus.Success)]
    [InlineData(499, "client cancelled the request", ProxyRequestLifecycleStatus.Cancelled)]
    [InlineData(500, "upstream failed", ProxyRequestLifecycleStatus.Failed)]
    public async Task WriteLog_ResolvesLifecycleStatusFromStatusCode(
        int statusCode,
        string? error,
        string expectedLifecycleStatus)
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-log-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        await service.WriteLogAsync(
            new ProxyLogContext(
                RequestId: $"req-status-{Guid.NewGuid():N}",
                OwnerUsername: "admin",
                ApiKeyId: null,
                Payload: new Dictionary<string, object?>(),
                UpstreamRequest: new Dictionary<string, object?>(),
                UpstreamResponse: new Dictionary<string, object?>(),
                ResponsePayload: new Dictionary<string, object?>(),
                ErrorResponse: null,
                RequestModel: "gpt-test",
                UpstreamModel: "gpt-test",
                ChannelId: null,
                ChannelType: "responses",
                IsStream: false,
                TtftMs: null,
                StatusCode: statusCode,
                DurationMs: 1,
                Error: error,
                WebSearchDetails: null),
            new ProxyRequestMetadata("POST", "/v1/responses", null, new Dictionary<string, string>()));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = context.RequestLogs.AsNoTracking().Single();
        Assert.Equal(expectedLifecycleStatus, log.LifecycleStatus);
    }

    [Theory]
    [InlineData(PricingPhaseSources.WindowHit, PricingPhases.OffPeak)]
    [InlineData(PricingPhaseSources.WindowMiss, PricingPhases.Peak)]
    [InlineData(PricingPhaseSources.TimeZoneUnresolved, PricingPhases.Peak)]
    [InlineData(PricingPhaseSources.Disabled, null)]
    [InlineData(null, null)]
    [InlineData("", null)]
    public void PricingPhaseForRequestLog_OnlyRecordsPlansWithPeakOffPeak(string? phaseSource, string? expected)
    {
        Assert.Equal(expected, PricingPhases.ForRequestLog(phaseSource));
    }

    // UTC 全天谷段必然命中；无法解析的时区必然按峰价；没有价格计划即未启用峰谷。
    [Theory]
    [InlineData("UTC", PricingPhases.OffPeak, false)]
    [InlineData("UTC", PricingPhases.OffPeak, true)]
    [InlineData("Not/AZone", PricingPhases.Peak, false)]
    [InlineData("Not/AZone", PricingPhases.Peak, true)]
    [InlineData(null, null, false)]
    [InlineData(null, null, true)]
    public async Task CompletedLog_PersistsPricingPhase(string? timeZoneId, string? expected, bool completeQueued)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
            if (timeZoneId is not null)
            {
                SeedPeakOffPeakModel(bootstrap, "phase-model", timeZoneId);
            }
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        var logContext = new ProxyLogContext(
            "req-phase", "admin", null, new Dictionary<string, object?>(), new Dictionary<string, object?>(),
            new Dictionary<string, object?>
            {
                ["usage"] = new Dictionary<string, object?> { ["input_tokens"] = 1000, ["output_tokens"] = 10 }
            },
            new Dictionary<string, object?>(), null, "phase-model", "phase-model",
            null, "responses", false, null, 200, 10, null, null);
        var metadata = new ProxyRequestMetadata("POST", "/v1/responses", null, new Dictionary<string, string>());
        if (completeQueued)
        {
            var id = service.CreateQueuedLog(new ProxyRequestLogQueuedContext(
                "req-phase", "admin", null, new Dictionary<string, object?>(), "phase-model", false,
                "POST", "/v1/responses", null, new Dictionary<string, string>()));
            await service.CompleteLogAsync(id, logContext, metadata);
        }
        else
        {
            await service.WriteLogAsync(logContext, metadata);
        }

        using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = db.RequestLogs.AsNoTracking().Single();
        Assert.Equal(expected, log.PricingPhase);
        Assert.NotNull(log.PricingSnapshotJson);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task CompletedLog_PersistsUpstreamResponseModelWithoutOverwritingUpstreamModel(
        bool hasResponseModel,
        bool completeQueued)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        var upstreamResponse = hasResponseModel
            ? new Dictionary<string, object?>
            {
                ["success"] = true,
                ["data"] = new Dictionary<string, object?>
                {
                    ["object"] = "chat.completion",
                    ["model"] = "deepseek/deepseek-v4.1-flash",
                    ["choices"] = new List<object?>()
                }
            }
            : new Dictionary<string, object?>();
        var logContext = new ProxyLogContext(
            "req-response-model", "admin", null, new Dictionary<string, object?>(), new Dictionary<string, object?>(),
            upstreamResponse, new Dictionary<string, object?>(), null,
            "deepseek-v4.1-flash", "cline-pass/deepseek-v4.1-flash",
            null, "chat", false, null, 200, 10, null, null);
        var metadata = new ProxyRequestMetadata("POST", "/v1/chat/completions", null, new Dictionary<string, string>());
        if (completeQueued)
        {
            var id = service.CreateQueuedLog(new ProxyRequestLogQueuedContext(
                "req-response-model", "admin", null, new Dictionary<string, object?>(), "deepseek-v4.1-flash", false,
                "POST", "/v1/chat/completions", null, new Dictionary<string, string>()));
            await service.CompleteLogAsync(id, logContext, metadata);
        }
        else
        {
            await service.WriteLogAsync(logContext, metadata);
        }

        using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = db.RequestLogs.AsNoTracking().Single();
        Assert.Equal("deepseek-v4.1-flash", log.Model);
        Assert.Equal("cline-pass/deepseek-v4.1-flash", log.UpstreamModel);
        Assert.Equal(hasResponseModel ? "deepseek/deepseek-v4.1-flash" : null, log.UpstreamResponseModel);
    }

    private static void SeedPeakOffPeakModel(IOpenCodexDbContext context, string modelKey, string timeZoneId)
    {
        var provider = new ModelProvider
        {
            Code = "phase-test",
            Name = "Phase Test",
            Enabled = true,
            SortOrder = 1,
            Source = "test",
            CreatedAt = 1,
            UpdatedAt = 1
        };
        context.ModelProviders.Add(provider);
        context.SaveChanges();

        var model = new ModelInfo
        {
            Scope = ModelInfoScopes.Global,
            ProviderId = provider.Id,
            ModelKey = modelKey,
            DisplayName = modelKey,
            Description = string.Empty,
            MatchType = ModelMatchTypes.Exact,
            MatchPattern = modelKey,
            CatalogJson = "{}",
            CapabilitiesJson = "{}",
            Enabled = true,
            Source = "test",
            CreatedAt = 1,
            UpdatedAt = 1
        };
        context.ModelInfos.Add(model);
        context.SaveChanges();

        var plan = new ModelPricingPlan
        {
            ModelInfoId = model.Id,
            Currency = "USD",
            TimeZoneId = timeZoneId,
            OffPeakWindowsJson = PricingWindowCalendar.Serialize(
            [
                new PricingOffPeakWindow { Start = "00:00", End = "24:00", Days = [1, 2, 3, 4, 5, 6, 7] }
            ]),
            Enabled = true,
            Source = "test",
            CreatedAt = 1,
            UpdatedAt = 1
        };
        context.ModelPricingPlans.Add(plan);
        context.SaveChanges();

        context.ModelPricingRules.Add(new ModelPricingRule
        {
            PricingPlanId = plan.Id,
            BillingItem = ModelBillingItems.Input,
            BillingMode = ModelBillingModes.PerMillionTokens,
            UnitPrice = 1m,
            TiersJson = "[]",
            OffPeakEnabled = true,
            OffPeakUnitPrice = 0.5m,
            OffPeakTiersJson = "[]",
            Enabled = true
        });
        context.SaveChanges();
    }

    private ProxyLogService CreateService(string dbPath)
    {
        var settingsProvider = new TestSettingsProvider(dbPath);
        var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var catalog = new ModelCatalogService(
            new EfRepository<ModelProvider>(context),
            new EfRepository<ModelInfo>(context),
            new EfRepository<ChannelModelInfo>(context),
            new EfRepository<ModelPricingPlan>(context),
            new EfRepository<ModelPricingRule>(context),
            new EfRepository<ChannelModelMapping>(context),
            new EfRepository<Channel>(context),
            new TestWorkContext(Guid.Parse("55555555-5555-5555-5555-555555555599"), "admin", "superadmin"),
            new TestCacheService());
        return new ProxyLogService(
            settingsProvider,
            catalog,
            context,
            new EfRepository<RequestLog>(context),
            new EfRepository<User>(context),
            _auditSpool);
    }

    private async Task<LogContentSnapshot> WriteImageLogAsync(
        Dictionary<string, object?>? payload = null,
        Dictionary<string, object?>? responsePayload = null,
        object? errorResponse = null,
        int statusCode = 200,
        string? error = null)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-proxy-log-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var bootstrap = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            bootstrap.Database.Migrate();
        }

        EnsureAdminUser(dbPath);
        var service = CreateService(dbPath);
        await service.WriteLogAsync(new ProxyRequestLogContext(
            requestId: $"req-image-log-{Guid.NewGuid():N}",
            ownerUsername: "admin",
            apiKeyId: null,
            payload: payload ?? new Dictionary<string, object?>(),
            upstreamRequest: new Dictionary<string, object?>(),
            upstreamResponse: new Dictionary<string, object?>(),
            responsePayload: responsePayload,
            errorResponse: errorResponse,
            requestModel: "gpt-image-1",
            upstreamModel: "gpt-image-1",
            channelId: TestChannelId.ToString(),
            channelType: "images",
            isStream: false,
            ttftMs: null,
            statusCode: statusCode,
            durationMs: 1,
            error: error,
            webSearchDetails: null,
            method: "POST",
            path: "/v1/images/generations",
            clientIp: "127.0.0.1",
            requestHeaders: new Dictionary<string, string>()));

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        context.Database.Migrate();
        var logId = context.RequestLogs.AsNoTracking().Single().Id;
        return new LogContentStore(context).Read(logId);
    }

    private sealed class TestWorkContext : IWorkContext
    {
        private readonly SessionUser _user;

        public TestWorkContext(Guid userId, string username, string role)
        {
            _user = new SessionUser(userId, username, role, true);
        }

        public SessionUser? CurrentUser => _user;

        public bool IsSignedIn => true;

        public bool IsSuperadmin => _user.Role == "superadmin";

        public SessionUser RequireUser()
        {
            return _user;
        }

        public SessionUser RequireSuperadmin()
        {
            return IsSuperadmin
                ? _user
                : throw new UnauthorizedAccessException("superadmin required");
        }
    }

    private static void EnsureAdminUser(string dbPath)
    {
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        context.Database.Migrate();
        if (!context.Users.Any(u => u.Username == "admin"))
        {
            context.Users.Add(new User
            {
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.SaveChanges();
        }
    }

    private sealed class TestSettingsProvider : IOpenCodexRuntimeSettingsProvider
    {
        private readonly OpenCodexRuntimeSettings _settings;

        public TestSettingsProvider(string dbPath)
        {
            _settings = new OpenCodexRuntimeSettings(
                "sqlite",
                $"Data Source={dbPath}",
                "admin",
                "password",
                120);
        }

        public OpenCodexRuntimeSettings GetSettings()
        {
            return _settings;
        }
    }
}
