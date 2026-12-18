using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Credits;

// Vanzari V6.1 (02.03, V6 3.3–3.5, 3.8): nota de credit ca factura cu IsReversal — storno integral sau pe linii (FS-FV), din retur (FS-RC), diferenta de
// pret si reducerea pe valoare (FS-RED), refacturarea dupa storno integral si aprobarea notelor peste plafon.

/// <summary>O linie de factura care poate fi creditata, cu antetul facturii ei si ce s-a creditat deja (cu ciornele altor note).</summary>
public sealed record CreditSourceLine(long InvoiceId, string? Number, DateOnly DocDate, SalesInvoiceStatus Status, bool IsReversal, SalesInvoiceKind InvoiceKind,
    int PartnerId, int? PayerPartnerId, int? DeliveryPointId, string CurrencyCode, decimal ExchangeRate, DateOnly? ExchangeRateDate, bool VatOnCollection,
    int? PaymentMethodId, int? SalesAgentId, int? CostCenterId, int? ProjectId, decimal InvoiceNetAmount, decimal InvoiceTotalAmount, long LineId, short LineNo,
    SalesInvoiceLineSource SourceKind, long? DeliveryNoteLineId, int? ItemVariantId, string? ServiceText, int UomId, decimal Qty, decimal QtyBase,
    decimal? ListPrice, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, string VatCategoryCode, int? VatExemptionReasonId,
    decimal NetAmount, decimal VatAmount, decimal NetAmountRon, decimal VatAmountRon, string? CustomerItemCode, string? CnCode, decimal? UnitCostRon,
    decimal? CostAmountRon, decimal CreditedQtyBase, decimal CreditedNet, decimal CreditedVat)
{
    public decimal OpenQtyBase => QtyBase - CreditedQtyBase;

    public decimal OpenNet => NetAmount - CreditedNet;
}

/// <summary>Baza unei reduceri pe o perioada, pe o cota de TVA.</summary>
public sealed record CreditPeriodBase(int VatRateId, decimal VatPercent, string VatCategoryCode, int? VatExemptionReasonId, decimal NetAmount);

public sealed record CreditApprovalState(long Id, string? Number, SalesInvoiceStatus Status, SalesCreditApprovalStatus? ApprovalStatus,
    byte? RequiredApprovalLevel, byte[] RowVersion);

public sealed record ReinvoiceResult(long CreditNoteId, string? CreditNoteNumber, long NewInvoiceId, byte[] NewInvoiceRowVersion);

/// <summary>Accesul la date al notelor de credit (sales.usp_Credit_*).</summary>
public interface ICreditNoteStore
{
    /// <summary>Liniile facturilor date sau ale facturilor validate care au facturat liniile de aviz date.</summary>
    Task<IReadOnlyList<CreditSourceLine>> GetSourcesAsync(int companyId, IReadOnlyCollection<long> invoiceIds, IReadOnlyCollection<long>? deliveryNoteLineIds,
        CancellationToken ct);

    Task<IReadOnlyList<CreditPeriodBase>> GetPeriodBaseAsync(int companyId, int partnerId, DateOnly from, DateOnly to, string currencyCode, CancellationToken ct);

    /// <summary>Partea notei din validare: verificarile, aprobarea (52723), factura stornata, avizele redeschise, returul inchis.</summary>
    Task<(byte[] RowVersion, IReadOnlyList<long> ReopenedNoteIds)> ValidateAsync(int companyId, long id, int userId, CancellationToken ct);

    /// <summary>Cererea (1), aprobarea (2) sau respingerea (3) notei.</summary>
    Task<CreditApprovalState> ApprovalAsync(int companyId, long id, byte action, string? comment, byte[] rowVersion, int userId, CancellationToken ct);
}

// ---------- Cereri ----------

/// <summary>O linie stornata: linia facturii si cantitatea in UM de baza (lipsa = tot restul liniei).</summary>
public sealed record CreditLineInput(long InvoiceLineId, decimal? QtyBase = null);

/// <summary>
/// Storno din factura (FS-FV, V6 3.3, 3.4): fara linii, storno integral — toata factura, cu semn schimbat, la cursul ei; cu linii, storno partial pe
/// cantitati. Preturile, discounturile si TVA-ul sunt ale facturii initiale (52722); nu se crediteaza peste linie (52720). Ciorna se valideaza cu
/// ValidateInvoice (numarul din seria facturilor sau din seria notelor de credit).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
[Audited("Sales.CreditNote.Reverse")]
public sealed record CreateInvoiceReversal(long InvoiceId, int ReasonId, string? ReasonNote, IReadOnlyList<CreditLineInput>? Lines = null,
    DateOnly? DocDate = null) : ICommand<SalesDocumentSaved>;

