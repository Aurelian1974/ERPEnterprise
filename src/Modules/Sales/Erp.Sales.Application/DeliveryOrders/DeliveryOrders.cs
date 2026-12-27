using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.DeliveryOrders;

// Vanzari V4.2 (02.03, V4 3.1, 4.1): dispozitia de livrare (DL-CV) din comenzile confirmate ale unei gestiuni, lansarea cu loturile fixate prin rezervari
// specifice, pregatirea cu diferentele motivate si avizele AV-DL, cate unul pe client si punct de livrare.

public sealed record DeliveryOrderRow(long Id, string Number, DateOnly DocDate, int WarehouseId, DateOnly PlannedDate, long? DeliveryPlanId,
    int? AssignedToUserId, string? AssignedToName, byte Priority, DeliveryOrderStatus Status, bool NeedsRework, bool OrderChanged, decimal GrossWeightKg,
    int LineCount, int CustomerCount, decimal QtyRequested, decimal QtyPicked);

public sealed record DeliveryOrderHeaderDto(long Id, string Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, int WarehouseId,
    int? DepotId, DateOnly PlannedDate, long? DeliveryPlanId, string? DeliveryPlanNumber, int? AssignedToUserId, string? AssignedToName, byte Priority,
    DeliveryOrderStatus Status, short? PackagesCount, short? PalletsCount, decimal GrossWeightKg, decimal? VolumeM3, string? NoteToWarehouse, bool NeedsRework,
    bool OrderChanged, DateTime? ReleasedAt, DateTime? CompletedAt, DateTime CreatedAt, int CreatedBy, string CreatedByName, byte[] RowVersion);

/// <summary>Linia dispozitiei: linia comenzii, clientul si punctul, cerutul, pregatitul, motivul diferentei si ce a ajuns pe avize (validate sau in ciorna).</summary>
public sealed record DeliveryOrderLineDto(long Id, short LineNo, long SalesOrderLineId, long SalesOrderId, string? SalesOrderNumber, int PartnerId,
    string PartnerName, int? DeliveryPointId, int ItemVariantId, string VariantCode, string VariantName, bool IsStockable, string UomCode,
    decimal QtyRequested, decimal QtyPicked, int? DifferenceReasonId, short? MinShelfLifeDays, decimal GrossWeightKg, decimal DeliveredQtyBase,
    decimal DraftNoteQtyBase)
{
    /// <summary>Ce s-a pregatit si n-a ajuns inca pe un aviz.</summary>
    public decimal ToDeliverQtyBase => Math.Max(0m, QtyPicked - DeliveredQtyBase - DraftNoteQtyBase);
}

/// <summary>Alegerea pe lot: propunerea FEFO de la lansare si cantitatea pregatita (goala pana la inregistrare), motivul altui lot si ce s-a livrat din ea.</summary>
public sealed record DeliveryOrderPickDto(long Id, long LineId, int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyProposed,
    decimal? QtyPicked, byte? LotOverrideReason, int? PickedBy, DateTime? PickedAt, decimal DeliveredQtyBase)
{
    /// <summary>Cantitatea tinuta pe lot: cea pregatita sau, inainte de inregistrare, cea propusa.</summary>
    public decimal HeldQtyBase => QtyPicked ?? QtyProposed;
}

public sealed record DeliveryOrderDetail(DeliveryOrderHeaderDto Header, IReadOnlyList<DeliveryOrderLineDto> Lines, IReadOnlyList<DeliveryOrderPickDto> Picks);

// ---------- Ce scrie aplicatia ----------

public sealed record DeliveryOrderSave(long? Id, int TransactionTypeId, string? Number, DateOnly DocDate, int WarehouseId, int? DepotId, DateOnly PlannedDate,
    long? DeliveryPlanId, int? AssignedToUserId, byte Priority, short? PackagesCount, short? PalletsCount, decimal? GrossWeightKg, decimal? VolumeM3,
    string? NoteToWarehouse);

public sealed record DeliveryOrderLineSave(short LineNo, long SalesOrderLineId, int PartnerId, int? DeliveryPointId, int ItemVariantId, decimal QtyRequested,
    short? MinShelfLifeDays, decimal GrossWeightKg);

public sealed record DeliveryOrderWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<short, long> LineIds);

public sealed record DeliveryPickLineWrite(long LineId, int? DifferenceReasonId);

public sealed record DeliveryPickWrite(long LineId, int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyProposed, decimal? QtyPicked,
    byte? LotOverrideReason);

public sealed record DeliveryPickRow(long Id, long LineId, int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyProposed,
    decimal? QtyPicked);

/// <summary>O linie de comanda inchisa pe rest (motivul diferentei sau sub pragul de inchidere automata).</summary>
public sealed record OrderLineRestClose(long LineId, int ReasonId);

/// <summary>Accesul la date al dispozitiilor (sales.usp_DeliveryOrder_*).</summary>
public interface IDeliveryOrderStore
{
    Task<IReadOnlyList<DeliveryOrderRow>> ListAsync(int companyId, GetDeliveryOrders query, CancellationToken ct);

