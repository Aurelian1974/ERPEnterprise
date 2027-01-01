namespace Erp.Core.Contracts;

/// <summary>
/// Portul de stoc (02.05, S2 6; decizia 1): Vanzarile, Achizitiile si Productia misca stocul sincron, in tranzactia documentului lor.
/// Definit aici pentru ca acele module sunt sub Stocuri in dependente; implementat de Erp.Inventory. Fara Stocuri licentiat, implementarea
/// implicita accepta totul si nu scrie nimic (IsEnabled = false).
/// </summary>
public interface IStockLedger
{
    bool IsEnabled { get; }

    Task<StockPostingResult> PostAsync(StockPostingRequest request, CancellationToken ct);

    Task<StockPostingResult> ReverseAsync(StockReversalRequest request, CancellationToken ct);

    Task<IReadOnlyList<StockAvailabilityDto>> GetAvailabilityAsync(int companyId, int? depotId, int? warehouseId, IReadOnlyCollection<int> itemVariantIds,
        DateOnly onDate, CancellationToken ct);

    /// <summary>
    /// Costul adaugat sau diferenta de pret dupa receptie (02.05, S3 3.3 si 6): creeaza documentul CA (in ciorna sau validat) si intoarce Id-ul lui;
    /// 0 fara Stocuri licentiat.
    /// </summary>
    Task<int> AdjustInboundCostAsync(InboundCostAdjustmentRequest request, CancellationToken ct);

    /// <summary>
    /// Intoarce corectiile de cost de un fel ale unui document stornat (02.05, S3 3.3): documente CA noi, validate, cu sumele opuse, pe aceleasi intrari.
    /// Fara corectii sau fara Stocuri licentiat nu face nimic.
    /// </summary>
    Task ReverseInboundCostAsync(InboundCostReversalRequest request, CancellationToken ct);

    /// <summary>
    /// Costul de acum, in lei, al intrarilor date prin liniile sursa ale modulului, dupa care se judeca o reducere inainte de documentul CA (02.05, S3 3.3): costul unei
    /// intrari nu poate cobori sub zero. Gol fara Stocuri licentiat; o linie fara intrare nestornata e refuzata.
    /// </summary>
    Task<IReadOnlyDictionary<long, decimal>> InboundCostsAsync(int companyId, string sourceModule, IReadOnlyCollection<long> sourceLineIds, CancellationToken ct);

    /// <summary>Propunerea FEFO de loturi pentru o iesire (02.05, S4 3.5, 6): loturile disponibile, cu durata minima a clientului.</summary>
    Task<IReadOnlyList<LotAllocationDto>> ProposeLotsAsync(LotProposalRequest request, CancellationToken ct);

    /// <summary>Lotul unei variante dupa cod si, optional, termen (S4 6).</summary>
    Task<LotInfoDto?> FindLotAsync(int companyId, int itemVariantId, string lotCode, DateOnly? expiryDate, CancellationToken ct);

    /// <summary>Lotul dupa codul sau id-ul CKU de pe eticheta interna (S4 6).</summary>
    Task<LotInfoDto?> FindCkuAsync(int companyId, string ckuCodeOrUid, CancellationToken ct);

    /// <summary>Seria unei variante dupa numar (S4 6).</summary>
    Task<SerialInfoDto?> FindSerialAsync(int itemVariantId, string serialNo, CancellationToken ct);

    /// <summary>Bucatile gasite dupa serie sau dupa un identificator (IMEI, MAC, VIN), optional doar pe un tip (S4 3.4, 6).</summary>
    Task<IReadOnlyList<SerialInfoDto>> FindSerialByIdentifierAsync(string value, string? identifierTypeCode, CancellationToken ct);

    /// <summary>
    /// Rezervarea unei linii (02.05, S5 3.2, 6), in tranzactia documentului apelantului: o creeaza sau o ajusteaza la cantitatea totala a liniei.
    /// Rezervarea ferma blocheaza cat e disponibil, restul ramane in asteptare (sau, fara AllowWaiting, e refuzat: INV_RESERVATION_EXCEEDS_AVAILABLE).
    /// </summary>
    Task<ReservationResult> ReserveAsync(ReservationRequest request, CancellationToken ct);

