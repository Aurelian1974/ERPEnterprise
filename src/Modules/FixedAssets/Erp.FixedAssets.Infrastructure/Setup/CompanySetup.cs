using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Setup;

namespace Erp.FixedAssets.Infrastructure.Setup;

/// <summary>Activarea modulului pe o firma prin fa.usp_FixedAssetCompany_Ensure, in tranzactia apelantului daca exista (SP-03).</summary>
public sealed class FixedAssetCompanySetup(IDbSession session) : IFixedAssetCompanySetup
{
    public Task EnsureAsync(int companyId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fa.usp_FixedAssetCompany_Ensure", new { CompanyId = companyId, UserId = userId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>
/// Firma noua sau reactivata (FirmaModificata, Nucleu): primeste configurarea livrata a Mijloacelor fixe (02.15 M1 5.2). Idempotent; firma inactiva
/// e ignorata de procedura.
/// </summary>
public sealed class InitializeCompanyFixedAssets(IDbSession session, IFixedAssetCompanySetup setup) : IIntegrationEventHandler<FirmaModificata>
{
    public Task HandleAsync(FirmaModificata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return setup.EnsureAsync(evt.CompanyId, 1, ct);
    }
}
