using OpenCodex.ProtocolConversion.Models;
using OpenCodex.ProtocolConversion.Errors;
using System.Text.Json;

namespace OpenCodex.ProtocolConversion;

public sealed class ProtocolConversionFacade
{
    public CanonicalRequest ToCanonicalRequest(
        Dictionary<string, object?> payload,
        ProtocolKind sourceProtocol,
        IReadOnlyDictionary<string, object?>? compat = null)
    {
        return ProtocolConverter.ReadFacadeCanonicalRequest(payload, sourceProtocol.ToWireValue(), compat);
    }

    public CanonicalResponse ToCanonicalResponse(
        Dictionary<string, object?> payload,
        ProtocolKind sourceProtocol,
        string? originalModel = null)
    {
        if (sourceProtocol == ProtocolKind.Chat)
            return ProtocolConverter.ReadCanonicalChatResponse(
                payload, originalModel, null, ProtocolJson.ToElement(payload));
        if (sourceProtocol == ProtocolKind.Messages)
            return ProtocolConverter.ReadCanonicalMessagesResponse(
                payload, originalModel, null, ProtocolJson.ToElement(payload));
        if (sourceProtocol == ProtocolKind.Responses)
            return ProtocolConverter.ReadCanonicalResponsesResponse(
                payload, originalModel, ProtocolJson.ToElement(payload));
        throw new ArgumentOutOfRangeException("protocol");
    }

    public Dictionary<string, object?> ConvertRequest(
        CanonicalRequest request,
        ProtocolKind targetProtocol,
        string upstreamModel,
        IReadOnlyDictionary<string, object?>? compat = null)
    {
        return ConvertRequestWithMetadata(request, targetProtocol, upstreamModel, compat).Request;
    }

    public RequestConversionResult ConvertRequestWithMetadata(
        CanonicalRequest request,
        ProtocolKind targetProtocol,
        string upstreamModel,
        IReadOnlyDictionary<string, object?>? compat = null)
    {
        return ProtocolConverter.ConvertFacadeCanonicalRequest(
            request, targetProtocol, upstreamModel, compat);
    }

    /// <summary>
    /// 将强类型响应写为目标协议；同协议原始快照保留无损投影，来源冲突按既有规则拒绝。
    /// </summary>
    /// <param name="response">唯一 Canonical 响应事实，Raw 仅保留原始上游快照。</param>
    /// <param name="targetProtocol">客户入口的目标协议。</param>
    /// <param name="sourceProtocol">显式上游来源，不能与响应自带来源冲突。</param>
    public Dictionary<string, object?> ConvertResponse(
        CanonicalResponse response,
        ProtocolKind targetProtocol,
        ProtocolKind? sourceProtocol = null)
    {
        if (sourceProtocol is not null && response.SourceProtocol is not null && sourceProtocol != response.SourceProtocol)
            throw new BadRequestException("The explicit response source protocol conflicts with CanonicalResponse.SourceProtocol.");
        var source = response.SourceProtocol ?? sourceProtocol;
        if (response.Raw is not null)
        {
            if (source is null || response.Raw.Value.ValueKind != JsonValueKind.Object)
                throw new BadRequestException("A raw response requires an explicit source protocol and a JSON object snapshot.");
            if (source == targetProtocol) return CanonicalModelMapper.ToSameProtocolResponseGraph(response, source.Value);
        }
        if (targetProtocol == ProtocolKind.Chat)
            return ProtocolConverter.RenderCanonicalChatResponse(response);
        if (targetProtocol == ProtocolKind.Messages)
            return ProtocolConverter.RenderCanonicalMessagesResponse(response);
        if (targetProtocol == ProtocolKind.Responses)
        {
            CanonicalModelMapper.ValidateResponseStatusForRendering(response);
            return ProtocolConverter.RenderCanonicalResponsesResponse(response);
        }
        // 原错误路径先验证字段，再报告枚举错误；不为此构造响应图。
        _ = CanonicalModelMapper.ReadResponseProjectionFields(response);
        throw new ArgumentOutOfRangeException("protocol");
    }
}
