using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Invoices;

// Vanzari V5.1 (02.03, V5 3.1, 3.2, 3.4): factura din avize (FV-AV), din comanda (FV-CV, liniile nestocabile), fara sursa (FV-MAN) si cu livrare (FV-LIV,
// cu avizul intern), rezumatul TVA, scadentele, validarea cu numarul fiscal si FacturaEmisa cu blocul de contare.

public sealed record SalesInvoiceRow(long Id, string? Number, DateOnly DocDate, string TransactionCode, SalesInvoiceKind InvoiceKind, int PartnerId,
    string PartnerName, string CurrencyCode, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal AmountDue, decimal TotalAmountRon,
    DateOnly DueDate, SalesInvoiceStatus Status, SalesEInvoiceStatus EInvoiceStatus, DateOnly? EInvoiceDeadline, bool IsReversal = false,
    SalesCreditKind? CreditKind = null, SalesCreditApprovalStatus? ApprovalStatus = null, string? ReversedInvoiceNumber = null, string? ReasonName = null);

public sealed record SalesInvoiceHeaderDto(long Id, string? Number, DateOnly DocDate, DateOnly? TaxPointDate, int TransactionTypeId, string TransactionCode,
    string Behavior, SalesInvoiceKind InvoiceKind, int PartnerId, string PartnerName, string? PartnerFiscalCode, int? PayerPartnerId, int? DeliveryPointId,
    int? WarehouseId, long? InternalDeliveryNoteId, string CurrencyCode, decimal ExchangeRate, DateOnly? ExchangeRateDate, bool VatOnCollection,
    int? PaymentMethodId, short PaymentTermDays, int? PaymentScheduleTemplateId, DateOnly DueDate, string? CustomerOrderRef, string? ContractRef,
    string? BuyerReference, int? SalesAgentId, int? CostCenterId, int? ProjectId, decimal NetAmount, decimal VatAmount, decimal TotalAmount,
    decimal AdvanceSettledAmount, decimal AmountDue, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal CostAmountRon,
    SalesEInvoiceStatus EInvoiceStatus, DateOnly? EInvoiceDeadline, SalesInvoiceStatus Status, string? Notes, string? LegalMentions, DateTime CreatedAt,
    string CreatedByName, DateTime? ValidatedAt, byte[] RowVersion, long? BillingPlanId = null, DateOnly? BillingPeriodFrom = null,
    DateOnly? BillingPeriodTo = null, long? AdvanceOrderId = null, long? ConsignmentReportId = null, DateTime? EmailedAt = null, string? EmailTo = null,
    bool IsReversal = false, SalesCreditKind? CreditKind = null, long? ReversedInvoiceId = null, string? ReversedInvoiceNumber = null, int? ReasonId = null,
    string? ReasonName = null, string? ReasonNote = null, long? CustomerReturnId = null, string? CustomerReturnNumber = null,
    DateOnly? CreditPeriodFrom = null, DateOnly? CreditPeriodTo = null, long? ReplacesInvoiceId = null, string? ReplacesInvoiceNumber = null,
    SalesCreditApprovalStatus? ApprovalStatus = null, byte? RequiredApprovalLevel = null, decimal CreditedAmount = 0m);

/// <summary>Linia facturii cu sursa (avizul si numarul lui, comanda), valorile, categoria si motivul de TVA, costul.</summary>
public sealed record SalesInvoiceLineDto(long Id, short LineNo, SalesInvoiceLineSource SourceKind, long? DeliveryNoteLineId, long? DeliveryNoteId,
    string? DeliveryNoteNumber, long? SalesOrderLineId, long? SalesOrderId, string? SalesOrderNumber, int? ItemVariantId, string? VariantCode, string? Description,
    bool IsStockable, int UomId, string UomCode, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId,
    decimal VatPercent, string VatCategoryCode, int? VatExemptionReasonId, string? VatExemptionReasonCode, decimal NetAmount, decimal VatAmount,
    decimal NetAmountRon, decimal VatAmountRon, string? CustomerItemCode, string? CnCode, DateOnly? DeliveryDate, decimal? UnitCostRon, decimal? CostAmountRon,
    string? ServiceText, int? DeliveryPointId, long? BillingPlanLineId = null, long? ConsignmentReportLineId = null, long? AdvanceInvoiceId = null,
    string? AdvanceInvoiceNumber = null, long? OriginalInvoiceLineId = null, long? OriginalInvoiceId = null, string? OriginalInvoiceNumber = null,
    long? ReturnLineId = null, long? AssetId = null, string? AssetInventoryNumber = null);

