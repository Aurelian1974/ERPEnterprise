using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Contracts;

/// <summary>O pozitie de evidenta creata sau anulata de o dare in folosinta: articolul, primitorul, cantitatea si valoarea (02.15 M6 5).</summary>
public sealed record InUsePositionValue(long InUseRecordId, int ItemId, string ItemName, int? EmployeeId, int? LocationId, int? CostCenterId,
    string? IndividualNumber, decimal Quantity, decimal Value);

/// <summary>
/// Darea in folosinta a obiectelor de inventar (02.15 M6 5, pasul M6.1), la validarea OBF sau la stornarea ei (IsReversal, sumele cu semn opus).
/// Accounting: nota extrabilantiera „8035” debit (componenta InUseValue, partida simpla), numai la darea din bonul de consum; preluarea initiala
/// (OBF-INI) nu are nota, soldul 8035 vine din balanta de deschidere. Consumatori: C2 (nota), C3 (concordanta IN_USE).
/// </summary>
public sealed record ObiectInventarDatInFolosinta(long InUseIssueId, string Number, string TransactionCode, DateOnly DocumentDate, long? SourceStockIssueId,
    bool IsReversal, IReadOnlyList<InUsePositionValue> Positions) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// O pozitie mutata, casata sau lipsa (02.15 M6 5): pozitia sursa si unde era, pozitia noua si primitorul (transfer, restituire), cantitatea si valoarea,
/// starea la restituire (1 bun, 2 uzat, 3 defect).
/// </summary>
public sealed record InUseMovedPosition(long InUseRecordId, long? NewRecordId, int ItemId, string ItemName, string? IndividualNumber, int? FromEmployeeId,
    int? FromLocationId, int? FromCostCenterId, int? ToEmployeeId, int? ToLocationId, int? ToCostCenterId, decimal Quantity, decimal Value,
    byte? Condition);

/// <summary>
/// Transferul (OBT) sau restituirea (OBR) obiectelor de inventar in folosinta (02.15 M6 3.2, 5; pasul M6.3), la validare sau la stornare (IsReversal).
/// Kind: TRANSFER sau RETURN. Soldul 8035 nu se schimba (decizia 5); cu analiticul pe persoana (InUsePersonAnalytics), Accounting muta valoarea pozitiilor
/// care schimba detinatorul de pe analiticul vechi pe cel nou (componenta InUseValue: TRANSFER_OUT „8035” credit, TRANSFER_IN debit, partida simpla;
/// plan 5.1), altfel e null. Consumatori: C2 (nota), M7 (inventarierea pe locuri), 02.11.
/// </summary>
public sealed record ObiectInventarMutat(long InUseOperationId, string Number, string TransactionCode, string Kind, DateOnly DocumentDate, bool IsReversal,
    IReadOnlyList<InUseMovedPosition> Positions) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// Tratamentul unei pozitii lipsa: 1 imputata (angajatul sau tertul, suma fara TVA), 2 neimputabila, 3 acoperita de asigurare. RequiresVatAdjustment:
/// semnalul pentru C4 ca la mijloacele fixe (M5.6): lipsa imputata sau neimputabila poate cere ajustarea TVA dedus la achizitie.
/// </summary>
public sealed record InUseRemovedPosition(long InUseRecordId, int ItemId, string ItemName, string? IndividualNumber, int? EmployeeId, int? LocationId,
    int? CostCenterId, decimal Quantity, decimal Value, byte? Treatment, int? ChargeEmployeeId, int? ChargePartnerId, decimal? ChargeAmount,
    bool RequiresVatAdjustment);

