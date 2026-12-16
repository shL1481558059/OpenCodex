using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using OpenCodex.Api.Infrastructure;
using OpenCodex.Core.Errors;
using OpenCodex.ProtocolConversion;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Proxy;
using OpenCodex.CoreBase.Services;
using OpenCodex.CoreBase.Services.Proxy;

namespace OpenCodex.Api.Services;

/// <summary>
/// 代理端点统一处理：responses / chat.completions / messages 转发，以及模型列表组装。
/// </summary>
public sealed class ProxyService : IProxyService
{
    private readonly IRequestBodyReader _bodyReader;
    private readonly IProxyEndpointService _proxy;
    private readonly IProxyIdentityContext _identity;
    private readonly IProxyRouteService _routes;
    private readonly IModelCatalogService _catalog;
    private readonly ICodexOfficialModelCatalogService _codexModels;
    private readonly IProxySettingsService _proxySettings;
    private readonly IProxyLogService _logs;

    public ProxyService(
        IRequestBodyReader bodyReader,
        IProxyEndpointService proxy,
        IProxyIdentityContext identity,
        IProxyRouteService routes,
        IModelCatalogService catalog,
        ICodexOfficialModelCatalogService codexModels,
        IProxySettingsService proxySettings,
        IProxyLogService logs)
    {
        _bodyReader = bodyReader;
        _proxy = proxy;
        _identity = identity;
        _routes = routes;
        _catalog = catalog;
        _codexModels = codexModels;
        _proxySettings = proxySettings;
        _logs = logs;
    }

    public async Task<IActionResult> ModelsAsync(HttpRequest request, HttpResponse response)
    {
        var identity = _identity.RequireIdentity();
        var models = await _routes.ListModelCapabilitiesAsync(identity.OwnerUsername);
        var catalogModels = _catalog.BuildProxyModelCatalog(models);
        NormalizeModelInstructions(catalogModels);

        if (IsCodexClient(request))
        {
            var merged = BuildCodexClientModels(catalogModels, models);
            return StatusCodeResult(
                response,
                new Dictionary<string, object?>
                {
                    ["models"] = merged
                });
        }

        var openAiModels = catalogModels
            .Select(model => (object?)new Dictionary<string, object?>
            {
                ["id"] = model.TryGetValue("slug", out var slug) ? slug : null,
                ["display_name"] = model.TryGetValue("display_name", out var displayName)
                    ? displayName
                    : null,
                ["created_at"] = "2024-01-01T00:00:00Z",
                ["type"] = "model"
            })
            .ToList();

        var payload = new Dictionary<string, object?>
        {
            ["object"] = "list",
            ["data"] = openAiModels,
            ["models"] = catalogModels
        };

        return StatusCodeResult(response, payload);
    }

    private List<Dictionary<string, object?>> BuildCodexClientModels(
        IReadOnlyList<Dictionary<string, object?>> catalogModels,
        IReadOnlyList<ProxyModelCapabilityDto> routedModels)
    {
        var templatesBySlug = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in _codexModels.BuildCodexGptModels())
        {
            var slug = ReadRawString(template, "slug").Trim();
            if (slug.Length > 0)
            {
                templatesBySlug.TryAdd(slug, template);
            }
        }

