using System.Diagnostics;
using OpenCodex.Core.Errors;
using OpenCodex.Core.ExternalIntegrations;
using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Streaming;
using OpenCodex.Core.Services.WebSearch;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.DTOs.Proxy;
using OpenCodex.CoreBase.Services.Proxy;
using OpenCodex.CoreBase.Services.WebSearch;

namespace OpenCodex.Core.Services.Proxy;

public sealed partial class ProxyEndpointService : IProxyEndpointService
{
    private const string DefaultResponsesUserAgent =
        "Codex Desktop/0.140.0-alpha.2 (Mac OS 13.7.8; arm64) unknown (Codex Desktop; 26.609.71450)";
    private const string DefaultResponsesOriginator = "Codex Desktop";
    private const string DefaultResponsesBetaFeatures = "terminal_resize_reflow,remote_compaction_v2";

    private static readonly string[] ResponsesPassthroughHeaders =
    [
        "OpenAI-Beta",
        "User-Agent",
        "x-oai-attestation",
        "x-codex-turn-metadata",
        "x-codex-window-id",
        "x-client-request-id",
        "originator",
        "session-id",
        "thread-id",
        "x-codex-beta-features"
    ];

    private readonly IProxyLogService _logs;
    private readonly IProxyRequestService _requests;
    private readonly IProxyIdentityContext _identity;
    private readonly IProxyRouteService _routes;
    private readonly IChannelCapacityService _channelCapacity;
    private readonly IChannelCircuitBreakerService _channelCircuitBreaker;
    private readonly IChannelAffinityService _channelAffinity;
    private readonly IProxyImageFallbackService _imageFallback;
    private readonly IProxyNonStreamService _nonStreams;
    private readonly IProxyStreamService _streams;
    private readonly IWebSearchToolExecutor _webSearch;
    private readonly WebSearchContinuationStore _webSearchHistory;
    private readonly MultiAgentRepeatGuard _multiAgentRepeatGuard;
    private readonly ProxyAuditSpool _auditSpool;

    public ProxyEndpointService(
        IProxyLogService logs,
        IProxyRequestService requests,
        IProxyIdentityContext identity,
        IProxyRouteService routes,
        IChannelCapacityService channelCapacity,
        IChannelCircuitBreakerService channelCircuitBreaker,
        IChannelAffinityService channelAffinity,
        IProxyImageFallbackService imageFallback,
        IProxyNonStreamService nonStreams,
        IProxyStreamService streams,
        IWebSearchToolExecutor webSearch,
        WebSearchContinuationStore webSearchHistory,
        MultiAgentRepeatGuard multiAgentRepeatGuard,
        ProxyAuditSpool auditSpool)
    {
        _logs = logs;
        _requests = requests;
        _identity = identity;
        _routes = routes;
        _channelCapacity = channelCapacity;
        _channelCircuitBreaker = channelCircuitBreaker;
        _channelAffinity = channelAffinity;
        _imageFallback = imageFallback;
        _nonStreams = nonStreams;
        _streams = streams;
        _webSearch = webSearch;
        _webSearchHistory = webSearchHistory;
        _multiAgentRepeatGuard = multiAgentRepeatGuard;
        ArgumentNullException.ThrowIfNull(auditSpool);
        _auditSpool = auditSpool;
    }

    /// <summary>
    /// 仅在同 Responses 通道补原请求头，渠道配置优先；Beta 合并及降级处理保留原规则。
    /// </summary>
    internal static ProxyRouteDto ApplyResponsesPassthroughHeaders(
        ProxyRouteDto route,
        string entryProtocol,
        string channelType,
        ProxyRequestMetadata requestMetadata,
        MultiAgentV2Action multiAgentAction = MultiAgentV2Action.None)
    {
        if (entryProtocol != ProtocolConverter.Responses || channelType != ProtocolConverter.Responses)
        {
            return route;
        }

        var passthroughHeaders = ResponsesPassthroughHeaders
            .Select(headerName => TryGetResponsesHeader(requestMetadata.Headers, headerName, out var value)
                ? (Name: headerName, Value: value)
                : (Name: (string?)null, Value: (string?)null))
            .Where(item => !string.IsNullOrEmpty(item.Name) && !string.IsNullOrEmpty(item.Value))
            .ToList();

        var channel = WebSearchPayload.DeepCopyObject(route.Channel);
        var headers = WebSearchPayload.TryAsObject(JsonDictionaryValue.Get(channel, "headers"), out var existingHeaders)
            ? existingHeaders
            : new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in passthroughHeaders)
        {
            if (string.Equals(name, "OpenAI-Beta", StringComparison.OrdinalIgnoreCase)
                && multiAgentAction == MultiAgentV2Action.Downgrade)
            {
                continue;
            }

            if (!ContainsHeader(headers, name!))
            {
                headers[name!] = value;
                continue;
            }

            if (string.Equals(name, "OpenAI-Beta", StringComparison.OrdinalIgnoreCase))
            {
                headers[name!] = MergeOpenAiBetaHeader(
                    TryGetHeaderValue(headers, name!) ?? string.Empty,
                    value!);
            }
        }

