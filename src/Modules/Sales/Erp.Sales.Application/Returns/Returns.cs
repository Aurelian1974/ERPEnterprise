using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Returns;

// Vanzari V6.1 (02.03, V6 3.1, 3.2, 3.6): returul de la client din aviz (RC-AV) sau fara sursa (RC-MAN), autorizarea, receptia in gestiunea de retur pe
// lotul livrat si la costul iesirii, deciziile de calitate cu miscarile lor de stoc si politica de retur.

public sealed record CustomerReturnRow(long Id, string Number, DateOnly DocDate, string TransactionCode, int PartnerId, string PartnerName, long? DeliveryNoteId,
    string? DeliveryNoteNumber, string ReasonName, CustomerReturnStatus Status, decimal QtyAnnounced, decimal QtyReceived, int PendingLines,
    decimal CostAmountRon, DateTime? ReceivedAt, long? CreditNoteId, string? CreditNoteNumber, DateOnly? ApprovalValidUntil);

public sealed record CustomerReturnHeaderDto(long Id, string Number, DateOnly DocDate, int TransactionTypeId, string TransactionCode, int PartnerId,
    string PartnerName, int? DeliveryPointId, long? DeliveryNoteId, string? DeliveryNoteNumber, DateOnly? DeliveryNoteDate, DateTime? DeliveredAt,
    string? CustomerDocRef, DateOnly? CustomerDocDate, int WarehouseId, int? TargetWarehouseId, int? DepotId, int ReasonId, string ReasonCode, string ReasonName,
    string? ReasonNote, string? ComplaintRef, bool RequiresPickup, int? ReturnPolicyId, bool PolicyOverride, string CurrencyCode, bool QualityCheck,
    CustomerReturnStatus Status, DateTime? ApprovedAt, DateOnly? ApprovalValidUntil, DateTime? ReceivedAt, DateTime? VerifiedAt, DateTime? ClosedAt,
    long? CreditNoteId, string? CreditNoteNumber, SalesInvoiceStatus? CreditNoteStatus, decimal CostAmountRon, string? Notes, DateTime CreatedAt, int CreatedBy,
    string CreatedByName, byte[] RowVersion, bool IsDeposit = false);

/// <summary>Linia returului: cantitatile sunt in UM de baza; UninvoicedQty = partea din restul nefacturat al avizului, CreditQty = ce se crediteaza.</summary>
public sealed record CustomerReturnLineDto(long Id, short LineNo, long? DeliveryNoteLineId, int ItemVariantId, string VariantCode, string VariantName,
    bool IsStockable, int UomId, string UomCode, decimal QtyAnnounced, decimal QtyReceived, int? ReasonId, ReturnDisposition Disposition,
    decimal? DispositionQty, string? DispositionByName, DateTime? DispositionAt, string? DispositionNote, decimal CreditQty, decimal UninvoicedQty,
    decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal? UnitCostRon, decimal? CostAmountRon);

public sealed record CustomerReturnLotDto(long Id, long LineId, long? DeliveryNoteLotId, int? LotId, int? SerialId, string? LotCode, DateOnly? ExpiryDate,
    decimal QtyBase, decimal? UnitCostRon, long? StockMovementId);

public sealed record CustomerReturnDetail(CustomerReturnHeaderDto Header, IReadOnlyList<CustomerReturnLineDto> Lines, IReadOnlyList<CustomerReturnLotDto> Lots);

public sealed record ReturnState(long Id, string Number, CustomerReturnStatus Status, byte[] RowVersion, long? CreditNoteId = null);

/// <summary>Politica de retur (V6 3.6); ReasonIds gol = toate motivele de retur.</summary>
public sealed record ReturnPolicyDto(int Id, string Code, string Name, short MaxDays, bool RequiresApproval, short ApprovalValidDays, decimal RestockingFeePct,
    byte CreditMode, bool IsDefault, bool IsActive, byte[] RowVersion, IReadOnlyList<int> ReasonIds);

/// <summary>Setarile V6 ale firmei.</summary>
public sealed record ReturnSettings(bool ReturnQualityCheck, bool AutoCreditOnReturn, int? CreditNoteSeriesId, short EInvoiceCreditNoteFormat);

// ---------- Ce scrie aplicatia ----------

public sealed record ReturnLineSave(short LineNo, long? DeliveryNoteLineId, int ItemVariantId, int UomId, decimal QtyAnnounced, int? ReasonId, decimal UnitPrice,
    decimal DiscountPct, int VatRateId, decimal VatPercent, decimal? UnitCostRon);

public sealed record ReturnLotSave(short LineNo, long? DeliveryNoteLotId, int? LotId, int? SerialId, decimal QtyBase, decimal? UnitCostRon);

