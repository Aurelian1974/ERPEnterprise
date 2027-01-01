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
/// O linie a elementului. TVA-ul e cel din XML (A5 4.7, R303): <c>VatRateKnown</c> e <c>false</c> numai când linia trebuie să ia cota din XML (furnizor din România, altă
/// categorie decât AE) și nomenclatorul nu are una cu categoria și procentul ei; <c>ItemVatRatePct</c> = cota articolului de stoc, numai pe linia care ia cota normală din XML
/// și numai când diferă de ea. Centrul de cost și proiectul sunt ale regulii pe denumire care a potrivit linia (A1 4.3, R312).
/// </summary>
public sealed record InboxLineDto(long Id, short LineNo, string? SellerItemCode, string? BuyerItemCode, string? Gtin, string Name, string? UneceCode, decimal Qty,
    decimal UnitPrice, decimal NetAmount, string VatCategory, decimal VatRatePct, string? VatExemptionReasonCode, string? VatExemptionReason, bool VatRateKnown,
    decimal? ItemVatRatePct, int? ItemVariantId, string? VariantCode, string? VariantName, int? UomId, string? UomCode, byte? MatchStep,
    byte Confidence, string? SourceLineType, long? SourceDocumentId, long? SourceLineId, string? SourceNumber, int? ItemId, int? CostCenterId, string? CostCenterCode,
    int? ProjectId, string? ProjectCode, int? SupplierUomId, bool IsStockable);

/// <summary>
/// Un element cu liniile lui; <c>RememberMatches</c> = bifa „Ține minte pentru acest furnizor” propusă la potrivirea din ecran (EInvoiceAutoLearn); <c>CanReceive</c> = la
/// înregistrare se poate alege gestiunea, deci factura face și recepția (FF-REC, R313).
/// </summary>
public sealed record InboxItemDetail(InboxItemRow Header, string? OrderReference, string? DespatchReference, string? BillingReference, decimal NetAmount, decimal VatAmount,
    DateOnly? DueDate, string? StatusReason, bool RememberMatches, bool CanReceive, IReadOnlyList<InboxLineDto> Lines);

/// <summary>Rezultatul încărcării: elementele noi și câte fișiere erau deja în inbox (53402, arătat doar la încărcarea manuală).</summary>
public sealed record InboxImportResult(IReadOnlyList<long> Created, int Duplicates);

/// <summary>Potrivirea salvată a unei linii: varianta, UM-ul, pasul, încrederea, sursa propusă, centrul de cost și proiectul regulii.</summary>
public sealed record InboxLineMatch(long LineId, int? ItemVariantId, int? UomId, byte? MatchStep, byte Confidence, string? SourceLineType, long? SourceDocumentId,
    long? SourceLineId, int? CostCenterId, int? ProjectId);

public sealed record InboxSourceProposal(long LineId, string SourceLineType, long SourceDocumentId, long SourceLineId);

public interface IEInvoiceInboxStore
{
    Task<(long Id, bool Duplicate)> InsertAsync(int companyId, UblFile file, UblInvoice invoice, int userId, CancellationToken ct);

    Task<IReadOnlyList<InboxItemRow>> ListAsync(int companyId, InboxStatus? status, CancellationToken ct);

    Task<InboxItemDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Ca GetAsync, cu elementul blocat până la sfârșitul tranzacției: pentru comenzile care scriu pornind de la liniile citite.</summary>
    Task<InboxItemDetail?> GetForUpdateAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Partenerul după CUI și factura deja înregistrată a furnizorului cu aceeași cheie de număr (A5 4.1 pașii 2 și 5).</summary>
    Task<(int? PartnerId, long? InvoiceId)> LookupAsync(int companyId, string? fiscalCode, int? partnerId, string invoiceNo, SupplierInvoiceKind kind, CancellationToken ct);

    Task SaveMatchAsync(int companyId, long id, int? partnerId, InboxStatus status, IReadOnlyList<InboxLineMatch> lines, int userId, CancellationToken ct);

    Task<IReadOnlyList<InboxSourceProposal>> ProposeSourcesAsync(int companyId, long id, int partnerId, CancellationToken ct);

    Task SetStatusAsync(int companyId, long id, InboxStatus status, string? reason, long? invoiceId, int userId, CancellationToken ct);

    /// <summary>Elementul facturii stornate intern sau anulate revine „Gata” (A5 4.11, A5-A12); întoarce elementele redeschise.</summary>
    Task<IReadOnlyList<long>> ReopenForInvoiceAsync(int companyId, long invoiceId, int userId, CancellationToken ct);

    /// <summary>Cotele de TVA ale nomenclatorului (Nucleu), cu perioadele lor.</summary>
    Task<IReadOnlyList<EInvoiceVatRate>> GetVatRatesAsync(CancellationToken ct);
}