        // 公开模型是唯一入口。渠道别名使用 upstream_model 继承官方 GPT 模板，
        // 但不会把当前用户不可路由的官方模板带进响应。
        var routesByModel = new Dictionary<string, ProxyModelCapabilityDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var route in routedModels)
        {
            var model = (route.Model ?? string.Empty).Trim();
            if (model.Length > 0)
            {
                routesByModel.TryAdd(model, route);
            }
        }

        var mergedSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<Dictionary<string, object?>>(catalogModels.Count);
        foreach (var catalog in catalogModels)
        {
            var slug = ReadRawString(catalog, "slug").Trim();
            if (slug.Length == 0 || !mergedSlugs.Add(slug))
            {
                continue;
            }

            routesByModel.TryGetValue(slug, out var route);
            var templateKey = route?.UpstreamModel?.Trim();
            if (string.IsNullOrEmpty(templateKey)
                || !templatesBySlug.ContainsKey(templateKey))
            {
                templateKey = slug;
            }

            var model = templatesBySlug.TryGetValue(templateKey, out var template)
                ? WebSearchPayload.DeepCopyObject(template)
                : WebSearchPayload.DeepCopyObject(catalog);
            ApplyCatalogOverrides(model, catalog, slug);
            merged.Add(model);
        }

        NormalizeModelInstructions(merged);

        return merged;
    }

    /// <summary>
    /// 模型目录统一只下发 base_instructions，删除内容等价的 instructions_template、
    /// 客户端不读取的 instructions_variables，并清理会原样进入提示词的 {{ personality }}
    /// 占位符。Codex 客户端对目录有 1 MiB 硬上限，重复指令字段会让目录超限回退内置元数据；
    /// 普通 /models 客户端也遵守同一字段契约。
    /// </summary>
    private static void NormalizeModelInstructions(
        IReadOnlyList<Dictionary<string, object?>> models)
    {
        foreach (var model in models)
        {
            NormalizeModelInstructions(model);
        }
    }

    private static void NormalizeModelInstructions(Dictionary<string, object?> model)
    {
        const string templateKey = "instructions_template";
        const string variablesKey = "instructions_variables";
        const string personalityPlaceholder = "{{ personality }}";

        var instructions = ReadRawString(model, "base_instructions");
        if (instructions.Length == 0
            && AsObjectDictionary(model, "model_messages") is { } messages)
        {
            instructions = ReadRawString(messages, templateKey);
        }

        instructions = instructions.Replace(
            personalityPlaceholder,
            string.Empty,
            StringComparison.Ordinal);
        if (instructions.Length > 0)
        {
            model["base_instructions"] = instructions;
        }

        if (AsObjectDictionary(model, "model_messages") is not { } modelMessages)
        {
            return;
        }

        // model_messages 可能是 CodexModelInstructions 的共享单例，必须复制后再删键。
        var normalizedMessages = new Dictionary<string, object?>(modelMessages, StringComparer.Ordinal);
        normalizedMessages.Remove(templateKey);
        normalizedMessages.Remove(variablesKey);
        if (normalizedMessages.Count == 0)
        {
            model.Remove("model_messages");
        }
        else
        {
            model["model_messages"] = normalizedMessages;
        }
    }

    private static string ReadRawString(
        IReadOnlyDictionary<string, object?> source,
        string key)
    {
        if (!source.TryGetValue(key, out var value))
        {
            return string.Empty;
        }

        return value switch
        {
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? string.Empty,
            null => string.Empty,
            _ => value.ToString() ?? string.Empty
        };
    }

    private static void ApplyCatalogOverrides(
        Dictionary<string, object?> target,
        IReadOnlyDictionary<string, object?> catalog,
        string slug)
    {
        target["slug"] = slug;
        var displayName = ReadRawString(catalog, "display_name").Trim();
        if (displayName.Length > 0)
        {
            target["display_name"] = displayName;
        }

        var description = ReadRawString(catalog, "description").Trim();
        if (description.Length > 0
            && !description.Equals(
                $"OpenCodex routed model: {slug}.",
                StringComparison.Ordinal))
        {
            target["description"] = description;
        }

        if (ReadPositiveLong(catalog, "context_window") is { } contextWindow)
        {
            target["context_window"] = contextWindow;
        }

        if (ReadPositiveLong(catalog, "max_context_window") is { } maxContextWindow)
        {
            target["max_context_window"] = maxContextWindow;
        }

        if (ReadPositiveLong(catalog, "effective_context_window_percent") is { } effectivePercent
            && effectivePercent is >= 1 and <= 100)
        {
            target["effective_context_window_percent"] = effectivePercent;
        }

        if (AsObjectDictionary(catalog, "truncation_policy") is not { } policy)
        {
            return;
        }

        var mergedPolicy = AsObjectDictionary(target, "truncation_policy") is { } existing
            ? new Dictionary<string, object?>(existing, StringComparer.Ordinal)
            : new Dictionary<string, object?>(StringComparer.Ordinal);

        if (policy.TryGetValue("mode", out var modeValue)
            && modeValue is string mode
            && mode.Length > 0)
        {
            mergedPolicy["mode"] = mode;
        }

        if (ReadPositiveLong(policy, "limit") is { } limit)
        {
            mergedPolicy["limit"] = limit;
        }

        target["truncation_policy"] = mergedPolicy;
    }

    private static Dictionary<string, object?>? AsObjectDictionary(
        IReadOnlyDictionary<string, object?> source,
        string key)
    {
        if (!source.TryGetValue(key, out var value))
        {
            return null;
        }

        return value switch
        {
            Dictionary<string, object?> dictionary => dictionary,
            IReadOnlyDictionary<string, object?> readOnly => readOnly.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal),
            JsonElement { ValueKind: JsonValueKind.Object } element => element
                .EnumerateObject()
                .ToDictionary(
                    property => property.Name,
                    property => JsonRequestValue.Value(property.Value),
                    StringComparer.Ordinal),
            _ => null
        };
    }

    private static long? ReadPositiveLong(
        IReadOnlyDictionary<string, object?> source,
        string key)
    {
        if (!source.TryGetValue(key, out var value))
        {
            return null;
        }

        var number = value switch
        {
            int integer => integer,
            long longValue => longValue,
            double fraction => (long)fraction,
            decimal decimalValue => (long)decimalValue,
            string text when long.TryParse(text, out var parsed) => parsed,
            JsonElement { ValueKind: JsonValueKind.Number } element when element.TryGetInt64(out var parsed) => parsed,
            _ => 0L
        };
        return number > 0 ? number : null;
    }

    public async Task<IActionResult> ProxyAsync(
        string entryProtocol,
        HttpRequest request,
        HttpResponse response)
    {
        var started = Stopwatch.GetTimestamp();
        await using var payloadSource = await _bodyReader.ReadJsonPayloadAsync(
            request, request.HttpContext.RequestAborted);
        var payload = payloadSource is null
            ? null
            : await payloadSource.MaterializeObjectAndReleaseAsync(request.HttpContext.RequestAborted);
        if (entryProtocol == ProtocolConverter.Responses && payload is not null)
        {
            var services = request.HttpContext.RequestServices;
            if (services?.GetService<MultiAgentResponseService>() is { } clientAgents)
            {
                // Continue native identities without re-entering the legacy task scheduler.
                // A known native parent also permits a child using a different routed model.
                var boundResponse = await clientAgents.TryClientResponsesAsync(payload, allowCreate: false);
                if (boundResponse is not null) return boundResponse;
            }
        }
        if (entryProtocol == ProtocolConverter.Responses && payload is not null
            && await ModelSimulationPolicy.IsEnabledAsync(
                _catalog, _routes, _identity.RequireIdentity().OwnerUsername,
                JsonDictionaryValue.String(payload, "model")))
        {
            return await request.HttpContext.RequestServices.GetRequiredService<MultiAgentResponseService>().Responses(payload);
        }
        var probeRequestId = Guid.NewGuid().ToString();
        if (payload is not null
            && _proxySettings.GetBool("intercept_probe_requests", false)
            && ProbeRequestInterceptor.TryIntercept(
                entryProtocol,
                payload,
                probeRequestId,
                out var probeResult))
        {
            var identity = _identity.RequireIdentity();
            var requestMetadata = ProxyRequestMetadataFactory.FromHttpRequest(
                request,
                request.HttpContext.Connection.RemoteIpAddress?.ToString());
            var responsePayload = probeResult!.Payload as Dictionary<string, object?>;
            await _logs.WriteLogAsync(
                new ProxyLogContext(
                    probeRequestId,
                    identity.OwnerUsername,
                    identity.ApiKeyId,
                    payload,
                    UpstreamRequest: null,
                    UpstreamResponse: null,
                    ResponsePayload: responsePayload,
                    ErrorResponse: null,
                    RequestModel: payload.TryGetValue("model", out var modelValue)
                        ? modelValue?.ToString()
                        : null,
                    UpstreamModel: null,
                    ChannelId: null,
                    ChannelType: null,
                    IsStream: false,
                    TtftMs: null,
                    StatusCode: probeResult.StatusCode,
                    DurationMs: (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    Error: null,
                    WebSearchDetails: null),
                requestMetadata);
            if (probeResult!.IsEmpty)
            {
                return new EmptyResult();
            }

            return StatusCodeResult(response, probeResult.StatusCode, probeResult.Payload);
        }

        var result = await _proxy.ProxyAsync(
            new ProxyEndpointContext(
                entryProtocol,
                payload,
                ProxyRequestMetadataFactory.FromHttpRequest(
                    request,
                    request.HttpContext.Connection.RemoteIpAddress?.ToString()),
                new ProxyStreamResponseWriter(response),
                request.HttpContext.RequestAborted,
                payloadSource: payloadSource));
        if (result.IsEmpty)
        {
            return new EmptyResult();
        }

        return StatusCodeResult(response, result.StatusCode, result.Payload);
    }

    private static bool IsCodexClient(HttpRequest request)
    {
        if (request.Query.ContainsKey("client_version"))
        {
            return true;
        }

        var userAgent = request.Headers.UserAgent.ToString();
        return userAgent.Contains("codex", StringComparison.OrdinalIgnoreCase);
    }

    private static IActionResult StatusCodeResult(
        HttpResponse response,
        object? value)
    {
        return new ObjectResult(value) { StatusCode = StatusCodes.Status200OK };
    }

    private static IActionResult StatusCodeResult(
        HttpResponse response,
        int statusCode,
        object? value)
    {
        return new ObjectResult(value) { StatusCode = statusCode };
    }
}