    /// <summary>Eliberarea rezervarilor unei linii (anulare, reducere, manual, expirare); idempotenta pentru rezervarile deja inchise (S5 6).</summary>
    Task ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, CancellationToken ct);

    /// <summary>
    /// Disponibilul proiectat pe zile (02.05, S5 3.4, 6): disponibilul de azi plus intrarile asteptate minus cererile in asteptare si rezervarile
    /// provizorii, cumulat zi de zi de la <paramref name="from"/>; Vanzarile iau termenul propus din prima zi care acopera cantitatea.
    /// </summary>
    Task<IReadOnlyList<ProjectedAvailabilityDto>> GetProjectedAvailabilityAsync(int companyId, int? depotId, int warehouseId, int itemVariantId, DateOnly from,
        int days, CancellationToken ct);
}

/// <summary>O zi a disponibilului proiectat: intrarile si iesirile asteptate in ziua respectiva si proiectatul la sfarsitul ei.</summary>
public sealed record ProjectedAvailabilityDto(DateOnly Day, decimal Incoming, decimal Outgoing, decimal Projected);

/// <summary>Felul rezervarii (02.05, S5 3.2): ferma blocheaza cantitatea; provizorie apare doar in disponibilul proiectat.</summary>
public enum ReservationKind : byte
{
    Firm = 1,
    Tentative = 2,
}

/// <summary>Starea rezervarii (02.05, S5 3.2).</summary>
public enum ReservationStatus : byte
{
    Active = 1,
    Waiting = 2,
    PartiallyDelivered = 3,
    Delivered = 4,
    Expired = 5,
    Cancelled = 6,
    Uncovered = 7,
}

public enum ReleaseReason : byte
{
    LineCancelled = 1,
    LineReduced = 2,
    Manual = 3,
    Expired = 4,
}

/// <summary>
/// Cererea de rezervare a unei linii: sursa, cheia (lotul sau seria doar la rezervarea specifica), cantitatea totala a liniei in UM de baza,
/// clientul si data ceruta; prioritatea (1–9) si expirarea, implicit din regula clientului sau din setarile firmei.
/// </summary>
public sealed record ReservationRequest(int CompanyId, string SourceModule, string SourceDocumentType, long SourceDocumentId, long SourceLineId,
    int? DepotId, int WarehouseId, int ItemVariantId, int? LotId, int? SerialId, decimal QtyBase, ReservationKind Kind, int? PartnerId, DateOnly RequiredDate,
    byte? Priority, DateTime? ExpiresAt, bool AllowWaiting);

/// <summary>Rezultatul rezervarii: cantitatea blocata acum (nelivrata), cea in asteptare si starea.</summary>
public sealed record ReservationResult(long ReservationId, decimal QtyReserved, decimal QtyWaiting, ReservationStatus Status);

/// <summary>Cererea de propunere a loturilor: cheia, cantitatea, clientul (durata minima) si data livrarii.</summary>
public sealed record LotProposalRequest(int CompanyId, int WarehouseId, int? DepotId, int ItemVariantId, decimal QtyBase, int? CustomerPartnerId,
    DateOnly DeliveryDate, long? ExcludeReservationsOfSourceLineId);

/// <summary>O parte a propunerii: lotul, cantitatea propusa, zilele ramase si daca e prima alegere FEFO.</summary>
public sealed record LotAllocationDto(int LotId, string CkuCode, string LotCode, DateOnly? ExpiryDate, decimal QtyBase, int DaysLeft, bool IsFirstChoice);

/// <summary>Un lot (CKU) gasit dupa cod sau eticheta.</summary>
public sealed record LotInfoDto(int LotId, Guid CkuUid, string CkuCode, string LotCode, string? SupplierLotCode, DateOnly? ExpiryDate, LotStatus Status);

public enum InboundCostSourceKind : byte
{
    ServiceInvoice = 1,
    InvoicePriceDifference = 2,
    RebateAfterReceipt = 3,
}

public enum AllocationBasis : byte
{
    Value = 1,
    Quantity = 2,
    Weight = 3,
    Volume = 4,
    Manual = 5,
}

/// <summary>Cererea de cost adaugat: suma fara TVA in RON (negativa la reducere), baza de repartizare si liniile de receptie vizate.</summary>
public sealed record InboundCostAdjustmentRequest(int CompanyId, InboundCostSourceKind Kind, long SupplierInvoiceId, DateOnly AccountingDate, decimal AmountRon,
    AllocationBasis Basis, IReadOnlyList<InboundCostTarget> Targets, bool ValidateImmediately);