        channel["headers"] = headers;
        return new ProxyRouteDto(
            channel,
            route.OriginalModel,
            route.UpstreamModel,
            route.SupportsImage,
            route.MatchedModelMapping);
    }

    private static bool TryGetResponsesHeader(
        IReadOnlyDictionary<string, string> headers,
        string headerName,
        out string value)
    {
        if (TryGetHeader(headers, headerName, out var requestValue))
        {
            if (string.Equals(headerName, "User-Agent", StringComparison.OrdinalIgnoreCase)
                && !requestValue.Contains("Codex Desktop", StringComparison.OrdinalIgnoreCase))
            {
                value = DefaultResponsesUserAgent;
                return true;
            }

            value = requestValue;
            return true;
        }

        value = DefaultResponsesHeaderValue(headerName);
        return value.Length > 0;
    }

    private static string DefaultResponsesHeaderValue(string headerName)
    {
        if (string.Equals(headerName, "User-Agent", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultResponsesUserAgent;
        }

        if (string.Equals(headerName, "originator", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultResponsesOriginator;
        }

        if (string.Equals(headerName, "x-oai-attestation", StringComparison.OrdinalIgnoreCase))
        {
            return "test-attestation";
        }

        if (string.Equals(headerName, "x-codex-turn-metadata", StringComparison.OrdinalIgnoreCase))
        {
            return """{"session_id":"test-session","thread_id":"test-thread","thread_source":"user","turn_id":"test-turn","request_kind":"turn","window_id":"test-window"}""";
        }

        if (string.Equals(headerName, "x-codex-window-id", StringComparison.OrdinalIgnoreCase))
        {
            return "test-window";
        }

        if (string.Equals(headerName, "x-client-request-id", StringComparison.OrdinalIgnoreCase))
        {
            return "test-request";
        }

        if (string.Equals(headerName, "session-id", StringComparison.OrdinalIgnoreCase))
        {
            return "test-session";
        }

        if (string.Equals(headerName, "thread-id", StringComparison.OrdinalIgnoreCase))
        {
            return "test-thread";
        }

        if (string.Equals(headerName, "x-codex-beta-features", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultResponsesBetaFeatures;
        }

        return string.Empty;
    }

    private static bool TryGetHeader(
        IReadOnlyDictionary<string, string> headers,
        string headerName,
        out string value)
    {
        foreach (var (key, headerValue) in headers)
        {
            if (string.Equals(key, headerName, StringComparison.OrdinalIgnoreCase))
            {
                value = headerValue;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static bool ContainsHeader(IReadOnlyDictionary<string, object?> headers, string headerName)
    {
        foreach (var key in headers.Keys)
        {
            if (string.Equals(key, headerName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? TryGetHeaderValue(IReadOnlyDictionary<string, object?> headers, string headerName)
    {
        foreach (var (key, value) in headers)
        {
            if (string.Equals(key, headerName, StringComparison.OrdinalIgnoreCase))
            {
                return value?.ToString();
            }
        }

        return null;
    }

    private static string MergeOpenAiBetaHeader(string existingValue, string incomingValue)
    {
        var values = existingValue
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(incomingValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return string.Join(", ", values);
    }

    private static int PriorityValue(IReadOnlyDictionary<string, object?> channel)
    {
        if (!channel.TryGetValue("priority", out var value)
            || value is null)
        {
            return 0;
        }

        return value switch
        {
            int priority => priority,
            long priority => (int)priority,
            short priority => priority,
            byte priority => priority,
            _ => 0
        };
    }

    private static int IntValue(IReadOnlyDictionary<string, object?> dictionary, string key, int fallback)
    {
        if (!dictionary.TryGetValue(key, out var value)
            || value is null)
        {
            return fallback;
        }

        return value switch
        {
            int intValue => intValue,
            long longValue => (int)longValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            _ => fallback
        };
    }

    private static int ElapsedMilliseconds(long started)
    {
        return (int)Math.Round(
            Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            MidpointRounding.AwayFromZero);
    }

    private static Dictionary<string, object?>? UpstreamErrorBody(ProxyException exception)
    {
        if (exception is UpstreamException { Body: not null } upstream)
        {
            if (upstream.Body is Dictionary<string, object?> evidence
                && (ReceivedFrameEvidence.IsEvidence(evidence) || UpstreamJsonEvidence.IsEvidence(evidence)))
                return evidence;
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["error"] = upstream.Body
            };
        }

        return null;
    }


}