/// <summary>Nota de credit a unui retur verificat (FS-RC, V6 3.3): cantitatile de creditat ale liniilor, pe facturile care au facturat liniile de aviz.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
[Audited("Sales.CreditNote.FromReturn")]
public sealed record CreateCreditFromReturn(long ReturnId, DateOnly? DocDate = null) : ICommand<SalesDocumentSaved>;

/// <summary>Diferenta de pret pe o linie: cantitatea (lipsa = toata linia) si cu cat scade pretul unitar.</summary>
public sealed record PriceDifferenceInput(long InvoiceLineId, decimal PriceDifference, decimal? QtyBase = null);

/// <summary>Nota de credit pentru diferenta de pret (FS-RED, V6 3.5): cantitatea × diferenta, cu cota liniei initiale; conteaza pe 709 (pe linia unei
/// facturi FV-MF pe 7583, cu fisa, si ajusteaza venitul vanzarii; decizia D4).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
[Audited("Sales.CreditNote.PriceDifference")]
public sealed record CreatePriceDifferenceCredit(long InvoiceId, int ReasonId, string? ReasonNote, IReadOnlyList<PriceDifferenceInput> Lines,
    DateOnly? DocDate = null) : ICommand<SalesDocumentSaved>;

/// <summary>Valoarea notei pentru diferentele de pret completate in formular, inainte de creare (UI-05), cu aceeasi rotunjire ca nota.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
public sealed record PreviewPriceDifference(long InvoiceId, IReadOnlyList<PriceDifferenceInput> Lines) : IQuery<PriceDifferencePreview>;

/// <summary>Valoarea fara TVA a notei, cu semnul ei (negativa), in moneda facturii.</summary>
public sealed record PriceDifferencePreview(decimal NetAmount);

internal sealed class PreviewPriceDifferenceValidator : AbstractValidator<PreviewPriceDifference>
{
    public PreviewPriceDifferenceValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => l.PriceDifference > 0m && PreviewLimits.Accepts(l.PriceDifference)
                && (l.QtyBase is not { } qty || (qty > 0m && PreviewLimits.Accepts(qty))))
            .WithMessage("Diferența de preț trebuie să fie pozitivă și să aibă cel mult 13 cifre întregi și 6 zecimale.");
    }
}

/// <summary>
/// Reducerea pe valoare (FS-RED, V6 3.5): o suma fara TVA acordata pe facturile date sau pe vanzarile unei perioade, repartizata pe cotele de TVA
/// proportional cu baza lor (regula 5). Are o factura sau o perioada de referinta (52725).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
[Audited("Sales.CreditNote.Value")]
public sealed record CreateValueCredit(int PartnerId, decimal NetAmount, int ReasonId, string? ReasonNote, IReadOnlyList<long>? InvoiceIds = null,
    DateOnly? PeriodFrom = null, DateOnly? PeriodTo = null, string? CurrencyCode = null, DateOnly? DocDate = null) : ICommand<SalesDocumentSaved>;

/// <summary>
/// Storno integral si refacturare intr-o singura tranzactie (V6 3.4): nota de storno se valideaza (peste plafon cere intai aprobarea, 52723), avizele si
/// comanda redevin de facturat, iar ciorna facturii noi se reface din aceleasi surse, cu referinta la factura inlocuita.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteValidate)]
[Audited("Sales.CreditNote.ReverseAndReinvoice")]
public sealed record ReverseAndReinvoice(long InvoiceId, int ReasonId, string? ReasonNote) : ICommand<ReinvoiceResult>;

/// <summary>Ciorna facturii noi pentru o factura deja stornata integral (dupa aprobarea si validarea notei de storno).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.Reinvoice")]
public sealed record ReinvoiceReversed(long InvoiceId) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
[Audited("Sales.CreditNote.RequestApproval")]
public sealed record SubmitCreditForApproval(long Id, string? Comment, byte[] RowVersion) : ICommand<CreditApprovalState>;

/// <summary>Aprobarea sau respingerea unei note de credit care asteapta (V6 3.8): nu de catre cel care a cerut-o (52724), in limita nivelului (52227).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteApprove)]
[Audited("Sales.CreditNote.Decide")]
public sealed record DecideCreditApproval(long Id, bool Approve, string? Comment, byte[] RowVersion) : ICommand<CreditApprovalState>;

public sealed class CreateInvoiceReversalValidator : AbstractValidator<CreateInvoiceReversal>
{
    public CreateInvoiceReversalValidator()
    {
        RuleFor(x => x.ReasonId).GreaterThan(0).WithMessage("Alegeți motivul stornării.");
        RuleFor(x => x.ReasonNote).MaximumLength(500);
        RuleForEach(x => x.Lines).ChildRules(l => l.RuleFor(x => x.QtyBase).GreaterThan(0m).When(x => x.QtyBase is not null)
            .WithMessage("Cantitatea stornată trebuie să fie pozitivă."));
    }
}

