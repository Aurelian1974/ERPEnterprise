using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Invoices;

/// <summary>Legatura facturii de penalitati cu calculul Finantelor (sales.PenaltyInvoice).</summary>
public interface IPenaltyInvoiceStore
{
    /// <summary>Factura deja creata pentru calcul, partener si moneda (reluarea evenimentului).</summary>
    Task<long?> FindAsync(int companyId, int calculationId, int partnerId, string currencyCode, CancellationToken ct);

    /// <summary>Calculul de penalitati al facturii, daca e o factura de penalitati.</summary>
    Task<int?> CalculationOfAsync(int companyId, long invoiceId, CancellationToken ct);

    Task LinkAsync(int companyId, long invoiceId, int calculationId, int partnerId, string currencyCode, int userId, CancellationToken ct);
}

/// <summary>
/// Facturile de penalitati (F3 4.7 pasul 3; consumatorul PenalitatiCalculate): la aprobarea calculului, Vanzari creeaza cate o ciorna pe partener si moneda,
/// fara sursa (tranzactia „Factura fara sursa”), cu o linie pe penalitate (factura, intervalul, zilele) sau pe suma fixa de recuperare. Penalitatile nu se
/// cuprind in baza de impozitare a TVA (Cod fiscal art. 286 alin. (4) lit. b)): categoria E cu motivul RO-286-4-B (de confirmat cu consultantul fiscal).
/// Ciorna se verifica si se valideaza de utilizator; validarea trimite calculul in FacturaEmisa.
/// </summary>
public sealed class PenaltyInvoices(IInvoiceStore invoices, IPenaltyInvoiceStore links, InvoiceBuilder builder, ITransactionTypeService transactions,
    ICurrentContext context)
{
    /// <summary>Motivul de neimpozitare al penalitatilor (core.VatExemptionReason).</summary>
    public const string ExemptionCode = "RO-286-4-B";

    public async Task<IReadOnlyList<long>> CreateAsync(PenalitatiCalculate evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var companyId = context.CompanyId;
        var created = new List<long>();
        TransactionTypeDto? transaction = null;
        foreach (var partner in evt.Partners.Where(p => p.Total > 0 && p.Lines.Count > 0))
        {
            var currency = partner.CurrencyCode.Trim().ToUpperInvariant();
            if (await links.FindAsync(companyId, evt.PenaltyCalculationId, partner.PartnerId, currency, ct).ConfigureAwait(false) is not null)
            {
                continue; // deja creata (reluare)
            }

            transaction ??= await InvoiceTransactions.ChooseAsync(transactions, companyId, InvoiceBuilder.ManualBehavior, null, ct).ConfigureAwait(false);
            var ctx = await invoices.GetContextAsync(companyId, partner.PartnerId, evt.CalculationDate, [], null, ct).ConfigureAwait(false);
            var rate = ctx.VatRates.FirstOrDefault(r => r.Category == "E" && r.IsValidAt(evt.CalculationDate))
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_PENALTY_NO_EXEMPT_RATE", "Lipsește cota de TVA scutită (E) pentru factura de penalități.");
            var reason = ctx.Exemptions.FirstOrDefault(e => e.Code == ExemptionCode)?.Id;
            var uom = ctx.UnitUomId
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_PENALTY_NO_UNIT", "Lipsește unitatea de măsură „unitate” pentru factura de penalități.");
            var lines = partner.Lines.Where(l => l.PenaltyAmount > 0).Select((l, i) => new InvoiceLineSave((short)(i + 1), SalesInvoiceLineSource.Manual, null, null,
                null, LineText(l), uom, 1m, 1m, null, l.PenaltyAmount, 0m, rate.Id, rate.Percent, rate.Category, reason, l.PenaltyAmount, 0m, 0m, 0m, null, null, null,
                null, null, null)).ToList();
            var notes = string.Create(CultureInfo.InvariantCulture,
                $"Penalități de întârziere conform calculului {evt.Number} ({evt.PeriodFrom:dd.MM.yyyy}–{evt.PeriodTo:dd.MM.yyyy}).");
            var draft = new InvoiceDraft(null, transaction, SalesInvoiceKind.Standard, evt.CalculationDate, partner.PartnerId, currency, null, null, null, null, null,
                null, notes, null, null, null, lines, null);
            var save = await builder.ComposeAsync(draft, ct).ConfigureAwait(false);
            var written = await invoices.SaveAsync(companyId, save, context.UserId, ct).ConfigureAwait(false);
            await links.LinkAsync(companyId, written.Id, evt.PenaltyCalculationId, partner.PartnerId, currency, context.UserId, ct).ConfigureAwait(false);
            created.Add(written.Id);
        }

        return created;
    }

    /// <summary>Textul liniei: factura si intervalul penalizat, sau suma fixa de recuperare (Legea 72/2013).</summary>
    public static string LineText(PenalitateLinie line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Kind == 2
            ? $"Sumă fixă pentru costurile de recuperare (Legea 72/2013), factura {line.InvoiceNo}"
            : string.Create(CultureInfo.InvariantCulture,
                $"Penalități de întârziere, factura {line.InvoiceNo} (scadentă {line.DueDate:dd.MM.yyyy}), {line.FromDate:dd.MM.yyyy}–{line.ToDate:dd.MM.yyyy}, {line.Days} zile");
    }
}
