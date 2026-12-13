namespace Erp.Inventory.Contracts;

/// <summary>O linie a intrarii din recuperari: varianta, cantitatea in UM de baza si pretul de valorificare (costul unitar al intrarii).</summary>
public sealed record RecoveredMaterialLine(int ItemVariantId, decimal QtyBase, decimal UnitPrice);

/// <summary>
/// Cererea de intrare din recuperari (02.15 M5 3.3, pasul M5.2): firma, gestiunea, data (a casarii), documentul sursa (numarul casarii, pentru observatii)
/// si liniile. Intrarea se valideaza imediat, in tranzactia apelantului; cand data e in afara limitei de antedatare a utilizatorului (BackdatingDays, fara
/// dreptul Inv.Movement.Backdate) ramane ciorna in asteptare, validata de gestionar la aceeasi data (decizia D2, 02.15 M5.2).
/// </summary>
public sealed record RecoveredMaterialIntakeRequest(int CompanyId, int WarehouseId, DateOnly DocumentDate, string SourceNumber,
    IReadOnlyList<RecoveredMaterialLine> Lines, int? CostCenterId = null);

/// <summary>Intrarea creata: documentul de stoc RC si numarul lui; numarul lipseste cat timp ciorna asteapta validarea gestionarului (decizia D2).</summary>
public sealed record RecoveredMaterialIntake(int StockDocumentId, string? Number);

/// <summary>
/// Portul Stocurilor pentru materialele recuperate la casarea mijloacelor fixe (02.05 S2; 02.15 M5 3.3, pasul M5.2): creeaza si valideaza intrarea NIR-REC
/// (documentul RC, miscarea RECOVERY_IN, nota „3xx = 7588”) si o storneaza odata cu casarea, numai daca materialele sunt inca in gestiune.
/// Ruleaza in tranzactia apelantului (IDbSession comun); drepturile le verifica apelantul.
/// </summary>
public interface IRecoveredMaterialIntakePort
{
    Task<RecoveredMaterialIntake> CreateAsync(RecoveredMaterialIntakeRequest request, CancellationToken ct);

    /// <summary>Stornarea la data data; INV_RECOVERY_ALREADY_ISSUED (409) daca o parte din materiale a iesit din gestiune.</summary>
    Task ReverseAsync(int companyId, int stockDocumentId, DateOnly reversalDate, CancellationToken ct);
}

/// <summary>
/// Validarea ciornei RC in asteptare (decizia D2, 02.15 M5.2): cand gestionarul o valideaza in Stocuri, modulul care a creat-o (Mijloace fixe) isi trece
/// numarul ei, in aceeasi tranzactie. Implementat de Mijloace fixe; fara modul, nimic.
/// </summary>
public interface IRecoveredMaterialConfirmationPort
{
    Task ConfirmedAsync(int companyId, int stockDocumentId, string number, CancellationToken ct);
}
