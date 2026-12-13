using System.Text.Json;
using OpenCodex.Core.Domain;
using OpenCodex.Core.Services.Caching;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Caching;
using OpenCodex.CoreBase.Data;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Models;
using OpenCodex.CoreBase.Results;
using OpenCodex.CoreBase.Services;

namespace OpenCodex.Core.Services;

/// <summary>
/// 同一实例共享仓库、缓存及数据上下文，业务职责分布于同名 partial，主文件仅保留装配和通用值工具。
/// </summary>
public sealed partial class ModelCatalogService : IModelCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IRepository<ModelProvider> _providers;
    private readonly IRepository<ModelInfo> _models;
    private readonly IRepository<ChannelModelInfo> _channelModels;
    private readonly IRepository<ModelPricingPlan> _plans;
    private readonly IRepository<ModelPricingRule> _rules;
    private readonly IRepository<ChannelModelMapping> _mappings;
    private readonly IRepository<Channel> _channels;
    private readonly IWorkContext _workContext;
    private readonly ICacheService _cache;
    private readonly IRedisConnectionProvider? _redis;
    private readonly IOpenCodexDbContext _dbContext;

    /// <summary>
    /// 使用显式或仓库共享的数据上下文，不为各职责创建独立事务状态。
    /// </summary>
    public ModelCatalogService(
        IRepository<ModelProvider> providers,
        IRepository<ModelInfo> models,
        IRepository<ChannelModelInfo> channelModels,
        IRepository<ModelPricingPlan> plans,
        IRepository<ModelPricingRule> rules,
        IRepository<ChannelModelMapping> mappings,
        IRepository<Channel> channels,
        IWorkContext workContext,
        ICacheService cache,
        IRedisConnectionProvider? redis = null,
        IOpenCodexDbContext? dbContext = null)
    {
        _providers = providers;
        _models = models;
        _channelModels = channelModels;
        _plans = plans;
        _rules = rules;
        _mappings = mappings;
        _channels = channels;
        _workContext = workContext;
        _cache = cache;
        _redis = redis;
        _dbContext = dbContext
            ?? (SharedContext(
                    providers,
                    models,
                    channelModels,
                    plans,
                    rules,
                    mappings,
                    channels)
                ?? throw new InvalidOperationException(
                    "Model catalog repositories must use the same DbContext"));
    }

    /// <summary>
    /// 复制目录结构与嵌套容器，JSON 值沿用原类型化读取规则。
    /// </summary>
    private static Dictionary<string, object?> CloneDictionary(
        IReadOnlyDictionary<string, object?> source)
    {
        return source.ToDictionary(
            pair => pair.Key,
            pair => CloneProxyCatalogValue(pair.Value),
            StringComparer.Ordinal);
    }

    private static object? CloneProxyCatalogValue(object? value)
    {
        if (value is JsonElement element)
        {
            return JsonRequestValue.Value(element);
        }

        if (value is IReadOnlyDictionary<string, object?> dictionary)
        {
            return CloneDictionary(dictionary);
        }

        if (value is IEnumerable<object?> values)
        {
            return values.Select(CloneProxyCatalogValue).ToList();
        }

        return value;
    }

    /// <summary>
    /// 在隔离的基础目录上应用覆盖字段，不修改两份输入容器。
    /// </summary>
    private static Dictionary<string, object?> MergeDictionaries(
        IReadOnlyDictionary<string, object?> baseValues,
        IReadOnlyDictionary<string, object?> overrides)
    {
        var result = CloneDictionary(baseValues);
        foreach (var pair in overrides)
        {
            result[pair.Key] = CloneProxyCatalogValue(pair.Value);
        }

        return result;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;
    }

    private static string ReadString(
        IReadOnlyDictionary<string, object?> source,
        string key)
    {
        return source.TryGetValue(key, out var value) ? value?.ToString()?.Trim() ?? string.Empty : string.Empty;
    }

    private static bool? ReadBoolean(
        IReadOnlyDictionary<string, object?> source,
        string key)
    {
        if (!source.TryGetValue(key, out var value))
        {
            return null;
        }

        return value switch
        {
            bool boolean => boolean,
            string text when bool.TryParse(text, out var parsed) => parsed,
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
            _ => 0
        };
        return number > 0 ? number : null;
    }

    private static string DisplayName(string? value, string modelKey)
    {
        var normalized = Normalize(value);
        return normalized.Length == 0 ? modelKey : normalized;
    }

    /// <summary>
    /// 同步 Catalog 中的模型身份字段，避免「显示名称」与 CatalogJson 各自维护而漂移。
    /// </summary>
    /// <summary>
    /// 同步目录的模型身份和展示名，保留其余已配置字段。
    /// </summary>
    private static Dictionary<string, object?> SyncCatalogIdentity(
        IReadOnlyDictionary<string, object?> catalog,
        string modelKey,
        string? displayName)
    {
        var merged = CloneDictionary(catalog);
        if (merged.ContainsKey("display_name"))
        {
            merged["display_name"] = DisplayName(displayName, modelKey);
        }

        if (merged.ContainsKey("slug"))
        {
            merged["slug"] = modelKey;
        }

        return merged;
    }

    /// <summary>
    /// 管理台只编辑 capabilities.context_window，而目录解析时 CatalogJson 优先，
    /// 会出现「输入框改了却不生效」。这里仅在输入框确实被改动时把值同步进 CatalogJson；
    /// 未改动时保留 CatalogJson 原值，避免用陈旧的 capabilities 覆盖同步得到的目录值
    /// （例如 gpt-5.5 的 1050000 被降回 272000）。
    /// </summary>
    /// <summary>
    /// 能力的上下文长度发生有效变化时同步目录，保留既有显式目录长度规则。
    /// </summary>
    private static Dictionary<string, object?> SyncCatalogContextWindow(
        IReadOnlyDictionary<string, object?> catalog,
        IReadOnlyDictionary<string, object?> capabilities,
        IReadOnlyDictionary<string, object?>? previousCapabilities = null)
    {
        var merged = CloneDictionary(catalog);
        if (ReadPositiveLong(capabilities, "context_window") is not { } contextWindow)
        {
            return merged;
        }

        if (previousCapabilities is null)
        {
            // 新建模型：Catalog 未显式给出上下文窗口时用输入框的值补齐。
            if (ReadPositiveLong(merged, "context_window") is not null)
            {
                return merged;
            }
        }
        else if (ReadPositiveLong(previousCapabilities, "context_window") == contextWindow)
        {
            return merged;
        }

        merged["context_window"] = contextWindow;
        return merged;
    }

    private static string NormalizeRequired(string? value, string field)
    {
        var normalized = Normalize(value);
        if (normalized.Length == 0)
        {
            throw new ArgumentException($"{field} is required", field);
        }

        return normalized;
    }

    private static string Normalize(string? value)
    {
        return (value ?? string.Empty).Trim();
    }

    private static string SerializeObject(IReadOnlyDictionary<string, object?>? value)
    {
        return JsonSerializer.Serialize(JsonRequestValue.Object(value));
    }

    private static Dictionary<string, object?> DeserializeObject(string? raw)
    {
        return DeserializeJson(raw) as Dictionary<string, object?>
            ?? new Dictionary<string, object?>(StringComparer.Ordinal);
    }

    private static List<object?> DeserializeList(string? raw)
    {
        return DeserializeJson(raw) as List<object?> ?? [];
    }

    /// <summary>
    /// 读取历史字段 JSON，空或解析失败时保留既有空值返回。
    /// </summary>
    private static object? DeserializeJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(raw);
            return FromJsonElement(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static object? FromJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().ToDictionary(
                property => property.Name,
                property => FromJsonElement(property.Value),
                StringComparer.Ordinal),
            JsonValueKind.Array => element.EnumerateArray().Select(FromJsonElement).ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetInt64(out var longValue) => longValue,
            JsonValueKind.Number when element.TryGetDouble(out var doubleValue) => doubleValue,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => null
        };
    }

    /// <summary>
    /// 从仓库适配器取得唯一共享上下文，供服务装配与事务操作使用。
    /// </summary>
    private static IOpenCodexDbContext? SharedContext(
        IRepository<ModelProvider> providers,
        IRepository<ModelInfo> models,
        IRepository<ChannelModelInfo> channelModels,
        IRepository<ModelPricingPlan> plans,
        IRepository<ModelPricingRule> rules,
        IRepository<ChannelModelMapping> mappings,
        IRepository<Channel> channels)
    {
        var repositories = new object[] { providers, models, channelModels, plans, rules, mappings, channels };
        return repositories
            .Select(repository => (Repository: repository, Property: repository.GetType().GetProperty(
                "SharedContext",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)))
            .Select(item => item.Property?.GetValue(item.Repository))
            .OfType<IOpenCodexDbContext>()
            .Distinct()
            .SingleOrDefault();
    }

    private static double UnixTimeSeconds()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
    }


}
