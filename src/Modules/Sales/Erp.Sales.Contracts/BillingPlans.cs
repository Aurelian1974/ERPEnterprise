namespace Erp.Sales.Contracts;

/// <summary>
/// Planul de facturare recurenta s-a schimbat (V5 5.1): activare, suspendare, indexare, incheiere. Status: 3 activ · 5 suspendat · 4 incheiat. MonthlyAmount:
/// valoarea fara TVA a unei luni, in moneda planului (valoarea unei perioade impartita la lunile ei). Consumatori: F5 (incasari previzionate), Raportare.
/// </summary>
public sealed record PlanFacturareModificat(long BillingPlanId, string? Number, int PartnerId, byte Status, string CurrencyCode, decimal MonthlyAmount,
    string Change) : Erp.Core.Contracts.IntegrationEvent
{
    public const string Activated = "Activated";
    public const string Suspended = "Suspended";
    public const string Indexed = "Indexed";
    public const string Closed = "Closed";
}

/// <summary>
/// O factura viitoare a unui plan activ (V5 6): perioada facturata, data emiterii, valoarea fara si cu TVA in moneda planului si data asteptata a incasarii
/// (data emiterii + termenul de plata al planului). AmountWithVatRon: la ultimul curs cunoscut; null cand moneda nu are curs.
/// </summary>
public sealed record BillingPlanForecastRow(long BillingPlanId, string? Number, int PartnerId, string CurrencyCode, DateOnly PeriodFrom, DateOnly PeriodTo,
    DateOnly BillingDate, decimal NetAmount, decimal AmountWithVat, decimal? AmountWithVatRon, DateOnly ExpectedReceiptDate);

/// <summary>
/// Incasarile previzionate din planurile de facturare active (F5): facturile cu data emiterii in interval, cu prorata liniilor si indexarea cu procent fix
/// aplicate. Indexarile dupa IPC si dupa curs nu se anticipeaza (procentul nu e cunoscut). Planurile suspendate nu apar.
/// </summary>
public interface IBillingPlanForecast
{
    Task<IReadOnlyList<BillingPlanForecastRow>> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);
}