/// <summary>Codurile de eroare ale inbox-ului (A5 7).</summary>
public static class InboxErrorCodes
{
    public const string Duplicate = "PURCH_INBOX_DUPLICATE_INDEX";
    public const string PartnerUnknown = "PURCH_INBOX_PARTNER_UNKNOWN";
    public const string LineUnmatched = "PURCH_INBOX_LINE_UNMATCHED";
    public const string MatchNotKept = "PURCH_INBOX_MATCH_NOT_KEPT";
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

/// <summary>
/// Înregistrează elementul ca factură FF-EF în ciornă: liniile cu sursă din NIR-uri sau comenzi, cu cantitatea și prețul furnizorului, celelalte fără sursă. Cu
/// <c>WarehouseId</c>, factura se înregistrează ca FF-REC: marfa intră în gestiunea aceasta la validarea ei (A5 4.3, R313); numai fără NIR și fără comandă.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.InboxProcess)]
[Audited("Purch.Inbox.Register")]
public sealed record RegisterInboxItem(long Id, int? WarehouseId = null) : ICommand<SupplierInvoiceSaved>;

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
/// liniile trec prin cascada catalogului furnizorului (păstrând potrivirile confirmate de om), primesc sursa propusă, iar elementul devine Gata (toate liniile sigure, cele de
/// marfă cu sursă, și cu o cotă de TVA din nomenclator) sau Potrivit parțial.
/// </summary>
public sealed class InboxProcessor(IEInvoiceInboxStore store, ISupplierCatalog catalog, IPurchaseOrderStore orders, ICurrentContext context)
{
    public async Task<InboxItemDetail> ProcessAsync(long id, CancellationToken ct)
    {
        var companyId = context.CompanyId;
        var item = await store.GetForUpdateAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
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
        var results = await catalog.MatchAsync(companyId, partnerId.Value, [.. pending.Select(l => Incoming(item, l))], ct).ConfigureAwait(false);
        var matched = item.Lines.Select(l =>
        {
            var i = pending.IndexOf(l);
            if (i < 0)
            {
                return Kept(l);
            }

            var r = results[i];
            return new InboxLineMatch(l.Id, r.ItemVariantId, r.UomId, r.Step is { } s ? (byte)s : null, (byte)r.Confidence, null, null, null, r.SuggestedCostCenterId,
                r.SuggestedProjectId);
        }).ToList();
        var expenses = await ExpenseUnitsAsync(partnerId.Value, matched.Select(m => (m.ItemVariantId, m.UomId)), ct).ConfigureAwait(false);
        matched = [.. matched.Select(m => m.ItemVariantId is { } variant && expenses.TryGetValue(new OrderItemKey(variant, m.UomId), out var unit) ? m with { UomId = unit } : m)];
        await store.SaveMatchAsync(companyId, id, partnerId, InboxStatus.PartiallyMatched, matched, context.UserId, ct).ConfigureAwait(false);

        var final = kind == SupplierInvoiceKind.Invoice ? await WithSourcesAsync(id, partnerId.Value, matched, ct).ConfigureAwait(false) : matched;
        // Recitit: cota din XML se judecă după țara furnizorului, pe care elementul nou l-a primit abia acum (EInvoiceLineVat).
        var saved = await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
        // Linia de cheltuială potrivită sigur nu cere sursă (A5 4.1 pasul 6, R312); marfa fără NIR și fără comandă ține elementul la „Potrivit parțial”. Nota de credit se
        // înregistrează din factura sau returul ei, deci nu ajunge „Gata”.
        var expenseVariants = expenses.Keys.Select(k => k.ItemVariantId).ToHashSet();
        var ready = kind == SupplierInvoiceKind.Invoice && final.Count > 0 && saved.Lines.All(l => l.VatRateKnown)
            && final.All(m => m is { ItemVariantId: { } variant, Confidence: (byte)MatchConfidence.Certain } && (m.SourceLineId is not null || expenseVariants.Contains(variant)));
        await store.SaveMatchAsync(companyId, id, partnerId, ready ? InboxStatus.Ready : InboxStatus.PartiallyMatched, final, context.UserId, ct).ConfigureAwait(false);
        return await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw NotFound();
    }