public sealed record ReturnSave(long? Id, int TransactionTypeId, string? Number, string? Prefix, int? Year, DateOnly DocDate, int PartnerId, int? DeliveryPointId,
    long? DeliveryNoteId, string? CustomerDocRef, DateOnly? CustomerDocDate, int WarehouseId, int? TargetWarehouseId, int? DepotId, int ReasonId,
    string? ReasonNote, string? ComplaintRef, bool RequiresPickup, int? ReturnPolicyId, bool PolicyOverride, string CurrencyCode, bool QualityCheck,
    string? Notes);

public sealed record ReturnLotRow(long Id, long LineId, long? DeliveryNoteLotId);

public sealed record ReturnWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<short, long> LineIds, IReadOnlyList<ReturnLotRow> Lots);

public sealed record ReturnReceivedLine(long LineId, decimal QtyReceived);

public sealed record ReturnReceivedLot(long Id, decimal QtyBase);

public sealed record ReturnMovement(long LotRowId, long MovementId, decimal UnitCostRon);

public sealed record ReturnDispositionSave(long LineId, ReturnDisposition Disposition, decimal Qty, string? Note);

/// <summary>Accesul la date al retururilor (sales.usp_Return_*, sales.usp_ReturnPolicy_*).</summary>
public interface ICustomerReturnStore
{
    Task<ReturnWritten> SaveAsync(int companyId, ReturnSave header, IReadOnlyList<ReturnLineSave> lines, IReadOnlyList<ReturnLotSave> lots, byte[]? rowVersion,
        int userId, CancellationToken ct);

    Task<CustomerReturnDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<CustomerReturnRow>> ListAsync(int companyId, GetReturns query, int userId, DateOnly today, CancellationToken ct);