public sealed class CreatePriceDifferenceCreditValidator : AbstractValidator<CreatePriceDifferenceCredit>
{
    public CreatePriceDifferenceCreditValidator()
    {
        RuleFor(x => x.ReasonId).GreaterThan(0).WithMessage("Alegeți motivul notei de credit.");
        RuleFor(x => x.ReasonNote).MaximumLength(500);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Alegeți cel puțin o linie de factură.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.PriceDifference).GreaterThan(0m).WithMessage("Diferența de preț trebuie să fie pozitivă.");
            l.RuleFor(x => x.QtyBase).GreaterThan(0m).When(x => x.QtyBase is not null);
        });
    }
}

public sealed class CreateValueCreditValidator : AbstractValidator<CreateValueCredit>
{
    public CreateValueCreditValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.NetAmount).GreaterThan(0m).WithMessage("Valoarea reducerii trebuie să fie pozitivă.");
        RuleFor(x => x.ReasonId).GreaterThan(0).WithMessage("Alegeți motivul notei de credit.");
        RuleFor(x => x.ReasonNote).MaximumLength(500);
        RuleFor(x => x).Must(x => x.InvoiceIds is { Count: > 0 } || (x.PeriodFrom is not null && x.PeriodTo is not null))
            .WithMessage("Nota de credit are o factură sau o perioadă de referință.");
        RuleFor(x => x.PeriodTo).GreaterThanOrEqualTo(x => x.PeriodFrom).When(x => x.PeriodFrom is not null && x.PeriodTo is not null)
            .WithMessage("Perioada de referință se încheie după ce începe.");
    }
}

/// <summary>Calculele notei de credit, fara acces la date.</summary>
public static class CreditCalculator
{
    /// <summary>
    /// Repartizarea unei sume pe baze, proportional (V6 regula 5, exemplul 4.4): fiecare parte rotunjita cu precizia valorii a firmei, ultima baza nenula preluand
    /// diferenta, ca suma partilor sa fie exact suma repartizata.
    /// </summary>
    public static IReadOnlyList<decimal> Split(decimal amount, IReadOnlyList<decimal> bases, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(bases);
        var total = bases.Sum();
        var parts = new decimal[bases.Count];
        if (total <= 0m)
        {
            return parts;
        }

        var left = amount;
        var last = -1;
        for (var i = 0; i < bases.Count; i++)
        {
            if (bases[i] <= 0m)
            {
                continue;
            }

            parts[i] = InvoiceCalculator.Money(amount * bases[i] / total, amounts);
            left -= parts[i];
            last = i;
        }

        parts[last] += left;
        return parts;
    }

    /// <summary>Valoarea stornata a unei cantitati: toata valoarea ramasa cand se storneaza tot restul, altfel proportional, cel mult valoarea ramasa.</summary>
    public static decimal ReversedNet(decimal lineNet, decimal lineQtyBase, decimal creditedQtyBase, decimal creditedNet, decimal qtyBase,
        PrecisionInfo amounts)
    {
        var openNet = lineNet - creditedNet;
        if (lineQtyBase == 0m || qtyBase == lineQtyBase - creditedQtyBase)
        {
            return openNet;
        }

        var part = InvoiceCalculator.Money(lineNet * qtyBase / lineQtyBase, amounts);
        return lineNet >= 0m ? Math.Min(part, openNet) : Math.Max(part, openNet);
    }
}

internal static class CreditErrors
{
    public const string FromInvoiceBehavior = "SalesCreditNote.FromInvoice";
    public const string FromReturnBehavior = "SalesCreditNote.FromReturn";
    public const string DiscountBehavior = "SalesCreditNote.Discount";

    public static ErpException OverInvoiced(string message) => new(ErpErrorKind.Conflict, "SALES_CREDIT_OVER_INVOICED", message);

    public static ErpException Mixed(string message) => new(ErpErrorKind.Validation, "SALES_CREDIT_MIXED_CUSTOMERS", message);

    /// <summary>Decizia D4 (02.15 M5): factura FV-MF se storneaza numai integral; reducerea de pret se face cu diferenta de pret pe linia fisei.</summary>
    public static ErpException AssetPartial() => new(ErpErrorKind.Validation, "SALES_CREDIT_ASSET_PARTIAL",
        "Factura de vânzare a mijloacelor fixe se stornează numai integral (fișa revine în evidență); pentru o reducere de preț folosiți nota de credit pentru diferența de preț.");

    public static ErpException AssetValue() => new(ErpErrorKind.Validation, "SALES_CREDIT_ASSET_VALUE",
        "Reducerea pe o factură de vânzare a mijloacelor fixe se face ca diferență de preț pe linia fișei, ca să ajusteze rezultatul vânzării.");
}