/// <summary>
/// Casarea (OBC-MAN) sau lipsa (OBC-LIP) obiectelor de inventar in folosinta (02.15 M6 3.3, 5; pasul M6.3), la validare sau la stornare (IsReversal,
/// sumele cu semn opus). Kind: WRITE_OFF sau SHORTAGE. Accounting: componenta InUseValue pe „8035” credit (partida simpla) si, la lipsa imputata,
/// componenta InUseCharge („4282 = 7581” catre angajat, „461 = 7581” catre tert), fara TVA si fara cheltuiala noua. Consumatori: C2 (nota), C3, C4.
/// </summary>
public sealed record ObiectInventarScosDinFolosinta(long InUseOperationId, string Number, string TransactionCode, string Kind, DateOnly DocumentDate,
    bool IsReversal, IReadOnlyList<InUseRemovedPosition> Positions) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// Imputarea unui obiect de inventar lipsa (02.15 M6 3.3; pasul M6.3), la validarea OBC-LIP sau la stornarea ei (IsReversal): angajatul sau tertul, suma
/// (fara TVA, ca la mijloacele fixe, M5.6), scadenta si actul. Nota e pe ObiectInventarScosDinFolosinta. Consumatori: 02.11 (retinerea, viitor), M6.6.
/// </summary>
public sealed record ImputareObiectInventarInregistrata(long InUseOperationId, string Number, DateOnly DocumentDate, long InUseRecordId, int ItemId,
    string ItemName, string? IndividualNumber, int? EmployeeId, int? PartnerId, decimal Amount, DateOnly? DueDate, string? DecisionRef, bool IsReversal)
    : IntegrationEvent;

/// <summary>
/// Obiectele de inventar in folosinta unei persoane la o data (02.15 M6 6, pasul M6.5), din jurnalul miscarilor. Folosit de 02.11 HR (fisa angajatului),
/// de „Bunurile mele” si de M7. CompanyId explicit, ca la celelalte interogari din Contracts.
/// </summary>
public interface IInUseQuery
{
    Task<IReadOnlyList<InUsePositionDto>> GetByEmployeeAsync(int companyId, int employeeId, DateOnly date, CancellationToken ct);
}

/// <summary>O pozitie in folosinta: numarul individual, articolul, cantitatea si valoarea unitara, locatia si data darii.</summary>
public sealed record InUsePositionDto(long InUseRecordId, string? IndividualNumber, int ItemId, string ItemName, decimal Quantity, decimal UnitValue,
    int? LocationId, DateOnly IssuedOn);

/// <summary>O pozitie a predarii la plecare: felul (MF/OB), fisa sau pozitia OB, rezolvarea (1 succesor, 2 restituit, 3 ramane pe locatie, 4 lipsa,
/// 5 casat) si documentul care a facut-o.</summary>
public sealed record PredareLaPlecarePozitie(string Kind, long? AssetId, long? InUseRecordId, string Name, decimal Quantity, decimal Value, byte Resolution,
    string DocumentType, long DocumentId);

/// <summary>
/// Predarea la plecare inchisa (02.15 M6 3.5, 5; pasul M6.6): persoana, data plecarii, pozitiile rezolvate si suma de retinut (imputarile din documentele
/// de lipsa ale pozitiilor, fara TVA, ca la M5.6). Consumatori: 02.11 HR (lichidarea, viitor), Finante (creanta, la factura de imputare V5).
/// </summary>
public sealed record PredareLaPlecareInchisa(long EmployeeHandoverId, string Number, int EmployeeId, DateOnly LeaveDate, decimal ChargeTotal,
    IReadOnlyList<PredareLaPlecarePozitie> Positions, decimal? WithholdingAmount = null, byte? WithholdingBasis = null) : IntegrationEvent;

/// <summary>
/// Un bun al tertilor intrat in evidenta, restituit sau anulat (02.15 M6 3.6; pasul M6.7). Kind: 1 chirie sau leasing operational (8031), 2 pastrare,
/// custodie sau comodat (8033); Movement: IN, OUT (restituirea) sau CANCEL (anularea intrarii, suma cu semn opus). Accounting: componenta
/// ThirdPartyRentedIn/Out sau ThirdPartyCustodyIn/Out, in partida simpla. Consumatori: C2 (nota), M7 (inventarierea separata).
/// </summary>
public sealed record BunTertMiscat(long ThirdPartyAssetId, string Reference, string Name, int OwnerPartnerId, byte Kind, string Movement, DateOnly Date,
    decimal Value, int LocationId, int? EmployeeId) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}
