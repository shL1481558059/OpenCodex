using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 直接规范化 Canonical 内容，不构造 Responses 内容块作为中介；保留单文本折叠与未知块。
    /// </summary>
    internal static object? NormalizeCanonicalHistoryContent(IList<CanonicalContentPart> parts)
    {
        var normalized = new List<object?>();
        foreach (var part in parts)
        {
            var raw = CanonicalModelMapper.WriteContentPart(part);
            var type = GetString(raw, "type");
            if (type is "text" or "input_text" or "output_text")
            {
                normalized.Add(Obj(("type", "text"), ("text", GetValue(raw, "text") ?? string.Empty)));
            }
            else if (type is "image_url" or "input_image")
            {
                var image = type == "image_url" ? ObjectValue(raw, "image_url") : raw;
                var url = GetValue(image, type == "image_url" ? "url" : "image_url") ?? string.Empty;
                var converted = Obj(("url", url));
                if (GetValue(image, "detail") is { } detail)
                    converted["detail"] = detail is "original" ? "high" : detail;
                normalized.Add(Obj(("type", "image_url"), ("image_url", converted)));
            }
            else if (type is "file" or "input_file")
            {
                var file = type == "file" ? ObjectValue(raw, "file") : raw;
                var converted = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var key in new[] { "file_id", "file_data", "filename", "file_url" })
                    CopyIfPresent(file, converted, key);
                normalized.Add(Obj(("type", "file"), ("file", converted)));
            }
            else
            {
                normalized.Add(DeepCopy(raw));
            }
        }
        if (normalized.Count == 1 && TryAsObject(normalized[0], out var single) && GetString(single, "type") == "text")
            return GetValue(single, "text") ?? string.Empty;
        return normalized;
    }
}