    /// <summary>
    /// Elementul facturii anulate sau stornate intern revine „Gata” (A5 4.11), cu sursele propuse din nou: NIR-ul rămas de la factura stornată se facturează, nu se mai
    /// recepționează o dată din factura înregistrată iar (R313).
    /// </summary>
    public async Task ReopenAsync(long invoiceId, CancellationToken ct)
    {
        foreach (var id in await store.ReopenForInvoiceAsync(context.CompanyId, invoiceId, context.UserId, ct).ConfigureAwait(false))
        {
            await RefreshSourcesAsync(await store.GetForUpdateAsync(context.CompanyId, id, ct).ConfigureAwait(false) ?? throw NotFound(), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Sursele liniilor propuse din nou, după NIR-urile și comenzile de acum; articolele potrivite și starea elementului rămân. Nota de credit nu are surse aici.</summary>
    public async Task<InboxItemDetail> RefreshSourcesAsync(InboxItemDetail item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        var h = item.Header;
        if (h is not { PartnerId: { } partnerId, Status: InboxStatus.New or InboxStatus.PartiallyMatched or InboxStatus.Ready } || h.InvoiceTypeCode == "381")
        {
            return item;
        }

        var lines = await WithSourcesAsync(h.Id, partnerId, [.. item.Lines.Select(Kept)], ct).ConfigureAwait(false);
        await store.SaveMatchAsync(context.CompanyId, h.Id, partnerId, h.Status, lines, context.UserId, ct).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false) ?? throw NotFound();
    }

    /// <summary>Potrivirea salvată a liniei, fără sursă.</summary>
    private static InboxLineMatch Kept(InboxLineDto l) => new(l.Id, l.ItemVariantId, l.UomId, l.MatchStep, l.Confidence, null, null, null, l.CostCenterId, l.ProjectId);

    private async Task<List<InboxLineMatch>> WithSourcesAsync(long id, int partnerId, List<InboxLineMatch> lines, CancellationToken ct)
    {
        var sources = (await store.ProposeSourcesAsync(context.CompanyId, id, partnerId, ct).ConfigureAwait(false)).ToDictionary(s => s.LineId);
        return [.. lines.Select(m => sources.TryGetValue(m.LineId, out var s) ? m with
        {
            SourceLineType = s.SourceLineType, SourceDocumentId = s.SourceDocumentId, SourceLineId = s.SourceLineId,
        } : m)];
    }

    /// <summary>Linia elementului, ca intrare a potrivirii din catalogul furnizorului.</summary>
    internal static IncomingLine Incoming(InboxItemDetail item, InboxLineDto line) =>
        new(line.SellerItemCode, line.BuyerItemCode, line.Gtin, line.Name, line.UneceCode, Math.Abs(line.Qty), line.UnitPrice, item.OrderReference);

    /// <summary>
    /// UM-ul fiecărei perechi articol–UM cu articol nestocabil (perechile de marfă lipsesc din rezultat): unitatea furnizorului care nu e în setul articolului (lună, serviciu)
    /// se înlocuiește cu UM-ul lui implicit, fiindcă linia nu mișcă stoc, iar valoarea e cea din XML (A1 4.3, R312).
    /// </summary>
    internal async Task<IReadOnlyDictionary<OrderItemKey, int>> ExpenseUnitsAsync(int partnerId, IEnumerable<(int? ItemVariantId, int? UomId)> matches, CancellationToken ct)
    {
        var keys = matches.Where(m => m.ItemVariantId is not null).Select(m => new OrderItemKey(m.ItemVariantId!.Value, m.UomId)).Distinct().ToList();
        if (keys.Count == 0)
        {
            return new Dictionary<OrderItemKey, int>();
        }

        var items = (await orders.LoadLineDataAsync(context.CompanyId, partnerId, [.. keys.Concat(keys.Select(k => k with { UomId = null })).Distinct()], ct).ConfigureAwait(false))
            .Items;
        var usual = items.Where(i => i.RequestedUomId is null).ToDictionary(i => i.ItemVariantId, i => i.UomId);
        return items.Where(i => !i.IsStockable)
            .ToDictionary(i => new OrderItemKey(i.ItemVariantId, i.RequestedUomId), i => i.FactorToBase is null ? usual[i.ItemVariantId] : i.UomId);
    }

    internal static ErpException NotFound() => new(ErpErrorKind.NotFound, InboxErrorCodes.NotFound, "Elementul din inbox nu există.");
}

/// <summary>Înregistrarea unui element ca factură FF-EF în ciornă (A5 4.1 pasul 6), comună comenzii și ciornei automate (EInvoiceAutoDraft).</summary>
public sealed class InboxRegistration(IEInvoiceInboxStore store, ISupplierInvoiceStore invoices, SupplierInvoiceGenerator generator, SupplierInvoiceBuilder builder,
    InvoiceReceiptService receipts, IPurchaseOrderStore orders, ITransactionTypeService transactions, ICurrentContext context)
{
    /// <param name="warehouseId">Gestiunea în care intră marfa la validare (FF-REC); null = factura nu face recepția.</param>
    public async Task<SupplierInvoiceSaved> RegisterAsync(InboxItemDetail item, int? warehouseId, CancellationToken ct)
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

        // Înaintea liniilor: sursele vin cu furnizorul păstrat la unificare, deci refuzul ar vorbi de mai mulți furnizori, nu de cel inactiv.
        var partner = await builder.PartnerAsync(partnerId, ct).ConfigureAwait(false);
        InvoiceErrors.RequireActiveSupplier(partner);

        // Articolul „probabil” e o propunere: nu trece pe factură până nu îl confirmă un om (A1 4.3).
        if (item.Lines.FirstOrDefault(l => l.ItemVariantId is null || l.Confidence != (byte)MatchConfidence.Certain) is { } open)
        {
            throw new ErpException(ErpErrorKind.Validation, InboxErrorCodes.LineUnmatched, open.ItemVariantId is null
                ? $"Linia {open.LineNo} nu e potrivită cu un articol; potriviți-o înainte de înregistrare."
                : $"Linia {open.LineNo} are un articol propus, neconfirmat; confirmați-l sau alegeți altul înainte de înregistrare.");
        }

        if (warehouseId is not null && item.Lines.FirstOrDefault(l => l.SourceLineId is not null) is { } sourced)
        {
            throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_DATA",
                $"Linia {sourced.LineNo} vine din documentul {sourced.SourceNumber}; marfa ei nu se recepționează din factură. Reluați potrivirea și înregistrați factura fără gestiune.");
        }

        var code = warehouseId is null ? "FF-EF" : "FF-REC";
        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.SupplierInvoice, ct).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == code && t.IsActive)
            ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_NO_ACTIVE_TRANSACTION", $"Tranzacția {code} nu este activă sau nu vă este permisă.");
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
                overrides.Add(new InvoiceLineOverride(line.Qty * factor, line.NetAmount / line.Qty / factor, line.NetAmount, xmlVat, line.CostCenterId, line.ProjectId));
                continue;
            }

            // Linia cu minus (reducere, regularizare) nu ia marfă din nicio sursă; minusul stă pe cantitate, prețul e mereu pozitiv.
            var vat = xmlVat.For(partner, info.VatRateId, info.VatPercent, !info.IsStockable);
            var qty = line.NetAmount < 0m ? -Math.Abs(line.Qty) : Math.Abs(line.Qty);
            manual.Add(new InvoiceLineDraft(Settings.ItemLineKinds.Propose(info.IsStockable, info.InvoiceLineKind, vat.Percent), line.ItemVariantId!.Value, info.UomId, factor, qty,
                qty == 0m ? line.UnitPrice : line.NetAmount / qty, 0m, vat.VatRateId, vat.Percent, vat.OperationType, vat.OperationType == "A-NOD" ? 0m : 100m, 0m, line.CostCenterId,
                line.ProjectId, null, null, null, line.Name.Length > 500 ? line.Name[..500] : line.Name) { KnownNetAmount = line.NetAmount });
        }

        // Ziua primirii e a României, nu cea UTC (NET-29).
        var received = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(h.ReceivedAt, DateTimeKind.Utc), RomaniaTime.Zone));
        var header = new InvoiceHeaderInput(h.InvoiceNo, h.IssueDate, received, null, 4, h.SpvIndexNo, h.TotalAmount, item.DueDate, null, null,
            null, WarehouseId: warehouseId);
        var saved = await generator.GenerateAsync(transaction.Id, picks, header, overrides, partner, h.CurrencyCode.Trim(), manual, ct).ConfigureAwait(false);
        if (warehouseId is not null)
        {
            // Aceleași condiții ca la validare: altfel ciorna ar rămâne fără ieșire.
            var draft = await invoices.GetAsync(companyId, saved.Id, ct).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
            await receipts.EnsurePossibleAsync(draft, ct).ConfigureAwait(false);
        }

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
                await registration.RegisterAsync(item, null, ct).ConfigureAwait(false);
            }
        }

        return new InboxImportResult(created, duplicates);
    }
}

internal sealed class RefreshInboxItemHandler(InboxProcessor processor) : ICommandHandler<RefreshInboxItem, InboxItemDetail>
{
    public Task<InboxItemDetail> Handle(RefreshInboxItem request, CancellationToken cancellationToken) => processor.ProcessAsync(request.Id, cancellationToken);
}

internal sealed class RegisterInboxItemHandler(IEInvoiceInboxStore store, InboxProcessor processor, InboxRegistration registration, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RegisterInboxItem, SupplierInvoiceSaved>
{
    public async Task<SupplierInvoiceSaved> Handle(RegisterInboxItem request, CancellationToken cancellationToken)
    {
        var item = await store.GetForUpdateAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InboxProcessor.NotFound();
        if (request.WarehouseId is not null)
        {
            // Între timp marfa poate să fi intrat pe un NIR, după potrivirea elementului: linia cu sursă nu se mai recepționează din factură.
            item = await processor.RefreshSourcesAsync(item, cancellationToken).ConfigureAwait(false);
        }

        var saved = await registration.RegisterAsync(item, request.WarehouseId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.Inbox", request.Id, new { InvoiceId = saved.Id, request.WarehouseId });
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