    Task<DeliveryOrderDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Antetul si, doar in ciorna, liniile (null = liniile raman).</summary>
    Task<DeliveryOrderWritten> SaveAsync(int companyId, DeliveryOrderSave save, IReadOnlyList<DeliveryOrderLineSave>? lines, byte[]? rowVersion, int userId,
        CancellationToken ct);

    Task<byte[]> SetStatusAsync(int companyId, long id, IReadOnlyCollection<DeliveryOrderStatus> from, DeliveryOrderStatus to, byte[]? rowVersion, int userId,
        CancellationToken ct);

    /// <summary>Rescrie alegerile liniilor date; versiunea diferita e refuzata (52017), null numai la propunerea de la lansare.</summary>
    Task<IReadOnlyList<DeliveryPickRow>> WritePicksAsync(int companyId, long id, IReadOnlyList<DeliveryPickLineWrite> lines,
        IReadOnlyList<DeliveryPickWrite> picks, byte[]? rowVersion, int userId, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Inchide restul liniilor de comanda (V3 4.8) cu motivul dat; intoarce liniile inchise.</summary>
    Task<IReadOnlyList<long>> CloseOrderRestAsync(int companyId, IReadOnlyList<OrderLineRestClose> lines, int userId, CancellationToken ct);

    /// <summary>Marcheaza de refacut dispozitiile deschise (lansate, in pregatire, pregatite) ale alegerilor date; intoarce dispozitiile marcate.</summary>
    Task<IReadOnlyList<long>> MarkReworkAsync(int companyId, IReadOnlyCollection<long> pickIds, int userId, CancellationToken ct);
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderView)]
public sealed record GetDeliveryOrders(DeliveryOrderStatus? Status = null, int? WarehouseId = null, DateOnly? PlannedDate = null, string? Search = null)
    : IQuery<IReadOnlyList<DeliveryOrderRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderView)]
public sealed record GetDeliveryOrder(long Id) : IQuery<DeliveryOrderDetail>;

/// <summary>
/// Dispozitia din comenzi (DL-CV, V4 3.1): liniile alese ale comenzilor confirmate, livrabile, dintr-o singura gestiune (52350) care livreaza prin
/// dispozitie (DeliveryOrderMode 1 sau 2), cu cantitatile in UM de baza, cel mult restul liber (deschis, fara avize in ciorna si fara ce e deja in
/// pregatire). Legaturile PREPARE raman in ciorna pana la lansare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderEdit)]
[Audited("Sales.DeliveryOrder.Generate")]
public sealed record GenerateDeliveryOrder(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, DateOnly? PlannedDate = null,
    int? AssignedToUserId = null, string? NoteToWarehouse = null) : GenerateFromSourcesCommand<SalesDocumentSaved>(TransactionTypeId, Picks);

/// <summary>O linie a dispozitiei in ciorna: linia comenzii si cantitatea in UM de baza.</summary>
public sealed record DeliveryOrderLineInput(long SalesOrderLineId, decimal QtyBase);

/// <summary>
/// Datele de lucru ale dispozitiei (pregatitorul, data, prioritatea, coletele, paletii, masa, volumul, nota), in orice stare deschisa; liniile (optional)
/// doar in ciorna (52351).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderEdit)]
[Audited("Sales.DeliveryOrder.Save")]
public sealed record SaveDeliveryOrder(long Id, DateOnly PlannedDate, int? AssignedToUserId, byte? Priority, short? PackagesCount, short? PalletsCount,
    decimal? GrossWeightKg, decimal? VolumeM3, string? NoteToWarehouse, IReadOnlyList<DeliveryOrderLineInput>? Lines, byte[] RowVersion)
    : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderEdit)]