/// <summary>Corectiile documentului <c>SupplierInvoiceId</c>, de intors la data contabila data; documentele CA noi sunt ale stornarii, <c>ReversalInvoiceId</c>.</summary>
public sealed record InboundCostReversalRequest(int CompanyId, InboundCostSourceKind Kind, long SupplierInvoiceId, long ReversalInvoiceId, DateOnly AccountingDate);

/// <summary>O linie de receptie vizata: modulul si linia sursa a miscarii de intrare; suma, doar la repartizarea manuala.</summary>
public sealed record InboundCostTarget(string SourceModule, long SourceLineId, decimal? ManualAmountRon);

/// <summary>
/// Un set de miscari dintr-un document sursa. IsExternalFact = fapt deja petrecut in afara ERP (bon POS): se accepta mereu, cu marcajul de
/// stoc negativ fortat.
/// </summary>
public sealed record StockPostingRequest(int CompanyId, string SourceModule, string SourceDocumentType, long SourceDocumentId, string SourceDocumentNumber,
    DateOnly MovementDate, DateOnly AccountingDate, int? PartnerId, bool IsExternalFact, IReadOnlyList<StockMovementRequest> Lines);

/// <summary>O miscare ceruta: cantitatea cu semn, in UM de baza; InboundUnitCost doar la intrarile cu cost din sursa (pretul de receptie).</summary>
public sealed record StockMovementRequest(long SourceLineId, byte SourceRole, string MovementTypeCode, int? DepotId, int WarehouseId, int ItemVariantId,
    decimal QtyBase, decimal? InboundUnitCost, int? LotId, string? NewLotCode, DateOnly? ExpiryDate, int? SerialId, int? CostCenterId, int? ProjectId,
    int? ReasonId)
{
    /// <summary>
    /// Valoarea in lei (pozitiva) a miscarii cu InboundUnitCost dat, cand documentul o stie: intrarea (linia NIR-ului) si returul la furnizor (valoarea cu care a intrat marfa).
    /// Se posteaza intocmai, impartita dupa cantitate cand iesirea fara lot ia din mai multe loturi; fara ea, valoarea e cantitatea × InboundUnitCost, rotunjita.
    /// </summary>
    public decimal? InboundAmount { get; init; }

    /// <summary>Lotul dat prin eticheta interna (CkuUid), alternativa la LotId (S4 6).</summary>
    public Guid? CkuUid { get; init; }

    /// <summary>La intrarea unui lot nou: codul de pe ambalajul furnizorului, data fabricatiei, tara de origine (ISO 3166-1).</summary>
    public string? SupplierLotCode { get; init; }

    public DateOnly? ProductionDate { get; init; }

    public string? CountryOfOriginCode { get; init; }

    /// <summary>Confirmarea unui lot nou cu un cod existent si alt termen (S4 3.2, 54452).</summary>
    public bool ConfirmNewExpiry { get; init; }

    /// <summary>Motivul alegerii altui lot decat primul propus FEFO (S4 3.5): 1 cererea clientului, 2 lot deja pregatit, 3 altul.</summary>
    public byte? LotOverrideReason { get; init; }

    /// <summary>Seria bucatii (S4 3.4): numarul citit (la intrare sau, cu citire doar la iesire, la iesire) si identificatorii ei (IMEI, MAC, VIN).</summary>
    public string? NewSerialNo { get; init; }

    public IReadOnlyList<SerialIdentifierValue>? SerialIdentifiers { get; init; }

    /// <summary>Livrarea consuma rezervarea ferma a acestei linii sursa (de exemplu linia comenzii), din acelasi modul (S5 3.2, 6).</summary>
    public long? ConsumesReservationOfSourceLineId { get; init; }
}

/// <summary>Un identificator al bucatii: tipul (IMEI, MAC, VIN...) si valoarea.</summary>
public sealed record SerialIdentifierValue(string TypeCode, string Value);

/// <summary>Starea unei serii (02.05, S4 3.4).</summary>
public enum SerialStatus : byte
{
    InStock = 1,
    InTransit = 2,
    Sold = 3,
    ReturnedByCustomer = 4,
    Scrapped = 5,
    Blocked = 6,
}

/// <summary>O serie gasita dupa numar sau dupa un identificator.</summary>
public sealed record SerialInfoDto(int SerialId, string SerialNo, int ItemVariantId, int CompanyId, SerialStatus Status, int? WarehouseId, DateOnly? WarrantyUntil);

/// <summary>Starea unui lot (02.05, S4 3.3).</summary>
public enum LotStatus : byte
{
    Available = 1,
    Quarantine = 2,
    Blocked = 3,
    Expired = 4,
    Recalled = 5,
}