public sealed record SalesInvoiceVatDto(string VatCategoryCode, decimal VatRate, decimal TaxableAmount, decimal VatAmount, decimal TaxableAmountRon,
    decimal VatAmountRon, string? ExemptionReasonCode, string? ExemptionReasonText);

public sealed record SalesInvoiceDueDto(byte Seq, DateOnly DueDate, decimal Amount);

public sealed record SalesInvoiceDetail(SalesInvoiceHeaderDto Header, IReadOnlyList<SalesInvoiceLineDto> Lines, IReadOnlyList<SalesInvoiceVatDto> Vat,
    IReadOnlyList<SalesInvoiceDueDto> DueDates);

/// <summary>Starea facturii dupa validare, cu avertizarile care nu blocheaza (termenul peste prag, creditul in avertizare).</summary>
public sealed record InvoiceState(long Id, string? Number, SalesInvoiceStatus Status, byte[] RowVersion, IReadOnlyList<string> Warnings);

// ---------- Ce citeste si scrie aplicatia ----------

/// <summary>O linie de aviz ceruta de factura, cu antetul avizului si restul de facturat (cantitatea minus stornarile si legaturile INVOICE).</summary>
public sealed record InvoiceDeliverySource(long DeliveryNoteId, string? Number, DateOnly DocDate, SalesDeliveryNoteStatus NoteStatus, bool IsInvoiceDelivery,
    bool IsConsignment, int PartnerId, int? PayerPartnerId, int? DeliveryPointId, string CurrencyCode, decimal ExchangeRate, string? CustomerOrderRef,
    DateTime? DeliveredAt, long LineId, short LineNo, long? SalesOrderLineId, long? SalesOrderId, int ItemVariantId, bool IsStockable, int UomId, decimal Qty,
    decimal QtyBase, decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal VatAmount,
    decimal NetAmountRon, decimal VatAmountRon, string? CustomerItemCode, decimal? UnitCostRon, string? CnCode, decimal OpenQtyBase, decimal SettledQtyBase);

/// <summary>O linie de comanda ceruta de factura (FV-CV), cu restul de facturat (cantitatea minus legaturile INVOICE).</summary>
public sealed record InvoiceOrderSource(long SalesOrderId, string? Number, SalesOrderStatus OrderStatus, int PartnerId, int? PayerPartnerId, int? DeliveryPointId,
    string CurrencyCode, string? CustomerOrderRef, short PaymentTermDays, int? PaymentMethodId, int? SalesAgentId, long LineId, int ItemVariantId,
    bool IsStockable, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal? UnitPrice, decimal DiscountPct, int? VatRateId, decimal VatPercent,
    decimal NetAmount, decimal VatAmount, string? CustomerItemCode, decimal OpenQtyBase);

/// <summary>Un articol al facturii, pentru categoria de TVA (V5 3.4) si codurile e-Factura.</summary>
public sealed record InvoiceItemInfo(int ItemVariantId, bool IsStockable, string? DomesticReverseChargeCode, string? CnCode);

/// <summary>O cota de TVA din Nucleu, cu valabilitatea ei (tabelul e mic: se citeste intreg).</summary>
public sealed record InvoiceVatRateInfo(int Id, string Code, string Category, decimal Percent, DateOnly ValidFrom, DateOnly? ValidTo)
{
    public bool IsValidAt(DateOnly date) => ValidFrom <= date && (ValidTo is null || ValidTo >= date);
}

/// <summary>Un motiv de scutire (core.VatExemptionReason).</summary>
public sealed record InvoiceExemptionInfo(int Id, string Code, string Category, string MentionText, bool IsDefault);

