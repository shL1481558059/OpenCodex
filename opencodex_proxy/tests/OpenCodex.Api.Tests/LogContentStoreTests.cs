using System.Text.Json;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using OpenCodex.Core.Domain;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.CoreBase.Data;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.Data;
using Xunit;

namespace OpenCodex.Api.Tests;

[Collection(LogContentCollection.Name)]
public sealed class LogContentStoreTests
{
    [Fact]
    public void Write_SameContentTwice_CompressesOnlyFirstTime()
    {
        var (dbPath, firstLogId, secondLogId) = CreateDatabaseWithTwoLogs();
        var value = BuildConversation(180);

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);

        var beforeFirst = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount);
        store.Write(firstLogId, Values(value));
        var firstCost = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount) - beforeFirst;

        var beforeSecond = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount);
        store.Write(secondLogId, Values(value));
        var secondCost = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount) - beforeSecond;

        Assert.True(firstCost > 0, "首次写入应产生压缩调用。");
        Assert.Equal(0, secondCost);
    }

    [Fact]
    public void Write_AppendedConversation_CompressesOnlyNewChunks()
    {
        var (dbPath, firstLogId, secondLogId) = CreateDatabaseWithTwoLogs();
        var original = BuildConversation(180);
        var appended = BuildConversation(181);

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);

        var beforeFirst = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount);
        store.Write(firstLogId, Values(original));
        var fullCost = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount) - beforeFirst;

        var beforeSecond = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount);
        store.Write(secondLogId, Values(appended));
        var incrementalCost = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount) - beforeSecond;

        Assert.True(fullCost > 3, "首次写入应产生多个块的压缩调用。");
        Assert.True(
            incrementalCost < fullCost,
            $"追加一轮只应压缩新增块,实际全量 {fullCost} 次、追加 {incrementalCost} 次。");
    }

    [Fact]
    public void Read_DoesNotInvokeCompression()
    {
        var (dbPath, firstLogId, _) = CreateDatabaseWithTwoLogs();
        var value = BuildConversation(180);

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        store.Write(firstLogId, Values(value));

        var before = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount);
        var read = store.Read(firstLogId).Get(RequestLogContentSlot.RequestBody);
        var cost = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount) - before;

        Assert.Equal(value, read);
        Assert.Equal(0, cost);
    }

    [Fact]
    public void IdenticalValuesAcrossRequests_ShareManifestAndBlocks()
    {
        var (dbPath, firstLogId, secondLogId) = CreateDatabaseWithTwoLogs();
        var value = BuildConversation(180);

        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            var store = new LogContentStore(context);
            store.Write(firstLogId, Values(value));
            store.Write(secondLogId, Values(value));

            Assert.Equal(value, store.Read(firstLogId).Get(RequestLogContentSlot.RequestBody));
            Assert.Equal(value, store.Read(secondLogId).Get(RequestLogContentSlot.RequestBody));
            var references = context.RequestLogContentRefs
                .Where(reference => reference.Slot == RequestLogContentSlot.RequestBody)
                .ToList();
            Assert.Equal(2, references.Count);
            Assert.Single(references.Select(reference => reference.ManifestId).Distinct());
            Assert.Single(context.LogContentManifests);
            Assert.True(context.LogContentBlocks.Count() > 1);
        }
    }

    [Fact]
    public void AppendAndEdit_CreateImmutableBranchesThatReuseUnchangedBlocks()
    {
        var dbPath = CreateDatabase();
        Guid originalLogId;
        Guid appendedLogId;
        Guid editedLogId;
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            originalLogId = AddLog(context, "original");
            appendedLogId = AddLog(context, "appended");
            editedLogId = AddLog(context, "edited-branch");
            context.SaveChanges();
        }

        var original = BuildConversation(220);
        var appended = BuildConversation(221);
        var edited = BuildConversation(220, editedTurn: 70);
        using var readContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(readContext);
        store.Write(originalLogId, Values(original));
        store.Write(appendedLogId, Values(appended));
        store.Write(editedLogId, Values(edited));

        var originalBlocks = ReadBlockIds(readContext, originalLogId);
        var appendedBlocks = ReadBlockIds(readContext, appendedLogId);
        var editedBlocks = ReadBlockIds(readContext, editedLogId);

        Assert.Equal(original, store.Read(originalLogId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal(appended, store.Read(appendedLogId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal(edited, store.Read(editedLogId).Get(RequestLogContentSlot.RequestBody));
        Assert.True(originalBlocks.Intersect(appendedBlocks).Count() >= originalBlocks.Count - 1);
        Assert.True(originalBlocks.Intersect(editedBlocks).Count() >= originalBlocks.Count / 2);
        Assert.NotEqual(
            readContext.RequestLogContentRefs.Single(reference => reference.RequestLogId == originalLogId).ManifestId,
            readContext.RequestLogContentRefs.Single(reference => reference.RequestLogId == editedLogId).ManifestId);
    }

    [Fact]
    public void ReplacingOneReference_DoesNotMutateOtherRequestOrSharedManifest()
    {
        var (dbPath, firstLogId, secondLogId) = CreateDatabaseWithTwoLogs();
        var original = BuildConversation(140);
        var replacement = BuildConversation(141);

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        store.Write(firstLogId, Values(original));
        store.Write(secondLogId, Values(original));
        var sharedManifestId = context.RequestLogContentRefs
            .Single(reference => reference.RequestLogId == firstLogId)
            .ManifestId;

        store.Write(secondLogId, Values(replacement));

        Assert.Equal(original, store.Read(firstLogId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal(replacement, store.Read(secondLogId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal(
            sharedManifestId,
            context.RequestLogContentRefs.Single(reference => reference.RequestLogId == firstLogId).ManifestId);
    }

    [Fact]
    public void ReplacingLastReference_RemovesOrphanedManifestAndBlocks()
    {
        var dbPath = CreateDatabase();
        Guid logId;
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            logId = AddLog(context, "replace-last-reference");
            context.SaveChanges();
        }

        var original = BuildConversation(180);
        var replacement = BuildConversation(180, editedTurn: 70);
        using var readContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(readContext);
        store.Write(logId, Values(original));
        var originalManifestId = readContext.RequestLogContentRefs.Single().ManifestId;

        store.Write(logId, Values(replacement));

        Assert.Equal(replacement, store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        Assert.DoesNotContain(
            readContext.LogContentManifests,
            manifest => manifest.Id == originalManifestId);
        Assert.DoesNotContain(
            readContext.LogContentBlocks,
            block => !readContext.LogContentManifestChunks.Any(chunk => chunk.BlockId == block.Id));
    }

    [Fact]
    public void EmptyStringAndNull_AreStoredAsDifferentStates()
    {
        var dbPath = CreateDatabase();
        Guid logId;
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            logId = AddLog(context, "empty-null");
            context.SaveChanges();
        }

        using var readContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(readContext);
        store.Write(logId, new Dictionary<RequestLogContentSlot, string?>
        {
            [RequestLogContentSlot.ResponseBody] = string.Empty,
            [RequestLogContentSlot.WebSearchJson] = null
        });

        var snapshot = store.Read(logId);
        Assert.Equal(string.Empty, snapshot.Get(RequestLogContentSlot.ResponseBody));
        Assert.Null(snapshot.Get(RequestLogContentSlot.WebSearchJson));
        var manifestId = readContext.RequestLogContentRefs.Single().ManifestId;
        var manifest = readContext.LogContentManifests.Single(item => item.Id == manifestId);
        Assert.Equal(0, manifest.RawLength);
        Assert.Equal(0, manifest.ChunkCount);
    }

    [Fact]
    public void DeduplicatedManifestLookup_DoesNotQueryBlocks()
    {
        var (dbPath, firstLogId, secondLogId) = CreateDatabaseWithTwoLogs();
        var value = BuildConversation(180);
        var probe = new BlockSqlProbe();

        using (var context = CreateCapturingContext(dbPath, probe))
        {
            var store = new LogContentStore(context);
            store.Write(firstLogId, Values(value));
            var blockLookups = probe.Commands.Where(command =>
                command.Contains("LogContentBlocks", StringComparison.OrdinalIgnoreCase)
                && command.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.NotEmpty(blockLookups);
            Assert.All(blockLookups, sql => Assert.DoesNotContain("Data", sql, StringComparison.OrdinalIgnoreCase));
        }

        probe.Reset();
        using (var context = CreateCapturingContext(dbPath, probe))
        {
            var store = new LogContentStore(context);
            store.Write(secondLogId, Values(value));
        }

        Assert.DoesNotContain(probe.Commands,
            command => command.Contains("LogContentBlocks", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(probe.Commands,
            command => command.Contains("LogContentManifests", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IdenticalContentWrittenTwice_DoesNotAddBlocksAndSharesManifest()
    {
        var (dbPath, firstLogId, secondLogId) = CreateDatabaseWithTwoLogs();
        var value = BuildConversation(120);

        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        store.Write(firstLogId, Values(value));
        var blockCountAfterFirstWrite = context.LogContentBlocks.Count();
        var firstManifestId = context.RequestLogContentRefs.Single(
            reference => reference.RequestLogId == firstLogId).ManifestId;

        store.Write(secondLogId, Values(value));

        Assert.Equal(blockCountAfterFirstWrite, context.LogContentBlocks.Count());
        Assert.Equal(2, context.RequestLogContentRefs.Count());
        Assert.All(
            context.RequestLogContentRefs.ToList(),
            reference => Assert.Equal(firstManifestId, reference.ManifestId));
    }

    [Fact]
    public void HashCollision_WithDifferentRawLength_ThrowsInvalidData()
    {
        var dbPath = CreateDatabase();
        Guid logId;
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            logId = AddLog(context, "hash-collision");
            context.SaveChanges();
        }

        var encoded = LogContentCodec.Encode(BuildConversation(10));
        var collisionChunk = encoded.Chunks.First();
        var collisionBlock = new LogContentBlock
        {
            Id = Guid.NewGuid(),
            Sha256 = collisionChunk.Hash,
            RawLength = collisionChunk.OriginalLength + 1,
            StoredLength = collisionChunk.Data.Length,
            Compression = collisionChunk.Codec,
            Data = collisionChunk.Data,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0
        };
        using (var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            context.LogContentBlocks.Add(collisionBlock);
            context.SaveChanges();
        }

        using var readContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(readContext);
        var exception = Assert.Throws<InvalidDataException>(
            () => store.Write(logId, Values(BuildConversation(10))));
        Assert.Contains("Content hash collision detected for block", exception.Message);
    }

    [Fact]
    public void UnchangedSlot_PreservesReferenceAndDoesNotQueryOrWriteBlocks()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        var probe = new BlockSqlProbe();
        using var context = CreateCapturingContext(dbPath, probe);
        var store = new LogContentStore(context);
        var value = BuildConversation(180);
        store.Write(logId, Values(value));
        var referenceId = context.RequestLogContentRefs.AsNoTracking().Single().Id;
        probe.Reset();

        store.Write(logId, Values(value));

        Assert.Equal(referenceId, context.RequestLogContentRefs.AsNoTracking().Single().Id);
        Assert.DoesNotContain(probe.Commands, sql =>
            sql.Contains("LogContentBlocks", StringComparison.OrdinalIgnoreCase)
            || sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            || sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnchangedSlots_QueryReferencesAndSharedManifestOncePerBatch()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        var probe = new BlockSqlProbe();
        using var context = CreateCapturingContext(dbPath, probe);
        var store = new LogContentStore(context);
        var values = new Dictionary<RequestLogContentSlot, string?>
        {
            [RequestLogContentSlot.RequestBody] = "shared",
            [RequestLogContentSlot.ResponseBody] = "shared",
            [RequestLogContentSlot.UpstreamRequestBody] = "shared",
            [RequestLogContentSlot.UpstreamResponseBody] = "shared"
        };
        store.Write(logId, values);
        probe.Reset();

        store.Write(logId, values);

        Assert.Single(probe.Commands, sql => sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("RequestLogContentRefs", StringComparison.OrdinalIgnoreCase));
        Assert.Single(probe.Commands, sql => sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("LogContentManifests", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(probe.Commands, sql =>
            sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            || sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MovingLastReferenceToAnotherSlot_ReusesManifestWithoutRecompression()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        var value = BuildConversation(100);
        store.Write(logId, Values(value));
        var manifestId = context.RequestLogContentRefs.AsNoTracking().Single().ManifestId;
        var before = Interlocked.Read(ref LogContentCodec.CompressionInvocationCount);

        store.Write(logId, new Dictionary<RequestLogContentSlot, string?>
        {
            [RequestLogContentSlot.RequestBody] = null,
            [RequestLogContentSlot.ResponseBody] = value
        });

        Assert.Equal(0, Interlocked.Read(ref LogContentCodec.CompressionInvocationCount) - before);
        Assert.Equal(manifestId, context.RequestLogContentRefs.AsNoTracking().Single().ManifestId);
        Assert.Null(store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal(value, store.Read(logId).Get(RequestLogContentSlot.ResponseBody));
    }

    [Fact]
    public void ReplacingSeveralSlots_DeletesReferencesOnceAndCleansOnlyOrphans()
    {
        var (dbPath, logId, secondLogId) = CreateDatabaseWithTwoLogs();
        var probe = new BlockSqlProbe();
        using var context = CreateCapturingContext(dbPath, probe);
        var store = new LogContentStore(context);
        store.Write(logId, new Dictionary<RequestLogContentSlot, string?>
        {
            [RequestLogContentSlot.RequestBody] = "retained by other request",
            [RequestLogContentSlot.ResponseBody] = "orphan after replacement",
            [RequestLogContentSlot.UpstreamResponseBody] = "orphan after deletion"
        });
        store.Write(secondLogId, Values("retained by other request"));
        probe.Reset();

        store.Write(logId, new Dictionary<RequestLogContentSlot, string?>
        {
            [RequestLogContentSlot.RequestBody] = "new",
            [RequestLogContentSlot.ResponseBody] = "new",
            [RequestLogContentSlot.UpstreamResponseBody] = null
        });

        Assert.Single(probe.Commands, sql => sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("RequestLogContentRefs", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("new", store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal("new", store.Read(logId).Get(RequestLogContentSlot.ResponseBody));
        Assert.Null(store.Read(logId).Get(RequestLogContentSlot.UpstreamResponseBody));
        Assert.Equal("retained by other request", store.Read(secondLogId).Get(RequestLogContentSlot.RequestBody));
        Assert.Equal(2, context.LogContentManifests.Count());
        Assert.DoesNotContain(context.LogContentBlocks,
            block => !context.LogContentManifestChunks.Any(chunk => chunk.BlockId == block.Id));
    }

    [Fact]
    public void RepeatedSlot_UsesLastValueAndRemovesSupersededContent()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        store.Write(logId, Values("original"));
        var values = new Queue<byte[]?>(
            [System.Text.Encoding.UTF8.GetBytes("temporary"), null, System.Text.Encoding.UTF8.GetBytes("final")]);

        store.WriteSequential(logId,
            [RequestLogContentSlot.RequestBody, RequestLogContentSlot.RequestBody, RequestLogContentSlot.RequestBody],
            _ => values.Dequeue());

        Assert.Equal("final", store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        Assert.Single(context.RequestLogContentRefs);
        Assert.Single(context.LogContentManifests);
        Assert.DoesNotContain(context.LogContentBlocks,
            block => !context.LogContentManifestChunks.Any(chunk => chunk.BlockId == block.Id));
    }

    [Fact]
    public void SuccessfulWrite_DetachesOnlyOwnedEntitiesAndRetainsUnrelatedPendingChange()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var log = context.RequestLogs.Single(value => value.Id == logId);
        new LogContentStore(context).Write(logId, Values(BuildConversation(180)));

        Assert.Empty(context.ChangeTracker.Entries<LogContentBlock>());
        Assert.Empty(context.ChangeTracker.Entries<LogContentManifest>());
        Assert.Empty(context.ChangeTracker.Entries<LogContentManifestChunk>());
        Assert.Empty(context.ChangeTracker.Entries<RequestLogContentRef>());
        Assert.Same(log, context.ChangeTracker.Entries<RequestLog>().Single().Entity);
        log.Error = "pending after body persistence";
        context.ChangeTracker.DetectChanges();
        Assert.Equal(EntityState.Modified, context.Entry(log).State);
        context.SaveChanges();
        Assert.Equal(log.Error, context.RequestLogs.AsNoTracking().Single(value => value.Id == logId).Error);
    }

    [Fact]
    public void FailedBatch_RollsBackSlotsAndDetachesOwnedEntities()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        store.Write(logId, Values("original"));
        Assert.Throws<IOException>(() => store.WriteSequential(logId,
            [RequestLogContentSlot.RequestBody, RequestLogContentSlot.ResponseBody],
            slot => slot == RequestLogContentSlot.RequestBody
                ? System.Text.Encoding.UTF8.GetBytes(BuildConversation(100))
                : throw new IOException("injected encoding failure")));

        Assert.Equal("original", store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        Assert.Null(store.Read(logId).Get(RequestLogContentSlot.ResponseBody));
        Assert.Empty(context.ChangeTracker.Entries<LogContentBlock>());
        Assert.Empty(context.ChangeTracker.Entries<LogContentManifest>());
        Assert.Empty(context.ChangeTracker.Entries<LogContentManifestChunk>());
        Assert.Empty(context.ChangeTracker.Entries<RequestLogContentRef>());
        store.Write(logId, Values("recovered"));
        Assert.Equal("recovered", store.Read(logId).Get(RequestLogContentSlot.RequestBody));
    }

    [Fact]
    public void MemorySlice_StoresOnlySliceAndNullStillDeletes()
    {
        var (dbPath, logId, _) = CreateDatabaseWithTwoLogs();
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var store = new LogContentStore(context);
        var bytes = System.Text.Encoding.UTF8.GetBytes("prefix正文suffix");
        var slice = bytes.AsMemory(6, System.Text.Encoding.UTF8.GetByteCount("正文"));
        store.WriteSequentialMemory(logId, [RequestLogContentSlot.RequestBody], _ => slice);
        Assert.Equal("正文", store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        store.WriteSequentialMemory(logId, [RequestLogContentSlot.RequestBody], _ => null);
        Assert.Null(store.Read(logId).Get(RequestLogContentSlot.RequestBody));
        Assert.Empty(context.LogContentManifests);
        Assert.Empty(context.LogContentBlocks);
    }

    [PostgresTheory]
    [InlineData("LogContentBlocks")]
    [InlineData("LogContentManifests")]
    public async Task Write_ConcurrentContent_RecoversUniqueKeyRace(string tableName)
    {
        var connectionString = Environment.GetEnvironmentVariable("OPENCODEX_TEST_POSTGRES_CONNECTION")!;
        var schema = $"log_content_race_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(connectionString))
        {
            await admin.OpenAsync();
            await using var createSchema = admin.CreateCommand();
            createSchema.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await createSchema.ExecuteNonQueryAsync();
        }

        var scopedConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = schema
        }.ConnectionString;
        try
        {
            using (var bootstrap = OpenCodexDbContextFactory.Create("postgres", scopedConnectionString))
            {
                bootstrap.Database.Migrate();
            }

            const int concurrentWrites = 8;
            var commonPrefix = DeterministicText(91, 480 * 1024);
            var sharedValue = $"concurrent-log-content-{Guid.NewGuid():N}:{commonPrefix}";
            var values = Enumerable.Range(0, concurrentWrites)
                .Select(index => tableName == "LogContentBlocks"
                    ? $"{commonPrefix}:session-{index:D2}:{DeterministicText(300 + index, 32 * 1024)}"
                    : sharedValue)
                .ToList();
            var contentBytes = values.Select(System.Text.Encoding.UTF8.GetBytes).ToList();
            var logIds = new List<Guid>(concurrentWrites);
            using var spool = new ProxyAuditSpool(new()
            {
                Directory = Path.Combine(Path.GetTempPath(), "opencodex-content-race", schema),
                MemoryThresholdBytes = 0
            });
            using (var seed = OpenCodexDbContextFactory.Create("postgres", scopedConnectionString))
            {
                for (var index = 0; index < concurrentWrites; index++)
                {
                    logIds.Add(AddLog(seed, $"race-{schema}-{index}"));
                }

                if (tableName == "LogContentManifests")
                {
                    var plan = LogContentCodec.Plan(contentBytes[0]);
                    foreach (var chunkPlan in plan.Chunks)
                    {
                        seed.LogContentBlocks.Add(CreateBlock(
                            LogContentCodec.Compress(plan.Source, chunkPlan)));
                    }
                }

                seed.SaveChanges();
            }

            var barrier = new ContentLookupBarrier(tableName, concurrentWrites);
            await Task.WhenAll(logIds.Select((logId, index) => Task.Run(() =>
            {
                using var context = CreatePostgresContext(scopedConnectionString, barrier);
                using var body = spool.CaptureUtf8(contentBytes[index]);
                new LogContentStore(context).WriteBodies(
                    logId, [RequestLogContentSlot.RequestBody], _ => body);
            })));
            Assert.True(barrier.SynchronizedReads >= concurrentWrites);

            using var verify = OpenCodexDbContextFactory.Create("postgres", scopedConnectionString);
            Assert.Equal(concurrentWrites, verify.RequestLogContentRefs.Count());
            Assert.Equal(tableName == "LogContentManifests" ? 1 : concurrentWrites,
                verify.LogContentManifests.Count());
            for (var index = 0; index < logIds.Count; index++)
            {
                Assert.Equal(values[index], new LogContentStore(verify).Read(logIds[index])
                    .Get(RequestLogContentSlot.RequestBody));
            }
        }
        finally
        {
            await using var admin = new NpgsqlConnection(connectionString);
            await admin.OpenAsync();
            await using var dropSchema = admin.CreateCommand();
            dropSchema.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    [PostgresFact]
    public async Task Write_BlockUniqueConflictsWithMultipleWinners_UsesFinalRequery()
    {
        var connectionString = Environment.GetEnvironmentVariable("OPENCODEX_TEST_POSTGRES_CONNECTION")!;
        var schema = $"log_content_retry_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(connectionString))
        {
            await admin.OpenAsync();
            await using var createSchema = admin.CreateCommand();
            createSchema.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await createSchema.ExecuteNonQueryAsync();
        }

        var scopedConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = schema
        }.ConnectionString;
        try
        {
            using (var bootstrap = OpenCodexDbContextFactory.Create("postgres", scopedConnectionString))
            {
                bootstrap.Database.Migrate();
            }

            var value = DeterministicText(814, 32 * 1024 + 1);
            var bytes = System.Text.Encoding.UTF8.GetBytes(value);
            var plan = LogContentCodec.Plan(bytes);
            Assert.True(plan.Chunks.Count >= 2);
            var competingBlocks = plan.Chunks
                .Select(chunk => CreateBlock(LogContentCodec.Compress(plan.Source, chunk)))
                .ToList();
            Guid logId;
            using (var seed = OpenCodexDbContextFactory.Create("postgres", scopedConnectionString))
            {
                logId = AddLog(seed, $"retry-{schema}");
                seed.SaveChanges();
            }

            var conflictWriter = new CompetingBlockWriter(scopedConnectionString,
            [
                competingBlocks.Take(1).ToList(),
                competingBlocks.Skip(1).ToList()
            ]);
            using (var context = CreatePostgresContext(scopedConnectionString, conflictWriter))
            {
                new LogContentStore(context).Write(logId, Values(value));
            }

            Assert.Equal(competingBlocks.Count, conflictWriter.InjectedBlocks);
            using var verify = OpenCodexDbContextFactory.Create("postgres", scopedConnectionString);
            Assert.Equal(value, new LogContentStore(verify).Read(logId)
                .Get(RequestLogContentSlot.RequestBody));
            Assert.Equal(plan.Chunks.Count, verify.LogContentBlocks.Count());
        }
        finally
        {
            await using var admin = new NpgsqlConnection(connectionString);
            await admin.OpenAsync();
            await using var dropSchema = admin.CreateCommand();
            dropSchema.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    private static (string DbPath, Guid FirstLogId, Guid SecondLogId) CreateDatabaseWithTwoLogs()
    {
        var dbPath = CreateDatabase();
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var firstLogId = AddLog(context, "first");
        var secondLogId = AddLog(context, "second");
        context.SaveChanges();
        return (dbPath, firstLogId, secondLogId);
    }

    private static string CreateDatabase()
    {
        var dbPath = Path.Combine(
            Path.GetTempPath(),
            "opencodex-content-store-tests",
            $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        using var context = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        context.Database.Migrate();
        return dbPath;
    }

    private static Guid AddLog(IOpenCodexDbContext context, string requestId)
    {
        var log = new RequestLog
        {
            Id = Guid.NewGuid(),
            RequestId = requestId,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
            RequestType = ProxyRequestTypes.Main,
            OwnerUserId = Guid.Empty
        };
        context.RequestLogs.Add(log);
        return log.Id;
    }

    private static IReadOnlyDictionary<RequestLogContentSlot, string?> Values(string value)
    {
        return new Dictionary<RequestLogContentSlot, string?>
        {
            [RequestLogContentSlot.RequestBody] = value
        };
    }

    private static OpenCodexSqliteDbContext CreateCapturingContext(string dbPath, BlockSqlProbe probe)
    {
        var builder = new DbContextOptionsBuilder<OpenCodexSqliteDbContext>();
        OpenCodexDbContextFactory.ConfigureSqlite(builder, $"Data Source={dbPath}");
        builder.AddInterceptors(probe);
        return new OpenCodexSqliteDbContext(builder.Options);
    }

    private static OpenCodexPostgresDbContext CreatePostgresContext(
        string connectionString,
        DbCommandInterceptor interceptor)
    {
        var builder = new DbContextOptionsBuilder<OpenCodexPostgresDbContext>();
        OpenCodexDbContextFactory.ConfigurePostgres(builder, connectionString);
        builder.AddInterceptors(interceptor);
        return new OpenCodexPostgresDbContext(builder.Options);
    }

    private static LogContentBlock CreateBlock(EncodedLogContentChunk chunk) => new()
    {
        Id = Guid.NewGuid(),
        Sha256 = chunk.Hash,
        RawLength = chunk.OriginalLength,
        StoredLength = chunk.Data.Length,
        Compression = chunk.Codec,
        Data = chunk.Data,
        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0
    };

    private static List<Guid> ReadBlockIds(IOpenCodexDbContext context, Guid logId)
    {
        var manifestId = context.RequestLogContentRefs
            .Single(reference => reference.RequestLogId == logId
                && reference.Slot == RequestLogContentSlot.RequestBody)
            .ManifestId;
        return context.LogContentManifestChunks
            .Where(chunk => chunk.ManifestId == manifestId)
            .OrderBy(chunk => chunk.Ordinal)
            .Select(chunk => chunk.BlockId)
            .ToList();
    }

    private static string BuildConversation(int turnCount, int? editedTurn = null)
    {
        var messages = Enumerable.Range(0, turnCount)
            .Select(index => new Dictionary<string, object?>
            {
                ["role"] = index % 2 == 0 ? "user" : "assistant",
                ["content"] = index == editedTurn
                    ? $"edited-{index:D4}:{DeterministicText(9000 + index, 420)}"
                    : $"turn-{index:D4}:{DeterministicText(index, 320)}"
            })
            .ToList();
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["model"] = "gpt-5",
            ["stream"] = true,
            ["messages"] = messages
        });
    }

    private static string DeterministicText(int seed, int length)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var chars = new char[length];
        uint state = unchecked((uint)seed + 0x9e3779b9U);
        for (var index = 0; index < chars.Length; index++)
        {
            state = unchecked(state * 1664525U + 1013904223U);
            chars[index] = alphabet[(int)(state % alphabet.Length)];
        }

        return new string(chars);
    }

    private sealed class BlockSqlProbe : DbCommandInterceptor
    {
        private readonly object _sync = new();
        private readonly List<string> _commands = [];

        public IReadOnlyList<string> Commands
        {
            get
            {
                lock (_sync)
                {
                    return _commands.ToArray();
                }
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _commands.Clear();
            }
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            lock (_sync) _commands.Add(command.CommandText);
            return result;
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            lock (_sync)
            {
                _commands.Add(command.CommandText);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                _commands.Add(command.CommandText);
            }

            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }
    }

    private sealed class ContentLookupBarrier(string tableName, int parties) : DbCommandInterceptor
    {
        private readonly Barrier _barrier = new(parties);
        private int _synchronizedReads;

        public int SynchronizedReads => Volatile.Read(ref _synchronizedReads);

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result)
        {
            if (command.CommandText.Contains($"FROM \"{tableName}\"", StringComparison.OrdinalIgnoreCase)
                && Interlocked.Increment(ref _synchronizedReads) <= _barrier.ParticipantCount)
            {
                if (!_barrier.SignalAndWait(TimeSpan.FromSeconds(30)))
                {
                    throw new TimeoutException($"Timed out synchronizing reads from {tableName}.");
                }
            }

            return result;
        }
    }

    private sealed class CompetingBlockWriter(
        string connectionString,
        IReadOnlyList<IReadOnlyList<LogContentBlock>> competingBatches) : DbCommandInterceptor
    {
        private int _interceptedInserts;
        private int _injectedBlocks;

        public int InjectedBlocks => Volatile.Read(ref _injectedBlocks);

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            if (!command.CommandText.Contains(
                    "INSERT INTO \"LogContentBlocks\"", StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }

            var index = Interlocked.Increment(ref _interceptedInserts) - 1;
            if (index < competingBatches.Count)
            {
                using var competing = OpenCodexDbContextFactory.Create("postgres", connectionString);
                competing.LogContentBlocks.AddRange(competingBatches[index]);
                competing.SaveChanges();
                Interlocked.Add(ref _injectedBlocks, competingBatches[index].Count);
            }

            return result;
        }
    }
}

internal sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENCODEX_TEST_POSTGRES_CONNECTION")))
        {
            Skip = "Set OPENCODEX_TEST_POSTGRES_CONNECTION to run the PostgreSQL race test.";
        }
    }
}

internal sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENCODEX_TEST_POSTGRES_CONNECTION")))
        {
            Skip = "Set OPENCODEX_TEST_POSTGRES_CONNECTION to run the PostgreSQL race test.";
        }
    }
}
