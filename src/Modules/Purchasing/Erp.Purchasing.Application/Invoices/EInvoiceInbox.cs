using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Invoices;

// Inbox-ul e-Factura (02.04, A5 3.1, 4.1; pasul A5.4): încărcarea manuală a XML-ului sau a arhivei SPV (decizia 2), furnizorul după CUI, potrivirea liniilor cu cascada din A1 4.3,
// sursele propuse, legarea facturii deja înregistrate, înregistrarea ca FF-EF, ignorarea și respingerea comercială.

/// <summary>Starea elementului (A5 3.1): 1 Nou · 2 Potrivit parțial · 3 Gata · 4 Înregistrat · 8 Ignorat · 9 Respins comercial.</summary>
public enum InboxStatus : byte
{
    New = 1,
    PartiallyMatched = 2,
    Ready = 3,
    Registered = 4,
    Ignored = 8,
    Rejected = 9,
}

public sealed record InboxItemRow(long Id, string SpvIndexNo, string InvoiceNo, DateOnly IssueDate, string? SupplierFiscalCode, string? SupplierName, int? PartnerId,
    string? PartnerName, string CurrencyCode, decimal TotalAmount, string InvoiceTypeCode, InboxStatus Status, long? InvoiceId, string? InvoiceNumber, DateTime ReceivedAt);

/// <summary>
/// O linie a elementului. TVA-ul e cel din XML (A5 4.7, R303): <c>VatRateKnown</c> = nomenclatorul are o cotă cu categoria și procentul lui; <c>ItemVatRatePct</c> = cota
/// articolului de stoc, numai când diferă de cota normală din XML.
/// </summary>
public sealed record InboxLineDto(long Id, short LineNo, string? SellerItemCode, string? BuyerItemCode, string? Gtin, string Name, string? UneceCode, decimal Qty,
    decimal UnitPrice, decimal NetAmount, string VatCategory, decimal VatRatePct, string? VatExemptionReasonCode, string? VatExemptionReason, bool VatRateKnown,
    decimal? ItemVatRatePct, int? ItemVariantId, string? VariantCode, string? VariantName, int? UomId, byte? MatchStep,
    byte Confidence, string? SourceLineType, long? SourceDocumentId, long? SourceLineId, string? SourceNumber);

public sealed record InboxItemDetail(InboxItemRow Header, string? OrderReference, string? DespatchReference, string? BillingReference, decimal NetAmount, decimal VatAmount,
    DateOnly? DueDate, string? StatusReason, IReadOnlyList<InboxLineDto> Lines);

/// <summary>Rezultatul încărcării: elementele noi și câte fișiere erau deja în inbox (53402, arătat doar la încărcarea manuală).</summary>
public sealed record InboxImportResult(IReadOnlyList<long> Created, int Duplicates);

/// <summary>Potrivirea salvată a unei linii: varianta, UM-ul, pasul, încrederea și sursa propusă.</summary>
public sealed record InboxLineMatch(long LineId, int? ItemVariantId, int? UomId, byte? MatchStep, byte Confidence, string? SourceLineType, long? SourceDocumentId,
    long? SourceLineId);

public sealed record InboxSourceProposal(long LineId, string SourceLineType, long SourceDocumentId, long SourceLineId);

public interface IEInvoiceInboxStore
{
    Task<(long Id, bool Duplicate)> InsertAsync(int companyId, UblFile file, UblInvoice invoice, int userId, CancellationToken ct);

    Task<IReadOnlyList<InboxItemRow>> ListAsync(int companyId, InboxStatus? status, CancellationToken ct);

    Task<InboxItemDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Partenerul după CUI și factura deja înregistrată a furnizorului cu aceeași cheie de număr (A5 4.1 pașii 2 și 5).</summary>
    Task<(int? PartnerId, long? InvoiceId)> LookupAsync(int companyId, string? fiscalCode, int? partnerId, string invoiceNo, SupplierInvoiceKind kind, CancellationToken ct);

    Task SaveMatchAsync(int companyId, long id, int? partnerId, InboxStatus status, IReadOnlyList<InboxLineMatch> lines, int userId, CancellationToken ct);

    Task<IReadOnlyList<InboxSourceProposal>> ProposeSourcesAsync(int companyId, long id, int partnerId, CancellationToken ct);