/// <summary>
/// Datele de context ale facturii (V5 3.2, 3.4, 3.10): clientul (tara, UE, platitor de TVA, codul fiscal, tipul), regimul de autoritate publica si
/// sablonul de scadente din conditii, setarile V5, articolele, cotele de TVA si motivele de scutire, totalul numerar al zilei pe client.
/// </summary>
public sealed record InvoiceContext(int PartnerId, string PartnerName, byte PartnerType, string? FiscalCode, string CountryCode, bool PartnerIsEu,
    bool PartnerVatPayer, bool HasPersonalId, bool IsPublicAuthority, bool AuthorityLongerTermAllowed, int? PaymentScheduleTemplateId, short MaxPaymentTermDays,
    short PublicAuthorityMaxTermDays, bool CashPaymentLimitCheck, decimal CashPaymentLimitAmount, byte EInvoiceSendDeadlineDays, bool EInvoiceForeignPartners,
    bool PodRequiredForInvoice, int? DefaultPaymentMethodId, IReadOnlyList<InvoiceItemInfo> Items, IReadOnlyList<InvoiceVatRateInfo> VatRates,
    IReadOnlyList<InvoiceExemptionInfo> Exemptions, IReadOnlyList<(decimal Pct, short DaysAfter)> Schedule, IReadOnlyList<int> CashPaymentMethodIds,
    int? AdvanceInvoiceSeriesId = null, int? UnitUomId = null, IReadOnlyList<EInvoiceScopeRuleInfo>? EInvoiceRules = null);

/// <summary>
/// O regula e-Factura activa (V5 3.7, V5.5). PartnerScope: 1 persoana juridica din Romania · 2 persoana fizica din Romania · 3 UE · 4 din afara UE.
/// Mode: 0 nu se trimite · 1 se trimite · 2 dupa setarea EInvoiceForeignPartners. IsCompanyRule: regula firmei, cu prioritate fata de cea livrata.
/// </summary>
public sealed record EInvoiceScopeRuleInfo(byte PartnerScope, byte Mode, DateOnly ValidFrom, DateOnly? ValidTo, bool IsCompanyRule);

/// <summary>Restul unui avans pe o cota (V5 3.3), cu cota si UM-ul liniei de avans, pentru linia de regularizare.</summary>
public sealed record InvoiceAdvanceOpen(long AdvanceInvoiceId, string Number, DateOnly DocDate, int PartnerId, long? SalesOrderId, string? SalesOrderNumber,
    string CurrencyCode, int VatRateId, string VatCategoryCode, decimal VatPercent, int UomId, decimal Base, decimal Vat, decimal SettledBase, decimal OpenBase);

/// <summary>O linie a raportului de consum validat, sursa facturii de consignatie (V5 4.6), cu gestiunea clientului si factura care l-a preluat.</summary>
public sealed record InvoiceConsignmentSource(long ReportId, string? Number, ConsignmentReportStatusCode Status, int PartnerId, int WarehouseId, DateOnly PeriodTo,
    long? InvoiceId, long LineId, short LineNo, int ItemVariantId, int UomId, decimal QtyBase);

/// <summary>Starea raportului de consum, vazuta de factura (Consignment.ConsignmentReportStatus).</summary>
public enum ConsignmentReportStatusCode : byte
{
    Draft = 1,
    Validated = 3,
    Invoiced = 4,
}

public sealed record InvoiceLineSave(short LineNo, SalesInvoiceLineSource SourceKind, long? DeliveryNoteLineId, long? SalesOrderLineId, int? ItemVariantId,
    string? ServiceText, int UomId, decimal Qty, decimal QtyBase, decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent,
    string VatCategoryCode, int? VatExemptionReasonId, decimal NetAmount, decimal VatAmount, decimal NetAmountRon, decimal VatAmountRon,
    string? CustomerItemCode, string? CnCode, int? DeliveryPointId, DateOnly? DeliveryDate, decimal? UnitCostRon, decimal? CostAmountRon,
    long? SalesOrderId = null, long? BillingPlanLineId = null, long? ConsignmentReportLineId = null, long? AdvanceInvoiceId = null,
    long? OriginalInvoiceLineId = null, long? OriginalInvoiceId = null, long? ReturnLineId = null, long? AssetId = null, string? AssetInventoryNumber = null);

/// <summary>Varianta MF-VANZARE, UM ei de baza si cota implicita (pasul M5.3).</summary>
public sealed record AssetSaleItem(int VariantId, int UomId, int VatRateId);

