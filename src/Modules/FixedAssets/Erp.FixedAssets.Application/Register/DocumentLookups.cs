using Erp.Core.Contracts;

namespace Erp.FixedAssets.Application.Register;

// Nomenclatoarele ecranelor de documente (02.15 M2 11, pasul M2.7b): tranzactiile modulului, locatiile, angajatii, centrele de cost si proiectele active
// ale firmei, citite cu dreptul de consultare al registrului (contabilul MF nu are neaparat drepturile Nucleului pe aceste nomenclatoare).

public sealed record FaTransactionDto(int Id, string Code, string Name, string DocumentType, string Behavior);

/// <summary>IsInUseStorage: locatia de depozitare a bunurilor restituite (filtrul restituirii, M6 3.3).</summary>
public sealed record FaLocationDto(int Id, string Code, string Name, bool IsInUseStorage = false);

public sealed record FaEmployeeDto(int Id, string EmployeeNo, string Name);

/// <summary>O valoare de dimensiune; DimensionType: COST_CENTER sau PROJECT.</summary>
public sealed record FaDimensionDto(int Id, string DimensionType, string Code, string Name);

public sealed record FixedAssetDocumentLookupsDto(IReadOnlyList<FaTransactionDto> Transactions, IReadOnlyList<FaLocationDto> Locations,
    IReadOnlyList<FaEmployeeDto> Employees, IReadOnlyList<FaDimensionDto> Dimensions);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetFixedAssetDocumentLookups : IQuery<FixedAssetDocumentLookupsDto>;

/// <summary>Portul nomenclatoarelor (fa.usp_DocumentLookups_Get).</summary>
public interface IDocumentLookupsStore
{
    Task<FixedAssetDocumentLookupsDto> GetAsync(int companyId, CancellationToken ct);
}

internal sealed class GetFixedAssetDocumentLookupsHandler(IDocumentLookupsStore store, ICurrentContext context)
    : IQueryHandler<GetFixedAssetDocumentLookups, FixedAssetDocumentLookupsDto>
{
    public Task<FixedAssetDocumentLookupsDto> Handle(GetFixedAssetDocumentLookups request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, cancellationToken);
}