    Task SetStatusAsync(int companyId, long id, InboxStatus status, string? reason, long? invoiceId, int userId, CancellationToken ct);

    /// <summary>Elementul facturii stornate intern sau anulate revine „Gata” (A5 4.11, A5-A12).</summary>
    Task ReopenForInvoiceAsync(int companyId, long invoiceId, int userId, CancellationToken ct);

    /// <summary>Cotele de TVA ale nomenclatorului (Nucleu), cu perioadele lor.</summary>
    Task<IReadOnlyList<EInvoiceVatRate>> GetVatRatesAsync(CancellationToken ct);
}

/// <summary>Codurile de eroare ale inbox-ului (A5 7).</summary>
public static class InboxErrorCodes
{
    public const string Duplicate = "PURCH_INBOX_DUPLICATE_INDEX";
    public const string PartnerUnknown = "PURCH_INBOX_PARTNER_UNKNOWN";
    public const string LineUnmatched = "PURCH_INBOX_LINE_UNMATCHED";
    public const string CreditNote = "PURCH_INBOX_CREDIT_NOTE";
    public const string VatRateUnknown = "PURCH_INBOX_VAT_RATE_UNKNOWN";
    public const string NotFound = "PURCH_NOT_FOUND";
}

// ---------- Cereri ----------

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxView)]
public sealed record ListInboxItems(InboxStatus? Status = null) : IQuery<IReadOnlyList<InboxItemRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxView)]
public sealed record GetInboxItem(long Id) : IQuery<InboxItemDetail>;

/// <summary>Încarcă un XML e-Factura sau arhiva ZIP descărcată din SPV (conținutul în base64); fiecare factură devine un element potrivit imediat (A5 4.1 pașii 1–6).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.Import")]
public sealed record ImportEInvoices(string FileName, string ContentBase64) : ICommand<InboxImportResult>;

/// <summary>Reia potrivirea unui element (după crearea partenerului sau a articolului lipsă).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.Refresh")]
public sealed record RefreshInboxItem(long Id) : ICommand<InboxItemDetail>;

/// <summary>Potrivirea manuală a unei linii: varianta și UM-ul alese de om; se învață în catalogul furnizorului (EInvoiceAutoLearn) și se caută din nou sursa.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.MatchLine")]
public sealed record MatchInboxLine(long ItemId, long LineId, int ItemVariantId, int? UomId) : ICommand<InboxItemDetail>;

/// <summary>Înregistrează elementul ca factură FF-EF în ciornă: liniile cu sursă din NIR-uri sau comenzi, cu cantitatea și prețul furnizorului, celelalte fără sursă.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.Register")]
public sealed record RegisterInboxItem(long Id) : ICommand<SupplierInvoiceSaved>;

/// <summary>Leagă elementul de o factură deja înregistrată (de pe hârtie, sau o notă de credit FS-FF / FS-RT): factura primește indexul SPV (EInvoiceStatus 4).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.Link")]
public sealed record LinkInboxItem(long Id, long InvoiceId) : ICommand<bool>;

/// <summary>Ignoră elementul (dublură, nu privește firma, test) sau îl respinge comercial (A5 4.1 pașii 7–8), cu motiv; elementul rămâne.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.Ignore")]
public sealed record IgnoreInboxItem(long Id, string Reason, bool Reject = false) : ICommand<bool>;

internal sealed class ImportEInvoicesValidator : AbstractValidator<ImportEInvoices>
{
    public ImportEInvoicesValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().WithMessage("Fișierul nu are nume.").MaximumLength(260);
        RuleFor(x => x.ContentBase64).NotEmpty().WithMessage("Fișierul e gol.")
            .Must(c => c.Length <= 14_000_000).WithMessage("Fișierul depășește 10 MB.");
    }
}

internal sealed class IgnoreInboxItemValidator : AbstractValidator<IgnoreInboxItem>
{
    public IgnoreInboxItemValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Motivul este obligatoriu.").MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
}

