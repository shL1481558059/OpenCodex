using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OpenCodex.Api.Configuration;
using OpenCodex.Api.Authentication;
using OpenCodex.Api.Infrastructure;
using OpenCodex.Api.Services;
using OpenCodex.Core.ExternalIntegrations;
using OpenCodex.Core.Services;
using OpenCodex.Core.Services.Caching;
using OpenCodex.Core.Services.Events;
using OpenCodex.Core.Services.LogMaintenance;
using OpenCodex.CoreBase.Events;
using OpenCodex.CoreBase.Caching;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.Core.Services.WebSearch;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.Services;
using OpenCodex.CoreBase.Services.Proxy;
using OpenCodex.CoreBase.Services.WebSearch;
using OpenCodex.CoreBase.Data;
using OpenCodex.Data;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.Api.Hosting;

public static class OpenCodexServiceCollectionExtensions
{
    public static IServiceCollection AddOpenCodexApi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        RuntimeCapacityConfiguration.Validate(configuration);
        var sseWriter = new SseWriteOptions();
        sseWriter.Validate();
        services.AddSingleton(Options.Create(sseWriter));
        services.AddSingleton(new SseFrameOptions());
        services.AddSingleton(new SseTransportOptions());
        services.AddSingleton<DeploymentConnectionMetrics>();
        services.AddControllers();
        services.Configure<KestrelServerOptions>(options =>
        {
            // 与代理端点上限保持一致；代理端点还会在资源过滤器中按请求再确认一次。
            options.Limits.MaxRequestBodySize = ProxyRequestLimits.ResolveMaxRequestBodyBytes(configuration);
        });
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "OpenCodex Proxy API",
                Version = "v1",
                Description = "Admin, observability, and OpenAI-compatible proxy endpoints."
            });
        });
        services.AddOpenCodexServices();
        services.AddSingleton(serviceProvider => new OpenCodex.Core.Services.MultiAgent.MultiAgentRunStore(
            serviceProvider.GetRequiredService<IConfiguration>()["MultiAgent:StateDirectory"] ?? "logs/multi-agent-runs",
            configuration.GetSection("MultiAgent:RuntimeCache").Get<OpenCodex.Core.Services.MultiAgent.MultiAgentRunCacheOptions>()));
        services.AddSingleton(serviceProvider => new OpenCodex.Core.Services.MultiAgent.MultiAgentClientStore(
            serviceProvider.GetRequiredService<OpenCodex.Core.Services.MultiAgent.MultiAgentRunStore>(),
            serviceProvider.GetRequiredService<IConfiguration>()["MultiAgent:StateDirectory"] ?? "logs/multi-agent-runs",
            configuration.GetSection("MultiAgent:BindingCache").Get<OpenCodex.Core.Services.MultiAgent.MultiAgentBindingCacheOptions>()));
        services.AddSingleton(serviceProvider => new OpenCodex.Core.Services.MultiAgent.NativeClientSessionStore(
            serviceProvider.GetRequiredService<IConfiguration>()["MultiAgent:StateDirectory"] ?? "logs/multi-agent-runs",
            configuration.GetSection("MultiAgent:NativeClientCache").Get<OpenCodex.Core.Services.MultiAgent.NativeClientCacheOptions>(),
            null,
            new OpenCodex.Core.Services.MultiAgent.NativeClientStateCache(
                serviceProvider.GetRequiredService<OpenCodex.Core.Services.Caching.IRedisConnectionProvider>(),
                configuration.GetSection("MultiAgent:NativeClientState").Get<OpenCodex.Core.Services.MultiAgent.NativeClientStateCacheOptions>(),
                serviceProvider.GetService<Microsoft.Extensions.Logging.ILogger<OpenCodex.Core.Services.MultiAgent.NativeClientStateCache>>())));
        services.AddOpenCodexAuthentication(configuration);

        return services;
    }

    private static IServiceCollection AddOpenCodexServices(this IServiceCollection services)
    {
        services.AddDbContext<OpenCodexSqliteDbContext>((serviceProvider, options) =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOpenCodexRuntimeSettingsProvider>()
                .GetSettings();
            OpenCodexDbContextFactory.ConfigureSqlite(
                options,
                settings.ConnectionString);
        });
        services.AddDbContext<OpenCodexPostgresDbContext>((serviceProvider, options) =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOpenCodexRuntimeSettingsProvider>()
                .GetSettings();
            OpenCodexDbContextFactory.ConfigurePostgres(
                options,
                settings.ConnectionString);
        });
        services.AddScoped<IOpenCodexDbContext>(serviceProvider =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOpenCodexRuntimeSettingsProvider>()
                .GetSettings();
            return OpenCodexDbContextFactory.NormalizeProvider(settings.DatabaseProvider) switch
            {
                "sqlite" => serviceProvider.GetRequiredService<OpenCodexSqliteDbContext>(),
                "postgres" => serviceProvider.GetRequiredService<OpenCodexPostgresDbContext>(),
                _ => throw new InvalidOperationException(
                    $"Unsupported database provider: '{settings.DatabaseProvider}'. Supported values: sqlite, postgres.")
            };
        });
        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));

        // 缓存基础设施:L1 进程内内存 + L2 Redis(可选降级)。
        services.AddMemoryCache();
        services.AddSingleton<IRedisConnectionProvider>(serviceProvider =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOpenCodexRuntimeSettingsProvider>()
                .GetSettings();
            return new RedisConnectionProvider(settings.RedisConnection, settings.RedisPrefix);
        });
        services.AddSingleton<ICacheService>(serviceProvider =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOpenCodexRuntimeSettingsProvider>()
                .GetSettings();
            return new TwoLevelCacheService(
                serviceProvider.GetRequiredService<IMemoryCache>(),
                serviceProvider.GetRequiredService<IRedisConnectionProvider>(),
                TimeSpan.FromSeconds(settings.CacheDefaultTtlSeconds));
        });

        services.AddHttpClient<IUpstreamClient, HttpUpstreamClient>()
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
                MaxConnectionsPerServer = 100,
                EnableMultipleHttp2Connections = true
            });
        
        services.AddHttpClient<IUpstreamModelClient, HttpUpstreamClient>()
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
                MaxConnectionsPerServer = 100,
                EnableMultipleHttp2Connections = true
            });
        
        services.AddHttpClient<TavilyWebSearchClient>()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                MaxConnectionsPerServer = 50
            });

        services.AddHttpClient<KeenableWebSearchClient>()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                MaxConnectionsPerServer = 50
            });

        services.AddScoped<IWebSearchClient>(serviceProvider =>
        {
            var tavilyClient = serviceProvider.GetRequiredService<TavilyWebSearchClient>();
            var keenableClient = serviceProvider.GetRequiredService<KeenableWebSearchClient>();
            return new WebSearchClientRouter(tavilyClient, keenableClient);
        });

        // Model catalog sync: independent HttpClient with 60s timeout,
        // automatic decompression, max 3 redirects, 5MB response cap.
        services.AddHttpClient<IModelCatalogSyncClient, ModelCatalogSyncClient>()
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                MaxConnectionsPerServer = 10,
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 3,
                AutomaticDecompression = System.Net.DecompressionMethods.All
            });
        services.AddSingleton<IOpenCodexRuntimeSettingsProvider, OpenCodexRuntimeSettingsProvider>();
        services.AddSingleton<IDesktopSystemSettingsStore, DesktopSystemSettingsStore>();
        services.AddSingleton<ICodexOfficialModelCatalogService, CodexOfficialModelCatalogService>();
        services.AddScoped<IRequestBodyReader, RequestBodyReader>();
        services.AddScoped<IImageEditRequestService, ImageEditRequestService>();
        services.AddScoped<IWorkContext, WebWorkContext>();
        services.AddScoped<IProxyIdentityContext, WebProxyIdentityContext>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IChannelDiagnosticsService, ChannelDiagnosticsService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IChannelService, ChannelService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IApiKeyService, ApiKeyService>();
        services.AddScoped<IModelCatalogService, ModelCatalogService>();
        services.AddScoped<IModelCatalogSyncService, ModelCatalogSyncService>();
        services.AddScoped<IObservabilityService, ObservabilityService>();
        services.AddScoped<IWebSearchService, WebSearchService>();
        services.AddScoped<IVisionTransferSettingsService, VisionTransferSettingsService>();
        services.AddScoped<IProxySettingsService, ProxySettingsService>();
        services.AddScoped<IStreamLineLogCleanupService, StreamLineLogCleanupService>();
        services.AddScoped<IProxyAccessService, ProxyAccessService>();
        services.AddScoped<IProxyEndpointService, ProxyEndpointService>();
        services.AddScoped<IProxyImageFallbackService, ProxyImageFallbackService>();
        services.AddScoped<IProxyImagePayloadRewriter, ProxyImagePayloadRewriter>();
        services.AddSingleton(serviceProvider => new OpenCodex.CoreBase.Domain.Proxy.ProxyAuditSpool(
            serviceProvider.GetRequiredService<IConfiguration>().GetSection("ProxyAuditSpool")
                .Get<OpenCodex.CoreBase.Domain.Proxy.ProxyAuditSpoolOptions>() ?? new()));
        services.AddSingleton(serviceProvider => serviceProvider.GetRequiredService<IConfiguration>()
            .GetSection("ProxyStreaming:Sessions").Get<OpenCodex.Core.Services.Proxy.ResponsesContextCacheOptions>() ?? new());
        services.AddScoped<IProxyLogService, ProxyLogService>();
        services.AddSingleton<IChannelCapacityService, ChannelCapacityService>();
        services.AddSingleton<IChannelCircuitBreakerService, ChannelCircuitBreakerService>();
        services.AddSingleton<IChannelAffinityService, ChannelAffinityService>();
        services.AddSingleton<MultiAgentRepeatGuard>();
        services.AddScoped<IProxyOcrService, ProxyOcrService>();
        services.AddScoped<IProxyRequestService, ProxyRequestService>();
        services.AddScoped<IProxyRouteService, ProxyRouteService>();
        services.AddScoped<IProxyNonStreamService, ProxyNonStreamService>();
        services.AddSingleton<ResponsesWebSocketPool>();
        services.AddSingleton<ResponsesUpstreamTransport>();
        services.AddScoped<IProxyStreamService, ProxyStreamService>();
        services.AddScoped<IWebSearchToolExecutor, WebSearchToolExecutor>();
        services.AddScoped<IWebSearchContinuationRepository, EfWebSearchContinuationRepository>();
        services.AddScoped<WebSearchContinuationStore>();
        services.AddSingleton<IHostSystemMetricsReader, HostSystemMetricsReader>();
        services.AddScoped<IRealtimeStreamService, RealtimeStreamService>();
        services.AddScoped<IProxyService, ProxyService>();
        services.AddScoped<MultiAgentResponseService>();
        services.AddSingleton<SnapshotStore>();
        services.AddSingleton<OpenCodex.Core.Services.MultiAgent.ClientConnectionCache>();
        services.AddScoped<ResponsesWebSocketClientService>();
        services.AddScoped<IObservabilityQueryService, ObservabilityQueryService>();
        services.AddScoped<ISessionControllerService, SessionControllerService>();
        services.AddScoped<ISetupControllerService, SetupControllerService>();
        services.AddScoped<ISystemSettingsControllerService, SystemSettingsControllerService>();
        services.AddScoped<IChannelControllerService, ChannelControllerService>();
        services.AddScoped<IChannelDiagnosticsControllerService, ChannelDiagnosticsControllerService>();
        services.AddScoped<IWebSearchAdminService, WebSearchAdminService>();
        services.AddScoped<IModelCatalogControllerService, ModelCatalogControllerService>();
        services.AddSingleton<IEventBus>(serviceProvider =>
        {
            var redis = serviceProvider.GetService<IRedisConnectionProvider>();
            return new EventBus(redis);
        });

        return services;
    }

    private static IServiceCollection AddOpenCodexAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(ResolveDataProtectionKeysPath(configuration)))
            .SetApplicationName(BuildDataProtectionApplicationName(configuration));
        services.AddAuthentication(IAuthService.AuthenticationScheme)
            .AddCookie(IAuthService.AuthenticationScheme, options =>
            {
                options.Cookie.Name = IAuthService.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.IsEssential = true;
                options.ExpireTimeSpan = TimeSpan.FromDays(ReadAdminCookieDays(configuration));
                options.SlidingExpiration = true;
                options.Events = new CookieAuthenticationEvents
                {
                    OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    },
                    OnRedirectToAccessDenied = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    }
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ProxyBearerAuthenticationHandler>(
                ProxyBearerAuthenticationDefaults.Scheme,
                configureOptions: null);
        services.AddAuthorization();

        return services;
    }

    private static int ReadAdminCookieDays(IConfiguration configuration)
    {
        var rawValue = ConfigValue(configuration, "OpenCodex:AdminCookieDays", "OPENCODEX_ADMIN_COOKIE_DAYS");
        return int.TryParse(rawValue, out var days) && days > 0
            ? days
            : 30;
    }

    private static string ResolveDataProtectionKeysPath(IConfiguration configuration)
    {
        var configured = ConfigValue(
            configuration,
            "OpenCodex:DataProtectionKeysPath",
            "OPENCODEX_DATA_PROTECTION_KEYS_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var absoluteConfigured = Path.GetFullPath(configured.Trim());
            Directory.CreateDirectory(absoluteConfigured);
            return absoluteConfigured;
        }

        // 显式配置优先;否则回退到运行目录下的 logs/.keys。
        // 注:此前版本依赖 DbPath 目录推断,切换到多 provider 后该路径不再可用,改为固定默认。
        var keysPath = Path.GetFullPath("logs/.keys");
        Directory.CreateDirectory(keysPath);
        return keysPath;
    }

    private static string BuildDataProtectionApplicationName(IConfiguration configuration)
    {
        var secret = (ConfigValue(configuration, "OpenCodex:SecretKey", "OPENCODEX_SECRET_KEY") ?? "change-me-session-secret").Trim();
        if (secret.Length == 0)
        {
            secret = "change-me-session-secret";
        }

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ToLowerInvariant();
        return $"OpenCodex.Admin.{digest[..16]}";
    }

    private static string? ConfigValue(
        IConfiguration configuration,
        string primaryKey,
        string fallbackKey)
    {
        return configuration[primaryKey] ?? configuration[fallbackKey];
    }
}
