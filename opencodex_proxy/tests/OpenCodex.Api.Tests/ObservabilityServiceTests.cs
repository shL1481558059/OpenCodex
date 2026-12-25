using OpenCodex.Domain;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using OpenCodex.Core.Services.Proxy;
using Microsoft.EntityFrameworkCore;
using OpenCodex.Core.Services;
using OpenCodex.CoreBase.Data;
using OpenCodex.CoreBase.Domain;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Observability;
using OpenCodex.CoreBase.Services;
using OpenCodex.CoreBase.Services.Proxy;
using OpenCodex.Data;
using OpenCodex.Api.Tests.Infrastructure;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class ObservabilityServiceTests
{
    private static readonly Guid AdminUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid KeyId101 = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid ChannelId401 = Guid.Parse("44444444-4444-4444-4444-444444444401");

    private static ObservabilityService CreateService(
        string dbPath,
        IChannelCapacityService? channelCapacity = null,
        Guid? currentUserId = null,
        string currentUsername = "admin",
        string currentRole = "superadmin",
        IOpenCodexDbContext? injectedContext = null)
    {
        var context = injectedContext ?? OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        return new ObservabilityService(
            new TestWorkContext(currentUserId ?? AdminUserId, currentUsername, currentRole),
            context,
            new EfRepository<RequestLog>(context),
            new EfRepository<AccessApiKey>(context),
            new EfRepository<User>(context),
            new EfRepository<Channel>(context),
            new EfRepository<RequestLogContentRef>(context),
            new EfRepository<LogContentManifestChunk>(context),
            new EfRepository<LogContentManifest>(context),
            new EfRepository<LogContentBlock>(context),
            new EfWebSearchContinuationRepository(context),
            channelCapacity ?? new ChannelCapacityService(),
            new ProxySettingsService(new EfRepository<ProxySetting>(context)),
            new ServiceCollection().AddMemoryCache().BuildServiceProvider().GetRequiredService<IMemoryCache>());
    }

    [Fact]
    public void ReadLogById_ReturnsMetadataWithoutLargeBodyContent()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-api-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var logId = Guid.NewGuid();
        var largeBody = new string('x', 128 * 1024);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true
            });
            context.RequestLogs.Add(new RequestLog
            {
                Id = logId,
                RequestId = "large-detail",
                OwnerUserId = AdminUserId,
                CreatedAt = 1,
                RequestType = ProxyRequestTypes.Main,
                LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                StatusCode = 200
            });
            context.SaveChanges();
            new LogContentStore(context).Write(logId, new Dictionary<RequestLogContentSlot, string?>
            {
                [RequestLogContentSlot.RequestBody] = largeBody
            });
        }

        var detail = CreateService(dbPath).ReadLogById(logId);

        Assert.True(detail.Succeeded);
        Assert.Equal(logId, detail.Payload!.Id);
        Assert.Null(detail.Payload.RequestBody);
    }

    /// <summary>
    /// 五种统计入口共享半开时间窗与 owner/request_type 口径，输入筛选不能被改写。
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void StatisticsEndpoints_PreserveWindowScopeAndExplicitDiagnosticFilters(bool nonAdmin, bool diagnostic)
    {
        var workerId = Guid.NewGuid();
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-api-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.AddRange(
                new User { Id = AdminUserId, Username = "admin", PasswordHash = "hash", Role = "superadmin", Enabled = true },
                new User { Id = workerId, Username = "worker", PasswordHash = "hash", Role = "user", Enabled = true });
            (Guid Owner, double Created, string Model, string Type, int Status, int Input, int Output, double Cost)[] rows =
            [
                (AdminUserId, 1000, "selected", ProxyRequestTypes.Main, 200, 2, 3, 1),
                (workerId, 1030, "selected", ProxyRequestTypes.Main, 502, 5, 7, 2),
                (AdminUserId, 1060, "selected", ProxyRequestTypes.Main, 200, 31, 0, 8),
                (AdminUserId, 999, "selected", ProxyRequestTypes.Main, 200, 37, 0, 9),
                (AdminUserId, 1010, "selected", ProxyRequestTypes.Diagnostic, 200, 13, 0, 4),
                (workerId, 1015, "selected", ProxyRequestTypes.Diagnostic, 502, 19, 0, 3),
                (workerId, 1020, "selected", ProxyRequestTypes.Attempt, 502, 17, 0, 6),
                (AdminUserId, 1040, "selected", ProxyRequestTypes.Attempt, 502, 23, 0, 5),
                (AdminUserId, 1010, "other", ProxyRequestTypes.Main, 200, 29, 0, 7)
            ];
            foreach (var row in rows)
            {
                context.RequestLogs.Add(new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    OwnerUserId = row.Owner,
                    CreatedAt = row.Created,
                    Model = row.Model,
                    RequestType = row.Type,
                    StatusCode = row.Status,
                    LifecycleStatus = row.Status == 200 ? ProxyRequestLifecycleStatus.Success : ProxyRequestLifecycleStatus.Failed,
                    Error = row.Status == 200 ? null : "failed",
                    InputTokens = row.Input,
                    OutputTokens = row.Output,
                    Cost = row.Cost,
                    CostCurrency = "USD"
                });
            }
            context.SaveChanges();
        }
        var filters = new Dictionary<string, object?> { ["model"] = "selected" };
        if (diagnostic) filters["request_type"] = ProxyRequestTypes.Diagnostic;
        if (nonAdmin) filters["owner_username"] = "admin";
        var originalFilters = JsonSerializer.Serialize(filters);
        var service = CreateService(dbPath,
            currentUserId: nonAdmin ? workerId : AdminUserId,
            currentUsername: nonAdmin ? "worker" : "admin",
            currentRole: nonAdmin ? "user" : "superadmin");

        var full = service.ReadStats("custom", 1000, 1060, filters);
        var summary = service.ReadStatsSummary("custom", 1000, 1060, filters);
        var points = service.ReadStatsTimeseries("custom", 1000, 1060, filters);
        var models = service.ReadStatsModelDistribution("custom", 1000, 1060, filters);
        var errors = service.ReadStatsErrorDistribution("custom", 1000, 1060, filters);

        Assert.True(full.Succeeded);
        Assert.True(summary.Succeeded);
        Assert.True(points.Succeeded);
        Assert.True(models.Succeeded);
        Assert.True(errors.Succeeded);
        var expectedCount = nonAdmin ? 1 : 2;
        var expectedInput = diagnostic ? nonAdmin ? 19 : 32 : nonAdmin ? 5 : 7;
        var expectedOutput = diagnostic ? 0 : nonAdmin ? 7 : 10;
        var expectedCost = diagnostic ? nonAdmin ? 3d : 7d : nonAdmin ? 2d : 3d;
        Assert.Equal(expectedCount, summary.Payload!.RequestCount);
        Assert.Equal(expectedInput, summary.Payload.InputTokens);
        Assert.Equal(expectedOutput, summary.Payload.OutputTokens);
        Assert.Equal(expectedCost, summary.Payload.Cost);
        var point = Assert.Single(points.Payload!);
        Assert.Equal(expectedInput, point.InputTokens);
        Assert.Equal(expectedOutput, point.OutputTokens);
        Assert.Equal(expectedCost, point.Cost);
        var model = Assert.Single(models.Payload!);
        Assert.Equal("selected", model.Model);
        Assert.Equal(expectedCount, model.Count);
        var error = Assert.Single(errors.Payload!);
        Assert.Equal(502, error.StatusCode);
        Assert.Equal(1, error.Count);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(full.Payload!.Summary), JsonSerializer.SerializeToElement(summary.Payload)));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(full.Payload.Points), JsonSerializer.SerializeToElement(points.Payload)));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(full.Payload.ModelDistribution), JsonSerializer.SerializeToElement(models.Payload)));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(full.Payload.ErrorDistribution), JsonSerializer.SerializeToElement(errors.Payload)));
        Assert.Equal(originalFilters, JsonSerializer.Serialize(filters));
    }

    [Fact]
    public void ModelDistributionUsesChannelNamesForScopedModels()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var backupChannelId = Guid.Parse("44444444-4444-4444-4444-444444444402");
        var removedChannelId = Guid.Parse("44444444-4444-4444-4444-444444444403");
        var scopedModel = $"ocxp-channel-{ChannelId401:N}/gpt-6.1-sol";
        var backupScopedModel = $"ocxp-channel-{backupChannelId:N}/gpt-6.1-sol";
        var removedScopedModel = $"ocxp-channel-{removedChannelId:N}/gpt-6.1-sol";

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.Channels.AddRange(
                new Channel
                {
                    Id = ChannelId401,
                    OwnerUserId = AdminUserId,
                    Position = 0,
                    Name = "主渠道",
                    Type = "openai",
                    BaseUrl = "https://example.com",
                    ApiKey = "sk-primary",
                    AuthMode = "config",
                    HeadersJson = "{}",
                    TimeoutSeconds = 30,
                    RetryCount = 0,
                    Capacity = 1,
                    CompatJson = "{}",
                    ModelsJson = "[]",
                    Enabled = true,
                    CreatedAt = 1,
                    UpdatedAt = 1
                },
                new Channel
                {
                    Id = backupChannelId,
                    OwnerUserId = AdminUserId,
                    Position = 1,
                    Name = "备用渠道",
                    Type = "openai",
                    BaseUrl = "https://example.com",
                    ApiKey = "sk-backup",
                    AuthMode = "config",
                    HeadersJson = "{}",
                    TimeoutSeconds = 30,
                    RetryCount = 0,
                    Capacity = 1,
                    CompatJson = "{}",
                    ModelsJson = "[]",
                    Enabled = true,
                    CreatedAt = 1,
                    UpdatedAt = 1
                });

            RequestLog[] logs =
            [
                new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    CreatedAt = 1,
                    Model = scopedModel,
                    ChannelId = ChannelId401,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    CreatedAt = 2,
                    Model = scopedModel,
                    ChannelId = ChannelId401,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    CreatedAt = 3,
                    Model = backupScopedModel,
                    ChannelId = backupChannelId,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    CreatedAt = 4,
                    Model = "gpt-6.1-sol",
                    ChannelId = ChannelId401,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    CreatedAt = 5,
                    Model = removedScopedModel,
                    ChannelId = removedChannelId,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.NewGuid(),
                    RequestId = Guid.NewGuid().ToString(),
                    CreatedAt = 6,
                    Model = scopedModel,
                    ChannelId = backupChannelId,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                }
            ];
            context.RequestLogs.AddRange(logs);
            context.SaveChanges();
        }

        var service = CreateService(dbPath);
        var stats = service.ReadStats(
            "custom",
            0,
            10,
            new Dictionary<string, object?>());
        var models = service.ReadStatsModelDistribution(
            "custom",
            0,
            10,
            new Dictionary<string, object?>());

        Assert.True(stats.Succeeded);
        Assert.True(models.Succeeded);
        Assert.Equal(2, stats.Payload!.ModelDistribution.Single(item => item.Model == "主渠道/gpt-6.1-sol").Count);
        Assert.Equal(1, stats.Payload.ModelDistribution.Single(item => item.Model == "备用渠道/gpt-6.1-sol").Count);
        Assert.Equal(2, stats.Payload.ModelDistribution.Single(item => item.Model == "gpt-6.1-sol").Count);
        Assert.Equal(1, stats.Payload.ModelDistribution.Single(item => item.Model == scopedModel).Count);
        Assert.True(JsonElement.DeepEquals(
            JsonSerializer.SerializeToElement(stats.Payload.ModelDistribution),
            JsonSerializer.SerializeToElement(models.Payload)));
    }

    [Fact]
    public void LogsAndApiKeyFilterOptionsExposeApiKeyName()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.AccessApiKeys.Add(new AccessApiKey
            {
                Id = KeyId101,
                OwnerUserId = AdminUserId,
                Name = "Primary Key",
                KeyHash = "hash-101",
                KeyPrefix = "sk",
                KeySuffix = "0101",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.Channels.Add(new Channel
            {
                Id = ChannelId401,
                OwnerUserId = AdminUserId,
                Position = 0,
                Name = "主渠道",
                Type = "openai",
                BaseUrl = "https://example.com",
                ApiKey = "sk-channel",
                AuthMode = "config",
                HeadersJson = "{}",
                TimeoutSeconds = 30,
                RetryCount = 0,
                Capacity = 1,
                CompatJson = "{}",
                ModelsJson = "[]",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.Add(new RequestLog
            {
                Id = Guid.Parse("33333333-3333-3333-3333-333333333301"),
                RequestId = "req-501",
                CreatedAt = 1,
                Method = "POST",
                Path = "/v1/chat/completions",
                Model = "gpt-test",
                UpstreamModel = "gpt-test",
                ChannelId = ChannelId401,
                IsStream = false,
                StatusCode = 200,
                OwnerUserId = AdminUserId,
                ApiKeyId = KeyId101
            });
            context.SaveChanges();
        }

        var service = CreateService(dbPath);

        var logs = service.ReadLogsPage(1, 20, new Dictionary<string, object?>());

        Assert.True(logs.Succeeded);
        var log = Assert.Single(logs.Payload!.Events);
        Assert.Equal(KeyId101, log.ApiKeyId);
        Assert.Equal("Primary Key", log.ApiKeyName);
        Assert.Equal(ChannelId401.ToString(), log.ChannelId);
        Assert.Equal("主渠道", log.ChannelName);

        var options = service.ReadLogFilterOption(
            "api_key_id",
            "Primary",
            new Dictionary<string, object?>());

        Assert.True(options.Succeeded);
        var apiKeyOptions = Assert.IsType<List<LogApiKeyFilterOption>>(options.Payload!["api_key_ids"]);
        var option = Assert.Single(apiKeyOptions);
        Assert.Equal(KeyId101, option.Id);
        Assert.Equal("Primary Key", option.Name);
    }

    [Fact]
    public void StatsRespectsLogFilters()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333311"),
                    RequestId = "req-a",
                    CreatedAt = 1_700_000_000,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-4.1",
                    UpstreamModel = "gpt-4.1",
                    ChannelId = Guid.Parse("44444444-4444-4444-4444-444444444411"),
                    IsStream = true,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId,
                    InputTokens = 120,
                    CachedTokens = 30,
                    OutputTokens = 50,
                    Cost = 3.5
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333312"),
                    RequestId = "req-b",
                    CreatedAt = 1_700_000_030,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-4.1",
                    UpstreamModel = "gpt-4.1",
                    ChannelId = Guid.Parse("44444444-4444-4444-4444-444444444412"),
                    IsStream = false,
                    StatusCode = 500,
                    Error = "upstream failed",
                    OwnerUserId = AdminUserId,
                    InputTokens = 80,
                    CachedTokens = 0,
                    OutputTokens = 20,
                    Cost = 1.2
                });
            context.SaveChanges();
        }

        var service = CreateService(dbPath);

        var stats = service.ReadStats(
            "custom",
            1_699_999_900,
            1_700_000_120,
            new Dictionary<string, object?>
            {
                ["model"] = "gpt-4.1",
                ["channel_id"] = Guid.Parse("44444444-4444-4444-4444-444444444411").ToString(),
                ["request_status"] = "success"
            });

        Assert.True(stats.Succeeded);
        var summary = stats.Payload!.Summary;
        Assert.Equal(1, summary.RequestCount);
        Assert.Equal(1, summary.SuccessCount);
        Assert.Equal(170, summary.TotalTokens);
        Assert.Equal(3.5d, summary.Cost, 6);

        var point = Assert.Single(
            stats.Payload.Points,
            item => item.InputTokens > 0 || item.CachedTokens > 0 || item.OutputTokens > 0);
        Assert.Equal(120L, point.InputTokens);
        Assert.Equal(30L, point.CachedTokens);
        Assert.Equal(50L, point.OutputTokens);

        var model = Assert.Single(stats.Payload.ModelDistribution);
        Assert.Equal("gpt-4.1", model.Model);
        Assert.Equal(1, model.Count);
    }

    [Fact]
    public void LogsAndStatsExcludeAttemptLogsByDefault()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var mainLogId = Guid.Parse("33333333-3333-3333-3333-333333333351");
        var attemptLogId = Guid.Parse("33333333-3333-3333-3333-333333333352");

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = mainLogId,
                    RequestId = "req-attempt-filter",
                    CreatedAt = 1_700_001_000,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    IsStream = false,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId,
                    InputTokens = 10,
                    OutputTokens = 5,
                    Cost = 0.01
                },
                new RequestLog
                {
                    Id = attemptLogId,
                    RequestId = "req-attempt-filter",
                    CreatedAt = 1_700_001_001,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    RequestType = ProxyRequestTypes.Attempt,
                    ParentRequestLogId = mainLogId,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                    IsStream = false,
                    StatusCode = 502,
                    Error = "primary unavailable",
                    OwnerUserId = AdminUserId,
                    InputTokens = 999,
                    OutputTokens = 999,
                    Cost = 99
                });
            context.SaveChanges();
            new LogContentStore(context).Write(attemptLogId, new Dictionary<RequestLogContentSlot, string?>
            {
                [RequestLogContentSlot.ResponseBody] = "{\"route_attempt_number\":1,\"route_retry_number\":0}",
                [RequestLogContentSlot.UpstreamResponseBody] = "{\"error\":{\"type\":\"rate_limit_exceeded\",\"message\":\"primary unavailable\"}}"
            });
        }

        var service = CreateService(dbPath);

        var defaultLogs = service.ReadLogsPage(1, 20, new Dictionary<string, object?>());
        Assert.True(defaultLogs.Succeeded);
        var defaultLog = Assert.Single(defaultLogs.Payload!.Events);
        Assert.Equal(mainLogId, defaultLog.Id);
        Assert.Equal("success", defaultLog.RequestStatus);
        Assert.Equal("success_with_retry", defaultLog.DisplayRequestStatus);
        Assert.Equal(1, defaultLog.AttemptCount);
        Assert.Equal(1, defaultLog.FailedAttemptCount);

        var mainDetail = service.ReadLogById(mainLogId);
        Assert.True(mainDetail.Succeeded);
        Assert.Equal("success_with_retry", mainDetail.Payload!.DisplayRequestStatus);
        Assert.Equal(1, mainDetail.Payload.AttemptCount);
        Assert.Equal(1, mainDetail.Payload.FailedAttemptCount);

        var defaultStats = service.ReadStats(
            "custom",
            1_700_000_900,
            1_700_001_100,
            new Dictionary<string, object?>());
        Assert.True(defaultStats.Succeeded);
        Assert.Equal(1, defaultStats.Payload!.Summary.RequestCount);
        Assert.Equal(15, defaultStats.Payload.Summary.TotalTokens);

        var attemptLogs = service.ReadLogsPage(1, 20, new Dictionary<string, object?>
        {
            ["request_type"] = ProxyRequestTypes.Attempt
        });
        Assert.True(attemptLogs.Succeeded);
        var attemptLog = Assert.Single(attemptLogs.Payload!.Events);
        Assert.Equal(attemptLogId, attemptLog.Id);
        Assert.Equal(mainLogId, attemptLog.ParentRequestLogId);

        var attemptStats = service.ReadStats(
            "custom",
            1_700_000_900,
            1_700_001_100,
            new Dictionary<string, object?>
            {
                ["request_type"] = ProxyRequestTypes.Attempt
            });
        Assert.True(attemptStats.Succeeded);
        Assert.Equal(1, attemptStats.Payload!.Summary.RequestCount);
        Assert.Equal(1_998, attemptStats.Payload.Summary.TotalTokens);

        var detail = service.ReadLogById(attemptLogId);
        Assert.True(detail.Succeeded);
        Assert.Equal(ProxyRequestTypes.Attempt, detail.Payload!.RequestType);
        Assert.Null(detail.Payload.ResponseBody);
        Assert.Null(detail.Payload.UpstreamResponseBody);
        var responseBody = service.ReadLogContentById(attemptLogId, "response_body");
        var upstreamResponseBody = service.ReadLogContentById(attemptLogId, "upstream_response_body");
        Assert.Contains("\"route_attempt_number\":1", responseBody.Payload!.Content, StringComparison.Ordinal);
        Assert.Contains("\"rate_limit_exceeded\"", upstreamResponseBody.Payload!.Content, StringComparison.Ordinal);

        var requestTypeOptions = service.ReadLogFilterOption(
            "request_type",
            null,
            new Dictionary<string, object?>());
        Assert.True(requestTypeOptions.Succeeded);
        var options = Assert.IsType<List<string>>(requestTypeOptions.Payload!["request_types"]);
        Assert.Contains(ProxyRequestTypes.Attempt, options);
    }

    [Fact]
    public void ReadLogContentById_OnlyReturnsTheRequestedSlotAndValidatesTypeAndOwner()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-api-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var ownLogId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var otherLogId = Guid.NewGuid();

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.AddRange(
                new User { Id = AdminUserId, Username = "admin", PasswordHash = "hash", Role = "superadmin", Enabled = true },
                new User { Id = otherUserId, Username = "other", PasswordHash = "hash", Role = "user", Enabled = true });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = ownLogId,
                    RequestId = "own-log",
                    OwnerUserId = AdminUserId,
                    CreatedAt = 1,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200
                },
                new RequestLog
                {
                    Id = otherLogId,
                    RequestId = "other-log",
                    OwnerUserId = otherUserId,
                    CreatedAt = 1,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    StatusCode = 200
                });
            context.SaveChanges();
            new LogContentStore(context).Write(ownLogId, new Dictionary<RequestLogContentSlot, string?>
            {
                [RequestLogContentSlot.RequestBody] = "{\"own\":true}",
                [RequestLogContentSlot.ResponseBody] = "{\"otherSlot\":true}"
            });
            var unrequestedReference = context.RequestLogContentRefs.AsNoTracking()
                .Single(reference => reference.RequestLogId == ownLogId && reference.Slot == RequestLogContentSlot.ResponseBody);
            var unrequestedChunk = context.LogContentManifestChunks.AsNoTracking()
                .Where(chunk => chunk.ManifestId == unrequestedReference.ManifestId)
                .OrderBy(chunk => chunk.Ordinal)
                .First();
            context.LogContentBlocks.Single(block => block.Id == unrequestedChunk.BlockId).Sha256 = new string('0', 64);
            context.SaveChanges();
            new LogContentStore(context).Write(otherLogId, new Dictionary<RequestLogContentSlot, string?>
            {
                [RequestLogContentSlot.RequestBody] = "{\"owner\":\"other\"}"
            });
        }

        var service = CreateService(
            dbPath,
            currentUserId: AdminUserId,
            currentUsername: "admin",
            currentRole: "user");

        var requested = service.ReadLogContentById(ownLogId, "request_body");
        var invalidType = service.ReadLogContentById(ownLogId, "all");
        var otherOwner = service.ReadLogContentById(otherLogId, "request_body");

        Assert.True(requested.Succeeded);
        Assert.Equal("request_body", requested.Payload!.Type);
        Assert.Equal("{\"own\":true}", requested.Payload.Content);
        Assert.False(invalidType.Succeeded);
        Assert.Equal(400, invalidType.Code);
        Assert.False(otherOwner.Succeeded);
        Assert.Equal(404, otherOwner.Code);
    }

    [Fact]
    public void StatsUsesCurrentTimeForRecentMetricsWhenCustomEndIsInFuture()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333321"),
                    RequestId = "req-recent",
                    CreatedAt = now - 30,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    IsStream = true,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId,
                    InputTokens = 10,
                    OutputTokens = 5,
                    Cost = 0.01
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333322"),
                    RequestId = "req-old",
                    CreatedAt = now - 7200,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    IsStream = true,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId,
                    InputTokens = 20,
                    OutputTokens = 10,
                    Cost = 0.02
                });
            context.SaveChanges();
        }

        var service = CreateService(dbPath);

        var stats = service.ReadStats(
            "custom",
            now - 10800,
            now + 10800,
            new Dictionary<string, object?>());

        Assert.True(stats.Succeeded);
        var summary = stats.Payload!.Summary;
        Assert.Equal(2, summary.RequestCount);
        Assert.Equal(1, summary.Recent1hRequestCount);
        Assert.Equal(15, summary.Recent1hTokens);
        Assert.True(summary.Rpm > 0);
        Assert.True(summary.Tpm > 0);
    }

    [Fact]
    public async Task ActiveChannelQueue_UsesRuntimeCapacityInsteadOfProcessingLogs()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var channelId402 = Guid.Parse("44444444-4444-4444-4444-444444444402");

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.Channels.AddRange(
                new Channel
                {
                    Id = ChannelId401,
                    OwnerUserId = AdminUserId,
                    Position = 0,
                    Name = "日志残留渠道",
                    Type = "openai",
                    BaseUrl = "https://example.com/a",
                    ApiKey = "sk-a",
                    AuthMode = "config",
                    HeadersJson = "{}",
                    TimeoutSeconds = 30,
                    RetryCount = 0,
                    Capacity = 3,
                    CompatJson = "{}",
                    ModelsJson = "[]",
                    Enabled = true,
                    CreatedAt = 1,
                    UpdatedAt = 1
                },
                new Channel
                {
                    Id = channelId402,
                    OwnerUserId = AdminUserId,
                    Position = 1,
                    Name = "实时占用渠道",
                    Type = "openai",
                    BaseUrl = "https://example.com/b",
                    ApiKey = "sk-b",
                    AuthMode = "config",
                    HeadersJson = "{}",
                    TimeoutSeconds = 30,
                    RetryCount = 0,
                    Capacity = 3,
                    CompatJson = "{}",
                    ModelsJson = "[]",
                    Enabled = true,
                    CreatedAt = 1,
                    UpdatedAt = 1
                });
            context.RequestLogs.Add(new RequestLog
            {
                Id = Guid.Parse("33333333-3333-3333-3333-333333333341"),
                RequestId = "req-stale-processing",
                CreatedAt = 1_700_000_100,
                Method = "POST",
                Path = "/v1/responses",
                Model = "gpt-test",
                ChannelId = ChannelId401,
                LifecycleStatus = ProxyRequestLifecycleStatus.Processing,
                IsStream = true,
                OwnerUserId = AdminUserId
            });
            context.SaveChanges();
        }

        var capacity = new ChannelCapacityService();
        var runtimeChannel = new Dictionary<string, object?>
        {
            ["id"] = channelId402.ToString(),
            ["capacity"] = 3
        };
        using var lease1 = await capacity.TryAcquireAsync("admin", runtimeChannel, "gpt-5", "gpt-5-upstream");
        using var lease2 = await capacity.TryAcquireAsync("admin", runtimeChannel, "gpt-5", "gpt-5-upstream");
        using var lease3 = await capacity.TryAcquireAsync("admin", runtimeChannel, "gpt-4.1", "gpt-4.1-upstream");

        var service = CreateService(dbPath, capacity);

        var queue = service.ReadActiveChannelQueue();

        Assert.True(queue.Succeeded);
        var item = Assert.Single(queue.Payload!.Channels);
        Assert.Equal(channelId402.ToString(), item.ChannelId);
        Assert.Equal("实时占用渠道", item.ChannelName);
        Assert.Equal(3, item.ProcessingCount);
        Assert.Collection(
            item.Models,
            model =>
            {
                Assert.Equal("gpt-5", model.Model);
                Assert.Equal("gpt-5-upstream", model.UpstreamModel);
                Assert.Equal(2, model.ProcessingCount);
            },
            model =>
            {
                Assert.Equal("gpt-4.1", model.Model);
                Assert.Equal("gpt-4.1-upstream", model.UpstreamModel);
                Assert.Equal(1, model.ProcessingCount);
            });
    }

    [Fact]
    public void RecentErrors_ExposeRequestAndUpstreamModels()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.Channels.Add(new Channel
            {
                Id = ChannelId401,
                OwnerUserId = AdminUserId,
                Position = 0,
                Name = "错误渠道",
                Type = "openai",
                BaseUrl = "https://example.com/a",
                ApiKey = "sk-a",
                AuthMode = "config",
                HeadersJson = "{}",
                TimeoutSeconds = 30,
                RetryCount = 0,
                Capacity = 3,
                CompatJson = "{}",
                ModelsJson = "[]",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.Add(new RequestLog
            {
                Id = Guid.Parse("33333333-3333-3333-3333-333333333342"),
                RequestId = "req-error-models",
                CreatedAt = 1_700_000_200,
                Method = "POST",
                Path = "/v1/responses",
                Model = "gpt-5",
                UpstreamModel = "gpt-5-upstream",
                ChannelId = ChannelId401,
                LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                IsStream = true,
                StatusCode = 500,
                Error = "upstream failed",
                OwnerUserId = AdminUserId
            });
            context.SaveChanges();
        }

        var service = CreateService(dbPath);

        var errors = service.ReadRecentErrors(5);

        Assert.True(errors.Succeeded);
        var item = Assert.Single(errors.Payload!);
        Assert.Equal("gpt-5", item.Model);
        Assert.Equal("gpt-5-upstream", item.UpstreamModel);
        Assert.Equal(ChannelId401.ToString(), item.ChannelId);
        Assert.Equal("错误渠道", item.ChannelName);
    }

    [Fact]
    public void RecentErrors_ReturnsEmptyForMissingScopedUser()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.RequestLogs.Add(new RequestLog
            {
                Id = Guid.Parse("33333333-3333-3333-3333-333333333343"),
                RequestId = "req-error-missing-user",
                CreatedAt = 1_700_000_300,
                Method = "POST",
                Path = "/v1/responses",
                Model = "gpt-5",
                UpstreamModel = "gpt-5-upstream",
                LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                IsStream = true,
                StatusCode = 500,
                Error = "upstream failed",
                OwnerUserId = AdminUserId
            });
            context.SaveChanges();
        }

        var service = CreateService(
            dbPath,
            currentUserId: Guid.Parse("99999999-9999-9999-9999-999999999999"),
            currentUsername: "missing-user",
            currentRole: "user");

        var errors = service.ReadRecentErrors(5);

        Assert.True(errors.Succeeded);
        Assert.Empty(errors.Payload!);
    }

    [Fact]
    public void LogsAndDetailsExposeLifecycleStatuses()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333331"),
                    RequestId = "req-queued",
                    CreatedAt = 1_700_000_000,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Queued,
                    IsStream = true,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333332"),
                    RequestId = "req-processing",
                    CreatedAt = 1_700_000_010,
                    ProcessingStartedAt = 1_700_000_011,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Processing,
                    IsStream = true,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
                    RequestId = "req-success",
                    CreatedAt = 1_700_000_020,
                    ProcessingStartedAt = 1_700_000_021,
                    CompletedAt = 1_700_000_022,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    IsStream = true,
                    StatusCode = 200,
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333334"),
                    RequestId = "req-failed",
                    CreatedAt = 1_700_000_030,
                    ProcessingStartedAt = 1_700_000_031,
                    CompletedAt = 1_700_000_032,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                    IsStream = true,
                    StatusCode = 500,
                    Error = "failed",
                    OwnerUserId = AdminUserId
                });
            context.SaveChanges();
            new LogContentStore(context).Write(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                new Dictionary<RequestLogContentSlot, string?>
                {
                    [RequestLogContentSlot.RequestBody] = "{\"model\":\"gpt-test\"}"
                });
        }

        var service = CreateService(dbPath);

        var logs = service.ReadLogsPage(1, 20, new Dictionary<string, object?>());

        Assert.True(logs.Succeeded);
        Assert.Equal(
            new[]
            {
                ProxyRequestLifecycleStatus.Failed,
                ProxyRequestLifecycleStatus.Success,
                ProxyRequestLifecycleStatus.Processing,
                ProxyRequestLifecycleStatus.Queued
            },
            logs.Payload!.Events.Select(item => item.RequestStatus).ToArray());

        var processingOnly = service.ReadLogsPage(1, 20, new Dictionary<string, object?>
        {
            ["request_status"] = ProxyRequestLifecycleStatus.Processing
        });
        Assert.True(processingOnly.Succeeded);
        var processingLog = Assert.Single(processingOnly.Payload!.Events);
        Assert.Equal("req-processing", processingLog.RequestId);

        var detail = service.ReadLogById(Guid.Parse("33333333-3333-3333-3333-333333333333"));
        Assert.True(detail.Succeeded);
        Assert.Equal(ProxyRequestLifecycleStatus.Success, detail.Payload!.RequestStatus);
        Assert.DoesNotContain(
            "stream_lines",
            JsonSerializer.Serialize(detail.Payload),
            StringComparison.Ordinal);
    }

    [Fact]
    public void CancelledStatus_NormalizesLegacyLogsAndExcludesThemFromErrors()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333361"),
                    RequestId = "req-cancelled-new",
                    CreatedAt = 1_700_000_030,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Cancelled,
                    IsStream = true,
                    StatusCode = 200,
                    Error = "client cancelled the request",
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333362"),
                    RequestId = "req-cancelled-legacy",
                    CreatedAt = 1_700_000_020,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                    IsStream = true,
                    StatusCode = 499,
                    Error = "client cancelled the request",
                    OwnerUserId = AdminUserId
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333363"),
                    RequestId = "req-failed",
                    CreatedAt = 1_700_000_010,
                    Method = "POST",
                    Path = "/v1/responses",
                    Model = "gpt-test",
                    LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                    IsStream = true,
                    StatusCode = 500,
                    Error = "upstream failed",
                    OwnerUserId = AdminUserId
                });
            context.SaveChanges();
        }

        var service = CreateService(dbPath);

        var logs = service.ReadLogsPage(1, 20, new Dictionary<string, object?>());
        Assert.True(logs.Succeeded);
        Assert.Equal(
            new[]
            {
                ProxyRequestLifecycleStatus.Cancelled,
                ProxyRequestLifecycleStatus.Cancelled,
                ProxyRequestLifecycleStatus.Failed
            },
            logs.Payload!.Events.Select(item => item.RequestStatus).ToArray());

        var cancelled = service.ReadLogsPage(1, 20, new Dictionary<string, object?>
        {
            ["request_status"] = ProxyRequestLifecycleStatus.Cancelled
        });
        Assert.True(cancelled.Succeeded);
        Assert.Equal(
            new[] { "req-cancelled-new", "req-cancelled-legacy" },
            cancelled.Payload!.Events.Select(item => item.RequestId).ToArray());

        var failed = service.ReadLogsPage(1, 20, new Dictionary<string, object?>
        {
            ["request_status"] = ProxyRequestLifecycleStatus.Failed
        });
        Assert.True(failed.Succeeded);
        Assert.Equal("req-failed", Assert.Single(failed.Payload!.Events).RequestId);

        var recentErrors = service.ReadRecentErrors(10);
        Assert.True(recentErrors.Succeeded);
        Assert.Equal(
            Guid.Parse("33333333-3333-3333-3333-333333333363"),
            Assert.Single(recentErrors.Payload!).Id);

        var stats = service.ReadStats(
            "custom",
            1_700_000_000,
            1_700_000_100,
            new Dictionary<string, object?>());
        Assert.True(stats.Succeeded);
        var errorDistribution = Assert.Single(stats.Payload!.ErrorDistribution);
        Assert.Equal(500, errorDistribution.StatusCode);
        Assert.Equal(1, errorDistribution.Count);

        var statusOptions = service.ReadLogFilterOption(
            "request_status",
            null,
            new Dictionary<string, object?>());
        Assert.True(statusOptions.Succeeded);
        Assert.Contains(
            ProxyRequestLifecycleStatus.Cancelled,
            Assert.IsType<List<string>>(statusOptions.Payload!["request_statuses"]));
    }

    [Fact]
    public void StatsAggregations_ArePushedToDatabaseAndPadEmptyBuckets()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var start = 1_699_999_000;
        var end = 1_700_000_200;
        var failedChannelId = Guid.Parse("44444444-4444-4444-4444-444444444455");

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.AddRange(
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333371"),
                    RequestId = "req-stats-a",
                    CreatedAt = start + 1000,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    Model = "gpt-a",
                    StatusCode = 200,
                    OwnerUserId = AdminUserId,
                    TtftMs = 100,
                    InputTokens = 10,
                    CachedTokens = 1,
                    OutputTokens = 5,
                    Cost = 1
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333372"),
                    RequestId = "req-stats-a0",
                    CreatedAt = start + 1000,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                    Model = "gpt-a",
                    StatusCode = 200,
                    OwnerUserId = AdminUserId,
                    TtftMs = 0,
                    InputTokens = 20,
                    CachedTokens = 2,
                    OutputTokens = 10,
                    Cost = 2
                },
                new RequestLog
                {
                    Id = Guid.Parse("33333333-3333-3333-3333-333333333373"),
                    RequestId = "req-stats-b",
                    CreatedAt = start + 1100,
                    RequestType = ProxyRequestTypes.Main,
                    LifecycleStatus = ProxyRequestLifecycleStatus.Failed,
                    Model = "gpt-b",
                    UpstreamModel = "gpt-b-upstream",
                    ChannelId = failedChannelId,
                    StatusCode = 500,
                    Error = "boom",
                    OwnerUserId = AdminUserId,
                    TtftMs = 300,
                    InputTokens = 30,
                    CachedTokens = 5,
                    OutputTokens = 15,
                    Cost = 3
                });
            context.SaveChanges();
        }

        var interceptor = new SqlCapture();
        using var captureContext = CreateCapturingContext(dbPath, interceptor);
        var service = CreateService(dbPath, injectedContext: captureContext);
        interceptor.Reset();

        var stats = service.ReadStats(
            "custom",
            start,
            end,
            new Dictionary<string, object?>());

        Assert.True(stats.Succeeded);
        var points = stats.Payload!.Points;
        Assert.Equal(20, points.Count);
        Assert.Equal(0, points[0].Cost);
        Assert.Equal(0, points[0].Rpm);
        var firstBucket = Assert.Single(points, item => item.CachedTokens == 3);
        Assert.Equal(100, firstBucket.AvgTtftMs);
        var secondBucket = Assert.Single(points, item => item.CachedTokens == 5);
        Assert.Equal(300, secondBucket.AvgTtftMs);
        Assert.Contains(
            points,
            item => item.InputTokens == 30 && item.CachedTokens == 3 && item.OutputTokens == 15);
        Assert.Contains(
            stats.Payload.ModelDistribution,
            item => item.Model == "gpt-a" && item.Count == 2);
        Assert.Contains(
            stats.Payload.ModelDistribution,
            item => item.Model == "gpt-b" && item.Count == 1);
        var errorItem = Assert.Single(stats.Payload.ErrorDistribution);
        Assert.Equal(failedChannelId.ToString(), errorItem.ChannelId);
        Assert.Equal(500, errorItem.StatusCode);
        Assert.Equal(1, errorItem.Count);
        Assert.Contains(
            interceptor.Commands,
            command => command.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LogsPage_ProjectionDoesNotReadPricingSnapshotJson()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var logId = Guid.Parse("33333333-3333-3333-3333-333333333381");
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.Add(new RequestLog
            {
                Id = logId,
                RequestId = "req-project",
                CreatedAt = 1_700_000_000,
                RequestType = ProxyRequestTypes.Main,
                LifecycleStatus = ProxyRequestLifecycleStatus.Success,
                Model = "gpt-a",
                StatusCode = 200,
                OwnerUserId = AdminUserId,
                PricingSnapshotJson = new string('x', 4096),
                PricingPhase = PricingPhases.OffPeak,
                UpstreamResponseModel = "deepseek/deepseek-v4.1-flash"
            });
            context.SaveChanges();
        }

        var interceptor = new SqlCapture();
        using var captureContext = CreateCapturingContext(dbPath, interceptor);
        var service = CreateService(dbPath, injectedContext: captureContext);
        interceptor.Reset();

        var logs = service.ReadLogsPage(1, 20, new Dictionary<string, object?>());
        var detail = service.ReadLogById(logId);

        Assert.True(logs.Succeeded);
        var log = Assert.Single(logs.Payload!.Events);
        Assert.Equal(logId, log.Id);
        Assert.Equal(PricingPhases.OffPeak, log.PricingPhase);
        Assert.Equal("deepseek/deepseek-v4.1-flash", log.UpstreamResponseModel);
        Assert.True(detail.Succeeded);
        Assert.Equal(PricingPhases.OffPeak, detail.Payload!.PricingPhase);
        Assert.Equal("deepseek/deepseek-v4.1-flash", detail.Payload.UpstreamResponseModel);
        Assert.Contains(
            interceptor.Commands,
            command => command.Contains("\"PricingPhase\"", StringComparison.Ordinal)
                && command.Contains("\"UpstreamResponseModel\"", StringComparison.Ordinal));
        Assert.DoesNotContain(
            interceptor.Commands,
            command => command.Contains("PricingSnapshotJson", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LogResponses_SerializePricingPhaseAsNullableSnakeCase()
    {
        var withPhase = LogEventResponse.From(LogEvent(PricingPhases.Peak, "deepseek/deepseek-v4.1-flash"));
        var withoutPhase = LogEventResponse.From(LogEvent(null, null));
        var detail = LogDetailResponse.From(new RequestLogDto(
            Guid.NewGuid(), "req", 1, null, null, "POST", "/v1/responses", null, "m", "m", null,
            ProxyRequestTypes.Main, null, false, null, null, 200, 0, 0, 0, 0, "admin", null, null,
            null, null, null, null, null, null, null, ProxyRequestLifecycleStatus.Success,
            pricingPhase: PricingPhases.OffPeak,
            upstreamResponseModel: "resp-model"));

        using var peakJson = JsonDocument.Parse(JsonSerializer.Serialize(withPhase));
        using var nullJson = JsonDocument.Parse(JsonSerializer.Serialize(withoutPhase));
        using var detailJson = JsonDocument.Parse(JsonSerializer.Serialize(detail));
        Assert.Equal("peak", peakJson.RootElement.GetProperty("pricing_phase").GetString());
        Assert.Equal(JsonValueKind.Null, nullJson.RootElement.GetProperty("pricing_phase").ValueKind);
        Assert.Equal("off_peak", detailJson.RootElement.GetProperty("pricing_phase").GetString());
        Assert.Equal("deepseek/deepseek-v4.1-flash", peakJson.RootElement.GetProperty("upstream_response_model").GetString());
        Assert.Equal(JsonValueKind.Null, nullJson.RootElement.GetProperty("upstream_response_model").ValueKind);
        Assert.Equal("resp-model", detailJson.RootElement.GetProperty("upstream_response_model").GetString());
        Assert.False(detailJson.RootElement.TryGetProperty("request_headers", out _));
        Assert.False(detailJson.RootElement.TryGetProperty("request_body", out _));
        Assert.False(detailJson.RootElement.TryGetProperty("upstream_request_body", out _));
        Assert.False(detailJson.RootElement.TryGetProperty("upstream_response_body", out _));
        Assert.False(detailJson.RootElement.TryGetProperty("response_body", out _));
        Assert.False(detailJson.RootElement.TryGetProperty("web_search_json", out _));
        Assert.False(detailJson.RootElement.TryGetProperty("ocr_json", out _));
    }

    private static RequestLogEventDto LogEvent(string? pricingPhase, string? upstreamResponseModel = null)
    {
        return new RequestLogEventDto(
            Guid.NewGuid(), "req", 1, null, null, "POST", "/v1/responses", null, "m", "m", null,
            ProxyRequestTypes.Main, null, false, null, null, 200, 0, 0, 0, 0, "admin", null, null,
            ProxyRequestLifecycleStatus.Success,
            pricingPhase: pricingPhase,
            upstreamResponseModel: upstreamResponseModel);
    }

    [Fact]
    public void LogsPage_OwnerUsernameFilter_ResolvesUserOnce()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.Add(new RequestLog
            {
                Id = Guid.Parse("33333333-3333-3333-3333-333333333391"),
                RequestId = "req-owner-filter",
                CreatedAt = 1_700_000_000,
                Method = "POST",
                Path = "/v1/chat/completions",
                Model = "gpt-a",
                StatusCode = 200,
                OwnerUserId = AdminUserId
            });
            context.SaveChanges();
        }

        var interceptor = new SqlCapture();
        using var captureContext = CreateCapturingContext(dbPath, interceptor);
        var service = CreateService(dbPath, injectedContext: captureContext);
        interceptor.Reset();

        var logs = service.ReadLogsPage(
            1,
            20,
            new Dictionary<string, object?>
            {
                ["owner_username"] = "admin"
            });

        Assert.True(logs.Succeeded);
        var log = Assert.Single(logs.Payload!.Events);
        Assert.Equal("admin", log.OwnerUsername);
        // A6 落点：ReadLogsPage 内部构建 Count() 与分页两个查询，用户解析提到 lambda
        // 之外后，两个查询共用同一次按 Username 解析。断言精确到「WHERE "u"."Username"」
        // 的解析查询恰 1 条，不把 BuildOwnerMap 按 Id 查 Username 的那条算进来。
        var userSql = interceptor.Commands
            .Where(command => command.Contains("FROM \"Users\"", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal(2, userSql.Count);
        Assert.Single(
            userSql,
            command => command.Contains("WHERE \"u\".\"Username\"", StringComparison.OrdinalIgnoreCase));
    }

    private static OpenCodexSqliteDbContext CreateCapturingContext(
        string dbPath,
        SqlCapture interceptor)
    {
        return SqlCapture.CreateCapturingContext($"Data Source={dbPath}", interceptor);
    }

    [Fact]
    public void ClearLogs_RemovesContentRefsManifestsBlocksAndLogs()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-api-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var logId = Guid.NewGuid();
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.Database.Migrate();
            context.Users.Add(new User
            {
                Id = AdminUserId,
                Username = "admin",
                PasswordHash = "hash",
                Role = "superadmin",
                Enabled = true,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            context.RequestLogs.Add(new RequestLog
            {
                Id = logId,
                RequestId = "req-clear",
                CreatedAt = 1,
                RequestType = ProxyRequestTypes.Main,
                OwnerUserId = AdminUserId
            });
            context.WebSearchContinuationEntries.Add(new WebSearchContinuationEntry
            {
                Id = Guid.NewGuid(),
                OwnerUserId = AdminUserId,
                EntryKey = "ws_ocxp_clear_test",
                Kind = "search",
                PayloadVersion = 1,
                PayloadJson = "{}",
                CreatedAt = 1
            });
            context.SaveChanges();
            new LogContentStore(context).Write(logId, new Dictionary<RequestLogContentSlot, string?>
            {
                [RequestLogContentSlot.RequestBody] = new string('x', 10_000)
            });
        }

        var result = CreateService(dbPath).ClearLogs();

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Payload!.DeletedLogs);
        Assert.Equal(1, result.Payload.DeletedContentRefs);
        Assert.True(result.Payload.DeletedContentBlocks > 0);
        Assert.Equal(1, result.Payload.DeletedWebSearchContinuations);
        using var readContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        Assert.Empty(readContext.RequestLogs);
        Assert.Empty(readContext.RequestLogContentRefs);
        Assert.Empty(readContext.LogContentManifests);
        Assert.Empty(readContext.LogContentManifestChunks);
        Assert.Empty(readContext.LogContentBlocks);
        Assert.Empty(readContext.WebSearchContinuationEntries);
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
}
