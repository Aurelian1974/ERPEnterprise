using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

// Factura de furnizor (02.04, A5 3.2–3.4, 4.2, 4.3, 4.7, 4.8; pasul A5.1): din NIR-uri (FF-NIR), din comandă (FF-CF) sau fără sursă (FF-MAN).

/// <summary>Felul documentului (A5 3.2): factură, factură de avans, notă de credit / storno.</summary>
public enum SupplierInvoiceKind : byte
{
    Invoice = 1,
    Advance = 2,
    CreditNote = 3,
}

/// <summary>Starea facturii (A5 3.4).</summary>
public enum SupplierInvoiceStatus : byte
{
    Draft = 1,
    InApproval = 2,
    Validated = 3,
    Reversed = 4,
    Cancelled = 9,
}

/// <summary>Felul liniei (A5 regula 3).</summary>
public enum InvoiceLineKind : byte
{
    Goods = 1,
    Service = 2,
    LandedCost = 3,
    AdvanceSettlement = 4,
    Deposit = 5,
}

public sealed record SupplierInvoiceRow(long Id, SupplierInvoiceKind DocKind, string? Number, string SupplierDocNo, int PartnerId, string PartnerName, DateOnly DocumentDate,
    DateOnly AccountingDate, SupplierInvoiceStatus Status, string CurrencyCode, decimal NetAmount, decimal TotalAmount, decimal TotalAmountRon, byte MatchStatus,
    byte ApprovalStatus, byte? PaymentBlockReason, byte EInvoiceStatus, string TransactionCode, byte[] RowVersion);

public sealed record SupplierInvoiceHeaderDto(long Id, SupplierInvoiceKind DocKind, string? Number, int TransactionTypeId, string TransactionCode, TransactionMode TransactionMode,
    string Behavior, int PartnerId, string PartnerName, string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate, DateOnly AccountingDate, string CurrencyCode,
    decimal ExchangeRate, DateOnly? ExchangeRateDate, bool IsVatOnCollection, bool IsReverseCharge, byte EInvoiceStatus, string? EInvoiceIndexNo, long? ReversedInvoiceId,
    bool IsInternalReversal, byte MatchStatus, byte ApprovalStatus, byte? PaymentBlockReason, SupplierInvoiceStatus Status, decimal NetAmount, decimal VatAmount,
    decimal TotalAmount, decimal NetAmountRon, decimal VatAmountRon, decimal TotalAmountRon, decimal? SupplierTotalAmount, int? CostCenterId, int? ProjectId,
    int? WarehouseId, long? ReceiptId, string? Notes, DateTime? ValidatedAt, byte[] RowVersion);

public sealed record SupplierInvoiceLineDto(long Id, short LineNumber, InvoiceLineKind LineKind, int ItemVariantId, string VariantCode, string VariantName, int ItemId,
    bool IsStockable, int UomId, string UomCode, decimal UomFactor, decimal Qty, decimal QtyBase, decimal UnitPrice, decimal DiscountPct, decimal NetAmount,
    decimal NetAmountRon, int VatRateId, string VatRateCode, decimal VatPercent, string VatOperationType, decimal DeductiblePct, decimal VatAmount, decimal VatAmountRon,
    decimal ReceiptVatAmountRon, int? CostCenterId, int? ProjectId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, string? SourceNumber, string? Notes);

public sealed record InvoiceVatDto(int VatRateId, string VatRateCode, decimal VatPercent, string VatOperationType, decimal BaseAmount, decimal VatCalculated, decimal? VatDocument,
    decimal VatAmount);

public sealed record InvoiceScheduleDto(short Seq, DateOnly DueDate, decimal Amount);

public sealed record SupplierInvoiceDetail(SupplierInvoiceHeaderDto Header, IReadOnlyList<SupplierInvoiceLineDto> Lines, IReadOnlyList<InvoiceVatDto> Vat,
    IReadOnlyList<InvoiceScheduleDto> Schedule);

