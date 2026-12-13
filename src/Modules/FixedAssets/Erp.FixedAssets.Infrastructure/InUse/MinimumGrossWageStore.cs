using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Infrastructure.InUse;

/// <summary>Salariul minim brut pe tara, versionat (fa.usp_MinimumGrossWage_*; plan 5.3, punctul 1, D1).</summary>
public sealed class MinimumGrossWageStore(IDbSession session) : IMinimumGrossWageStore
{
    public async Task<IReadOnlyList<MinimumGrossWageDto>> ListAsync(int companyId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<Row>(Command("fa.usp_MinimumGrossWage_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false))
            .Select(r => new MinimumGrossWageDto(r.Id, DateOnly.FromDateTime(r.ValidFrom), FaAmounts.Money(r.Amount), r.LegalReference))];

    public Task<int> AddAsync(int companyId, DateOnly validFrom, decimal amount, string legalReference, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("fa.usp_MinimumGrossWage_Add", new
        {
            CompanyId = companyId, ValidFrom = validFrom.ToDateTime(TimeOnly.MinValue), Amount = amount, LegalReference = legalReference, UserId = userId,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(int Id, DateTime ValidFrom, decimal Amount, string LegalReference);
}