    /// <summary>Autorizarea (action 1, cu valabilitatea) sau anularea (action 2).</summary>
    Task<byte[]> SetStatusAsync(int companyId, long id, byte action, DateOnly? validUntil, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Receptia: cantitatile primite, partea nefacturata a avizului, starea Receptionat; avizul fara rest de facturat se inchide.</summary>
    Task<byte[]> ReceiveAsync(int companyId, long id, IReadOnlyList<ReturnReceivedLine> lines, IReadOnlyList<ReturnReceivedLot> lots, DateOnly today,
        byte[] rowVersion, int userId, CancellationToken ct);

    Task<byte[]> SetMovementsAsync(int companyId, long id, IReadOnlyList<ReturnMovement> movements, CancellationToken ct);

    Task<(byte[] RowVersion, CustomerReturnStatus Status)> DispositionAsync(int companyId, long id, IReadOnlyList<ReturnDispositionSave> lines,
        byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Retine nota de credit a returului verificat sau il inchide.</summary>
    Task<byte[]> SetCreditAsync(int companyId, long id, long? creditNoteId, bool close, int userId, CancellationToken ct);

    /// <summary>Ce s-a returnat deja de pe aviz, fara returul dat: pe linia si pe lotul avizului.</summary>
    Task<(IReadOnlyDictionary<long, decimal> Lines, IReadOnlyDictionary<long, decimal> Lots)> GetNoteStateAsync(int companyId, long deliveryNoteId,
        long? excludeReturnId, CancellationToken ct);

    /// <summary>Politicile firmei sau, cu client, doar politica lui efectiva (client, grupa, implicita).</summary>
    Task<IReadOnlyList<ReturnPolicyDto>> GetPoliciesAsync(int companyId, int? partnerId, CancellationToken ct);

    Task<int> SavePolicyAsync(int companyId, SaveReturnPolicy policy, int userId, CancellationToken ct);

    Task<ReturnSettings> GetSettingsAsync(int companyId, CancellationToken ct);

    Task<ReturnSettingsDto> GetSettingsFormAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveSettingsAsync(int companyId, SaveReturnSettings settings, int userId, CancellationToken ct);
}

/// <summary>Setarile retururilor si ale notelor de credit (V6 3.8), cum le arata ecranul de configurare.</summary>
public sealed record ReturnSettingsDto(bool ReturnQualityCheck, bool AutoCreditOnReturn, int? CreditNoteSeriesId, short EInvoiceCreditNoteFormat,
    short SgrReturnLookbackDays, byte RebateSettlementDay, byte[] RowVersion);

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetReturnSettings : IQuery<ReturnSettingsDto>;

/// <summary>Salveaza setarile retururilor si ale notelor de credit. Valori in afara listelor: 52011; versiune diferita: 52017.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.ReturnSettings.Save")]
public sealed record SaveReturnSettings(bool ReturnQualityCheck, bool AutoCreditOnReturn, int? CreditNoteSeriesId, short EInvoiceCreditNoteFormat,
    short SgrReturnLookbackDays, byte RebateSettlementDay, byte[] RowVersion) : ICommand<SalesSaved>;

internal sealed class SaveReturnSettingsValidator : AbstractValidator<SaveReturnSettings>
{
    public SaveReturnSettingsValidator()
    {
        RuleFor(x => x.EInvoiceCreditNoteFormat).Must(v => v is 380 or 381).WithMessage("Formatul e-Factura al notei de credit este 381 sau 380.");
        RuleFor(x => x.SgrReturnLookbackDays).InclusiveBetween((short)1, (short)3650);
        RuleFor(x => x.RebateSettlementDay).InclusiveBetween((byte)1, (byte)28);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetReturnSettingsHandler(Settings.ISalesSettingsStore settings, ICustomerReturnStore store, ICurrentContext context)
    : IQueryHandler<GetReturnSettings, ReturnSettingsDto>
{
    public async Task<ReturnSettingsDto> Handle(GetReturnSettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetSettingsFormAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveReturnSettingsHandler(ICustomerReturnStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveReturnSettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveReturnSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetSettingsFormAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveSettingsAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.SalesSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnView)]
public sealed record GetReturns(CustomerReturnStatus? Status = null, int? PartnerId = null, string? Search = null, DateOnly? From = null, DateOnly? To = null,
    bool Pending = false) : IQuery<IReadOnlyList<CustomerReturnRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnView)]
public sealed record GetReturn(long Id) : IQuery<CustomerReturnDetail>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnView)]
public sealed record GetReturnPolicies(int? PartnerId = null) : IQuery<IReadOnlyList<ReturnPolicyDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.ReturnPolicy.Save")]
public sealed record SaveReturnPolicy(int? Id, string Code, string Name, short MaxDays, bool RequiresApproval, short ApprovalValidDays, decimal RestockingFeePct,
    byte CreditMode, bool IsDefault, bool IsActive, IReadOnlyList<int>? ReasonIds, byte[]? RowVersion) : ICommand<int>;

/// <summary>Un lot returnat: lotul avizului (DeliveryNoteLotId) sau, la returul fara sursa, lotul din stoc.</summary>
public sealed record ReturnLotInput(long? DeliveryNoteLotId, int? LotId, decimal QtyBase);

/// <summary>
/// O linie a returului, in UM de baza: din aviz (DeliveryNoteLineId; pretul, cota si loturile vin din aviz, loturile se propun in ordinea livrarii) sau
/// fara sursa (articolul, pretul, cota si costul de intrare).
/// </summary>
public sealed record ReturnLineInput(long? DeliveryNoteLineId, int? ItemVariantId, decimal Qty, int? ReasonId = null, decimal? UnitPrice = null,
    int? VatRateId = null, decimal? UnitCostRon = null, IReadOnlyList<ReturnLotInput>? Lots = null);

/// <summary>
/// Salveaza returul in ciorna (V6 3.1). Din aviz (RC-AV): avizul validat al clientului (52700), cantitatea in restul de returnat (52701), loturile livrate
/// (52705), politica de retur a clientului — termenul (52703) si motivele (52704), cu exceptie pe dreptul Sales.Return.PolicyOverride. Fara sursa
/// (RC-MAN): dreptul Sales.Return.WithoutSource si motivul scris (52702). Marfa intra in gestiunea de retur a gestiunii de livrare. Ambalajele SGR
/// (RC-SGR, IsDeposit, V6 3.7): articole de garantie (Item.DepositItemId), fara TVA, la pretul de lista al clientului, in gestiunea de ambalaje SGR aleasa;
/// cel mult cate i s-au livrat clientului in ultimele SgrReturnLookbackDays zile (52740). Numarul se aloca la prima salvare. Returul receptionat nu se mai
/// modifica (52710).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnEdit)]
[Audited("Sales.Return.Save")]
public sealed record SaveReturn(long? Id, DateOnly DocDate, int PartnerId, long? DeliveryNoteId, int ReasonId, string? ReasonNote, string? CustomerDocRef,
    DateOnly? CustomerDocDate, string? ComplaintRef, bool RequiresPickup, int? WarehouseId, string? Notes, IReadOnlyList<ReturnLineInput> Lines,
    byte[]? RowVersion, bool IsDeposit = false) : ICommand<SalesDocumentSaved>;

/// <summary>Autorizeaza returul (Ciorna -> Aprobat), valabil cat spune politica clientului (V6 3.1, 3.6).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnApprove)]
[Audited("Sales.Return.Approve")]
public sealed record ApproveReturn(long Id, byte[] RowVersion) : ICommand<ReturnState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnEdit)]
[Audited("Sales.Return.Cancel")]
public sealed record CancelReturn(long Id, byte[] RowVersion) : ICommand<ReturnState>;