/// <summary>Stornarea miscarilor unui document sursa (toate sau doar liniile date), la data ceruta.</summary>
public sealed record StockReversalRequest(int CompanyId, string SourceModule, long SourceDocumentId, IReadOnlyCollection<long>? SourceLineIds,
    DateOnly MovementDate, string ReversalDocumentType, long ReversalDocumentId, string ReversalDocumentNumber)
{
    /// <summary>
    /// Tipul documentului sursa al miscarilor de stornat; fara el se aleg miscarile oricarui document al modulului cu acelasi Id (un NIR si un retur al aceluiasi modul pot
    /// avea acelasi Id).
    /// </summary>
    public string? SourceDocumentType { get; init; }
}

public sealed record PostedMovementDto(long MovementId, long SourceLineId, decimal QtyBase, decimal UnitCost, decimal CostAmount, bool IsForcedNegative, int? LotId = null,
    int? SerialId = null);

public sealed record StockPostingResult(IReadOnlyList<PostedMovementDto> Movements);

/// <summary>
/// Disponibilul unei chei (S2 6, completat de S5 3.1): stocul la data ceruta, rezervatul ferm, disponibilul (in stoc − nedisponibil − rezervat),
/// nedisponibilul (loturi si gestiuni neutilizabile), cererile in asteptare si marfa in tranzit spre gestiune.
/// </summary>
public sealed record StockAvailabilityDto(int ItemVariantId, int WarehouseId, int? DepotId, decimal OnHand, decimal Reserved, decimal Available,
    decimal Unavailable = 0, decimal Waiting = 0, decimal InTransitIn = 0);

/// <summary>Portul fara Stocuri licentiat: nu scrie nimic si nu refuza nimic.</summary>
public sealed class NoStockLedger : IStockLedger
{
    public bool IsEnabled => false;

    public Task<StockPostingResult> PostAsync(StockPostingRequest request, CancellationToken ct) => Task.FromResult(new StockPostingResult([]));

    public Task<StockPostingResult> ReverseAsync(StockReversalRequest request, CancellationToken ct) => Task.FromResult(new StockPostingResult([]));

    public Task<IReadOnlyList<StockAvailabilityDto>> GetAvailabilityAsync(int companyId, int? depotId, int? warehouseId,
        IReadOnlyCollection<int> itemVariantIds, DateOnly onDate, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StockAvailabilityDto>>([]);

    public Task<int> AdjustInboundCostAsync(InboundCostAdjustmentRequest request, CancellationToken ct) => Task.FromResult(0);

    public Task ReverseInboundCostAsync(InboundCostReversalRequest request, CancellationToken ct) => Task.CompletedTask;

    public Task<IReadOnlyDictionary<long, decimal>> InboundCostsAsync(int companyId, string sourceModule, IReadOnlyCollection<long> sourceLineIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<long, decimal>>(new Dictionary<long, decimal>());

    public Task<IReadOnlyList<LotAllocationDto>> ProposeLotsAsync(LotProposalRequest request, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LotAllocationDto>>([]);

    public Task<LotInfoDto?> FindLotAsync(int companyId, int itemVariantId, string lotCode, DateOnly? expiryDate, CancellationToken ct) =>
        Task.FromResult<LotInfoDto?>(null);

    public Task<LotInfoDto?> FindCkuAsync(int companyId, string ckuCodeOrUid, CancellationToken ct) => Task.FromResult<LotInfoDto?>(null);

    public Task<SerialInfoDto?> FindSerialAsync(int itemVariantId, string serialNo, CancellationToken ct) => Task.FromResult<SerialInfoDto?>(null);

    public Task<IReadOnlyList<SerialInfoDto>> FindSerialByIdentifierAsync(string value, string? identifierTypeCode, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SerialInfoDto>>([]);

    public Task<ReservationResult> ReserveAsync(ReservationRequest request, CancellationToken ct) =>
        Task.FromResult(new ReservationResult(0, 0, 0, ReservationStatus.Active));

    public Task ReleaseAsync(int companyId, string sourceModule, long sourceLineId, ReleaseReason reason, CancellationToken ct) => Task.CompletedTask;

    public Task<IReadOnlyList<ProjectedAvailabilityDto>> GetProjectedAvailabilityAsync(int companyId, int? depotId, int warehouseId, int itemVariantId,
        DateOnly from, int days, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProjectedAvailabilityDto>>([]);
}
