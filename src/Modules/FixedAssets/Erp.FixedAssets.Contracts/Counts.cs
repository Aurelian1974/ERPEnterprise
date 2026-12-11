using Erp.Core.Contracts;

namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Inventarierea mijloacelor fixe pornita (02.15 M7 5, pasul M7.1): perimetrul (locatiile; lista goala = toate), categoriile si data. Consumatori: M4, M6
/// (avertismentul de miscare in locatiile inventariate, citit si sincron prin /asset-counts/running).
/// </summary>
public sealed record InventariereMfPornita(long AssetCountId, string Number, DateOnly CountDate, IReadOnlyList<int> LocationIds, bool IncludeAssets,
    bool IncludeInUse, bool IncludeThirdParty, int Lines) : IntegrationEvent;

/// <summary>
/// Inventarierea validata (02.15 M7 5, pasul M7.3): diferentele rezolvate si documentele generate ca ciorne (tipul si identificatorul). Consumatori:
/// Finantele (registrul-inventar, prin IAssetCountResultQuery), Raportarea.
/// </summary>
public sealed record InventariereMfValidata(long AssetCountId, string Number, DateOnly CountDate, int Differences, IReadOnlyList<AssetCountGeneratedDocument> Documents)
    : IntegrationEvent;

public sealed record AssetCountGeneratedDocument(string DocumentType, long DocumentId);

/// <summary>Inventarierea inchisa, dupa validarea documentelor generate (02.15 M7 5, pasul M7.3). Consumator: C3 (verificarea anuala).</summary>
public sealed record InventariereMfInchisa(long AssetCountId, string Number, DateOnly CountDate) : IntegrationEvent;

/// <summary>Randul registrului-inventar pentru un cont de imobilizari (02.15 M7 6): valoarea contabila si cea de inventar dupa inventariere.</summary>
public sealed record AssetCountAccountRowDto(string AccountCode, decimal BookValue, decimal InventoryValue);

/// <summary>Rezultatul inventarului pe conturi (02.15 M7 3.4, 6; pasul M7.3), pentru registrul-inventar al Finantelor; inventarul validat sau inchis.</summary>
public interface IAssetCountResultQuery
{
    Task<IReadOnlyList<AssetCountAccountRowDto>> GetByAccountAsync(long assetCountId, CancellationToken ct);
}
