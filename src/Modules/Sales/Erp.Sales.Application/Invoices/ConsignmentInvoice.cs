using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Invoices;

// Vanzari V5.2 (02.03, V5 4.6; V4 2 regula 8, 3.10): factura de consignatie FV-CSG din raportul de consum validat, cu preturile listei clientului (motorul V2)
// la data facturii; la validare marfa iese din gestiunea „La terti” a clientului (ISSUE_SALE, FEFO), cu costul pe linie, iar raportul trece in Facturat.

/// <summary>Ciorna facturii de consignatie din raportul de consum validat si nefacturat (o singura factura pe raport, 52502).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceEdit)]
[Audited("Sales.Invoice.Consignment")]
public sealed record GenerateConsignmentInvoice(long ConsignmentReportId, DateOnly? DocDate = null, int? TransactionTypeId = null) : ICommand<SalesDocumentSaved>;

public sealed class GenerateConsignmentInvoiceValidator : AbstractValidator<GenerateConsignmentInvoice>
{
    public GenerateConsignmentInvoiceValidator() => RuleFor(x => x.ConsignmentReportId).GreaterThan(0);
}

internal sealed class GenerateConsignmentInvoiceHandler(IInvoiceStore store, InvoiceBuilder builder, DeliveryNoteBuilder notes, ITransactionTypeService transactions,
    ICustomerTermsProvider terms, ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<GenerateConsignmentInvoice, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(GenerateConsignmentInvoice request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var source = await store.GetConsignmentSourceAsync(companyId, request.ConsignmentReportId, cancellationToken).ConfigureAwait(false);
        if (source.Count == 0)
        {
            throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Raportul de consum nu există în firmă.");
        }

        var report = source[0];
        if (report.Status != ConsignmentReportStatusCode.Validated || report.InvoiceId is not null)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_INV_SOURCE_INVOICED",
                $"Raportul de consum {report.Number} nu se facturează (nu e validat sau e deja facturat).");
        }

        var transaction = await InvoiceTransactions.ChooseAsync(transactions, companyId, InvoiceBuilder.FromConsignmentBehavior, request.TransactionTypeId,
            cancellationToken).ConfigureAwait(false);
        var docDate = request.DocDate ?? SalesDays.Today(time);
        var currency = (await terms.GetEffectiveAsync(companyId, report.PartnerId, cancellationToken).ConfigureAwait(false)).CurrencyCode.Trim().ToUpperInvariant();
        var priced = await notes.PriceManualAsync(new SaveDeliveryNote(null, transaction.Id, docDate, report.PartnerId, null, report.WarehouseId, null, null, null,
            null, null, null, null, null, null, null, null, null, false, null,
            [.. source.Select(l => new SalesDeliveryNoteLineInput(null, l.ItemVariantId, l.UomId, l.QtyBase, null, null, null, null))], null),
            transaction.Id, SalesDocumentType.SalesInvoice, currency, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<InvoiceLineSave> lines = [.. source.Select((l, i) =>
        {
            var p = priced[i];
            return new InvoiceLineSave(0, SalesInvoiceLineSource.ConsignmentReport, null, null, p.ItemVariantId, null, p.UomId, p.Qty, p.QtyBase, p.ListPrice,
                p.UnitPrice, p.DiscountPct, p.VatRateId, p.VatPercent, "S", null, p.NetAmount, p.VatAmount, 0m, 0m, p.CustomerItemCode, null, null, report.PeriodTo,
                null, null, ConsignmentReportLineId: l.LineId);
        })];
        var draft = new InvoiceDraft(null, transaction, SalesInvoiceKind.Consignment, docDate, report.PartnerId, currency, null, null, null, null, null, null,
            $"Consum raportat {report.Number}", report.WarehouseId, null, null, lines, null, ConsignmentReportId: report.ReportId);
        var save = await builder.ComposeAsync(draft, cancellationToken).ConfigureAwait(false);
        var written = await store.SaveAsync(companyId, save, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { Consignment = report.Number, Lines = lines.Count, save.TotalAmountRon });
        return new SalesDocumentSaved(written.Id, written.RowVersion, []);
    }
}

/// <summary>
/// Iesirea din gestiunea clientului la validarea facturii de consignatie (V5 3.2 pasul 5): ISSUE_SALE pe loturile propuse FEFO in gestiunea „La terti”, cate o
/// miscare pe lot; costul liniei = suma costurilor miscarilor ei (607 = 357 il face Stocurile, dupa tipul gestiunii).
/// </summary>
public sealed class ConsignmentIssue(IStockLedger ledger, IPrecisionService precision, ICurrentContext context)
{
    public async Task<IReadOnlyList<InvoiceLineCost>> PostAsync(SalesInvoiceDetail invoice, string number, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(invoice);
        var h = invoice.Header;
        if (!ledger.IsEnabled || h.WarehouseId is not { } warehouse)
        {
            return [];
        }

        var requests = new List<StockMovementRequest>();
        foreach (var line in invoice.Lines.Where(l => l.ItemVariantId is not null && l.IsStockable))
        {
            var left = line.QtyBase;
            var proposal = await ledger.ProposeLotsAsync(new LotProposalRequest(context.CompanyId, warehouse, null, line.ItemVariantId!.Value, line.QtyBase,
                null, h.DocDate, null), ct).ConfigureAwait(false);
            foreach (var lot in proposal)
            {
                var take = Math.Min(lot.QtyBase, left);
                if (take <= 0m)
                {
                    break;
                }

                requests.Add(new StockMovementRequest(line.Id, 1, "ISSUE_SALE", null, warehouse, line.ItemVariantId.Value, -take, null, lot.LotId, null, null, null,
                    h.CostCenterId, h.ProjectId, null));
                left -= take;
            }

            if (left > 0m)
            {
                requests.Add(new StockMovementRequest(line.Id, 1, "ISSUE_SALE", null, warehouse, line.ItemVariantId.Value, -left, null, null, null, null, null,
                    h.CostCenterId, h.ProjectId, null));
            }
        }

        if (requests.Count == 0)
        {
            return [];
        }

        var posted = await ledger.PostAsync(new StockPostingRequest(context.CompanyId, SalesDocumentTypes.Module, SalesDocumentTypes.Invoice, h.Id, number,
            h.DocDate, h.DocDate, h.PartnerId, false, requests), ct).ConfigureAwait(false);
        var lines = invoice.Lines.ToDictionary(l => l.Id);
        return [.. posted.Movements.Where(m => m.QtyBase < 0m).GroupBy(m => m.SourceLineId).Select(g =>
        {
            var cost = InvoiceCalculator.Money(g.Sum(m => Math.Abs(m.CostAmount)), amounts);
            var qty = lines[g.Key].QtyBase;
            return new InvoiceLineCost(g.Key, qty == 0m ? null : PrecisionRounding.Stored(cost / qty), cost);
        })];
    }
}
