using OpenCodex.Core.Domain;
using OpenCodex.CoreBase.DTOs.Models;
using OpenCodex.CoreBase.Results;

namespace OpenCodex.Core.Services;

public sealed partial class ModelCatalogService
{
    /// <summary>
    /// 按排序值及标识列出供应商，默认不包含停用项。
    /// </summary>
    public ApiOpResult<ModelProviderListResponse> ListProviders(bool includeDisabled = false)
    {
        var providers = _providers.TableNoTracking
            .Where(provider => includeDisabled || provider.Enabled)
            .OrderBy(provider => provider.SortOrder)
            .ThenBy(provider => provider.Code)
            .AsEnumerable()
            .Select(ToProviderResponse)
            .ToList();

        return ApiOpResult<ModelProviderListResponse>.Succeed(new ModelProviderListResponse(providers));
    }

    /// <summary>
    /// 创建具有唯一标识的供应商，未指定正排序值时追加到已有供应商之后。
    /// </summary>
    public ApiOpResult<ModelProviderResponsePayload> CreateProvider(ModelProviderUpsertRequest request)
    {
        try
        {
            var now = UnixTimeSeconds();
            var code = NormalizeProviderCodeRequired(request.Code);
            if (_providers.TableNoTracking.Any(provider => provider.Code == code))
            {
                return ProviderValidationFailure("provider_code already exists");
            }

            var provider = new ModelProvider
            {
                Code = code,
                Name = DisplayName(request.Name, code),
                Enabled = request.Enabled,
                SortOrder = request.SortOrder > 0 ? request.SortOrder : NextProviderSortOrder(),
                Source = ModelCatalogSources.Manual,
                CreatedAt = now,
                UpdatedAt = now
            };
            _providers.Insert(provider);

            return ApiOpResult<ModelProviderResponsePayload>.Succeed(
                new ModelProviderResponsePayload(ToProviderResponse(provider)));
        }
        catch (ArgumentException exception)
        {
            return ProviderValidationFailure(exception.Message);
        }
    }

    /// <summary>
    /// 更新供应商字段并检查标识冲突，非正排序值保留原排序。
    /// </summary>
    public ApiOpResult<ModelProviderResponsePayload> UpdateProvider(Guid id, ModelProviderUpsertRequest request)
    {
        try
        {
            if (id == Guid.Empty)
            {
                return ProviderValidationFailure("provider id is required");
            }

            var provider = _providers.Table.FirstOrDefault(p => p.Id == id);
            if (provider is null)
            {
                return ApiOpResult<ModelProviderResponsePayload>.Fail(404, "provider not found");
            }

            var code = NormalizeProviderCodeRequired(request.Code);
            if (_providers.TableNoTracking.Any(p => p.Code == code && p.Id != id))
            {
                return ProviderValidationFailure("provider_code already exists");
            }

            provider.Code = code;
            provider.Name = DisplayName(request.Name, code);
            provider.Enabled = request.Enabled;
            provider.SortOrder = request.SortOrder > 0 ? request.SortOrder : provider.SortOrder;
            provider.UpdatedAt = UnixTimeSeconds();
            _providers.Update(provider);

            return ApiOpResult<ModelProviderResponsePayload>.Succeed(
                new ModelProviderResponsePayload(ToProviderResponse(provider)));
        }
        catch (ArgumentException exception)
        {
            return ProviderValidationFailure(exception.Message);
        }
    }

    /// <summary>
    /// 删除未被模型引用的供应商，关联限制及失败结果保持既有契约。
    /// </summary>
    public ApiOpResult<ModelProviderResponsePayload> DeleteProvider(Guid id)
    {
        if (id == Guid.Empty)
        {
            return ProviderValidationFailure("provider id is required");
        }

        var provider = _providers.Table.FirstOrDefault(p => p.Id == id);
        if (provider is null)
        {
            return ApiOpResult<ModelProviderResponsePayload>.Fail(404, "provider not found");
        }

        // 检查是否有关联的模型
        var hasModels = _models.TableNoTracking.Any(m => m.ProviderId == id);
        if (hasModels)
        {
            return ProviderValidationFailure("cannot delete provider with existing models; disable or reassign models first");
        }

        _providers.Delete(provider);
        return ApiOpResult<ModelProviderResponsePayload>.Succeed(
            new ModelProviderResponsePayload(ToProviderResponse(provider)));
    }

    /// <summary>响应/查询所需的 provider 轻量投影，避免把完整 <see cref="ModelProvider"/> 实体拉进内存。</summary>
    private sealed record ProviderLookup(Guid Id, string Code, string Name);

    /// <summary>
    /// 按调用方的 ID 或规范化标识查找供应商，未找到时传播原参数错误。
    /// </summary>
    private ModelProvider ResolveProvider(Guid? providerId, string? providerCode)
    {
        if (providerId.HasValue)
        {
            var provider = _providers.TableNoTracking.FirstOrDefault(item => item.Id == providerId.Value);
            if (provider is not null)
            {
                return provider;
            }
        }

        var normalizedCode = NormalizeRequired(providerCode, "provider_code").ToLowerInvariant();
        return _providers.TableNoTracking.FirstOrDefault(provider => provider.Code == normalizedCode)
            ?? throw new ArgumentException("provider_code is invalid", nameof(providerCode));
    }

    private Dictionary<Guid, ProviderLookup> ProviderMap()
    {
        return _providers.TableNoTracking
            .Select(provider => new ProviderLookup(provider.Id, provider.Code, provider.Name))
            .ToDictionary(provider => provider.Id);
    }

    private int NextProviderSortOrder()
    {
        var currentMax = _providers.TableNoTracking
            .Select(provider => (int?)provider.SortOrder)
            .Max() ?? 0;
        return currentMax + 10;
    }

    private static ModelProviderResponse ToProviderResponse(ModelProvider provider)
    {
        return new ModelProviderResponse(
            provider.Id,
            provider.Code,
            provider.Name,
            provider.Enabled,
            provider.SortOrder,
            provider.Source,
            provider.CreatedAt,
            provider.UpdatedAt);
    }

    private static string NormalizeProviderCode(string? value)
    {
        var normalized = Normalize(value).ToLowerInvariant();
        return normalized;
    }

    private static string NormalizeProviderCodeRequired(string? value)
    {
        var normalized = NormalizeProviderCode(value);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("provider_code is required", nameof(value));
        }

        if (!normalized.All(IsProviderCodeCharacter))
        {
            throw new ArgumentException("provider_code may only contain lowercase letters, numbers, dots, underscores, and hyphens", nameof(value));
        }

        return normalized;
    }

    private static bool IsProviderCodeCharacter(char value)
    {
        return (value >= 'a' && value <= 'z')
            || (value >= '0' && value <= '9')
            || value == '.'
            || value == '_'
            || value == '-';
    }

    private static string ProviderText(
        IReadOnlyDictionary<Guid, ProviderLookup> providerById,
        Guid providerId)
    {
        return providerById.TryGetValue(providerId, out var provider)
            ? $"{provider.Code} {provider.Name}"
            : string.Empty;
    }

    private static ApiOpResult<ModelProviderResponsePayload> ProviderValidationFailure(string message)
    {
        return ApiOpResult<ModelProviderResponsePayload>.Fail(400, message);
    }

}
