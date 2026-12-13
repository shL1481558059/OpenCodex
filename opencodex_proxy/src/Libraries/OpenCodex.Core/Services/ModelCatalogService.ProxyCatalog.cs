using OpenCodex.Core.Domain;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.DTOs.Proxy;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    /// <summary>
    /// 保存本次目录组装的路由、渠道匹配和基础名称，供最后的名称消歧使用。
    /// </summary>
    private sealed class ProxyModelCatalogEntry
    {
        public ProxyModelCatalogEntry(
            ProxyModelCapabilityDto route,
            ChannelModelInfo? channelModel,
            string baseDisplayName,
            Dictionary<string, object?> payload)
        {
            Route = route;
            ChannelModel = channelModel;
            BaseDisplayName = baseDisplayName;
            Payload = payload;
        }

        public ProxyModelCapabilityDto Route { get; }

        public ChannelModelInfo? ChannelModel { get; }

        public string BaseDisplayName { get; }

        public Dictionary<string, object?> Payload { get; }
    }

    /// <summary>
    /// 仅组装传入的可见路由；保留首个同名路由及其顺序，再统一处理展示名称冲突。
    /// </summary>
    public IReadOnlyList<Dictionary<string, object?>> BuildProxyModelCatalog(
        IReadOnlyList<ProxyModelCapabilityDto> routedModels)
    {
        if (routedModels.Count == 0)
        {
            return [];
        }

        var routes = routedModels
            .Where(route => !string.IsNullOrWhiteSpace(route.Model))
            .GroupBy(route => route.Model, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        if (routes.Count == 0)
        {
            return [];
        }

        var channelIds = routes
            .Where(route => route.ChannelId.HasValue)
            .Select(route => route.ChannelId!.Value)
            .Distinct()
            .ToList();
        var lookupModels = routes
            .SelectMany(route => new[]
            {
                Normalize(route.Model),
                Normalize(string.IsNullOrWhiteSpace(route.UpstreamModel)
                    ? route.Model
                    : route.UpstreamModel)
            })
            .Where(model => model.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var channelModels = _channelModels.TableNoTracking
            .Where(model => channelIds.Contains(model.ChannelId) && model.Enabled)
            .AsEnumerable()
            .ToList();
        var globalModels = ResolveGlobalModels(lookupModels);
        var entries = routes
            .Select(route => BuildProxyModelEntry(route, channelModels, globalModels))
            .ToList();

        var displayNameCounts = entries
            .Where(entry => !ChannelScopedModelId.TryParse(entry.Route.Model, out _, out _))
            .GroupBy(entry => entry.BaseDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var displayName = entry.BaseDisplayName;
            if (ChannelScopedModelId.TryParse(entry.Route.Model, out _, out _)
                && !string.IsNullOrWhiteSpace(entry.Route.ChannelName))
            {
                displayName = $"{entry.Route.ChannelName}/{displayName}";
            }
            else if (displayNameCounts[entry.BaseDisplayName] > 1
                && entry.ChannelModel is not null
                && !string.IsNullOrWhiteSpace(entry.Route.ChannelName))
            {
                displayName = $"{entry.Route.ChannelName}/{displayName}";
            }

            entry.Payload["display_name"] = displayName;
            entry.Payload["slug"] = entry.Route.Model;
        }

        return entries.Select(entry => entry.Payload).ToList();
    }

    /// <summary>
    /// 合并全局和渠道目录，渠道字段优先；组装客户端能力，不读取定价计划。
    /// </summary>
    private ProxyModelCatalogEntry BuildProxyModelEntry(
        ProxyModelCapabilityDto route,
        IReadOnlyList<ChannelModelInfo> channelModels,
        IReadOnlyDictionary<string, ModelInfo?> globalModels)
    {
        var publicModel = Normalize(route.Model);
        var requestModel = ChannelScopedModelId.TryParse(publicModel, out _, out var scopedModel)
            ? Normalize(scopedModel)
            : publicModel;
        var upstreamModel = Normalize(string.IsNullOrWhiteSpace(route.UpstreamModel)
            ? requestModel
            : route.UpstreamModel);
        var channelModel = ResolveChannelModelMatch(
            channelModels.Where(model => model.ChannelId == route.ChannelId).ToList(),
            requestModel,
            upstreamModel)?.Model;
        var globalModel = ResolveGlobalModelFromLookup(globalModels, requestModel, upstreamModel);

        var globalCatalog = globalModel is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : DeserializeObject(globalModel.CatalogJson);
        var channelCatalog = channelModel is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : DeserializeObject(channelModel.CatalogJson);
        var catalog = MergeDictionaries(globalCatalog, channelCatalog);
        var globalCapabilities = globalModel is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : DeserializeObject(globalModel.CapabilitiesJson);
        var channelCapabilities = channelModel is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : DeserializeObject(channelModel.CapabilitiesJson);
        var capabilities = MergeDictionaries(globalCapabilities, channelCapabilities);

        var displayName = FirstNonEmpty(
            ReadString(channelCatalog, "display_name"),
            channelModel?.DisplayName,
            ReadString(globalCatalog, "display_name"),
            globalModel?.DisplayName,
            requestModel);
        var description = FirstNonEmpty(
            ReadString(channelCatalog, "description"),
            channelModel?.Description,
            ReadString(globalCatalog, "description"),
            globalModel?.Description,
            $"OpenCodex routed model: {requestModel}.");
        var supportsImage = ReadBoolean(channelCapabilities, "supports_image")
            ?? ReadBoolean(globalCapabilities, "supports_image")
            ?? route.SupportsImage;
        var contextWindow = ReadPositiveLong(channelCatalog, "context_window")
            ?? ReadPositiveLong(channelCapabilities, "context_window")
            ?? ReadPositiveLong(globalCatalog, "context_window")
            ?? ReadPositiveLong(globalCapabilities, "context_window")
            ?? 256000;

        // 客户端目录只暴露 Codex/OpenAI 客户端需要的能力字段。
        // 定价与内部标识只在管理台接口和计费链路使用，不随 /models 下发给访问 Key 持有者。
        ApplyProxyCatalogDefaults(catalog, route, displayName, description, supportsImage, contextWindow);
        var payload = CloneDictionary(catalog);
        payload["slug"] = route.Model;
        payload["display_name"] = displayName;
        payload["description"] = description;

        return new ProxyModelCatalogEntry(route, channelModel, displayName, payload);
    }

    /// <summary>
    /// 补齐客户端目录契约的默认字段，保留已有显式配置。
    /// </summary>
    private static void ApplyProxyCatalogDefaults(
        Dictionary<string, object?> catalog,
        ProxyModelCapabilityDto route,
        string displayName,
        string description,
        bool supportsImage,
        long contextWindow)
    {
        catalog["slug"] = route.Model;
        catalog["display_name"] = displayName;
        catalog["description"] = description;
        catalog["visibility"] = catalog.TryGetValue("visibility", out var visibility)
            ? visibility
            : "list";
        catalog["supported_in_api"] = catalog.TryGetValue("supported_in_api", out var supportedInApi)
            ? supportedInApi
            : true;
        catalog["shell_type"] = catalog.TryGetValue("shell_type", out var shellType)
            ? shellType
            : "shell_command";
        catalog["priority"] = catalog.TryGetValue("priority", out var priority)
            ? priority
            : 100;
        catalog["apply_patch_tool_type"] = catalog.TryGetValue("apply_patch_tool_type", out var applyPatchToolType)
            ? applyPatchToolType
            : "freeform";
        catalog["web_search_tool_type"] = catalog.TryGetValue("web_search_tool_type", out var webSearchToolType)
            ? webSearchToolType
            : "text";
        catalog["reasoning_summary_format"] = catalog.TryGetValue("reasoning_summary_format", out var summaryFormat)
            ? summaryFormat
            : "text";
        catalog["support_verbosity"] = catalog.TryGetValue("support_verbosity", out var supportVerbosity)
            ? supportVerbosity
            : true;
        catalog["default_verbosity"] = catalog.TryGetValue("default_verbosity", out var defaultVerbosity)
            ? defaultVerbosity
            : "medium";
        catalog["supports_parallel_tool_calls"] = catalog.TryGetValue("supports_parallel_tool_calls", out var parallel)
            ? parallel
            : true;
        catalog["additional_speed_tiers"] = catalog.TryGetValue("additional_speed_tiers", out var speedTiers)
            ? speedTiers
            : new List<object?> { "fast" };
        catalog["context_window"] = contextWindow;

        CodexModelCatalogContract.Apply(catalog, supportsImage);
    }

}