/// <summary>Cantitatea primita pe o linie (lipsa = cea anuntata) si, optional, pe loturile ei.</summary>
public sealed record ReturnReceiptInput(long LineId, decimal QtyReceived, IReadOnlyList<ReturnReceivedLot>? Lots = null);

/// <summary>
/// Receptia returului intr-o singura tranzactie (V6 3.2): cantitatile primite (cel mult cele anuntate, 52701), autorizarea valabila (52706), intrarea in
/// gestiunea de retur pe lotul livrat si la costul iesirii (RETURN_FROM_CUSTOMER), legaturile RETURN active, partea nefacturata a avizului scazuta din
/// restul lui de facturat (regula 6) si ReturClientReceptionat. Fara verificare de calitate (setare), liniile se repun direct in stoc.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnReceive)]
[Audited("Sales.Return.Receive")]
public sealed record ReceiveReturn(long Id, IReadOnlyList<ReturnReceiptInput>? Lines, byte[] RowVersion) : ICommand<ReturnState>;

public sealed record ReturnDispositionInput(long LineId, ReturnDisposition Disposition, string? Note = null);

/// <summary>
/// Deciziile de calitate pe liniile returului receptionat (V6 3.2): repunerea in stoc (transfer din gestiunea de retur in cea vandabila), casarea
/// (descarcare din gestiunea de retur), returul la furnizor si reparatia (marfa ramane in gestiunea de retur; ReturClientDecizie anunta Achizitiile si
/// Service-ul). Cand toate liniile au decizie, returul trece in Verificat; cel fara nimic de creditat se inchide, iar celui de creditat i se propune nota
/// de credit (setarea AutoCreditOnReturn).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ReturnDisposition)]
[Audited("Sales.Return.Disposition")]
public sealed record RecordReturnDisposition(long Id, IReadOnlyList<ReturnDispositionInput> Lines, byte[] RowVersion) : ICommand<ReturnState>;

public sealed class SaveReturnValidator : AbstractValidator<SaveReturn>
{
    public SaveReturnValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.ReasonId).GreaterThan(0).WithMessage("Alegeți motivul returului.");
        RuleFor(x => x.ReasonNote).MaximumLength(500);
        RuleFor(x => x.CustomerDocRef).MaximumLength(50);
        RuleFor(x => x.ComplaintRef).MaximumLength(50);
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Returul are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea returnată trebuie să fie pozitivă.");
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).When(x => x.UnitPrice is not null);
            l.RuleFor(x => x.UnitCostRon).GreaterThanOrEqualTo(0m).When(x => x.UnitCostRon is not null);
            l.RuleFor(x => x).Must(x => x.DeliveryNoteLineId is not null || x.ItemVariantId is not null)
                .WithMessage("Linia are o linie de aviz sau un articol.");
            l.RuleForEach(x => x.Lots).ChildRules(t => t.RuleFor(x => x.QtyBase).GreaterThan(0m));
        });
        RuleFor(x => x.WarehouseId).NotNull().When(x => x.DeliveryNoteId is null).WithMessage("Returul fără aviz are gestiunea în care revine marfa.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class SaveReturnPolicyValidator : AbstractValidator<SaveReturnPolicy>
{
    public SaveReturnPolicyValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.MaxDays).InclusiveBetween((short)0, (short)3650);
        RuleFor(x => x.ApprovalValidDays).InclusiveBetween((short)1, (short)365);
        RuleFor(x => x.RestockingFeePct).InclusiveBetween(0m, 100m);
        RuleFor(x => x.CreditMode).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class RecordReturnDispositionValidator : AbstractValidator<RecordReturnDisposition>
{
    public RecordReturnDispositionValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Alegeți cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Disposition).Must(d => d is >= ReturnDisposition.Restock and <= ReturnDisposition.Repair).WithMessage("Alegeți decizia liniei.");
            l.RuleFor(x => x.Note).MaximumLength(300);
        });
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal static class ReturnErrors
{
    public const string FromDeliveryNoteBehavior = "Return.FromDeliveryNote";
    public const string ManualBehavior = "Return.Manual";
    public const string DepositBehavior = "Return.Deposit";

    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Returul nu există sau nu este în portofoliul dumneavoastră.");

    public static ErpException Locked() => new(ErpErrorKind.Conflict, "SALES_RET_LOCKED", "Returul recepționat nu se mai modifică.");

    public static DocumentRef Ref(long id) => new(SalesDocumentTypes.Module, SalesDocumentTypes.CustomerReturn, id);
}
