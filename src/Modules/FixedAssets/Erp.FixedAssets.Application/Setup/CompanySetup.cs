namespace Erp.FixedAssets.Application.Setup;

/// <summary>
/// Activarea modulului pe o firma (02.15 M1 4.1 pasul 1): setarile, pragul, seriile numerelor de inventar, grupele livrate si seriile documentelor
/// (fa.usp_FixedAssetCompany_Ensure). Idempotenta; apelata de seed pentru firmele existente si de consumatorul FirmaModificata pentru cele noi.
/// </summary>
public interface IFixedAssetCompanySetup
{
    Task EnsureAsync(int companyId, int userId, CancellationToken ct);
}
