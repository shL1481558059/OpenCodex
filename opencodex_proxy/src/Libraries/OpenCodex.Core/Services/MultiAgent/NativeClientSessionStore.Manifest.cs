using System.Text.Json;
using OpenCodex.Core.Errors;
using OpenCodex.CoreBase.Domain.Proxy;

namespace OpenCodex.Core.Services.MultiAgent;

public sealed partial class NativeClientSessionStore
{
    private string GroupManifestPath(Guid owner, string rootThread)
        => Path.Combine(_directory, "groups", Hash(SessionKey(owner, rootThread)), "group.json");

    /// <summary>
    /// 缺失或既定解析/身份校验失败返回未命中，供原磁盘恢复使用；其他 IO/权限异常继续传播。
    /// </summary>
    private async Task<GroupManifest?> ReadGroupManifest(Guid owner, string rootThread, CancellationToken ct)
    {
        var path = GroupManifestPath(owner, rootThread);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = File.OpenRead(path);
            var manifest = await JsonSerializer.DeserializeAsync<GroupManifest>(stream, cancellationToken: ct);
            if (manifest is null || manifest.Version != 1 || manifest.Generation <= 0
                || manifest.Owner != owner || manifest.RootThreadId != rootThread
                || manifest.MaxConcurrentSubagents < 1)
                return null;
            foreach (var document in manifest.Sessions)
            {
                try { ValidateDocument(owner, document.ThreadId, document, manifest.MaxConcurrentSubagents); }
                catch (Exception exception) when (exception is InvalidDataException or BadRequestException)
                {
                    return null;
                }
            }
            return manifest;
        }
        catch (JsonException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>
    /// 将同一 owner/root 的成员和代次写入原版本清单，文件提交沿用原原子写流程。
    /// </summary>
    private async Task WriteGroupManifest(NativeClientGroup group, Guid owner, string rootThread, long generation,
        IReadOnlyList<NativeClientSession> sessions, CancellationToken ct)
    {
        var manifest = new GroupManifest
        {
            Version = 1,
            Generation = generation,
            Owner = owner,
            RootThreadId = rootThread,
            MaxConcurrentSubagents = group.Limit,
            Sessions = sessions.Select(ToDocument).ToList()
        };
        await WriteAtomic(GroupManifestPath(owner, rootThread), manifest, ct);
    }

    /// <summary>
    /// 失败时按原最佳努力恢复前清单，保留原 IO/权限忽略范围，其他异常不扩大捕获。
    /// </summary>
    private async Task TryRevertGroupManifest(Guid owner, string rootThread, GroupManifest? previous, CancellationToken ct)
    {
        try
        {
            var path = GroupManifestPath(owner, rootThread);
            if (previous is null)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            await WriteAtomic(path, previous, ct);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class GroupManifest
    {
        public int Version { get; set; } = 1;
        public long Generation { get; set; }
        public Guid Owner { get; set; }
        public string RootThreadId { get; set; } = "";
        public int MaxConcurrentSubagents { get; set; }
        public List<SessionDocument> Sessions { get; set; } = [];
    }


    /// <summary>
    /// 写临时文件、刷入物理存储后替换目标，退出时按原规则清理临时文件。
    /// </summary>
    private static async Task WriteAtomic(string path, object value, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
                BufferSize = 16 * 1024
            }))
            {
                using (var writer = new Utf8JsonWriter(stream))
                {
                    ProxyAuditSpool.WriteJson(writer, value, 0);
                    writer.Flush();
                }
                await stream.FlushAsync(ct);
                stream.Flush(true);
            }

            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

}