public sealed record SupplierInvoiceSaved(long Id, byte[] RowVersion, IReadOnlyList<string> Warnings);

public sealed record SupplierInvoiceValidated(long Id, string Number, decimal TotalAmountRon, byte? PaymentBlockReason, IReadOnlyList<string> Warnings, byte[] RowVersion);

// ---------- Accesul la date ----------

public sealed record InvoiceLineSave(short LineNumber, InvoiceLineKind LineKind, int ItemVariantId, int UomId, decimal UomFactor, decimal Qty, decimal QtyBase, decimal UnitPrice,
    decimal DiscountPct, decimal NetAmount, decimal NetAmountRon, int VatRateId, string VatOperationType, decimal DeductiblePct, decimal VatAmount, decimal VatAmountRon,
    decimal ReceiptVatAmountRon, int? CostCenterId, int? ProjectId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId, string? Notes);

public sealed record InvoiceVatSave(int VatRateId, string VatOperationType, decimal BaseAmount, decimal VatCalculated, decimal? VatDocument, decimal VatAmount);

public sealed record InvoiceScheduleSave(short Seq, DateOnly DueDate, decimal Amount);

public sealed record InvoiceSave(long? Id, SupplierInvoiceKind DocKind, int TransactionTypeId, int PartnerId, string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate,
    DateOnly AccountingDate, string CurrencyCode, decimal ExchangeRate, DateOnly? ExchangeRateDate, bool IsVatOnCollection, byte EInvoiceStatus, string? EInvoiceIndexNo,
    decimal? SupplierTotalAmount, int? CostCenterId, int? ProjectId, int? WarehouseId, long? ReversedInvoiceId, string? Notes, decimal NetAmount, decimal VatAmount,
    decimal NetAmountRon, decimal VatAmountRon, IReadOnlyList<InvoiceLineSave> Lines, IReadOnlyList<InvoiceVatSave> Vat, IReadOnlyList<InvoiceScheduleSave> Schedule,
    byte[]? RowVersion);

public sealed record InvoiceWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<int, long> LineIds);

/// <summary>O linie sursă aleasă în asistent: din NIR (cu TVA-ul pus de NIR pe 4428 pe unitatea de bază) sau din comandă.</summary>
public sealed record InvoiceSourceLine(string SourceDocumentType, long SourceDocumentId, long SourceLineId, decimal PickQtyBase, int ItemVariantId, int UomId, decimal UomFactor,
    decimal UnitPrice, decimal DiscountPct, int VatRateId, int? CostCenterId, int? ProjectId, int PartnerId, string CurrencyCode, decimal ExchangeRate, bool IsStockable,
    string? SourceNumber, decimal ReceiptVatPerBaseRon, bool AlreadyInvoicedAtReceipt);

/// <summary>Furnizorul facturii: țara și atributele fiscale din Nucleu, blocarea și termenul de plată din condițiile lui în firmă.</summary>
public sealed record InvoicePartnerData(int PartnerId, string CountryCode, bool IsEu, bool VatPayer, bool VatOnCollection, bool AnafInactive, bool IsActive, bool IsSupplier, bool IsBlocked,
    short? PaymentTermDays, string? TermsCurrencyCode);

public interface ISupplierInvoiceStore
{
    Task<IReadOnlyList<SupplierInvoiceRow>> ListAsync(int companyId, SupplierInvoiceStatus? status, int? partnerId, DateOnly? from, DateOnly? to, CancellationToken ct);

    Task<SupplierInvoiceDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<InvoiceSourceLine>> GetSourceLinesAsync(int companyId, IReadOnlyList<GenerationPick> picks, CancellationToken ct);

    Task<InvoicePartnerData?> GetPartnerAsync(int companyId, int partnerId, CancellationToken ct);

    /// <summary>Procentele cotelor de TVA (Nucleu), după Id.</summary>
    Task<IReadOnlyDictionary<int, decimal>> GetVatPercentsAsync(IReadOnlyCollection<int> vatRateIds, CancellationToken ct);