/// <summary>
/// Potrivirea unui element (A5 4.1 pașii 2–5): furnizorul după CUI; fără el, elementul rămâne Nou („Furnizor nou”). Factura deja înregistrată de pe hârtie se leagă; altfel
/// liniile trec prin cascada catalogului furnizorului (păstrând potrivirile confirmate de om), primesc sursa propusă, iar elementul devine Gata (toate liniile sigure, cu sursă
/// și cu o cotă de TVA din nomenclator) sau Potrivit parțial.
/// </summary>
public sealed class InboxProcessor(IEInvoiceInboxStore store, ISupplierCatalog catalog, ICurrentContext context)
{
    public async Task<InboxItemDetail> ProcessAsync(long id, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var item = await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
        var h = item.Header;
        if (h.Status is not (InboxStatus.New or InboxStatus.PartiallyMatched or InboxStatus.Ready))
        {
            return item;
        }

        var kind = h.InvoiceTypeCode == "381" ? SupplierInvoiceKind.CreditNote : SupplierInvoiceKind.Invoice;
        var (partnerId, registered) = await store.LookupAsync(companyId, h.SupplierFiscalCode, h.PartnerId, h.InvoiceNo, kind, ct).ConfigureAwait(false);
        if (partnerId is null)
        {
            await store.SaveMatchAsync(companyId, id, null, InboxStatus.New, [], context.UserId, ct).ConfigureAwait(false);
            return await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
        }

        if (registered is { } invoiceId)
        {
            // Factura deja înregistrată de pe hârtie sau PDF (pasul 5): elementul se leagă, nu se creează alta.
            await store.SaveMatchAsync(companyId, id, partnerId, h.Status, [], context.UserId, ct).ConfigureAwait(false);
            await store.SetStatusAsync(companyId, id, InboxStatus.Registered, null, invoiceId, context.UserId, ct).ConfigureAwait(false);
            return await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
        }

        var pending = item.Lines.Where(l => l.Confidence != (byte)MatchConfidence.Certain || l.ItemVariantId is null).ToList();
        var results = pending.Count == 0 ? [] : await catalog.MatchAsync(companyId, partnerId.Value,
            [.. pending.Select(l => new IncomingLine(l.SellerItemCode, l.BuyerItemCode, l.Gtin, l.Name, l.UneceCode, Math.Abs(l.Qty), l.UnitPrice, item.OrderReference))], ct)
            .ConfigureAwait(false);
        var matched = item.Lines.Select(l =>
        {
            var i = pending.IndexOf(l);
            if (i < 0)
            {
                return new InboxLineMatch(l.Id, l.ItemVariantId, l.UomId, l.MatchStep, l.Confidence, null, null, null);
            }

            var r = results[i];
            return new InboxLineMatch(l.Id, r.ItemVariantId, r.UomId, r.Step is { } s ? (byte)s : null, (byte)r.Confidence, null, null, null);
        }).ToList();
        await store.SaveMatchAsync(companyId, id, partnerId, InboxStatus.PartiallyMatched, matched, context.UserId, ct).ConfigureAwait(false);

        var sources = kind == SupplierInvoiceKind.Invoice
            ? (await store.ProposeSourcesAsync(companyId, id, partnerId.Value, ct).ConfigureAwait(false)).ToDictionary(s => s.LineId)
            : [];
        var final = matched.Select(m => sources.TryGetValue(m.LineId, out var s) ? m with
        {
            SourceLineType = s.SourceLineType, SourceDocumentId = s.SourceDocumentId, SourceLineId = s.SourceLineId,
        } : m).ToList();
        // Recitit: cota din XML se judecă după țara furnizorului, pe care elementul nou l-a primit abia acum (EInvoiceLineVat).
        var saved = await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
        var ready = final.Count > 0 && saved.Lines.All(l => l.VatRateKnown)
            && final.All(m => m.ItemVariantId is not null && m.Confidence == (byte)MatchConfidence.Certain && m.SourceLineId is not null);
        await store.SaveMatchAsync(companyId, id, partnerId, ready ? InboxStatus.Ready : InboxStatus.PartiallyMatched, final, context.UserId, ct).ConfigureAwait(false);
        return await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
    }

    internal static ErpException NotFound() => new(ErpErrorKind.NotFound, InboxErrorCodes.NotFound, "Elementul din inbox nu există.");
}

