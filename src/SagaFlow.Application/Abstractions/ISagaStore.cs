using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;

namespace SagaFlow.Application.Abstractions;

public interface ISagaStore
{
    Task AddAsync(SagaInstance instance, CancellationToken cancellationToken);

    Task<SagaInstance?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<SagaInstance?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task UpdateAsync(SagaInstance instance, CancellationToken cancellationToken);

    Task<IReadOnlyList<SagaInstance>> ListAsync(SagaListQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<SagaInstance>> FindPendingAsync(int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<SagaInstance>> FindDueRetriesAsync(DateTimeOffset now, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<SagaInstance>> FindStuckAsync(DateTimeOffset now, TimeSpan staleAfter, int take, CancellationToken cancellationToken);
}

public sealed class SagaListQuery
{
    public SagaStatus? Status { get; init; }

    public string? DefinitionName { get; init; }

    public int Skip { get; init; }

    public int Take { get; init; } = 50;
}