    Task<InvoiceWritten> SaveAsync(int companyId, InvoiceSave save, int userId, CancellationToken ct);

    Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, byte? paymentBlockReason, int userId, CancellationToken ct);

    Task CancelAsync(int companyId, long id, int userId, CancellationToken ct);
}

// ---------- Cereri ----------

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record ListSupplierInvoices(SupplierInvoiceStatus? Status = null, int? PartnerId = null, DateOnly? From = null, DateOnly? To = null)
    : IQuery<IReadOnlyList<SupplierInvoiceRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceView)]
public sealed record GetSupplierInvoice(long Id) : IQuery<SupplierInvoiceDetail>;

/// <summary>TVA-ul de pe documentul furnizorului, pe cotă și tip de operațiune (A5 4.7): înlocuiește TVA-ul calculat, în toleranță (53406).</summary>
public sealed record InvoiceVatInput(int VatRateId, string? VatOperationType, decimal VatDocument);

/// <summary>Antetul facturii, comun generării și salvării: documentul furnizorului, datele, e-Factura, totalul de control și scadența.</summary>
public sealed record InvoiceHeaderInput(string SupplierDocNo, DateOnly DocumentDate, DateOnly? ReceivedDate, DateOnly? AccountingDate, byte? EInvoiceStatus,
    string? EInvoiceIndexNo, decimal? SupplierTotalAmount, DateOnly? DueDate, int? CostCenterId, int? ProjectId, string? Notes);

/// <summary>
/// Factura din NIR-uri (FF-NIR) sau din comandă (FF-CF): asistentul alege liniile și cantitățile (UM de bază); varianta, UM-ul, prețul, reducerea, cota și centrul de cost vin
/// din sursă (A5 4.2). Un singur furnizor și o singură monedă (53414). Legăturile INVOICE rămân în ciornă până la validare.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Generate")]
public sealed record GenerateSupplierInvoice(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, InvoiceHeaderInput Header)
    : GenerateFromSourcesCommand<SupplierInvoiceSaved>(TransactionTypeId, Picks);

/// <summary>
/// O linie a facturii: existentă (Id, își păstrează sursa) sau nouă, fără sursă (doar pe o tranzacție cu linii manuale). Prețul, reducerea, cota și tipul de operațiune TVA
/// se corectează la ce scrie pe factura furnizorului; tipul TVA diferit de cel propus cere Purch.Invoice.EditVat (53418).
/// </summary>
public sealed record SupplierInvoiceLineInput(long? Id, int ItemVariantId, int? UomId, decimal Qty, decimal UnitPrice, decimal? DiscountPct, int? VatRateId,
    string? VatOperationType, decimal? DeductiblePct, int? CostCenterId, int? ProjectId, string? Notes);

/// <summary>Salvează ciorna facturii (Id gol = factură nouă fără sursă, FF-MAN); liniile se înlocuiesc, cele din surse își păstrează legăturile INVOICE în ciornă.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Save")]
public sealed record SaveSupplierInvoice(long? Id, int? TransactionTypeId, int PartnerId, string? CurrencyCode, InvoiceHeaderInput Header,
    IReadOnlyList<SupplierInvoiceLineInput> Lines, IReadOnlyList<InvoiceVatInput>? Vat, byte[]? RowVersion) : ICommand<SupplierInvoiceSaved>;

/// <summary>
/// Validează factura într-o singură tranzacție (A5 4.8): verificările (furnizor, dublură, total de control, luna deschisă, e-Factura, comanda), numărul din seria FF, legăturile
/// INVOICE active și FacturaFurnizorValidata cu blocul contabil (4.10), din care F3 creează partida.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceValidate)]
[Audited("Purch.SupplierInvoice.Validate")]
public sealed record ValidateSupplierInvoice(long Id) : ICommand<SupplierInvoiceValidated>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InvoiceEdit)]
[Audited("Purch.SupplierInvoice.Cancel")]
public sealed record CancelSupplierInvoice(long Id) : ICommand<bool>;