/// <summary>Înregistrarea unui element ca factură FF-EF în ciornă (A5 4.1 pasul 6), comună comenzii și ciornei automate (EInvoiceAutoDraft).</summary>
public sealed class InboxRegistration(IEInvoiceInboxStore store, SupplierInvoiceGenerator generator, SupplierInvoiceBuilder builder, IPurchaseOrderStore orders,
    ITransactionTypeService transactions, ICurrentContext context)
{
    public async Task<SupplierInvoiceSaved> RegisterAsync(InboxItemDetail item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        var companyId = context.CompanyId;
        var h = item.Header;
        if (h.Status is not (InboxStatus.New or InboxStatus.PartiallyMatched or InboxStatus.Ready))
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVOICE_NOT_EDITABLE", "Elementul din inbox a fost deja înregistrat, ignorat sau respins.");
        }

        if (h.PartnerId is not { } partnerId)
        {
            throw new ErpException(ErpErrorKind.Conflict, InboxErrorCodes.PartnerUnknown, "Furnizorul elementului nu există încă; creați întâi partenerul.");
        }

        if (h.InvoiceTypeCode == "381")
        {
            throw new ErpException(ErpErrorKind.Conflict, InboxErrorCodes.CreditNote,
                "Nota de credit se înregistrează din factura sau returul ei (FS-FF, FS-RT) și apoi se leagă de elementul din inbox.");
        }

        if (item.Lines.Any(l => l.ItemVariantId is null))
        {
            throw new ErpException(ErpErrorKind.Validation, InboxErrorCodes.LineUnmatched, "Fiecare linie trebuie potrivită cu un articol înainte de înregistrare.");
        }

        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.SupplierInvoice, ct).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == "FF-EF" && t.IsActive)
            ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_NO_ACTIVE_TRANSACTION", "Tranzacția FF-EF nu este activă sau nu vă este permisă.");
        var partner = await builder.PartnerAsync(partnerId, ct).ConfigureAwait(false);
        var data = await orders.LoadLineDataAsync(companyId, partnerId, [.. item.Lines.Select(l => new OrderItemKey(l.ItemVariantId!.Value, l.UomId)).Distinct()], ct)
            .ConfigureAwait(false);

        var rates = await store.GetVatRatesAsync(ct).ConfigureAwait(false);
        var picks = new List<GenerationPick>();
        var overrides = new List<InvoiceLineOverride?>();
        var manual = new List<InvoiceLineDraft>();
        foreach (var line in item.Lines)
        {
            var info = data.Items.FirstOrDefault(i => i.ItemVariantId == line.ItemVariantId && (line.UomId is null || i.UomId == line.UomId))
                ?? data.Items.First(i => i.ItemVariantId == line.ItemVariantId);
            var factor = info.FactorToBase is { } f and > 0m ? f : 1m;
            // Valoarea liniei e cea scrisă de furnizor, nu cantitatea × prețul scos din ea (R219): 10.000,00 / 30.000 × 30.000 ar da 9.999,99 la rotunjirea spre zero.
            // Cota și tipul de operațiune sunt cele din XML, și pe linia cu sursă (R303).
            var xmlVat = new EInvoiceLineVat(line.LineNo, line.VatCategory, line.VatRatePct, h.IssueDate, rates);
            if (line is { SourceLineType: { } sourceType, Qty: > 0m, NetAmount: >= 0m })
            {
                picks.Add(new GenerationPick(sourceType, line.SourceDocumentId!.Value, line.SourceLineId, line.Qty * factor, null, null));
                overrides.Add(new InvoiceLineOverride(line.Qty * factor, line.NetAmount / line.Qty / factor, line.NetAmount, xmlVat));
                continue;
            }

            // Linia cu minus (reducere, regularizare) nu ia marfă din nicio sursă; minusul stă pe cantitate, prețul e mereu pozitiv.
            var vat = xmlVat.For(partner, info.VatRateId, info.VatPercent, !info.IsStockable);
            var qty = line.NetAmount < 0m ? -Math.Abs(line.Qty) : Math.Abs(line.Qty);
            manual.Add(new InvoiceLineDraft(Settings.ItemLineKinds.Propose(info.IsStockable, info.InvoiceLineKind, vat.Percent), line.ItemVariantId!.Value, info.UomId, factor, qty,
                qty == 0m ? line.UnitPrice : line.NetAmount / qty, 0m, vat.VatRateId, vat.Percent, vat.OperationType, vat.OperationType == "A-NOD" ? 0m : 100m, 0m, null, null, null,
                null, null, line.Name.Length > 500 ? line.Name[..500] : line.Name) { KnownNetAmount = line.NetAmount });
        }

        // Ziua primirii e a României, nu cea UTC (NET-29).
        var received = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(h.ReceivedAt, DateTimeKind.Utc), RomaniaTime.Zone));
        var header = new InvoiceHeaderInput(h.InvoiceNo, h.IssueDate, received, null, 4, h.SpvIndexNo, h.TotalAmount, item.DueDate, null, null,
            null);
        var saved = await generator.GenerateAsync(transaction.Id, picks, header, overrides, partner, h.CurrencyCode.Trim(), manual, ct).ConfigureAwait(false);
        await store.SetStatusAsync(companyId, h.Id, InboxStatus.Registered, null, saved.Id, context.UserId, ct).ConfigureAwait(false);
        return saved;
    }
}

