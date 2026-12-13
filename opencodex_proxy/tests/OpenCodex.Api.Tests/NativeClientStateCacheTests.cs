using System.Reflection;
using OpenCodex.Core.Services.Caching;
using OpenCodex.Core.Services.MultiAgent;
using OpenCodex.CoreBase.Abstractions;
using StackExchange.Redis;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class NativeClientStateCacheTests
{
    /// <summary>
    /// 发布缓存时 index 已释放，不能因 Redis 等待阻塞同一 store 的会话查询。
    /// </summary>
    [Fact]
    public async Task CachePublishWaitDoesNotHoldTheSessionIndex()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var redis = new RecordingRedisConnectionProvider
        {
            OnSet = () => started.TrySetResult(),
            DelaySetsUntil = release.Task
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var directory = Path.Combine(Path.GetTempPath(), "native-index-publish-" + Guid.NewGuid().ToString("N"));
        using var store = new NativeClientSessionStore(directory, cache: new NativeClientStateCache(redis));
        var owner = Guid.NewGuid();
        var resolving = store.ResolveAsync(owner,
            new MultiAgentClientIdentity { ThreadId = "root", RootThreadId = "root", AgentName = "/root" },
            1, deadline.Token);
        try
        {
            await started.Task.WaitAsync(deadline.Token);
            Assert.False(resolving.IsCompleted);
            var found = await store.TryGetAsync(owner, "root", deadline.Token).WaitAsync(deadline.Token);
            Assert.NotNull(found);
            Assert.Equal("root", found.ThreadId);
            Assert.Equal(owner, found.Owner);
            Assert.False(resolving.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
            await resolving;
        }
    }

    /// <summary>
    /// 发布失败沿用原错误传播，但不能保留 index 锁或撤销已经落盘的会话。
    /// </summary>
    [Fact]
    public async Task CachePublishFailureReleasesIndexAndKeepsTheSavedSession()
    {
        var redis = new RecordingRedisConnectionProvider { OnSet = () => throw new IOException("publish failed") };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var directory = Path.Combine(Path.GetTempPath(), "native-index-publish-failure-" + Guid.NewGuid().ToString("N"));
        using var store = new NativeClientSessionStore(directory, cache: new NativeClientStateCache(redis));
        var owner = Guid.NewGuid();
        var failure = await Assert.ThrowsAsync<IOException>(() => store.ResolveAsync(owner,
            new MultiAgentClientIdentity { ThreadId = "root", RootThreadId = "root", AgentName = "/root" },
            1, deadline.Token));
        Assert.Equal("publish failed", failure.Message);
        redis.OnSet = null;
        var found = await store.TryGetAsync(owner, "root", deadline.Token).WaitAsync(deadline.Token);
        Assert.NotNull(found);
        Assert.Equal("root", found.ThreadId);
        Assert.Equal(owner, found.Owner);
    }

    [Fact]
    public async Task GroupCacheWritesTwentyFourHoursAndRefreshesOnHit()
    {
        var redis = new RecordingRedisConnectionProvider();
        var cache = new NativeClientStateCache(redis);
        var owner = Guid.NewGuid();
        var group = new NativeClientCachedGroup
        {
            Owner = owner,
            RootThreadId = "root",
            Generation = 1,
            MaxConcurrentSubagents = 2,
            Sessions =
            [
                new NativeClientCachedSession
                {
                    Owner = owner,
                    ThreadId = "root",
                    RootThreadId = "root",
                    AgentName = "/root",
                    MaxConcurrentSubagents = 2
                }
            ]
        };

        await cache.SetGroupAsync(group, default);
        Assert.Equal((Expiration)TimeSpan.FromHours(24), redis.LastSetExpiry);
        var restored = await cache.GetGroupAsync(owner, "root", default);
        Assert.Equal("root", restored!.RootThreadId);
        Assert.Null(redis.LastRefreshExpiry);
        await cache.TouchGroupAsync(owner, "root", default);
        Assert.Equal(TimeSpan.FromHours(24), redis.LastRefreshExpiry);
    }

    [Fact]
    public async Task ResponsePayloadsAreNotWrittenToRedis()
    {
        var redis = new RecordingRedisConnectionProvider();
        var cache = new NativeClientStateCache(redis);
        var owner = Guid.NewGuid();
        var payload = new D { ["model"] = "test", ["input"] = "question" };
        var response = new D { ["id"] = "r1", ["status"] = "completed", ["output"] = new List<object?>() };
        using var store = new NativeClientSessionStore(
            Path.Combine(Path.GetTempPath(), "native-cache-response-" + Guid.NewGuid().ToString("N")),
            cache: cache);
        var session = await store.ResolveAsync(owner, new MultiAgentClientIdentity
        {
            ThreadId = "root",
            RootThreadId = "root",
            AgentName = "/root"
        }, 1, default);
        var projection = await store.ProjectRequestAsync(session, payload, "turn-key", default);
        var setsBefore = redis.SetCount;

        await store.CommitResponseAsync(session, projection, response, default);

        Assert.Equal(setsBefore, redis.SetCount);
        Assert.Equal("r1", (await store.ProjectRequestAsync(session, payload, "turn-key", default)).ReplayResponse!["id"]);
    }

    [Fact]
    public async Task OversizeValueIsNotWrittenToRedis()
    {
        var redis = new RecordingRedisConnectionProvider();
        var cache = new NativeClientStateCache(redis, new() { RedisMaxValueBytes = 64 });
        var owner = Guid.NewGuid();
        await cache.SetGroupAsync(new()
        {
            Owner = owner,
            RootThreadId = new string('r', 500),
            MaxConcurrentSubagents = 1
        }, default);
        Assert.Equal(0, redis.SetCount);
    }

    [Fact]
    public async Task StoreRestoresSessionAndReplayFromDiskAfterRedisLoss()
    {
        var directory = Path.Combine(Path.GetTempPath(), "native-cache-fallback-" + Guid.NewGuid().ToString("N"));
        var redis = new RecordingRedisConnectionProvider();
        var cache = new NativeClientStateCache(redis);
        var owner = Guid.NewGuid();
        var identity = new MultiAgentClientIdentity
        {
            ThreadId = "root",
            RootThreadId = "root",
            AgentName = "/root"
        };
        try
        {
            using (var store = new NativeClientSessionStore(directory, cache: cache))
            {
                var session = await store.ResolveAsync(owner, identity, 1, default);
                var request = new D { ["model"] = "test", ["input"] = "question" };
                var projection = await store.ProjectRequestAsync(session, request, "turn", default);
                await store.CommitResponseAsync(session, projection,
                    new D { ["id"] = "r1", ["status"] = "completed", ["output"] = new List<object?>() }, default);
            }

            redis.Clear();
            using var restarted = new NativeClientSessionStore(directory, cache: cache);
            var restored = Assert.IsType<NativeClientSession>(await restarted.TryGetAsync(owner, "root", default));
            var replay = await restarted.ProjectRequestAsync(restored,
                new D { ["model"] = "test", ["input"] = "question" }, "turn", default);
            Assert.Equal("r1", replay.ReplayResponse!["id"]);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

}