public sealed record InvoiceSave(long? Id, int TransactionTypeId, SalesInvoiceKind InvoiceKind, DateOnly DocDate, DateOnly? TaxPointDate, int PartnerId,
    int? PayerPartnerId, int? DeliveryPointId, int? WarehouseId, long? InternalDeliveryNoteId, string CurrencyCode, decimal ExchangeRate,
    DateOnly? ExchangeRateDate, bool VatOnCollection, int? PaymentMethodId, short PaymentTermDays, int? PaymentScheduleTemplateId, DateOnly DueDate,
    string? CustomerOrderRef, string? ContractRef, string? BuyerReference, int? SalesAgentId, int? CostCenterId, int? ProjectId, decimal NetAmount,
    decimal VatAmount, decimal TotalAmount, decimal AmountDue, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal CostAmountRon,
    string? Notes, string? LegalMentions, IReadOnlyList<InvoiceLineSave> Lines, IReadOnlyList<InvoiceVatRow> Vat, IReadOnlyList<InvoiceDue> DueDates,
    byte[]? RowVersion, long? BillingPlanId = null, DateOnly? BillingPeriodFrom = null, DateOnly? BillingPeriodTo = null, long? AdvanceOrderId = null,
    long? ConsignmentReportId = null, bool IsReversal = false, SalesCreditKind? CreditKind = null, long? ReversedInvoiceId = null, int? ReasonId = null,
    string? ReasonNote = null, long? CustomerReturnId = null, DateOnly? CreditPeriodFrom = null, DateOnly? CreditPeriodTo = null,
    long? ReplacesInvoiceId = null);

public sealed record InvoiceWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<short, long> LineIds);

/// <summary>Costul unei linii dupa validare (din aviz sau din avizul intern).</summary>
public sealed record InvoiceLineCost(long LineId, decimal? UnitCostRon, decimal? CostAmountRon);

/// <summary>Accesul la date al facturilor (sales.usp_Invoice_*).</summary>
public interface IInvoiceStore
{
    /// <summary>Liniile avizelor date (toate liniile lor) si liniile de aviz date, ale firmei, cu restul de facturat fara ciorna facturii date.</summary>
    Task<IReadOnlyList<InvoiceDeliverySource>> GetDeliverySourcesAsync(int companyId, IReadOnlyCollection<long> noteIds, IReadOnlyCollection<long> lineIds,
        long? excludeInvoiceId, CancellationToken ct);

    /// <summary>Liniile de articol ale comenzilor date (toate) si liniile date, ale firmei, cu restul de facturat fara ciorna facturii date.</summary>
    Task<IReadOnlyList<InvoiceOrderSource>> GetOrderSourcesAsync(int companyId, IReadOnlyCollection<long> orderIds, IReadOnlyCollection<long> lineIds,
        long? excludeInvoiceId, CancellationToken ct);

    /// <summary>Contextul facturii; Schedule = transele sablonului cerut sau, fara el, ale sablonului din conditiile clientului.</summary>
    Task<InvoiceContext> GetContextAsync(int companyId, int partnerId, DateOnly docDate, IReadOnlyCollection<int> variantIds, int? scheduleTemplateId,
        CancellationToken ct);

    /// <summary>Totalul in lei al facturilor validate cu plata numerar ale clientului in ziua data, fara factura data (Legea 70/2015).</summary>
    Task<decimal> GetCashTotalAsync(int companyId, int partnerId, DateOnly docDate, long excludeInvoiceId, CancellationToken ct);

    /// <summary>Articolul tehnic MF-VANZARE al liniei FV-MF (sales.usp_Invoice_AssetSaleItem); null daca lipseste.</summary>
    Task<AssetSaleItem?> GetAssetSaleItemAsync(CancellationToken ct);

    /// <summary>Liniile FV-MF validate in interval (sales.usp_Invoice_AssetSaleLines, concordanta ASSET_SALES).</summary>
    Task<IReadOnlyList<AssetSaleLineRow>> GetAssetSaleLinesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<InvoiceWritten> SaveAsync(int companyId, InvoiceSave save, int userId, CancellationToken ct);

    Task<SalesInvoiceDetail?> GetAsync(int companyId, long id, int userId, DateOnly today, CancellationToken ct);

    Task<IReadOnlyList<SalesInvoiceRow>> ListAsync(int companyId, GetInvoices query, int userId, DateOnly today, CancellationToken ct);

    /// <summary>Sterge ciorna si avizul ei intern in ciorna.</summary>
    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Avansurile validate ale clientului cu rest pe cota (regularizarile altor facturi, fara factura data, scad restul), cele mai vechi primele.</summary>
    Task<IReadOnlyList<InvoiceAdvanceOpen>> GetOpenAdvancesAsync(int companyId, int partnerId, long? excludeInvoiceId, CancellationToken ct);

