using Erp.Core.Contracts;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// Recepția dată la validarea facturii cu recepție (FF-REC, A5 4.3). <paramref name="ReceiptDate"/> gol: azi sau data facturii, după <c>ReceiptDateRule</c> (A1 3.7);
/// <paramref name="ConfirmNegativeMarkup"/>: adaosul negativ în gestiunea la preț cu amănuntul (A4 4.8).
/// </summary>
public sealed record InvoiceReceiptInput(DateOnly? ReceiptDate, IReadOnlyList<InvoiceReceiptLineInput>? Lines, bool ConfirmNegativeMarkup = false);

/// <summary>Loturile, seriile și termenele mărfii de pe o linie a facturii, în unitatea liniei.</summary>
public sealed record InvoiceReceiptLineInput(long LineId, IReadOnlyList<ReceiptTrackingInput> Tracking);

internal sealed class ValidateSupplierInvoiceValidator : AbstractValidator<ValidateSupplierInvoice>
{
    public ValidateSupplierInvoiceValidator() =>
        RuleForEach(x => x.Receipt!.Lines).ChildRules(l => l.RuleForEach(x => x.Tracking).SetValidator(new ReceiptTrackingValidator())).When(x => x.Receipt?.Lines is not null);
}

/// <summary>
/// NIR-ul facturii cu recepție (A5 4.3, 4.8 pasul 3): liniile de marfă ale facturii devin un NIR-FF validat, în gestiunea facturii, în tranzacția validării ei. O eroare la NIR
/// sau la stoc anulează și factura.
/// </summary>
public sealed class InvoiceReceiptService(ISupplierInvoiceStore store, IGoodsReceiptStore receipts, GoodsReceiptGenerator generator, GoodsReceiptPosting posting, ITransactionTypeService transactions,
    IPurchaseSettingsProvider settings, ICurrentContext context)
{
    public const string Behavior = "SupplierInvoice.WithReceipt";
    public const string InvoiceTransaction = "FF-REC";
    private const string ReceiptTransaction = "NIR-FF";
    private const string SeparateReceipt = "înregistrați factura fără gestiune și recepționați marfa pe un NIR separat.";

    /// <summary>Marfa care intră în stoc: liniile stocabile cu cantitate pozitivă. Cele cu minus (reduceri) nu ies din stoc de aici.</summary>
    public static IReadOnlyList<SupplierInvoiceLineDto> GoodsLines(SupplierInvoiceDetail invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return [.. invoice.Lines.Where(l => l is { LineKind: InvoiceLineKind.Goods, IsStockable: true, QtyBase: > 0m, NonStockAssetKind: 0 })];
    }

    /// <summary>
    /// Factura cu recepție se poate face: setarea firmei, gestiunea, cel puțin o linie de marfă, nicio marfă de import (NIR-ul ei cere DVI-ul, A6 4.4) sau dintr-o comandă,
    /// niciun NIR care are deja documentul ei și nicio comisie cerută de valoarea mărfii (procesul-verbal se face pe un NIR, A4 3.6).
    /// </summary>
    public async Task EnsurePossibleAsync(SupplierInvoiceDetail invoice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (!(await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false)).AllowInvoiceWithReceipt)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.WithReceiptNotAllowed, "Setările firmei nu permit factura cu recepție; marfa se recepționează pe un NIR separat.");
        }

        if (invoice.Header.WarehouseId is null)
        {
            throw InvoiceErrors.Conflict(PurchaseReceiptErrorCodes.ReceiptWarehouseInvalid, "Factura cu recepție nu are gestiunea în care intră marfa.");
        }

        var goods = GoodsLines(invoice);
        if (goods.Count == 0)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.WithReceiptNoGoods, "Factura cu recepție nu are nicio linie de marfă cu cantitate pozitivă.");
        }

        if (goods.Any(l => string.Equals(l.VatOperationType, IntraEuVatRules.Import, StringComparison.Ordinal)))
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.WithReceiptImport, "Marfa de import se recepționează pe un NIR de import, după declarația vamală, nu odată cu factura.");
        }

        // Comanda numără numai recepțiile făcute din ea (R289): nici NIR-ul ei de dinainte n-ar opri factura, nici factura un NIR de după, iar marfa ar intra de două ori în stoc.
        if (goods.FirstOrDefault(l => l.SourceLineId is not null) is { } ordered)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.WithReceiptFromOrder, $"Linia {ordered.LineNumber} vine din documentul {ordered.SourceNumber}; factura cu recepție preia "
                + "numai marfă fără comandă și fără NIR. Anulați ciorna, recepționați marfa din comandă și înregistrați factura din NIR.");
        }

        // Marfa primită pe un NIR cu numărul facturii (făcut de mână sau rămas de la factura stornată) ar intra a doua oară în stoc.
        var h = invoice.Header;
        if (await receipts.FindOfInvoiceAsync(context.CompanyId, h.PartnerId, h.SupplierDocNo, h.DocumentDate, ct).ConfigureAwait(false) is { } received)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.WithReceiptReceived,
                $"Marfa facturii {h.SupplierDocNo} este deja pe {(received.Number is null ? "un NIR în ciornă" : "NIR-ul " + received.Number)}; factura se înregistrează fără gestiune, ca marfa să nu intre de două ori în stoc.");
        }

        var rule = await receipts.GetRuleDataAsync(context.CompanyId, invoice.Header.PartnerId, ct).ConfigureAwait(false);
        if (GoodsReceiptRules.CommitteeRequired(rule.ReceiptCommitteeMode, rule.ReceiptCommitteeAboveRon, goods.Sum(l => l.NetAmountRon), []))
        {
            throw InvoiceErrors.Conflict(PurchaseReceiptErrorCodes.ReceiptCommitteeRequired,
                "Valoarea mărfii cere comisie de recepție, cu proces-verbal pe NIR: " + SeparateReceipt);
        }
    }

    /// <summary>
    /// Linia scrisă de mână nu spune de unde vine marfa: dacă e deja pe un NIR nefacturat al furnizorului, ar intra a doua oară în stoc. Din e-Factura, același NIR e propus ca
    /// sursă, iar linia cu sursă nu se recepționează. Se verifică toată marfa, la fiecare salvare: schimbarea furnizorului sau a datei aduce alte NIR-uri.
    /// </summary>
    public async Task EnsureNotReceivedAsync(SupplierInvoiceDetail invoice, bool isNew, CancellationToken ct)
    {
        var goods = GoodsLines(invoice);
        var h = invoice.Header;
        if (await receipts.FindUninvoicedAsync(context.CompanyId, h.PartnerId, h.DocumentDate, [.. goods.Select(l => l.ItemVariantId).Distinct()], ct).ConfigureAwait(false)
            is { } received)
        {
            throw InvoiceErrors.Conflict(InvoiceErrorCodes.WithReceiptReceived, $"Marfa de pe linia {goods.First(l => l.ItemVariantId == received.ItemVariantId).LineNumber} este deja "
                + $"pe NIR-ul {received.Number}, încă nefacturat; {(isNew ? "scrieți factura" : "anulați ciorna și scrieți factura din nou,")} fără gestiune, ca marfa să nu intre de două "
                + "ori în stoc.");
        }
    }

    /// <summary>Verificările dinaintea validării, ca o cerere greșită să nu ajungă până la NIR. Null = factura nu face NIR.</summary>
    public async Task<InvoiceReceiptInput?> PrepareAsync(SupplierInvoiceDetail invoice, InvoiceReceiptInput? input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (!string.Equals(invoice.Header.Behavior, Behavior, StringComparison.Ordinal))
        {
            // Corpul gol al cererii (`{}`) nu spune nimic despre recepție.
            return input is null or { ReceiptDate: null, Lines: null or { Count: 0 }, ConfirmNegativeMarkup: false } ? null
                : throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA", $"Factura pe tranzacția {invoice.Header.TransactionCode} nu face și recepția.");
        }

        if (!context.HasPermission(PurchasingPermissions.ReceiptValidate))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "PURCH_INVOICE_RECEIPT_FORBIDDEN", "Factura cu recepție validează și NIR-ul; cere dreptul Purch.Receipt.Validate.");
        }

        await EnsurePossibleAsync(invoice, ct).ConfigureAwait(false);
        var given = input?.Lines ?? [];
        var goods = GoodsLines(invoice).Select(l => l.Id).ToHashSet();
        if (given.Any(l => !goods.Contains(l.LineId)) || given.DistinctBy(l => l.LineId).Count() != given.Count)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "Loturile date nu corespund liniilor de marfă ale facturii; reîncărcați factura.");
        }

        return input ?? new InvoiceReceiptInput(null, null);
    }

    /// <summary>Creează și validează NIR-ul facturii deja validate și îl ține minte pe ea; întoarce NIR-ul și versiunea nouă a facturii.</summary>
    public async Task<(GoodsReceiptValidated Receipt, byte[] InvoiceVersion)> CreateAsync(SupplierInvoiceDetail invoice, InvoiceReceiptInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(input);
        var companyId = context.CompanyId;
        var transaction = await ManualTransactions.ByCodeAsync(transactions, companyId, PurchaseDocumentTypes.GoodsReceipt, ReceiptTransaction, ct).ConfigureAwait(false);
        var picks = GoodsLines(invoice).Select(l => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, invoice.Header.Id, l.Id, l.QtyBase, null, null)).ToList();
        var tracking = (input.Lines ?? []).ToDictionary(l => l.LineId, l => l.Tracking);
        var invoiced = new InvoicedReceipt(invoice.Header.ExchangeRate, invoice.Header.ExchangeRateDate,
            GoodsLines(invoice).ToDictionary(l => l.Id, l => new InvoicedReceiptLine(l.Qty, l.QtyBase, new InvoicedValue(l.NetAmount, l.NetAmountRon), tracking.GetValueOrDefault(l.Id) ?? [])));
        var draft = (await generator.GenerateAsync(transaction.Id, picks, input.ReceiptDate, invoice.Header.WarehouseId, invoiced, ct).ConfigureAwait(false)).Single();
        await EnsureAsInvoicedAsync(draft.Id, ct).ConfigureAwait(false);
        var receipt = await posting.ValidateAsync(draft.Id, input.ConfirmNegativeMarkup, ct).ConfigureAwait(false);
        return (receipt, await store.SetReceiptAsync(companyId, invoice.Header.Id, receipt.Id, context.UserId, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Marfa se recepționează întocmai ca pe factură (A5 4.3). Diferența pe care o calculează NIR-ul singur, lotul cu termenul rămas sub prag, scoate lotul din recepție până
    /// la o hotărâre luată pe NIR; aici NIR-ul nu se vede înainte de validare, deci factura ar trece cu mai puțină marfă decât are.
    /// </summary>
    private async Task EnsureAsInvoicedAsync(long receiptId, CancellationToken ct)
    {
        var receipt = await receipts.GetAsync(context.CompanyId, receiptId, ct).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        if (receipt.Discrepancies is [var first, ..])
        {
            throw InvoiceErrors.Conflict(PurchaseReceiptErrorCodes.ReceiptShelfLifeShort,
                $"Articolul {receipt.Lines.First(l => l.Id == first.LineId).VariantCode} are un lot cu termenul rămas sub pragul setat; refuzul sau acceptarea lui se hotărăște pe NIR: " + SeparateReceipt);
        }
    }
}
