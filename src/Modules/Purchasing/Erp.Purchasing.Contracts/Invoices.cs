using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Purchasing.Contracts;

/// <summary>
/// DiferentaFacturaFurnizorAcceptata v1 (02.04, A5 4.4): o diferență a facturii de furnizor acceptată după validare. Blocul contabil poartă cantitatea facturată în plus
/// trecută pe cheltuială („6xx = 408”, componenta Expense, după articol și centrul de cost) sau, fără Stocuri licențiate, diferența de preț acceptată pe marfă
/// („371 = 408”, componenta StockDirect); cu Stocurile, diferența de preț o contează documentul CA (CostStocAjustat). Consumator: C2.
/// </summary>
public sealed record DiferentaFacturaFurnizorAcceptata(long InvoiceId, long MatchId, string Number, int PartnerId) : IntegrationEvent, IAccountable
{
    public const string DocumentType = "Purchasing.SupplierInvoiceDifference";

    public AccountingPayload? Accounting { get; init; }
}
