using System.Globalization;
using MediatR;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Import;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Application.Quotations;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Analysis;

/// <summary>Tabelul unui raport A1–A6 din catalog, cu nota de perioada (null = perioada standard a raportului).</summary>
internal sealed record DocumentReport(string Title, string Sheet, ReportColumn[] Columns, List<IReadOnlyList<string?>> Rows, string? PeriodNote);

/// <summary>
/// Rapoartele A1–A6 din catalog (A7 10) pentru export si trimiterea programata: fiecare trece prin lista documentului (drepturile ei se verifica in pipeline) si
/// primeste filtrul comun de perioada. Rapoartele „care expira”, „in aprobare”, „deschise” arata starea curenta; perioada le filtreaza doar cand e data explicit.
/// </summary>
internal static class DocumentReportTables
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static ReportColumn Col(string key, string header) => new(key, header);

    private static ReportColumn Num(string key, string header) => new(key, header, true);

    private static string N(decimal? v) => v?.ToString("0.##", Inv) ?? string.Empty;

    private static string D(DateOnly? d) => d?.ToString("dd.MM.yyyy", Inv) ?? string.Empty;

    private static bool In(DateOnly d, DateOnly from, DateOnly to) => d >= from && d <= to;

    private static readonly Dictionary<PurchaseOrderStatus, string> OrderStatus = new()
    {
        [PurchaseOrderStatus.Draft] = "Ciornă", [PurchaseOrderStatus.PendingApproval] = "De aprobat", [PurchaseOrderStatus.Confirmed] = "Confirmată",
        [PurchaseOrderStatus.Closed] = "Închisă", [PurchaseOrderStatus.Approved] = "Aprobată", [PurchaseOrderStatus.Sent] = "Trimisă", [PurchaseOrderStatus.Cancelled] = "Anulată",
    };

    private static readonly Dictionary<byte, string> DocStatus = new() { [1] = "Ciornă", [2] = "În lucru", [3] = "Validat", [4] = "Stornat", [9] = "Anulat" };

    private static readonly Dictionary<byte, string> RfqStatusText = new()
    {
        [RfqStatus.Draft] = "Ciornă", [RfqStatus.Sent] = "Trimisă", [RfqStatus.Closed] = "Închisă", [RfqStatus.Awarded] = "Atribuită", [RfqStatus.Cancelled] = "Anulată",
    };

    private static readonly Dictionary<ImportShipmentStatus, string> ShipmentStatus = new()
    {
        [ImportShipmentStatus.Ordered] = "Comandat", [ImportShipmentStatus.Shipped] = "Expediat", [ImportShipmentStatus.InCustoms] = "În vamă",
        [ImportShipmentStatus.Arrived] = "Sosit", [ImportShipmentStatus.Received] = "Recepționat", [ImportShipmentStatus.CostsComplete] = "Costuri complete",
    };

    private static string Status<T>(Dictionary<T, string> map, T value)
        where T : notnull => map.GetValueOrDefault(value) ?? value.ToString() ?? string.Empty;

    public static async Task<DocumentReport?> BuildAsync(ISender sender, string code, DateOnly from, DateOnly to, bool explicitPeriod, DateOnly today, CancellationToken ct)
    {
        switch (code)
        {
            case "price-lists-expiring":
                {
                    var (start, end) = explicitPeriod ? (from, to) : (today, today.AddDays(30));
                    var rows = (await sender.Send(new GetSupplierPriceLists(Status: 2), ct).ConfigureAwait(false))
                        .Where(r => r.ValidTo is { } v && In(v, start, end)).OrderBy(r => r.ValidTo).ToList();
                    return new("Liste de prețuri care expiră", "Liste preturi", [Col("code", "Cod"), Col("name", "Denumire"), Col("supplier", "Furnizor"), Col("currency", "Moneda"),
                        Col("from", "Valabilă din"), Col("to", "Expiră la"), Num("lines", "Linii")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Code, r.Name, r.PartnerName, r.CurrencyCode, D(r.ValidFrom), D(r.ValidTo), r.LineCount.ToString(Inv)])],
                        $"Expiră între {D(start)} și {D(end)}");
                }

            case "requests-pending":
                {
                    var rows = (await sender.Send(new ListPurchaseRequests(OnlyMine: false, Status: PurchaseRequestStatus.PendingApproval), ct).ConfigureAwait(false))
                        .Where(r => !explicitPeriod || In(r.DocDate, from, to)).ToList();
                    return new("Referate în aprobare", "Referate", [Col("number", "Număr"), Col("date", "Data"), Col("requester", "Solicitant"), Col("neededBy", "Necesar la"),
                        Num("value", "Valoare estimată (lei)"), Num("level", "Nivelul curent")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, D(r.DocDate), r.RequesterName, D(r.NeededBy), N(r.EstimatedValueRon), r.CurrentLevel.ToString(Inv)])],
                        explicitPeriod ? null : "Starea curentă");
                }

            case "rfqs":
                {
                    var rows = (await sender.Send(new ListRfqs(), ct).ConfigureAwait(false)).Where(r => In(r.DocDate, from, to)).ToList();
                    return new("Cereri de ofertă", "Cereri", [Col("number", "Număr"), Col("date", "Data"), Col("buyer", "Achizitor"), Col("due", "Răspuns până la"),
                        Col("status", "Stare"), Num("suppliers", "Furnizori"), Num("quotes", "Oferte"), Num("value", "Valoare estimată (lei)")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, D(r.DocDate), r.BuyerName, D(r.ResponseDueAt), Status(RfqStatusText, r.Status),
                            r.SupplierCount.ToString(Inv), r.QuotationCount.ToString(Inv), N(r.EstimatedValueRon)])], null);
                }

            case "orders-open":
                {
                    var rows = (await sender.Send(new ListPurchaseOrders(), ct).ConfigureAwait(false))
                        .Where(r => r.Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.Confirmed)
                        .Where(r => !explicitPeriod || In(r.DocDate, from, to)).ToList();
                    return new("Comenzi deschise", "Comenzi", [Col("number", "Număr"), Col("date", "Data"), Col("supplier", "Furnizor"), Col("status", "Stare"),
                        Col("currency", "Moneda"), Num("net", "Valoare fără TVA"), Num("netRon", "Valoare (lei)"), Col("next", "Următoarea livrare"), Num("received", "Recepționat %"),
                        Num("invoiced", "Facturat %"), Col("overdue", "Întârziată")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, D(r.DocDate), r.PartnerName, Status(OrderStatus, r.Status), r.CurrencyCode, N(r.NetAmount),
                            N(r.NetAmountRon), D(r.NextExpectedDate), N(r.ReceivedPct), N(r.InvoicedPct), r.IsOverdue ? "Da" : "Nu"])],
                        explicitPeriod ? null : "Starea curentă");
                }

            case "receipts":
                {
                    var rows = await sender.Send(new ListGoodsReceipts(From: from, To: to), ct).ConfigureAwait(false);
                    return new("Recepții pe perioadă", "Receptii", [Col("number", "Număr"), Col("date", "Data"), Col("supplier", "Furnizor"), Col("doc", "Document furnizor"),
                        Col("status", "Stare"), Num("netRon", "Valoare (lei)"), Num("vatRon", "TVA (lei)"), Num("invoiced", "Facturat %")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, D(r.ReceiptDate), r.PartnerName, r.SupplierDocNo, Status(DocStatus, (byte)r.Status),
                            N(r.NetAmountRon), N(r.VatAmountRon), N(r.InvoicedPct)])], null);
                }

            case "invoices":
                {
                    var rows = await sender.Send(new ListSupplierInvoices(From: from, To: to), ct).ConfigureAwait(false);
                    return new("Facturi furnizori", "Facturi", [Col("number", "Număr"), Col("supplierDoc", "Factura furnizorului"), Col("kind", "Fel"), Col("date", "Data"),
                        Col("supplier", "Furnizor"), Col("status", "Stare"), Col("currency", "Moneda"), Num("total", "Total"), Num("totalRon", "Total (lei)"),
                        Col("blocked", "Blocată la plată")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, r.SupplierDocNo,
                            r.DocKind switch { SupplierInvoiceKind.Advance => "Avans", SupplierInvoiceKind.CreditNote => "Notă de credit", _ => "Factură" }, D(r.DocumentDate),
                            r.PartnerName, Status(DocStatus, (byte)r.Status), r.CurrencyCode, N(r.TotalAmount), N(r.TotalAmountRon), r.PaymentBlockReason is null ? "Nu" : "Da"])],
                        null);
                }

            case "customs":
                {
                    var rows = await sender.Send(new ListCustomsDeclarations(from, to), ct).ConfigureAwait(false);
                    return new("Registrul DVI", "DVI", [Col("number", "Număr"), Col("mrn", "MRN"), Col("date", "Data"), Col("supplier", "Furnizor"), Col("status", "Stare"),
                        Num("customs", "Valoarea în vamă (lei)"), Num("duty", "Taxe vamale (lei)"), Num("vat", "TVA (lei)")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, r.Mrn, D(r.DeclarationDate), r.PartnerName, Status(DocStatus, (byte)r.Status), N(r.CustomsValueRon),
                            N(r.DutyRon), N(r.VatRon)])], null);
                }

            case "import-shipments":
                {
                    var rows = (await sender.Send(new ListImportShipments(), ct).ConfigureAwait(false))
                        .Where(r => !explicitPeriod || (r.Eta ?? r.Etd) is not { } d || In(d, from, to)).ToList();
                    return new("Importuri deschise", "Importuri", [Col("number", "Număr"), Col("supplier", "Furnizor"), Col("incoterm", "Incoterm"), Col("container", "Container"),
                        Col("etd", "Plecare"), Col("eta", "Sosire estimată"), Col("status", "Stare"), Num("documents", "Documente")],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.Number, r.PartnerName, r.Incoterm, r.ContainerOrVehicleNo, D(r.Etd), D(r.Eta),
                            Status(ShipmentStatus, r.Status), r.Documents.Count.ToString(Inv)])],
                        explicitPeriod ? null : "Starea curentă");
                }

            default:
                return null;
        }
    }
}