internal sealed class ListInboxItemsHandler(IEInvoiceInboxStore store, ICurrentContext context) : IQueryHandler<ListInboxItems, IReadOnlyList<InboxItemRow>>
{
    public Task<IReadOnlyList<InboxItemRow>> Handle(ListInboxItems request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, cancellationToken);
}

internal sealed class GetInboxItemHandler(IEInvoiceInboxStore store, ICurrentContext context) : IQueryHandler<GetInboxItem, InboxItemDetail>
{
    public async Task<InboxItemDetail> Handle(GetInboxItem request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InboxProcessor.NotFound();
}

internal sealed class ImportEInvoicesHandler(InboxImporter importer, IAuditScope audit) : ICommandHandler<ImportEInvoices, InboxImportResult>
{
    public async Task<InboxImportResult> Handle(ImportEInvoices request, CancellationToken cancellationToken)
    {
        byte[] content;
        try
        {
            content = Convert.FromBase64String(request.ContentBase64);
        }
        catch (FormatException)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INBOX_INVALID_XML", "Conținutul fișierului nu este valid.");
        }

        var result = await importer.ImportAsync(request.FileName, content, cancellationToken).ConfigureAwait(false);
        if (result.Created.Count == 0 && result.Duplicates > 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, InboxErrorCodes.Duplicate, "Factura din fișier este deja în inbox.");
        }

        audit.Describe("Purch.Inbox", result.Created.FirstOrDefault(), new { request.FileName, Created = result.Created.Count, result.Duplicates });
        return result;
    }
}

/// <summary>
/// Prelucrarea unui fisier e-Factura (XML sau arhiva SPV) in inbox (A5 4.1 pasii 1–6): fiecare factura noua devine element potrivit imediat, inregistrat ca
/// ciorna cand EInvoiceAutoDraft e pornit; facturile deja in inbox (acelasi index SPV) se numara ca dubluri. Aceeasi pentru incarcarea manuala si pentru
/// facturile descarcate de Integrari (FacturaDescarcataSPV, 02.14 decizia 5).
/// </summary>
public sealed class InboxImporter(IEInvoiceInboxStore store, InboxProcessor processor, InboxRegistration registration, IPurchaseSettingsProvider settings,
    ICurrentContext context)
{
    public async Task<InboxImportResult> ImportAsync(string fileName, byte[] content, CancellationToken ct)
    {
        var autoDraft = (await settings.GetAsync(context.CompanyId, ct).ConfigureAwait(false)).EInvoiceAutoDraft;
        var created = new List<long>();
        var duplicates = 0;
        foreach (var file in UblInvoiceReader.Unpack(fileName, content))
        {
            var invoice = UblInvoiceReader.Parse(file.Xml);
            var (id, duplicate) = await store.InsertAsync(context.CompanyId, file, invoice, context.UserId, ct).ConfigureAwait(false);
            if (duplicate)
            {
                duplicates++;
                continue;
            }

            created.Add(id);
            var item = await processor.ProcessAsync(id, ct).ConfigureAwait(false);
            if (autoDraft && item.Header.Status == InboxStatus.Ready)
            {
                await registration.RegisterAsync(item, ct).ConfigureAwait(false);
            }
        }

        return new InboxImportResult(created, duplicates);
    }
}

