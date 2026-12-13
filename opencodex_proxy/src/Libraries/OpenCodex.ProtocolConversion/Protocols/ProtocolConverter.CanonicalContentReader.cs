using OpenCodex.ProtocolConversion.Models;

namespace OpenCodex.ProtocolConversion;

public static partial class ProtocolConverter
{
    /// <summary>
    /// 内部请求同时持有类型内容块和原始表示，不额外构造 JSON DOM 或收紧旧 wire 容错。
    /// </summary>
    internal static IList<CanonicalContentPart> ReadWireCanonicalContent(object? value)
    {
        value = NormalizeJsonValue(value);
        if (value is string text) return [new() { Type = "text", Text = text }];
        if (!TryAsList(value, out var items))
            return [new() { Type = "text", Text = StringifyContent(value) }];
        var parts = new List<CanonicalContentPart>();
        foreach (var item in items)
        {
            if (!TryAsObject(item, out var raw)) continue;
            var image = GetValue(raw, "image_url");
            var detail = GetValue(raw, "detail");
            if (TryAsObject(image, out var imageObject))
            {
                image = GetValue(imageObject, "url");
                detail = GetValue(imageObject, "detail");
            }
            parts.Add(new()
            {
                Type = GetString(raw, "type") ?? "text", WirePart = new(raw),
                Text = GetValue(raw, "text") as string,
                ImageUrl = image as string, Detail = detail as string,
                FileId = GetValue(raw, "file_id") as string, FileData = GetValue(raw, "file_data") as string,
                FileName = GetValue(raw, "filename") as string, FileUrl = GetValue(raw, "file_url") as string
            });
        }
        return parts;
    }
}
