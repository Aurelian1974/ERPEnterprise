namespace Erp.Inventory.Contracts;

/// <summary>Bonul de consum ca sursa a legaturilor CIP_IN (INC-BC, 02.15 M2.5b): modulul si tipul documentului din legaturile Nucleului.</summary>
public static class ConstructionSource
{
    public const string Module = "inv";

    public const string DocumentType = "Inventory.Consumption";
}

/// <summary>
/// Proiectele investitiilor in curs (02.15 M2 3.5, pasul M2.5b), implementat de Mijloace fixe: la validarea bonului de consum, linia pe proiectul unei investitii
/// active sau decontate partial se conteaza pe 231.INV (nu pe cheltuiala) si devine sursa INC-BC. Fara modul (nicio implementare) linia ramane pe cheltuiala.
/// </summary>
public interface IConstructionProjectCheck
{
    /// <summary>Proiectele date care sunt ale unei investitii in curs deschise (stari 1, 2) a firmei.</summary>
    Task<IReadOnlySet<int>> OpenConstructionProjectsAsync(int companyId, IReadOnlyCollection<int> projectIds, CancellationToken ct);
}

/// <summary>
/// O linie de investitie a unui bon de consum validat si nestornat (02.15 M2 3.5, M2.5b): cantitatea de baza si costul inregistrat (deja contat „231.INV = 3xx”),
/// proiectul efectiv (al liniei sau al bonului), centrul de cost si gestiunea.
/// </summary>
public sealed record ConstructionStockIssueLineDto(int DocumentId, string Number, DateOnly DocumentDate, DateOnly AccountingDate, long LineId, int LineNumber,
    int ItemVariantId, string VariantCode, string ItemName, decimal QtyBase, decimal CostAmount, int? ProjectId, int? CostCenterId, int? WarehouseId,
    string? WarehouseCode);

/// <summary>Liniile de investitie ale bonurilor de consum, citite de Mijloace fixe (coada si adaugarea INC-BC).</summary>
public interface IConstructionStockIssueReader
{
    /// <summary>Liniile marcate ale bonurilor validate si nestornate ale firmei; lineIds sau projectId dat = doar acelea.</summary>
    Task<IReadOnlyList<ConstructionStockIssueLineDto>> ListAsync(int companyId, IReadOnlyCollection<long>? lineIds, int? projectId, CancellationToken ct);
}