internal sealed class RefreshInboxItemHandler(InboxProcessor processor) : ICommandHandler<RefreshInboxItem, InboxItemDetail>
{
    public Task<InboxItemDetail> Handle(RefreshInboxItem request, CancellationToken cancellationToken) => processor.ProcessAsync(request.Id, cancellationToken);
}

internal sealed class MatchInboxLineHandler(IEInvoiceInboxStore store, InboxProcessor processor, ISupplierCatalog catalog, IPurchaseOrderStore orders,
    IPurchaseSettingsProvider settings, ICurrentContext context) : ICommandHandler<MatchInboxLine, InboxItemDetail>
{
    public async Task<InboxItemDetail> Handle(MatchInboxLine request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var item = await store.GetAsync(companyId, request.ItemId, cancellationToken).ConfigureAwait(false) ?? throw InboxProcessor.NotFound();
        var line = item.Lines.FirstOrDefault(l => l.Id == request.LineId) ?? throw InboxProcessor.NotFound();
        if (item.Header.PartnerId is not { } partnerId)
        {
            throw new ErpException(ErpErrorKind.Conflict, InboxErrorCodes.PartnerUnknown, "Furnizorul elementului nu există încă; creați întâi partenerul.");
        }

        var data = await orders.LoadLineDataAsync(companyId, partnerId, [new OrderItemKey(request.ItemVariantId, request.UomId)], cancellationToken).ConfigureAwait(false);
        var info = data.Items.FirstOrDefault(i => i.ItemVariantId == request.ItemVariantId && i.FactorToBase is > 0m)
            ?? throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "Unitatea de măsură nu face parte din setul articolului.");
        var lines = item.Lines.Select(l => l.Id == line.Id
            ? new InboxLineMatch(l.Id, request.ItemVariantId, info.UomId, null, (byte)MatchConfidence.Certain, null, null, null)
            : new InboxLineMatch(l.Id, l.ItemVariantId, l.UomId, l.MatchStep, l.Confidence, l.SourceLineType, l.SourceDocumentId, l.SourceLineId)).ToList();
        await store.SaveMatchAsync(companyId, item.Header.Id, partnerId, item.Header.Status, lines, context.UserId, cancellationToken).ConfigureAwait(false);

        if ((await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false)).EInvoiceAutoLearn)
        {
            await catalog.LearnAsync(companyId, partnerId, new IncomingLine(line.SellerItemCode, line.BuyerItemCode, line.Gtin, line.Name, line.UneceCode, Math.Abs(line.Qty),
                line.UnitPrice, item.OrderReference), request.ItemVariantId, info.UomId, cancellationToken).ConfigureAwait(false);
        }

        return await processor.ProcessAsync(item.Header.Id, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class RegisterInboxItemHandler(IEInvoiceInboxStore store, InboxRegistration registration, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RegisterInboxItem, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(RegisterInboxItem request, CancellationToken cancellationToken)
    {
        var item = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InboxProcessor.NotFound();
        var saved = await registration.RegisterAsync(item, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.Inbox", request.Id, new { InvoiceId = saved.Id });
        return saved;
    }
}

internal sealed class LinkInboxItemHandler(IEInvoiceInboxStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<LinkInboxItem, bool>
{
    public async Task<bool> Handle(LinkInboxItem request, CancellationToken cancellationToken)
    {
        await store.SetStatusAsync(context.CompanyId, request.Id, InboxStatus.Registered, null, request.InvoiceId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.Inbox", request.Id, new { request.InvoiceId, Linked = true });
        return true;
    }
}

internal sealed class IgnoreInboxItemHandler(IEInvoiceInboxStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<IgnoreInboxItem, bool>
{
    public async Task<bool> Handle(IgnoreInboxItem request, CancellationToken cancellationToken)
    {
        await store.SetStatusAsync(context.CompanyId, request.Id, request.Reject ? InboxStatus.Rejected : InboxStatus.Ignored, request.Reason.Trim(), null, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.Inbox", request.Id, new { request.Reject, request.Reason });
        return true;
    }
}
