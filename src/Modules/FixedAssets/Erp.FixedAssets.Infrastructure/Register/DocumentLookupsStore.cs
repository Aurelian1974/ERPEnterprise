using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;

namespace Erp.FixedAssets.Infrastructure.Register;

/// <summary>Nomenclatoarele ecranelor de documente (fa.usp_DocumentLookups_Get).</summary>
public sealed class DocumentLookupsStore(IDbSession session) : IDocumentLookupsStore
{
    public async Task<FixedAssetDocumentLookupsDto> GetAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fa.usp_DocumentLookups_Get", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var transactions = (await grid.ReadAsync<FaTransactionDto>().ConfigureAwait(false)).ToList();
        var locations = (await grid.ReadAsync<FaLocationDto>().ConfigureAwait(false)).ToList();
        var employees = (await grid.ReadAsync<FaEmployeeDto>().ConfigureAwait(false)).ToList();
        var dimensions = (await grid.ReadAsync<FaDimensionDto>().ConfigureAwait(false)).ToList();
        return new FixedAssetDocumentLookupsDto(transactions, locations, employees, dimensions);
    }
}