internal sealed class InvoiceHeaderValidator : AbstractValidator<InvoiceHeaderInput>
{
    public InvoiceHeaderValidator()
    {
        RuleFor(x => x.SupplierDocNo).NotEmpty().WithMessage("Numărul facturii furnizorului este obligatoriu.").MaximumLength(40)
            .WithMessage("Numărul facturii are cel mult 40 de caractere.");
        RuleFor(x => x).Must(x => x.AccountingDate is null || x.AccountingDate >= x.DocumentDate).WithMessage("Data contabilă nu poate fi înaintea datei facturii.")
            .OverridePropertyName("AccountingDate");
        RuleFor(x => x).Must(x => x.DueDate is null || x.DueDate >= x.DocumentDate).WithMessage("Scadența nu poate fi înaintea datei facturii.").OverridePropertyName("DueDate");
        RuleFor(x => x.EInvoiceStatus).Must(s => s is null or 0 or 4 or 5).WithMessage("Starea e-Factura este 0, 4 sau 5.");
        RuleFor(x => x.SupplierTotalAmount).GreaterThanOrEqualTo(0m).When(x => x.SupplierTotalAmount is not null).WithMessage("Totalul de control nu poate fi negativ.");
        RuleFor(x => x.Notes).MaximumLength(500).WithMessage("Observațiile au cel mult 500 de caractere.");
    }
}

internal sealed class GenerateSupplierInvoiceValidator : AbstractValidator<GenerateSupplierInvoice>
{
    public GenerateSupplierInvoiceValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de NIR sau de comandă.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType is PurchaseDocumentTypes.GoodsReceipt or PurchaseDocumentTypes.PurchaseOrder && p.SourceLineId is not null
                && p.Qty is > 0m)
            .WithMessage("Factura preia linii de NIR sau de comandă, cu cantitate pozitivă.");
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
    }
}

internal sealed class SaveSupplierInvoiceValidator : AbstractValidator<SaveSupplierInvoice>
{
    public SaveSupplierInvoiceValidator()
    {
        RuleFor(x => x.Header).SetValidator(new InvoiceHeaderValidator());
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Factura are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.ItemVariantId).GreaterThan(0).WithMessage("Fiecare linie a facturii are o variantă de articol.");
            l.RuleFor(x => x.Qty).NotEqual(0m).WithMessage("Cantitatea liniei nu poate fi zero.");
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).WithMessage("Prețul nu poate fi negativ.");
            l.RuleFor(x => x.DiscountPct).InclusiveBetween(0m, 100m).When(x => x.DiscountPct is not null).WithMessage("Reducerea este între 0 și 100%.");
            l.RuleFor(x => x.DeductiblePct).InclusiveBetween(0m, 100m).When(x => x.DeductiblePct is not null).WithMessage("Procentul deductibil este între 0 și 100%.");
        });
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class InvoiceErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Factura nu există.");

    public static ErpException Conflict(string code, string message) => new(ErpErrorKind.Conflict, code, message);
}

/// <summary>Codurile de eroare ale facturilor aruncate de handlere (A5 7).</summary>
public static class InvoiceErrorCodes
{
    public const string SupplierInvalid = "PURCH_INVOICE_SUPPLIER_INVALID";
    public const string VatRoundingExceeded = "PURCH_INVOICE_VAT_ROUNDING_EXCEEDED";
    public const string SpvRequired = "PURCH_INVOICE_SPV_REQUIRED";
    public const string OrderRequired = "PURCH_INVOICE_ORDER_REQUIRED";
    public const string CurrencyMismatch = "PURCH_INVOICE_CURRENCY_MISMATCH";
    public const string VatTypeLocked = "PURCH_INVOICE_VAT_TYPE_LOCKED";
}
