using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SagaFlow.Application.Abstractions;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;

namespace SagaFlow.Infrastructure.Persistence;

public sealed class EfSagaStore : ISagaStore
{
    private readonly SagaFlowDbContext _db;

    public EfSagaStore(SagaFlowDbContext db)
    {
        _db = db;
    }

    public async Task AddAsync(SagaInstance instance, CancellationToken cancellationToken)
    {
        _db.Sagas.Add(instance);
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) && !string.IsNullOrWhiteSpace(instance.IdempotencyKey))
        {
            _db.ChangeTracker.Clear();
            throw new DuplicateIdempotencyKeyException(instance.IdempotencyKey);
        }
    }

    public async Task<SagaInstance?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _db.Sagas
            .Include(x => x.Steps)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SagaInstance?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        return await _db.Sagas
            .Include(x => x.Steps)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task UpdateAsync(SagaInstance instance, CancellationToken cancellationToken)
    {
        var expectedVersion = instance.Version;
        instance.Version = expectedVersion + 1;

        foreach (var step in instance.Steps)
        {
            var entry = _db.Entry(step);
            if (entry.State == EntityState.Added)
            {
                continue;
            }

            var exists = await _db.StepExecutions
                .AsNoTracking()
                .AnyAsync(x => x.Id == step.Id, cancellationToken)
                .ConfigureAwait(false);

            if (!exists)
            {
                if (entry.State == EntityState.Detached)
                {
                    _db.StepExecutions.Add(step);
                }
                else
                {
                    entry.State = EntityState.Added;
                }
            }
            else if (entry.State == EntityState.Detached)
            {
                _db.StepExecutions.Attach(step);
                entry.State = EntityState.Modified;
            }
        }

        var sagaEntry = _db.Entry(instance);
        if (sagaEntry.State == EntityState.Detached)
        {
            _db.Sagas.Attach(instance);
            sagaEntry.Property(x => x.Version).OriginalValue = expectedVersion;
            sagaEntry.State = EntityState.Modified;
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            instance.Version = expectedVersion;
            _db.ChangeTracker.Clear();
            throw new SagaConcurrencyException(instance.Id, expectedVersion);
        }
    }

    public async Task<IReadOnlyList<SagaInstance>> ListAsync(SagaListQuery query, CancellationToken cancellationToken)
    {
        var take = query.Take <= 0 ? 50 : Math.Min(query.Take, 200);
        var skip = Math.Max(query.Skip, 0);

        var q = _db.Sagas.AsNoTracking().Include(x => x.Steps).AsSplitQuery().AsQueryable();
        if (query.Status is { } status)
        {
            q = q.Where(x => x.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.DefinitionName))
        {
            q = q.Where(x => x.DefinitionName == query.DefinitionName);
        }

        var items = await q.ToListAsync(cancellationToken).ConfigureAwait(false);
        return items
            .OrderByDescending(x => x.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToList();
    }

    public async Task<IReadOnlyList<SagaInstance>> FindPendingAsync(int take, CancellationToken cancellationToken)
    {
        var pending = await _db.Sagas
            .Include(x => x.Steps)
            .Where(x => x.Status == SagaStatus.Pending)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return pending
            .OrderBy(x => x.CreatedAt)
            .Take(take)
            .ToList();
    }

    public async Task<IReadOnlyList<SagaInstance>> FindDueRetriesAsync(DateTimeOffset now, int take, CancellationToken cancellationToken)
    {
        var candidates = await _db.Sagas
            .Include(x => x.Steps)
            .Where(x =>
                (x.Status == SagaStatus.Running || x.Status == SagaStatus.Compensating) &&
                x.NextAttemptAt != null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return candidates
            .Where(x => x.NextAttemptAt <= now)
            .OrderBy(x => x.NextAttemptAt)
            .Take(take)
            .ToList();
    }

    public async Task<IReadOnlyList<SagaInstance>> FindStuckAsync(
        DateTimeOffset now,
        TimeSpan staleAfter,
        int take,
        CancellationToken cancellationToken)
    {
        var staleBefore = now - staleAfter;
        var active = await _db.Sagas
            .Include(x => x.Steps)
            .Where(x => x.Status == SagaStatus.Running || x.Status == SagaStatus.Compensating)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        active = active.OrderBy(x => x.UpdatedAt).ToList();

        return active
            .Where(x =>
                (x.LeaseExpiresAt == null || x.LeaseExpiresAt <= now) &&
                x.UpdatedAt <= staleBefore &&
                (x.NextAttemptAt == null || x.NextAttemptAt <= now))
            .Take(take)
            .ToList();
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        if (exception.InnerException is SqliteException sqlite)
        {
            return sqlite.SqliteErrorCode == 19;
        }

        if (exception.InnerException is PostgresException postgres)
        {
            return postgres.SqlState == PostgresErrorCodes.UniqueViolation;
        }

        return exception.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;
    }
}
