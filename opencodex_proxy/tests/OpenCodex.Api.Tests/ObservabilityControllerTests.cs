using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenCodex.CoreBase.DTOs.Observability;
using OpenCodex.CoreBase.Results;
using OpenCodex.CoreBase.Services;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class ObservabilityControllerTests
{
    [Fact]
    public async Task Logs_ForwardsConversationKeyFilter()
    {
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, "/logs", new() { ["conversation_key"] = "thread:abc" });

        Assert.Equal("thread:abc", service.LastFilters!["conversation_key"]);
    }

    [Fact]
    public async Task Logs_ForwardsBranchNavigationFilters()
    {
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, "/logs", new()
        {
            ["conversation_turn_id"] = "turn-7", ["conversation_window_id"] = "window-2",
            ["previous_response_id"] = "resp-parent"
        });

        Assert.Equal("turn-7", service.LastFilters!["conversation_turn_id"]);
        Assert.Equal("window-2", service.LastFilters["conversation_window_id"]);
        Assert.Equal("resp-parent", service.LastFilters["previous_response_id"]);
    }

    [Fact]
    public async Task LogFilterOptions_ExcludesCurrentConversationKeyFromDependentFilters()
    {
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, "/log-filter-options", new()
        {
            ["field"] = "conversation_key", ["q"] = "thread", ["conversation_key"] = "thread:abc"
        });

        Assert.NotNull(service.LastFilters);
        Assert.DoesNotContain("conversation_key", service.LastFilters!);
    }

    [Fact]
    public async Task Stats_ForwardsConversationKeyFilter()
    {
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, "/stats", new() { ["conversation_key"] = "thread:abc" });

        Assert.Equal("thread:abc", service.LastFilters!["conversation_key"]);
    }

    [Fact]
    public async Task LogDetail_ForwardsRequestedContentTypeAndRequiresAuthentication()
    {
        var logId = Guid.NewGuid();
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, $"/logs/{logId}", new());

        Assert.Equal(logId, service.LastLogId);
        Assert.Equal("metadata", service.LastLogDetailType);

        await SendRequestAsync(service, $"/logs/{logId}", new() { ["type"] = "request_body" });

        Assert.Equal(logId, service.LastLogId);
        Assert.Equal("request_body", service.LastLogDetailType);

        var anonymous = new CapturingObservabilityService();
        await SendRequestAsync(anonymous, $"/logs/{logId}", new() { ["type"] = "request_body" }, authenticated: false);
        Assert.Null(anonymous.LastLogId);
        Assert.Null(anonymous.LastLogDetailType);
    }

    /// <summary>
    /// 七个端点保留完整字符串值和各自的字段范围，不把 query 提前改成数值或布尔校验。
    /// </summary>
    [Theory]
    [InlineData("/logs")]
    [InlineData("/log-filter-options")]
    [InlineData("/stats")]
    [InlineData("/stats/summary")]
    [InlineData("/stats/timeseries")]
    [InlineData("/stats/model-distribution")]
    [InlineData("/stats/error-distribution")]
    public async Task QueryBinding_PreservesSnakeCaseValuesAndEndpointScope(string path)
    {
        var filters = new Dictionary<string, string?>
        {
            ["request_id"] = "req-test", ["model"] = "public-model", ["upstream_model"] = "upstream-model",
            ["channel_id"] = "not-a-guid", ["owner_username"] = "owner", ["api_key_id"] = "key",
            ["path"] = "/v1/responses", ["request_type"] = "attempt", ["status_code"] = "not-a-number",
            ["is_stream"] = "not-a-bool", ["client_ip"] = "127.0.0.1", ["error"] = "failure",
            ["request_status"] = "failed", ["created_from"] = "from", ["created_to"] = "to",
            ["conversation_key"] = "thread:test", ["conversation_turn_id"] = "turn",
            ["conversation_window_id"] = "window", ["previous_response_id"] = "previous",
            ["parent_request_log_id"] = "parent"
        };
        var query = new Dictionary<string, string?>(filters)
        {
            ["page"] = "not-a-page", ["page_size"] = "not-a-size", ["range"] = "custom",
            ["start"] = "start", ["end"] = "end", ["field"] = "model", ["q"] = "search"
        };
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, path, query);

        if (path != "/logs") filters.Remove("parent_request_log_id");
        if (path.StartsWith("/stats", StringComparison.Ordinal))
        {
            filters.Remove("created_from");
            filters.Remove("created_to");
            Assert.Equal("custom", service.LastRange);
            Assert.Equal("start", service.LastStart);
            Assert.Equal("end", service.LastEnd);
        }
        if (path == "/logs")
        {
            Assert.Equal("not-a-page", service.LastPage);
            Assert.Equal("not-a-size", service.LastPageSize);
        }
        if (path == "/log-filter-options")
        {
            filters.Remove("model");
            Assert.Equal("model", service.LastField);
            Assert.Equal("search", service.LastQuery);
        }
        Assert.NotNull(service.LastFilters);
        Assert.Equal(filters.Keys.Order(), service.LastFilters.Keys.Order());
        foreach (var (key, value) in filters) Assert.Equal(value, service.LastFilters[key]);
    }

    [Theory]
    [InlineData("/logs")]
    [InlineData("/log-filter-options")]
    [InlineData("/stats")]
    [InlineData("/stats/summary")]
    [InlineData("/stats/timeseries")]
    [InlineData("/stats/model-distribution")]
    [InlineData("/stats/error-distribution")]
    public async Task QueryBinding_PreservesDefaultsAndIgnoresUnknownNames(string path)
    {
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, path, new()
        {
            ["RequestId"] = "unknown-alias", ["filters.request_id"] = "unknown-prefix", ["unknown"] = "ignored"
        });
        Assert.NotNull(service.LastFilters);
        Assert.Empty(service.LastFilters);
        if (path == "/logs")
        {
            Assert.Equal("1", service.LastPage);
            Assert.Equal("50", service.LastPageSize);
        }
        if (path == "/log-filter-options")
        {
            Assert.Equal(string.Empty, service.LastField);
            Assert.Equal(string.Empty, service.LastQuery);
        }
        if (path.StartsWith("/stats", StringComparison.Ordinal))
        {
            Assert.Equal("1h", service.LastRange);
            Assert.Null(service.LastStart);
            Assert.Null(service.LastEnd);
        }
    }

    [Theory]
    [InlineData("/logs")]
    [InlineData("/log-filter-options")]
    [InlineData("/stats")]
    [InlineData("/stats/summary")]
    [InlineData("/stats/timeseries")]
    [InlineData("/stats/model-distribution")]
    [InlineData("/stats/error-distribution")]
    public async Task QueryBinding_RequiresAuthenticationBeforeCallingService(string path)
    {
        var service = new CapturingObservabilityService();
        await SendRequestAsync(service, path, new() { ["request_id"] = "req-test" }, authenticated: false);
        Assert.Null(service.LastFilters);
    }

    /// <summary>
    /// 运行实际 MVC 绑定和认证，底层查询显式返回捕获结果，不访问业务数据。
    /// </summary>
    private static async Task SendRequestAsync(
        CapturingObservabilityService service, string path, Dictionary<string, string?> query, bool authenticated = true)
    {
        using var source = new OpenCodexApiFactory();
        using var factory = source.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IObservabilityService>();
            services.AddSingleton<IObservabilityService>(service);
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (authenticated)
        {
            using var login = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = "admin", ["password"] = OpenCodexApiFactory.AdminPassword
            }));
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }
        using var response = await client.GetAsync(QueryHelpers.AddQueryString(path, query));
        Assert.Equal(authenticated ? HttpStatusCode.InternalServerError : HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private sealed class CapturingObservabilityService : IObservabilityService
    {
        public IReadOnlyDictionary<string, object?>? LastFilters { get; private set; }
        public object? LastPage { get; private set; }
        public object? LastPageSize { get; private set; }
        public string? LastRange { get; private set; }
        public object? LastStart { get; private set; }
        public object? LastEnd { get; private set; }
        public string? LastField { get; private set; }
        public object? LastQuery { get; private set; }
        public Guid? LastLogId { get; private set; }
        public string? LastLogDetailType { get; private set; }

        public ApiOpResult<LogsPageResponse> ReadLogsPage(object? page, object? pageSize, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastPage = page;
            LastPageSize = pageSize;
            return ApiOpResult<LogsPageResponse>.Fail(500, "captured");
        }

        public ApiOpResult<IReadOnlyDictionary<string, object>> ReadLogFilterOption(string field, object? query, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastField = field;
            LastQuery = query;
            return ApiOpResult<IReadOnlyDictionary<string, object>>.Fail(500, "captured");
        }

        public ApiOpResult<LogDetailResponse> ReadLogById(Guid logId)
        {
            LastLogId = logId;
            LastLogDetailType = "metadata";
            return ApiOpResult<LogDetailResponse>.Fail(500, "captured");
        }

        public ApiOpResult<LogDetailContentResponse> ReadLogContentById(Guid logId, string type)
        {
            LastLogId = logId;
            LastLogDetailType = type;
            return ApiOpResult<LogDetailContentResponse>.Fail(500, "captured");
        }
        public ApiOpResult<StatsResponse> ReadStats(string rangeKey, object? startTs, object? endTs, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastRange = rangeKey;
            LastStart = startTs;
            LastEnd = endTs;
            return ApiOpResult<StatsResponse>.Fail(500, "captured");
        }
        public ApiOpResult<ActiveChannelQueueResponse> ReadActiveChannelQueue() => throw new NotSupportedException();
        public ApiOpResult<IReadOnlyList<RecentErrorItemResponse>> ReadRecentErrors(int limit) => throw new NotSupportedException();
        public ApiOpResult<ClearLogsResponse> ClearLogs() => throw new NotSupportedException();

        public ApiOpResult<StatsSummaryResponse> ReadStatsSummary(string rangeKey, object? startTs, object? endTs, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastRange = rangeKey;
            LastStart = startTs;
            LastEnd = endTs;
            return ApiOpResult<StatsSummaryResponse>.Fail(500, "captured");
        }

        public ApiOpResult<IReadOnlyList<StatsPointResponse>> ReadStatsTimeseries(string rangeKey, object? startTs, object? endTs, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastRange = rangeKey;
            LastStart = startTs;
            LastEnd = endTs;
            return ApiOpResult<IReadOnlyList<StatsPointResponse>>.Fail(500, "captured");
        }
        public ApiOpResult<IReadOnlyList<StatsModelDistributionResponse>> ReadStatsModelDistribution(string rangeKey, object? startTs, object? endTs, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastRange = rangeKey;
            LastStart = startTs;
            LastEnd = endTs;
            return ApiOpResult<IReadOnlyList<StatsModelDistributionResponse>>.Fail(500, "captured");
        }
        public ApiOpResult<IReadOnlyList<ErrorDistributionResponse>> ReadStatsErrorDistribution(string rangeKey, object? startTs, object? endTs, IReadOnlyDictionary<string, object?> filters)
        {
            LastFilters = filters;
            LastRange = rangeKey;
            LastStart = startTs;
            LastEnd = endTs;
            return ApiOpResult<IReadOnlyList<ErrorDistributionResponse>>.Fail(500, "captured");
        }
    }
}
