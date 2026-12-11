using Erp.Core.Contracts;

namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Inventarierea mijloacelor fixe pornita (02.15 M7 5, pasul M7.1): perimetrul (locatiile; lista goala = toate), categoriile si data. Consumatori: M4, M6
/// (avertismentul de miscare in locatiile inventariate, citit si sincron prin /asset-counts/running).
/// </summary>
public sealed record InventariereMfPornita(long AssetCountId, string Number, DateOnly CountDate, IReadOnlyList<int> LocationIds, bool IncludeAssets,
    bool IncludeInUse, bool IncludeThirdParty, int Lines) : IntegrationEvent;