    /// <summary>Totalul (cu TVA) al facturilor de avans ale comenzii, ciorne si validate, fara factura data.</summary>
    Task<decimal> GetOrderAdvancedAsync(int companyId, long salesOrderId, long? excludeInvoiceId, CancellationToken ct);

    /// <summary>Liniile raportului de consum al firmei.</summary>
    Task<IReadOnlyList<InvoiceConsignmentSource>> GetConsignmentSourceAsync(int companyId, long reportId, CancellationToken ct);

    /// <summary>
    /// Trasabilitatea (sales.usp_Invoice_SourcesValidated; R148, 23.12.2026): factura are linii si fiecare are ca sursa un document anterior validat acum
    /// (aviz validat, plecat sau livrat, raport de consum validat, avans validat sau incasat). Comanda nu e sursa validata (R203, 23.12.2026).
    /// </summary>
    Task<bool> AreSourcesValidatedAsync(int companyId, long invoiceId, CancellationToken ct);

    /// <summary>
    /// Validarea (sales.usp_Invoice_Validate): seria din numar, data nu inaintea ultimei facturi validate din serie (52503), costurile liniilor, starea
    /// Validata, starea si termenul e-Factura; avizele facturate integral trec in Inchis; avansul regularizat e inca validat sau incasat (52520).
    /// Intoarce versiunea noua si avizele inchise.
    /// </summary>
    Task<(byte[] RowVersion, IReadOnlyList<long> ClosedNoteIds)> ValidateAsync(int companyId, long id, DocumentNumber number, IReadOnlyList<InvoiceLineCost> costs,
        SalesEInvoiceStatus eInvoiceStatus, DateOnly? eInvoiceDeadline, byte[] rowVersion, int userId, CancellationToken ct);
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetInvoices(SalesInvoiceStatus? Status = null, int? PartnerId = null, string? Search = null, DateOnly? From = null, DateOnly? To = null,
    SalesInvoiceKind? Kind = null, bool? Credit = null, SalesCreditApprovalStatus? Approval = null) : IQuery<IReadOnlyList<SalesInvoiceRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetInvoice(long Id) : IQuery<SalesInvoiceDetail>;

/// <summary>
/// Factura din surse (V5 3.2; asistentul comun, Nucleu 3.6.4): din avize (FV-AV, liniile cu restul INVOICE; o linie fara cantitate ia tot restul, un aviz
/// fara linie ia toate liniile lui) sau din comanda (FV-CV, liniile nestocabile). Valorile se copiaza proportional, nerecalculate (regula 3). Un client, un
/// platitor, o moneda (52500), avizele din aceeasi luna (52501). Cu InvoiceId, sursele se adauga ciornei date. Legaturile raman in ciorna pana la validare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.Generate")]
public sealed record GenerateInvoice(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, DateOnly? DocDate = null, long? InvoiceId = null,
    byte[]? RowVersion = null) : GenerateFromSourcesCommand<SalesDocumentSaved>(TransactionTypeId, Picks);

/// <summary>
/// O linie a facturii fara sursa (FV-MAN: articol nestocabil sau text de serviciu, cu UM, pret si cota) sau a facturii cu livrare (FV-LIV: linie de comanda
/// sau articol, ca pe aviz, cu loturile alese optional).
/// </summary>
public sealed record SalesInvoiceLineInput(long? SalesOrderLineId, int? ItemVariantId, string? ServiceText, int? UomId, decimal Qty, decimal? UnitPrice,
    decimal? DiscountPct, int? VatRateId, string? CustomerItemCode, IReadOnlyList<SalesDeliveryNoteLotInput>? Lots, long? AssetId = null);

/// <summary>
/// Salveaza ciorna facturii (V5 3.1). Antetul (data, termenul, modalitatea, sablonul de scadente, referintele, textele) se schimba pe orice ciorna; liniile
/// din surse nu-si schimba pretul (se pot doar scoate, RemoveLineIds). Fara Id: factura fara sursa (FV-MAN) sau cu livrare (FV-LIV, cu gestiunea), cu
/// liniile date; pe acestea liniile se rescriu la fiecare salvare. Factura validata nu se modifica (52504).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.Save")]
public sealed record SaveInvoice(long? Id, int? TransactionTypeId, DateOnly DocDate, int PartnerId, string? CurrencyCode, short? PaymentTermDays,
    int? PaymentMethodId, int? PaymentScheduleTemplateId, string? CustomerOrderRef, string? ContractRef, string? BuyerReference, string? Notes,
    int? WarehouseId, int? DeliveryPointId, IReadOnlyList<SalesInvoiceLineInput>? Lines, IReadOnlyList<long>? RemoveLineIds, byte[]? RowVersion)
    : ICommand<SalesDocumentSaved>;

/// <summary>
/// Valideaza factura intr-o singura tranzactie (V5 3.2): sursele (avize validate si nefacturate, din aceeasi luna, confirmarea livrarii ceruta, 52513),
/// elementele fiscale (motivul si mentiunea pe categoriile scutite 52506, VIES pentru K 52507, identificatorul cumparatorului 52508, termenul autoritatilor
/// 52512, numerarul 52530), avizul intern al facturii cu livrare (iesirea din stoc, consumul rezervarii), numarul fiscal din seria FV si data fata de ultima
/// factura (52503), legaturile active, avizele facturate integral in Inchis, coada e-Factura si FacturaEmisa cu blocul de contare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceValidate)]
[Audited("Sales.Invoice.Validate")]
public sealed record ValidateInvoice(long Id, byte[] RowVersion) : ICommand<InvoiceState>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.Delete")]
public sealed record DeleteInvoice(long Id, byte[] RowVersion) : ICommand<bool>;

public sealed class GenerateInvoiceValidator : AbstractValidator<GenerateInvoice>
{
    public GenerateInvoiceValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin un aviz sau o linie de comandă de facturat.");
        RuleForEach(x => x.Picks).Must(p => (p.SourceDocumentType == SalesDocumentTypes.DeliveryNote || p.SourceDocumentType == SalesDocumentTypes.Order)
                && p.Qty is null or > 0m)
            .WithMessage("Factura preia avize sau linii de comandă, cu cantitate pozitivă.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.InvoiceId is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class SaveInvoiceValidator : AbstractValidator<SaveInvoice>
{
    public SaveInvoiceValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.Lines).NotEmpty().When(x => x.Id is null).WithMessage("Factura are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea facturată trebuie să fie pozitivă.");
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).When(x => x.UnitPrice is not null);
            l.RuleFor(x => x.DiscountPct).InclusiveBetween(0m, 100m).When(x => x.DiscountPct is not null);
            l.RuleFor(x => x.ServiceText).MaximumLength(300);
            l.RuleFor(x => x).Must(x => x.AssetId is not null || x.SalesOrderLineId is not null || x.ItemVariantId is not null || !string.IsNullOrWhiteSpace(x.ServiceText))
                .WithMessage("Linia are un articol, o linie de comandă, o fișă de mijloc fix sau textul serviciului.");
            l.RuleFor(x => x).Must(x => x.AssetId is not null || x.ItemVariantId is not null || x.SalesOrderLineId is not null || (x.UomId is not null
                    && x.UnitPrice is not null && x.VatRateId is not null))
                .WithMessage("Linia de serviciu are unitatea de măsură, prețul și cota de TVA.");
            l.RuleFor(x => x.UnitPrice).NotNull().When(x => x.AssetId is not null).WithMessage("Linia cu fișă are prețul fără TVA.");
            l.RuleFor(x => x.CustomerItemCode).MaximumLength(50);
        });
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null);
        RuleFor(x => x.CustomerOrderRef).MaximumLength(50);
        RuleFor(x => x.ContractRef).MaximumLength(50);
        RuleFor(x => x.BuyerReference).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class InvoiceErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Factura nu există sau nu este în portofoliul dumneavoastră.");

    public static ErpException Locked() => new(ErpErrorKind.Conflict, "SALES_INV_LOCKED", "Factura validată nu se mai modifică; stornați-o.");

    public static ErpException MixedSources(string message) => new(ErpErrorKind.Validation, "SALES_INV_MIXED_SOURCES", message);

    public static ErpException MixedMonths() =>
        new(ErpErrorKind.Validation, "SALES_INV_MIXED_MONTHS", "O factură nu adună avize din luni diferite; facturați separat fiecare lună.");

    public static ErpException NonStockOnly(string what) =>
        new(ErpErrorKind.Validation, "SALES_INV_NONSTOCK_ONLY", $"{what} este stocabil; marfa se facturează din aviz sau cu factura cu livrare.");

    public static DocumentRef Ref(long id) => new(SalesDocumentTypes.Module, SalesDocumentTypes.Invoice, id);
}
