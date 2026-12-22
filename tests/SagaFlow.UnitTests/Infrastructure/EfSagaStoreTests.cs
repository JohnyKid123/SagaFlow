using Microsoft.EntityFrameworkCore;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;
using SagaFlow.Infrastructure.Persistence;
using SagaFlow.Application.Abstractions;

namespace SagaFlow.UnitTests.Infrastructure;

public sealed class EfSagaStoreTests : IAsyncLifetime
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"sagaflow-store-{Guid.NewGuid():N}.db");
    private SagaFlowDbContext _db = null!;
    private EfSagaStore _store = null!;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<SagaFlowDbContext>()
            .UseSqlite($"Data Source={_path}")
            .Options;
        _db = new SagaFlowDbContext(options);
        await _db.Database.EnsureCreatedAsync();
        _store = new EfSagaStore(_db);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        TryDelete(_path);
        TryDelete(_path + "-wal");
        TryDelete(_path + "-shm");
    }

    [Fact]
    public async Task Add_and_get_round_trips_saga_and_steps()
    {
        var saga = SagaInstance.Create("OrderFulfillment", 1, """{"orderId":"1"}""", "k1", DateTimeOffset.UtcNow);
        saga.Steps.Add(StepExecutionRecord.Create(saga.Id, 0, "ReserveInventory", StepDirection.Forward, saga.InputJson, DateTimeOffset.UtcNow));
        await _store.AddAsync(saga, CancellationToken.None);

        var loaded = await _store.GetAsync(saga.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal("k1", loaded!.IdempotencyKey);
        Assert.Single(loaded.Steps);
    }

    [Fact]
    public async Task Duplicate_idempotency_key_throws()
    {
        var first = SagaInstance.Create("OrderFulfillment", 1, "{}", "dup", DateTimeOffset.UtcNow);
        var second = SagaInstance.Create("OrderFulfillment", 1, "{}", "dup", DateTimeOffset.UtcNow);
        await _store.AddAsync(first, CancellationToken.None);
        await Assert.ThrowsAsync<DuplicateIdempotencyKeyException>(() => _store.AddAsync(second, CancellationToken.None));
    }

    [Fact]
    public async Task Update_increments_version()
    {
        var saga = SagaInstance.Create("OrderFulfillment", 1, "{}", null, DateTimeOffset.UtcNow);
        await _store.AddAsync(saga, CancellationToken.None);
        var loaded = await _store.GetAsync(saga.Id, CancellationToken.None);
        loaded!.Status = SagaStatus.Running;
        await _store.UpdateAsync(loaded, CancellationToken.None);
        Assert.Equal(2, loaded.Version);
    }

    [Fact]
    public async Task Stale_version_throws_concurrency_exception()
    {
        var saga = SagaInstance.Create("OrderFulfillment", 1, "{}", null, DateTimeOffset.UtcNow);
        await _store.AddAsync(saga, CancellationToken.None);

        await using var db2 = new SagaFlowDbContext(new DbContextOptionsBuilder<SagaFlowDbContext>().UseSqlite($"Data Source={_path}").Options);
        var store2 = new EfSagaStore(db2);
        var first = await _store.GetAsync(saga.Id, CancellationToken.None);
        var second = await store2.GetAsync(saga.Id, CancellationToken.None);
        first!.Error = "a";
        await _store.UpdateAsync(first, CancellationToken.None);
        second!.Error = "b";
        await Assert.ThrowsAsync<SagaConcurrencyException>(() => store2.UpdateAsync(second, CancellationToken.None));
    }

    [Fact]
    public async Task List_filters_by_status()
    {
        var pending = SagaInstance.Create("OrderFulfillment", 1, "{}", null, DateTimeOffset.UtcNow);
        var running = SagaInstance.Create("OrderFulfillment", 1, "{}", null, DateTimeOffset.UtcNow.AddSeconds(1));
        running.Status = SagaStatus.Running;
        await _store.AddAsync(pending, CancellationToken.None);
        await _store.AddAsync(running, CancellationToken.None);

        var listed = await _store.ListAsync(new SagaListQuery { Status = SagaStatus.Running }, CancellationToken.None);
        Assert.Single(listed);
        Assert.Equal(running.Id, listed[0].Id);
    }

    [Fact]
    public async Task Find_pending_returns_only_pending()
    {
        var pending = SagaInstance.Create("OrderFulfillment", 1, "{}", null, DateTimeOffset.UtcNow);
        await _store.AddAsync(pending, CancellationToken.None);
        var found = await _store.FindPendingAsync(10, CancellationToken.None);
        Assert.Contains(found, s => s.Id == pending.Id);
    }

    [Fact]
    public void Prometheus_formatter_emits_counters()
    {
        var text = SagaFlow.Infrastructure.Metrics.PrometheusFormatter.Format(new SagaMetricsSnapshot
        {
            SagasStarted = 3,
            SagasCompleted = 2
        });
        Assert.Contains("sagaflow_sagas_started_total 3", text);
        Assert.Contains("# TYPE sagaflow_sagas_completed_total counter", text);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}