[Audited("Sales.DeliveryOrder.Delete")]
public sealed record DeleteDeliveryOrder(long Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>
/// Lansarea (V4 3.1, 4.1 pasul 2): comenzile inca livrabile, propunerea FEFO a Stocurilor cu durata minima a clientului (S4) si rezervarea specifica pe
/// fiecare lot propus (S5), in locul blocajului generic al liniei de comanda; DispozitieLivrareLansata.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderRelease)]
[Audited("Sales.DeliveryOrder.Release")]
public sealed record ReleaseDeliveryOrder(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Retragerea in ciorna (din Lansata sau In pregatire): alegerile se sterg, rezervarile redevin generice pe liniile comenzilor.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderRelease)]
[Audited("Sales.DeliveryOrder.Withdraw")]
public sealed record WithdrawDeliveryOrder(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Anularea dispozitiei inainte de orice aviz validat: rezervarile redevin generice, liniile se intorc in restul comenzilor.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderRelease)]
[Audited("Sales.DeliveryOrder.Cancel")]
public sealed record CancelDeliveryOrder(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Cantitatea pregatita pe un lot (alt lot decat cel propus cere motivul, S4 3.5: 1 cererea clientului, 2 lot deja pregatit, 3 altul).</summary>
public sealed record DeliveryPickInput(int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate, decimal QtyPicked, byte? LotOverrideReason);

/// <summary>Pregatirea unei linii: loturile luate si, la diferenta fata de cerut, motivul de tip 8.</summary>
public sealed record DeliveryPickLineInput(long LineId, IReadOnlyList<DeliveryPickInput> Picks, int? DifferenceReasonId);

/// <summary>
/// Inregistreaza cantitatile pregatite pe liniile date (dispozitia trece In pregatire); rezervarea se muta pe lotul luat (V4 decizia 2). Peste cerut, 52352;
/// versiune diferita: 52017 (cantitatile salvate intre timp de alt utilizator nu se suprascriu).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderPick)]
[Audited("Sales.DeliveryOrder.Pick")]
public sealed record RecordDeliveryOrderPick(long Id, IReadOnlyList<DeliveryPickLineInput> Lines, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>
/// Incheie pregatirea (V4 3.1, 4.1 pasul 3-4): fiecare diferenta are motiv (52353); legaturile PREPARE iau cantitatile pregatite; restul liniei ramane pe
/// comanda sau se inchide (ShortPickAction = 2 sau clientul fara livrari partiale). Alegerile neinregistrate se iau ca pregatite integral.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderPick)]
[Audited("Sales.DeliveryOrder.Complete")]
public sealed record CompleteDeliveryOrderPicking(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Redeschide pregatirea (Pregatita -> In pregatire), inainte de primul aviz.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryOrderPick)]
[Audited("Sales.DeliveryOrder.Reopen")]
public sealed record ReopenDeliveryOrder(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>
/// Avizele dispozitiei pregatite (AV-DL, V4 4.1 pasul 5): cate unul pe client si punct de livrare, in ciorna, cu cantitatile pregatite inca neavizate, pe
/// loturile pregatite. Intoarce avizele create.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteEdit)]
[Audited("Sales.DeliveryOrder.GenerateNotes")]
public sealed record GenerateDeliveryNotesFromOrder(long Id, int? TransactionTypeId = null, DateOnly? DocDate = null) : ICommand<IReadOnlyList<long>>;

public sealed class GenerateDeliveryOrderValidator : AbstractValidator<GenerateDeliveryOrder>
{
    public GenerateDeliveryOrderValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de comandă de pregătit.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType == SalesDocumentTypes.Order && p.SourceLineId is not null && p.Qty is > 0m)
            .WithMessage("Dispoziția preia linii de comandă, cu cantitate pozitivă.");
        RuleFor(x => x.NoteToWarehouse).MaximumLength(1000);
    }
}

public sealed class SaveDeliveryOrderValidator : AbstractValidator<SaveDeliveryOrder>
{
    public SaveDeliveryOrderValidator()
    {
        RuleFor(x => x.Priority).InclusiveBetween((byte)1, (byte)9).When(x => x.Priority is not null);
        RuleFor(x => x.PackagesCount).GreaterThanOrEqualTo((short)0).When(x => x.PackagesCount is not null);
        RuleFor(x => x.PalletsCount).GreaterThanOrEqualTo((short)0).When(x => x.PalletsCount is not null);
        RuleFor(x => x.GrossWeightKg).GreaterThanOrEqualTo(0m).When(x => x.GrossWeightKg is not null);
        RuleFor(x => x.VolumeM3).GreaterThanOrEqualTo(0m).When(x => x.VolumeM3 is not null);
        RuleFor(x => x.NoteToWarehouse).MaximumLength(1000);
        RuleFor(x => x.Lines).NotEmpty().When(x => x.Lines is not null).WithMessage("Dispoziția are cel puțin o linie.");
        RuleForEach(x => x.Lines).Must(l => l.QtyBase > 0m).WithMessage("Cantitatea de pregătit trebuie să fie pozitivă.");
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class RecordDeliveryOrderPickValidator : AbstractValidator<RecordDeliveryOrderPick>
{
    public RecordDeliveryOrderPickValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Alegeți liniile pregătite.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleForEach(x => x.Picks).Must(p => p.QtyPicked >= 0m).WithMessage("Cantitatea pregătită nu poate fi negativă.");
            l.RuleForEach(x => x.Picks).Must(p => p.LotOverrideReason is null or >= 1 and <= 3).WithMessage("Motivul altui lot nu este valid.");
        });
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class DeliveryOrderErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Dispoziția de livrare nu există în firmă.");

    public static ErpException Locked(string message) => new(ErpErrorKind.Conflict, "SALES_DO_LOCKED", message);

    public static ErpException WarehouseMixed() => new(ErpErrorKind.Validation, "SALES_DO_WAREHOUSE_MIXED", "Dispoziția ia linii dintr-o singură gestiune.");

    public static ErpException DifferenceReason(string message) => new(ErpErrorKind.Validation, "SALES_PICK_DIFFERENCE_REASON", message);

    public static DocumentRef Ref(long id) => new(SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryOrder, id);
}
