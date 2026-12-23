using System.Globalization;
using System.Text.Json.Serialization;
using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using FluentValidation;
using MediatR;

namespace Erp.Sales.Application.BillingPlans;

// Vanzari V5.2 (02.03, V5 3.6, 4.1): planurile de facturare recurenta (seria PR) cu liniile nestocabile, frecventa, ziua si modul facturarii (in avans sau la
// sfarsitul perioadei), indexarea si validarea automata; facturile FV-REC create zilnic (BillingPlansDue, 06:00), o singura factura pe perioada (52540).
// V5.7: indexarea dupa IPC (introdus anual) si dupa cursul unei valute, prorata liniilor, PlanFacturareModificat si prognoza facturilor viitoare.

public enum BillingPlanStatus : byte
{
    Draft = 1,
    Active = 3,
    Closed = 4,
    Suspended = 5,
}

public enum BillingFrequency : byte
{
    Monthly = 1,
    Quarterly = 2,
    Yearly = 3,
    EveryNMonths = 4,
}

public sealed record BillingPlanRow(long Id, string? Number, int PartnerId, string PartnerName, string? ContractRef, string CurrencyCode, BillingFrequency Frequency,
    byte IntervalCount, DateOnly StartDate, DateOnly? EndDate, DateOnly? NextBillingDate, BillingPlanStatus Status, decimal PeriodAmount, bool AutoValidate, byte Indexation = 0, DateOnly? NextIndexationDate = null, bool IndexationDue = false);

public sealed record BillingPlanHeaderDto(long Id, string? Number, int PartnerId, string PartnerName, string? ContractRef, string CurrencyCode,
    BillingFrequency Frequency, byte IntervalCount, byte BillingDay, byte BillingMode, DateOnly StartDate, DateOnly? EndDate, DateOnly? NextPeriodStart,
    DateOnly? NextBillingDate, DateOnly? LastBilledPeriodEnd, byte Indexation, decimal? IndexationPct, DateOnly? NextIndexationDate, bool AutoValidate,
    short? PaymentTermDays, int? PaymentMethodId, int? CostCenterId, int? ProjectId, string? Notes, string? SuspendReason, BillingPlanStatus Status,
    DateTime CreatedAt, byte[] RowVersion, string? IndexationCurrency = null, decimal? IndexationBaseRate = null);

public sealed record BillingPlanLineDto(long Id, short LineNo, int? ItemVariantId, string? VariantCode, string? VariantName, string? LineText, int UomId,
    string UomCode, decimal Qty, decimal UnitPrice, int VatRateId, DateOnly? ValidFrom, DateOnly? ValidTo, int? CostCenterId, int? ProjectId);

/// <summary>O indexare aplicata. Source: 1 procent fix · 2 IPC · 3 manual · 4 curs. Reference: de unde vine procentul („IPC 2026”, cursurile).</summary>
public sealed record BillingPlanIndexationDto(DateOnly EffectiveFrom, decimal Pct, byte Source, decimal AmountBefore, decimal AmountAfter, DateTime CreatedAt,
    string? Reference = null);

public sealed record BillingPlanInvoiceDto(long InvoiceId, string? Number, DateOnly DocDate, DateOnly PeriodFrom, DateOnly PeriodTo, decimal TotalAmount,
    SalesInvoiceStatus Status);

public sealed record BillingPlanDetail(BillingPlanHeaderDto Header, IReadOnlyList<BillingPlanLineDto> Lines, IReadOnlyList<BillingPlanIndexationDto> Indexations,
    IReadOnlyList<BillingPlanInvoiceDto> Invoices)
{
    /// <summary>
    /// Precizia firmei, pusa de store la citire: cu ea se rotunjesc sumele planului (NET-14). Nu face parte din raspuns, deci nu poate fi „required”:
    /// System.Text.Json refuza un membru cerut si ignorat, iar Host-ul nu mai porneste (R193). Un plan construit fara ea da eroare la primul calcul.
    /// </summary>
    [JsonIgnore]
    public PrecisionInfo Amounts { get; init; } = null!;

    /// <summary>Valoarea fara TVA a unei perioade intregi, cu liniile valabile la inceputul perioadei urmatoare, fiecare rotunjita ca pe factura.</summary>
    public decimal PeriodAmount => BillingIndexation.PeriodAmount(Header.NextPeriodStart ?? Header.StartDate,
        Lines.Select(l => new BillingPlanAmountLine(l.Qty, l.UnitPrice, l.ValidFrom, l.ValidTo)), Amounts);
}

/// <summary>Cat ii trebuie unei linii ca sa intre in valoarea perioadei.</summary>
public sealed record BillingPlanAmountLine(decimal Qty, decimal UnitPrice, DateOnly? ValidFrom = null, DateOnly? ValidTo = null);

public sealed record BillingPlanAmount(decimal PeriodAmount);

/// <summary>Linia planului: articol nestocabil sau text de serviciu ({perioada} se inlocuieste cu perioada facturata), UM (implicit a articolului), pret si cota.</summary>
public sealed record BillingPlanLineInput(long? Id, int? ItemVariantId, string? LineText, int? UomId, decimal Qty, decimal UnitPrice, int VatRateId,
    DateOnly? ValidFrom, DateOnly? ValidTo, int? CostCenterId, int? ProjectId);

/// <summary>Programarea planului dupa o factura sau o schimbare de stare (ce scrie aplicatia).</summary>
public sealed record BillingPlanSchedule(BillingPlanStatus Status, DateOnly? NextPeriodStart, DateOnly? NextBillingDate, DateOnly? LastBilledPeriodEnd,
    DateOnly? NextIndexationDate, string? SuspendReason, DocumentNumber? Number, decimal? IndexationBaseRate = null);

/// <summary>Accesul la date al planurilor (sales.usp_BillingPlan_*).</summary>
public interface IBillingPlanStore
{
    Task<IReadOnlyList<BillingPlanRow>> ListAsync(int companyId, BillingPlanStatus? status, int? partnerId, string? search, DateOnly onDate, CancellationToken ct);

    Task<BillingPlanDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    /// <summary>Ciorna sau planul activ: antetul si liniile (cele scoase, deja facturate, se incheie la ultima perioada facturata). Articol stocabil: 52541.</summary>
    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, SaveBillingPlan plan, int userId, CancellationToken ct);

    Task<byte[]> SetScheduleAsync(int companyId, long id, BillingPlanSchedule schedule, byte[]? rowVersion, int userId, CancellationToken ct);

    /// <summary>
    /// Indexarea: preturile liniilor × (1 + procent), rotunjite la 4 zecimale, cu randul de istoric (sursa si referinta procentului). baseRate: cursul de
    /// referinta nou al planului indexat dupa curs.
    /// </summary>
    Task<byte[]> IndexAsync(int companyId, long id, DateOnly effectiveFrom, decimal pct, byte source, string? reference, decimal? baseRate,
        BillingIndexedAmounts amounts, byte[] rowVersion, int userId,
        CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Planurile active cu data urmatoare pana la ziua data.</summary>
    Task<IReadOnlyList<long>> DueAsync(int companyId, DateOnly onDate, CancellationToken ct);

    /// <summary>Planurile active cu perioade de facturat, cu liniile si cotele lor (prognoza).</summary>
    Task<IReadOnlyList<BillingForecastPlan>> ForecastAsync(int companyId, CancellationToken ct);
}

/// <summary>Indicele preturilor de consum al unui an (INS), in procente: 4,9 = preturile au crescut cu 4,9 %.</summary>
public sealed record ConsumerPriceIndexDto(short Year, decimal Pct, DateTime ChangedAt);

/// <summary>Indicii preturilor de consum introdusi anual (sales.usp_ConsumerPriceIndex_*); ai instalarii, nu ai firmei.</summary>
public interface IConsumerPriceIndexStore
{
    Task<IReadOnlyList<ConsumerPriceIndexDto>> ListAsync(CancellationToken ct);

    Task<ConsumerPriceIndexDto> SaveAsync(short year, decimal pct, int userId, CancellationToken ct);
}

/// <summary>Planul activ, cat ii trebuie prognozei: programarea, indexarea cu procent fix, termenul de plata si liniile cu cota de TVA.</summary>
public sealed record BillingForecastPlan(long Id, string? Number, int PartnerId, string CurrencyCode, BillingFrequency Frequency, byte IntervalCount,
    byte BillingDay, byte BillingMode, DateOnly? EndDate, DateOnly NextPeriodStart, byte Indexation, decimal? IndexationPct, DateOnly? NextIndexationDate,
    short PaymentTermDays, IReadOnlyList<BillingForecastLine> Lines);

public sealed record BillingForecastLine(decimal Qty, decimal UnitPrice, decimal VatPercent, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>Calendarul planului (V5 3.6): perioadele consecutive de la data de start, data facturarii fiecareia si textul perioadei.</summary>
public static class BillingCalendar
{
    public static int Months(BillingFrequency frequency, byte intervalCount) => frequency switch
    {
        BillingFrequency.Monthly => 1,
        BillingFrequency.Quarterly => 3,
        BillingFrequency.Yearly => 12,
        _ => Math.Max((int)intervalCount, 1),
    };

    /// <summary>Sfarsitul perioadei care incepe la data data, taiat la sfarsitul planului.</summary>
    public static DateOnly PeriodEnd(DateOnly start, int months, DateOnly? planEnd)
    {
        var end = start.AddMonths(months).AddDays(-1);
        return planEnd is { } e && e < end ? e : end;
    }

    /// <summary>
    /// Data facturarii perioadei: in avans (1), in luna inceputului perioadei; la sfarsit (2), in luna de dupa sfarsitul ei; ziua planului (0 = ultima zi a
    /// lunii) taiata la lungimea lunii. La sfarsit, factura nu se emite inainte de sfarsitul perioadei.
    /// </summary>
    public static DateOnly BillingDate(DateOnly periodStart, DateOnly periodEnd, byte mode, byte day)
    {
        var anchor = mode == 1 ? periodStart : periodEnd.AddDays(1);
        var last = DateTime.DaysInMonth(anchor.Year, anchor.Month);
        var date = new DateOnly(anchor.Year, anchor.Month, day == 0 ? last : Math.Min((int)day, last));
        return mode == 2 && date <= periodEnd ? periodEnd.AddDays(1) : date;
    }

    public static string PeriodText(DateOnly from, DateOnly to) =>
        string.Create(CultureInfo.InvariantCulture, $"{from:dd.MM.yyyy} – {to:dd.MM.yyyy}");

    /// <summary>Textul liniei cu {perioada} inlocuit; fara text, gol (linia arata denumirea articolului).</summary>
    public static string? LineText(string? template, DateOnly from, DateOnly to) =>
        string.IsNullOrWhiteSpace(template) ? null : template.Replace("{perioada}", PeriodText(from, to), StringComparison.OrdinalIgnoreCase).Trim();

    /// <summary>Data facturarii perioadei care incepe la data data, sau null daca perioada incepe dupa sfarsitul planului.</summary>
    public static DateOnly? NextBilling(BillingPlanHeaderDto plan, DateOnly periodStart)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.EndDate is { } end && periodStart > end)
        {
            return null;
        }

        var periodEnd = PeriodEnd(periodStart, Months(plan.Frequency, plan.IntervalCount), plan.EndDate);
        return BillingDate(periodStart, periodEnd, plan.BillingMode, plan.BillingDay);
    }
}

/// <summary>
/// Prorata liniei (V5 3.6): linia valabila doar o parte din perioada (ValidFrom, ValidTo, sfarsitul planului) se factureaza cu pretul × zilele valabile /
/// zilele perioadei intregi, rotunjit la 4 zecimale; cantitatea ramane. Perioada intreaga are lunile planului, chiar daca planul se incheie in ea.
/// </summary>
public static class BillingProrata
{
    /// <summary>Partea din perioada in care linia e valabila si fractia ei din perioada intreaga; null cand linia nu atinge perioada.</summary>
    public static (DateOnly From, DateOnly To, decimal Fraction)? Overlap(DateOnly periodStart, DateOnly periodEnd, int months, DateOnly? validFrom,
        DateOnly? validTo)
    {
        var from = validFrom is { } f && f > periodStart ? f : periodStart;
        var to = validTo is { } t && t < periodEnd ? t : periodEnd;
        if (to < from)
        {
            return null;
        }

        var full = periodStart.AddMonths(months).DayNumber - periodStart.DayNumber;
        var days = to.DayNumber - from.DayNumber + 1;
        return (from, to, days >= full ? 1m : (decimal)days / full);
    }

    public static decimal Price(decimal unitPrice, decimal fraction) =>
        // NET-14, exceptie: V5 3.6 cere pretul prorata rotunjit la 4 zecimale, oricare ar fi zecimalele politicii
        fraction == 1m ? unitPrice : Math.Round(unitPrice * fraction, 4, MidpointRounding.AwayFromZero);
}

/// <summary>Valoarea unei perioade inainte si dupa o indexare, calculata in aplicatie cu precizia firmei si memorata de sales.usp_BillingPlan_Index.</summary>
public sealed record BillingIndexedAmounts(decimal Before, decimal After);

/// <summary>Procentele indexarii (V5 3.6): dupa curs, cat s-a schimbat cursul fata de cel de referinta; dupa IPC, indicele anului dinaintea aniversarii.</summary>
public static class BillingIndexation
{
    public const byte SourceFixed = 1;
    public const byte SourceCpi = 2;
    public const byte SourceManual = 3;
    public const byte SourceRate = 4;

    public static decimal RatePct(decimal baseRate, decimal newRate) =>
        baseRate <= 0m ? 0m : Indicator.Round(((newRate / baseRate) - 1m) * 100m, 4);

    /// <summary>Anul indicelui aplicat la aniversare: anul calendaristic incheiat inaintea ei (INS il publica in ianuarie).</summary>
    public static short CpiYear(DateOnly anniversary) => (short)(anniversary.Year - 1);

    public static string RateReference(string currency, decimal baseRate, decimal newRate) =>
        string.Create(CultureInfo.InvariantCulture, $"{currency} {baseRate:0.000000} → {newRate:0.000000}");

    /// <summary>Valoarea fara TVA a unei luni: liniile valabile la inceputul perioadei urmatoare, impartite la lunile perioadei.</summary>
    public static decimal MonthlyAmount(BillingPlanDetail plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var h = plan.Header;
        return PrecisionRounding.Amount(plan.PeriodAmount / BillingCalendar.Months(h.Frequency, h.IntervalCount), plan.Amounts);
    }

    /// <summary>Valoarea fara TVA a unei perioade intregi: liniile valabile la ziua data, fiecare rotunjita ca pe factura.</summary>
    public static decimal PeriodAmount(DateOnly at, IEnumerable<BillingPlanAmountLine> lines, PrecisionInfo amounts) =>
        lines.Where(l => (l.ValidFrom is null || l.ValidFrom <= at) && (l.ValidTo is null || l.ValidTo >= at))
            .Sum(l => PrecisionRounding.Amount(l.Qty * l.UnitPrice, amounts));

    // NET-14, exceptie: V5 3.6 cere pretul indexat rotunjit la 4 zecimale, ca in sales.usp_BillingPlan_Index, oricare ar fi zecimalele politicii
    public static decimal IndexedPrice(decimal unitPrice, decimal pct) => Math.Round(unitPrice * (1m + (pct / 100m)), 4, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Valoarea unei perioade inainte si dupa indexare, pentru istoricul planului: liniile valabile la data indexarii, cu pretul de acum si cu cel indexat.
    /// Procedura indexeaza si liniile care devin valabile mai tarziu; ele intra in valoare cand devin valabile.
    /// </summary>
    public static BillingIndexedAmounts IndexedAmounts(BillingPlanDetail plan, DateOnly effectiveFrom, decimal pct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var lines = plan.Lines.Select(l => new BillingPlanAmountLine(l.Qty, l.UnitPrice, l.ValidFrom, l.ValidTo)).ToList();
        return new BillingIndexedAmounts(PeriodAmount(effectiveFrom, lines, plan.Amounts),
            PeriodAmount(effectiveFrom, lines.Select(l => l with { UnitPrice = IndexedPrice(l.UnitPrice, pct) }), plan.Amounts));
    }
}

/// <summary>
/// Prognoza unui plan activ (V5 6): facturile cu data emiterii in interval, de la perioada urmatoare a planului, cu prorata liniilor si indexarea cu procent
/// fix aplicata la aniversari. Indexarile dupa IPC si dupa curs nu se anticipeaza.
/// </summary>
public static class BillingForecast
{
    private const int MaxPeriods = 600;

    public static IReadOnlyList<BillingPlanForecastRow> Project(BillingForecastPlan plan, DateOnly from, DateOnly to, PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var rows = new List<BillingPlanForecastRow>();
        var months = BillingCalendar.Months(plan.Frequency, plan.IntervalCount);
        var prices = plan.Lines.Select(l => l.UnitPrice).ToArray();
        var (start, anniversary) = (plan.NextPeriodStart, plan.NextIndexationDate);
        for (var i = 0; i < MaxPeriods && (plan.EndDate is not { } planEnd || start <= planEnd); i++)
        {
            var end = BillingCalendar.PeriodEnd(start, months, plan.EndDate);
            var billing = BillingCalendar.BillingDate(start, end, plan.BillingMode, plan.BillingDay);
            if (billing > to)
            {
                break;
            }

            if (plan.Indexation == 1 && plan.IndexationPct is { } pct && pct != 0m && anniversary is { } a && a <= start)
            {
                for (var n = 0; n < prices.Length; n++)
                {
                    prices[n] = BillingIndexation.IndexedPrice(prices[n], pct);
                }

                anniversary = a.AddMonths(12);
            }

            if (billing >= from)
            {
                var (net, vat, any) = (0m, 0m, false);
                for (var n = 0; n < prices.Length; n++)
                {
                    var l = plan.Lines[n];
                    if (BillingProrata.Overlap(start, end, months, l.ValidFrom, l.ValidTo) is not { } part)
                    {
                        continue;
                    }

                    var lineNet = PrecisionRounding.Amount(l.Qty * BillingProrata.Price(prices[n], part.Fraction), amounts);
                    net += lineNet;
                    vat += PrecisionRounding.Amount(lineNet * l.VatPercent / 100m, amounts);
                    any = true;
                }

                if (any)
                {
                    rows.Add(new BillingPlanForecastRow(plan.Id, plan.Number, plan.PartnerId, plan.CurrencyCode, start, end, billing, net, net + vat, null,
                        billing.AddDays(plan.PaymentTermDays)));
                }
            }

            start = end.AddDays(1);
        }

        return rows;
    }
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetBillingPlans(BillingPlanStatus? Status = null, int? PartnerId = null, string? Search = null) : IQuery<IReadOnlyList<BillingPlanRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetBillingPlan(long Id) : IQuery<BillingPlanDetail>;

/// <summary>Valoarea unei perioade pentru liniile din formular, inainte de salvare (UI-05): OnDate = inceputul perioadei urmatoare.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record PreviewBillingPlanAmount(DateOnly OnDate, IReadOnlyList<BillingPlanAmountLine> Lines) : IQuery<BillingPlanAmount>;

internal sealed class PreviewBillingPlanAmountValidator : AbstractValidator<PreviewBillingPlanAmount>
{
    public PreviewBillingPlanAmountValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).Must(l => PreviewLimits.Accepts(l.Qty) && PreviewLimits.Accepts(l.UnitPrice))
            .WithMessage("Cantitățile și prețurile nu sunt negative și au cel mult 13 cifre întregi și 6 zecimale.");
    }
}

/// <summary>Facturile viitoare ale planurilor active, cu data emiterii in interval (prognoza; aceleasi randuri ca IBillingPlanForecast).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetBillingPlanForecast(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<BillingPlanForecastRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetConsumerPriceIndexes : IQuery<IReadOnlyList<ConsumerPriceIndexDto>>;

/// <summary>Indicele preturilor de consum al unui an (INS): se adauga sau se corecteaza; il aplica planurile indexate dupa IPC, la aniversare.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.ConsumerPriceIndex.Save")]
public sealed record SaveConsumerPriceIndex(short Year, decimal Pct) : ICommand<ConsumerPriceIndexDto>;

/// <summary>Salveaza planul (ciorna, activ sau suspendat): clientul, contractul, moneda, frecventa, ziua, modul, perioada, indexarea, validarea automata, liniile.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Save")]
public sealed record SaveBillingPlan(long? Id, int PartnerId, string? ContractRef, string CurrencyCode, BillingFrequency Frequency, byte IntervalCount,
    byte BillingDay, byte BillingMode, DateOnly StartDate, DateOnly? EndDate, byte Indexation, decimal? IndexationPct, bool AutoValidate, short? PaymentTermDays,
    int? PaymentMethodId, int? CostCenterId, int? ProjectId, string? Notes, IReadOnlyList<BillingPlanLineInput> Lines, byte[]? RowVersion,
    string? IndexationCurrency = null)
    : ICommand<SalesDocumentSaved>;

/// <summary>Activeaza ciorna (numarul PR si prima perioada) sau reia planul suspendat (de la prima perioada cu data facturarii de azi incolo).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Activate")]
public sealed record ActivateBillingPlan(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Suspend")]
public sealed record SuspendBillingPlan(long Id, string Reason, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Close")]
public sealed record CloseBillingPlan(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Indexarea manuala sau dupa IPC (introdus anual): procentul aplicat preturilor liniilor de la data data.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Index")]
public sealed record IndexBillingPlan(long Id, decimal Pct, DateOnly EffectiveFrom, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Delete")]
public sealed record DeleteBillingPlan(long Id, byte[] RowVersion) : ICommand<bool>;

/// <summary>Planurile active cu factura de emis pana la data data (BillingPlansDue).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
public sealed record GetDueBillingPlans(DateOnly OnDate) : IQuery<IReadOnlyList<long>>;

/// <summary>O factura creata de plan, in ciorna, de validat daca planul cere validarea automata.</summary>
public sealed record BillingPlanInvoiceCreated(long InvoiceId, byte[] RowVersion, DateOnly PeriodFrom, DateOnly PeriodTo, bool AutoValidate);

/// <summary>
/// Facturile planului pentru perioadele cu data facturarii pana la ziua data (V5 3.6): cate o ciorna FV-REC pe perioada (52540 la a doua), cu liniile valabile
/// in perioada (prorata pentru cele valabile doar o parte din ea) si {perioada} inlocuit, datata cu ziua rularii; indexarea la aniversare (procent fix, IPC
/// sau curs; fara indice ori curs factura pleaca la pretul vechi si planul ramane de indexat); planul trece la perioada urmatoare.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.BillingPlanManage)]
[Audited("Sales.BillingPlan.Run")]
public sealed record RunBillingPlan(long Id, DateOnly OnDate) : ICommand<IReadOnlyList<BillingPlanInvoiceCreated>>;

public sealed class SaveBillingPlanValidator : AbstractValidator<SaveBillingPlan>
{
    public SaveBillingPlanValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.Frequency).IsInEnum();
        RuleFor(x => x.IntervalCount).InclusiveBetween((byte)1, (byte)60);
        RuleFor(x => x.BillingDay).InclusiveBetween((byte)0, (byte)28).WithMessage("Ziua facturării este între 1 și 28, sau 0 pentru ultima zi a lunii.");
        RuleFor(x => x.BillingMode).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.Indexation).InclusiveBetween((byte)0, (byte)3).WithMessage("Indexarea este fără, cu procent fix anual, după IPC sau după curs.");
        RuleFor(x => x.IndexationCurrency).NotEmpty().Length(3).When(x => x.Indexation == 3).WithMessage("Indexarea după curs cere valuta.");
        RuleFor(x => x).Must(x => !string.Equals(x.IndexationCurrency?.Trim(), x.CurrencyCode?.Trim(), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(x.IndexationCurrency?.Trim(), "RON", StringComparison.OrdinalIgnoreCase))
            .When(x => x.Indexation == 3).WithMessage("Valuta indexării e alta decât moneda planului și decât leul.");
        RuleFor(x => x.IndexationPct).NotNull().GreaterThan(-100m).When(x => x.Indexation == 1).WithMessage("Indexarea fixă cere procentul anual.");
        RuleFor(x => x).Must(x => x.EndDate is null || x.EndDate >= x.StartDate).WithMessage("Sfârșitul planului nu poate fi înaintea începutului.");
        RuleFor(x => x.ContractRef).MaximumLength(50);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Planul are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m);
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m);
            l.RuleFor(x => x.LineText).MaximumLength(300);
            l.RuleFor(x => x).Must(x => x.ItemVariantId is not null || (!string.IsNullOrWhiteSpace(x.LineText) && x.UomId is not null))
                .WithMessage("Linia are un articol sau textul serviciului cu unitatea de măsură.");
            l.RuleFor(x => x).Must(x => x.ValidTo is null || x.ValidFrom is null || x.ValidTo >= x.ValidFrom).WithMessage("Valabilitatea liniei e inversată.");
        });
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class SuspendBillingPlanValidator : AbstractValidator<SuspendBillingPlan>
{
    public SuspendBillingPlanValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(300).WithMessage("Suspendarea cere motivul.");
}

public sealed class IndexBillingPlanValidator : AbstractValidator<IndexBillingPlan>
{
    public IndexBillingPlanValidator() => RuleFor(x => x.Pct).GreaterThan(-100m).NotEqual(0m).WithMessage("Procentul indexării e nenul și peste -100 %.");
}

public sealed class SaveConsumerPriceIndexValidator : AbstractValidator<SaveConsumerPriceIndex>
{
    public SaveConsumerPriceIndexValidator()
    {
        RuleFor(x => x.Year).InclusiveBetween((short)2000, (short)2100).WithMessage("Anul indicelui este între 2000 și 2100.");
        RuleFor(x => x.Pct).GreaterThan(-100m).LessThan(1000m).WithMessage("Indicele e un procent anual peste -100 %.");
    }
}

public sealed class GetBillingPlanForecastValidator : AbstractValidator<GetBillingPlanForecast>
{
    public GetBillingPlanForecastValidator() =>
        RuleFor(x => x).Must(x => x.To >= x.From && x.To.DayNumber - x.From.DayNumber <= 3660).WithMessage("Intervalul prognozei are cel mult 10 ani.");
}

internal static class BillingPlanErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Planul de facturare nu există în firmă.");

    public static ErpException State(string message) => new(ErpErrorKind.Conflict, "SALES_BILLING_PLAN_STATE", message);

    /// <summary>Codul Nucleului pentru cursul lipsa (IExchangeRateProvider).</summary>
    public const string RateNotFound = "CORE_EXCHANGE_RATE_NOT_FOUND";
}

/// <summary>PlanFacturareModificat (V5 5.1) in outbox, in tranzactia comenzii: starea si valoarea lunara de dupa schimbare.</summary>
internal static class BillingPlanEvents
{
    public static Task PublishAsync(IOutbox outbox, ICurrentContext context, BillingPlanDetail plan, BillingPlanStatus status, string change, string? number,
        CancellationToken ct)
    {
        var h = plan.Header;
        return outbox.EnqueueAsync(new PlanFacturareModificat(h.Id, number ?? h.Number, h.PartnerId, (byte)status, h.CurrencyCode,
            BillingIndexation.MonthlyAmount(plan), change) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, ct);
    }
}

internal sealed class GetBillingPlansHandler(IBillingPlanStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetBillingPlans, IReadOnlyList<BillingPlanRow>>
{
    public Task<IReadOnlyList<BillingPlanRow>> Handle(GetBillingPlans request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.PartnerId, string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            SalesDays.Today(time), cancellationToken);
}

internal sealed class GetBillingPlanForecastHandler(IBillingPlanForecast forecast, ICurrentContext context)
    : IQueryHandler<GetBillingPlanForecast, IReadOnlyList<BillingPlanForecastRow>>
{
    public Task<IReadOnlyList<BillingPlanForecastRow>> Handle(GetBillingPlanForecast request, CancellationToken cancellationToken) =>
        forecast.GetAsync(context.CompanyId, request.From, request.To, cancellationToken);
}

internal sealed class PreviewBillingPlanAmountHandler(IPrecisionService precision, ICurrentContext context) : IQueryHandler<PreviewBillingPlanAmount, BillingPlanAmount>
{
    public async Task<BillingPlanAmount> Handle(PreviewBillingPlanAmount request, CancellationToken cancellationToken)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        return new BillingPlanAmount(BillingIndexation.PeriodAmount(request.OnDate, request.Lines, amounts));
    }
}

internal sealed class GetConsumerPriceIndexesHandler(IConsumerPriceIndexStore store) : IQueryHandler<GetConsumerPriceIndexes, IReadOnlyList<ConsumerPriceIndexDto>>
{
    public Task<IReadOnlyList<ConsumerPriceIndexDto>> Handle(GetConsumerPriceIndexes request, CancellationToken cancellationToken) =>
        store.ListAsync(cancellationToken);
}

internal sealed class SaveConsumerPriceIndexHandler(IConsumerPriceIndexStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveConsumerPriceIndex, ConsumerPriceIndexDto>
{
    public async Task<ConsumerPriceIndexDto> Handle(SaveConsumerPriceIndex request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveAsync(request.Year, request.Pct, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ConsumerPriceIndex", request.Year, new { request.Pct });
        return saved;
    }
}

/// <summary>
/// Prognoza planurilor active (IBillingPlanForecast, V5 6): proiectia fiecarui plan (BillingForecast) si valoarea in lei la ultimul curs cunoscut al monedei.
/// </summary>
public sealed class BillingPlanForecastService(IBillingPlanStore store, IExchangeRateProvider rates, IPrecisionService precision, TimeProvider time)
    : IBillingPlanForecast
{
    public async Task<IReadOnlyList<BillingPlanForecastRow>> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var plans = await store.ForecastAsync(companyId, ct).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(companyId, null, null, ct).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var perUnit = new Dictionary<string, decimal?>(StringComparer.Ordinal);
        var rows = new List<BillingPlanForecastRow>();
        foreach (var plan in plans)
        {
            if (!perUnit.TryGetValue(plan.CurrencyCode, out var rate))
            {
                rate = await RateAsync(plan.CurrencyCode, today, ct).ConfigureAwait(false);
                perUnit[plan.CurrencyCode] = rate;
            }

            rows.AddRange(BillingForecast.Project(plan, from, to, amounts)
                .Select(r => r with { AmountWithVatRon = rate is { } v ? PrecisionRounding.Amount(r.AmountWithVat * v, amounts) : null }));
        }

        return [.. rows.OrderBy(r => r.BillingDate).ThenBy(r => r.BillingPlanId)];
    }

    private async Task<decimal?> RateAsync(string currency, DateOnly today, CancellationToken ct)
    {
        try
        {
            return (await rates.GetClosingRateAsync(currency, today, ct).ConfigureAwait(false)).PerUnit;
        }
        catch (ErpException ex) when (ex.Code == BillingPlanErrors.RateNotFound)
        {
            return null;
        }
    }
}

internal sealed class GetBillingPlanHandler(IBillingPlanStore store, ICurrentContext context) : IQueryHandler<GetBillingPlan, BillingPlanDetail>
{
    public async Task<BillingPlanDetail> Handle(GetBillingPlan request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
}

internal sealed class GetDueBillingPlansHandler(IBillingPlanStore store, ICurrentContext context) : IQueryHandler<GetDueBillingPlans, IReadOnlyList<long>>
{
    public Task<IReadOnlyList<long>> Handle(GetDueBillingPlans request, CancellationToken cancellationToken) =>
        store.DueAsync(context.CompanyId, request.OnDate, cancellationToken);
}

internal sealed class SaveBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveBillingPlan request, CancellationToken cancellationToken)
    {
        if (request.Id is { } id)
        {
            var plan = await store.GetAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
            if (plan.Header.Status == BillingPlanStatus.Closed)
            {
                throw BillingPlanErrors.State("Planul încheiat nu se mai modifică.");
            }

            if (plan.Header.Status != BillingPlanStatus.Draft && (plan.Header.PartnerId != request.PartnerId || !string.Equals(plan.Header.CurrencyCode, request.CurrencyCode, StringComparison.OrdinalIgnoreCase)))
            {
                throw BillingPlanErrors.State("Clientul și moneda planului activat nu se schimbă; încheiați planul și creați altul.");
            }
        }

        var clean = request with
        {
            CurrencyCode = request.CurrencyCode.Trim().ToUpperInvariant(), ContractRef = Trim(request.ContractRef), Notes = Trim(request.Notes),
            IndexationCurrency = request.Indexation == 3 ? request.IndexationCurrency!.Trim().ToUpperInvariant() : null,
            Lines = [.. request.Lines.Select(l => l with { LineText = Trim(l.LineText) })],
        };
        var (planId, rowVersion) = await store.SaveAsync(context.CompanyId, clean, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", planId, new { request.PartnerId, request.Frequency, Lines = request.Lines.Count });
        return new SalesDocumentSaved(planId, rowVersion, []);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed class ActivateBillingPlanHandler(IBillingPlanStore store, INumberSeriesService numbers, IExchangeRateProvider rates, IOutbox outbox,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<ActivateBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ActivateBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var h = plan.Header;
        BillingPlanSchedule schedule;
        if (h.Status == BillingPlanStatus.Draft)
        {
            var number = await numbers.NextAsync(context.CompanyId, SalesDocumentTypes.BillingPlan, h.StartDate, cancellationToken,
                choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false);
            // Indexarea dupa curs porneste de la cursul zilei de inceput a planului (al zilei activarii, cand planul incepe in viitor).
            decimal? baseRate = null;
            if (h.Indexation == 3 && h.IndexationCurrency is { } currency)
            {
                var today = SalesDays.Today(time);
                baseRate = (await rates.GetRateAsync(currency, h.StartDate <= today ? h.StartDate : today, cancellationToken).ConfigureAwait(false)).PerUnit;
            }

            schedule = new BillingPlanSchedule(BillingPlanStatus.Active, h.StartDate, BillingCalendar.NextBilling(h, h.StartDate), null,
                h.Indexation == 0 ? null : h.StartDate.AddMonths(12), null, number, baseRate);
        }
        else if (h.Status == BillingPlanStatus.Suspended)
        {
            // Perioadele cu data facturarii in timpul suspendarii nu se mai factureaza (decizie: nicio factura retroactiva fara cererea operatorului).
            var today = SalesDays.Today(time);
            var start = h.NextPeriodStart ?? h.StartDate;
            var months = BillingCalendar.Months(h.Frequency, h.IntervalCount);
            while (BillingCalendar.NextBilling(h, start) is { } billing && billing < today)
            {
                start = start.AddMonths(months);
            }

            schedule = new BillingPlanSchedule(BillingPlanStatus.Active, start, BillingCalendar.NextBilling(h, start), h.LastBilledPeriodEnd, h.NextIndexationDate,
                null, null);
        }
        else
        {
            throw BillingPlanErrors.State("Se activează doar planul în ciornă sau suspendat.");
        }

        var rowVersion = await store.SetScheduleAsync(context.CompanyId, h.Id, schedule, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        var active = plan with { Header = h with { NextPeriodStart = schedule.NextPeriodStart } };
        await BillingPlanEvents.PublishAsync(outbox, context, active, BillingPlanStatus.Active, PlanFacturareModificat.Activated, schedule.Number?.Formatted,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", h.Id, new { Activated = true, schedule.Number?.Formatted, schedule.NextBillingDate });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class SuspendBillingPlanHandler(IBillingPlanStore store, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SuspendBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SuspendBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var h = plan.Header;
        if (h.Status != BillingPlanStatus.Active)
        {
            throw BillingPlanErrors.State("Se suspendă doar planul activ.");
        }

        var rowVersion = await store.SetScheduleAsync(context.CompanyId, h.Id, new BillingPlanSchedule(BillingPlanStatus.Suspended, h.NextPeriodStart,
            h.NextBillingDate, h.LastBilledPeriodEnd, h.NextIndexationDate, request.Reason.Trim(), null), request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        await BillingPlanEvents.PublishAsync(outbox, context, plan, BillingPlanStatus.Suspended, PlanFacturareModificat.Suspended, null, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", h.Id, new { Suspended = request.Reason });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class CloseBillingPlanHandler(IBillingPlanStore store, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<CloseBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CloseBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var h = plan.Header;
        if (h.Status is not (BillingPlanStatus.Active or BillingPlanStatus.Suspended))
        {
            throw BillingPlanErrors.State("Se încheie doar planul activ sau suspendat; ciorna se șterge.");
        }

        var rowVersion = await store.SetScheduleAsync(context.CompanyId, h.Id, new BillingPlanSchedule(BillingPlanStatus.Closed, h.NextPeriodStart, null,
            h.LastBilledPeriodEnd, null, h.SuspendReason, null), request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        await BillingPlanEvents.PublishAsync(outbox, context, plan, BillingPlanStatus.Closed, PlanFacturareModificat.Closed, null, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", h.Id, new { Closed = true });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class IndexBillingPlanHandler(IBillingPlanStore store, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<IndexBillingPlan, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(IndexBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        if (plan.Header.Status == BillingPlanStatus.Closed)
        {
            throw BillingPlanErrors.State("Planul încheiat nu se mai indexează.");
        }

        if (!plan.Header.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_CONCURRENCY_CONFLICT", "Planul a fost schimbat de alt utilizator; reîncărcați datele.");
        }

        // Procentul introdus de operator e o indexare manuala, orice fel de indexare ar avea planul; cursul de referinta ramane neschimbat.
        var rowVersion = await store.IndexAsync(context.CompanyId, request.Id, request.EffectiveFrom, request.Pct, BillingIndexation.SourceManual, null, null,
            BillingIndexation.IndexedAmounts(plan, request.EffectiveFrom, request.Pct), plan.Header.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        if (plan.Header.Status != BillingPlanStatus.Draft)
        {
            var indexed = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
            await BillingPlanEvents.PublishAsync(outbox, context, indexed, indexed.Header.Status, PlanFacturareModificat.Indexed, null, cancellationToken)
                .ConfigureAwait(false);
        }

        audit.Describe("Sales.BillingPlan", request.Id, new { Indexed = request.Pct, request.EffectiveFrom });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }
}

internal sealed class DeleteBillingPlanHandler(IBillingPlanStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<DeleteBillingPlan, bool>
{
    public async Task<bool> Handle(DeleteBillingPlan request, CancellationToken cancellationToken)
    {
        var plan = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        if (plan.Header.Status != BillingPlanStatus.Draft)
        {
            throw BillingPlanErrors.State("Se șterge doar ciorna planului; planul activ se încheie.");
        }

        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.BillingPlan", request.Id, new { Deleted = true });
        return true;
    }
}

internal sealed class RunBillingPlanHandler(IBillingPlanStore store, IInvoiceStore invoices, InvoiceBuilder builder, ITransactionTypeService transactions,
    IConsumerPriceIndexStore indexes, IExchangeRateProvider rates, IOutbox outbox, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<RunBillingPlan, IReadOnlyList<BillingPlanInvoiceCreated>>
{
    private const int MaxPeriodsPerRun = 36;

    public async Task<IReadOnlyList<BillingPlanInvoiceCreated>> Handle(RunBillingPlan request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var plan = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        var created = new List<BillingPlanInvoiceCreated>();
        if (plan.Header.Status != BillingPlanStatus.Active)
        {
            return created;
        }

        var transaction = await InvoiceTransactions.ChooseAsync(transactions, companyId, InvoiceBuilder.FromBillingPlanBehavior, null, cancellationToken)
            .ConfigureAwait(false);
        var rowVersion = plan.Header.RowVersion;
        for (var i = 0; i < MaxPeriodsPerRun; i++)
        {
            var h = plan.Header;
            if (h.NextPeriodStart is not { } start || h.NextBillingDate is not { } billing || billing > request.OnDate)
            {
                break;
            }

            var end = BillingCalendar.PeriodEnd(start, BillingCalendar.Months(h.Frequency, h.IntervalCount), h.EndDate);
            if (h.NextIndexationDate is { } anniversary && anniversary <= start
                && await IndexationStepAsync(h, anniversary, cancellationToken).ConfigureAwait(false) is { } step)
            {
                if (step.Pct != 0m)
                {
                    rowVersion = await store.IndexAsync(companyId, h.Id, anniversary, step.Pct, step.Source, step.Reference, step.BaseRate,
                        BillingIndexation.IndexedAmounts(plan, anniversary, step.Pct), rowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
                }

                rowVersion = await store.SetScheduleAsync(companyId, h.Id, new BillingPlanSchedule(h.Status, h.NextPeriodStart, h.NextBillingDate,
                    h.LastBilledPeriodEnd, anniversary.AddMonths(12), h.SuspendReason, null, step.BaseRate), rowVersion, context.UserId, cancellationToken)
                    .ConfigureAwait(false);
                plan = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
                h = plan.Header;
                if (step.Pct != 0m)
                {
                    await BillingPlanEvents.PublishAsync(outbox, context, plan, h.Status, PlanFacturareModificat.Indexed, null, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var months = BillingCalendar.Months(h.Frequency, h.IntervalCount);
            var lines = plan.Lines.Select(l => (Line: l, Part: BillingProrata.Overlap(start, end, months, l.ValidFrom, l.ValidTo)))
                .Where(x => x.Part is not null).Select(x => new PlanLinePart(x.Line, x.Part!.Value.From, x.Part.Value.To, x.Part.Value.Fraction)).ToList();
            if (lines.Count > 0)
            {
                created.Add(await InvoiceAsync(plan, lines, transaction, start, end, request.OnDate, cancellationToken).ConfigureAwait(false));
            }

            var next = end.AddDays(1);
            rowVersion = await store.SetScheduleAsync(companyId, h.Id, new BillingPlanSchedule(h.Status, next, BillingCalendar.NextBilling(h, next), end,
                h.NextIndexationDate, h.SuspendReason, null), rowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
            plan = await store.GetAsync(companyId, h.Id, cancellationToken).ConfigureAwait(false) ?? throw BillingPlanErrors.NotFound();
        }

        audit.Describe("Sales.BillingPlan", request.Id, new { Run = request.OnDate, Invoices = created.Select(c => c.InvoiceId) });
        return created;
    }

    /// <summary>Linia planului cu partea din perioada in care e valabila si fractia ei (prorata).</summary>
    private sealed record PlanLinePart(BillingPlanLineDto Line, DateOnly From, DateOnly To, decimal Fraction);

    /// <summary>Indexarea de aplicat la aniversare; null cand procentul nu e inca cunoscut (indicele anului nu e introdus, cursul lipseste).</summary>
    private sealed record IndexationStep(decimal Pct, byte Source, string? Reference, decimal? BaseRate);

    private async Task<IndexationStep?> IndexationStepAsync(BillingPlanHeaderDto h, DateOnly anniversary, CancellationToken ct)
    {
        switch (h.Indexation)
        {
            case 1 when h.IndexationPct is { } pct && pct != 0m:
                return new IndexationStep(pct, BillingIndexation.SourceFixed, null, null);
            case 2:
                var year = BillingIndexation.CpiYear(anniversary);
                var index = (await indexes.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(i => i.Year == year);
                return index is null ? null : new IndexationStep(index.Pct, BillingIndexation.SourceCpi, $"IPC {year}", null);
            case 3 when h.IndexationCurrency is { } currency:
                decimal rate;
                try
                {
                    rate = (await rates.GetRateAsync(currency, anniversary, ct).ConfigureAwait(false)).PerUnit;
                }
                catch (ErpException ex) when (ex.Code == BillingPlanErrors.RateNotFound)
                {
                    return null;
                }

                // Fara curs de referinta (plan activat inainte de indexarea dupa curs, valuta schimbata): cursul aniversarii devine referinta, fara indexare.
                return h.IndexationBaseRate is { } reference
                    ? new IndexationStep(BillingIndexation.RatePct(reference, rate), BillingIndexation.SourceRate,
                        BillingIndexation.RateReference(currency, reference, rate), rate)
                    : new IndexationStep(0m, BillingIndexation.SourceRate, null, rate);
            default:
                return null;
        }
    }

    private async Task<BillingPlanInvoiceCreated> InvoiceAsync(BillingPlanDetail plan, IReadOnlyList<PlanLinePart> parts, TransactionTypeDto transaction,
        DateOnly start, DateOnly end, DateOnly docDate, CancellationToken ct)
    {
        var h = plan.Header;
        var ctx = await invoices.GetContextAsync(context.CompanyId, h.PartnerId, docDate,
            [.. parts.Where(p => p.Line.ItemVariantId is not null).Select(p => p.Line.ItemVariantId!.Value)], null, ct).ConfigureAwait(false);
        if (ctx.Items.FirstOrDefault(i => i.IsStockable) is { } stock)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_BILLING_PLAN_STOCK_ITEM", $"Planul {h.Number} are articolul stocabil {stock.ItemVariantId}.");
        }

        var invoiceLines = new List<InvoiceLineSave>();
        foreach (var part in parts)
        {
            var l = part.Line;
            var rate = ctx.VatRates.FirstOrDefault(r => r.Id == l.VatRateId) ?? throw SalesErrors.InvalidReference($"Linia {l.LineNo} a planului are o cotă necunoscută.");
            var price = BillingProrata.Price(l.UnitPrice, part.Fraction);
            var net = PrecisionRounding.Amount(l.Qty * price, plan.Amounts);
            invoiceLines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.BillingPlan, null, null, l.ItemVariantId,
                BillingCalendar.LineText(l.LineText, part.From, part.To), l.UomId, l.Qty, l.Qty, null, price, 0m, rate.Id, rate.Percent, "S", null, net,
                PrecisionRounding.Amount(net * rate.Percent / 100m, plan.Amounts), 0m, 0m, null, null, null, null, null, null, BillingPlanLineId: l.Id));
        }

        var draft = new InvoiceDraft(null, transaction, SalesInvoiceKind.Recurring, docDate, h.PartnerId, h.CurrencyCode, h.PaymentTermDays, h.PaymentMethodId, null,
            null, h.ContractRef, null, h.Notes, null, null, null, invoiceLines, null, BillingPlanId: h.Id, BillingPeriodFrom: start, BillingPeriodTo: end,
            CostCenterId: h.CostCenterId, ProjectId: h.ProjectId);
        var save = await builder.ComposeAsync(draft, ct).ConfigureAwait(false);
        var written = await invoices.SaveAsync(context.CompanyId, save, context.UserId, ct).ConfigureAwait(false);
        return new BillingPlanInvoiceCreated(written.Id, written.RowVersion, start, end, h.AutoValidate);
    }
}

/// <summary>Rezultatul unei rulari a planurilor scadente.</summary>
public sealed record BillingRunSummary(int Plans, int Invoices, int Validated, IReadOnlyList<string> Errors);

/// <summary>
/// Rularea planurilor scadente (BillingPlansDue, V5 3.6): fiecare plan in tranzactia lui (RunBillingPlan), apoi validarea fiecarei facturi a planurilor cu
/// validare automata, tot in tranzactia ei; o eroare nu opreste restul (factura nevalidata ramane ciorna, de verificat). Folosita de job si de ecran.
/// </summary>
public sealed class BillingPlansRunner(ISender sender)
{
    public async Task<BillingRunSummary> RunDueAsync(DateOnly onDate, CancellationToken ct)
    {
        var plans = await sender.Send(new GetDueBillingPlans(onDate), ct).ConfigureAwait(false);
        var (invoices, validated) = (0, 0);
        var errors = new List<string>();
        foreach (var planId in plans)
        {
            IReadOnlyList<BillingPlanInvoiceCreated> created;
            try
            {
                created = await sender.Send(new RunBillingPlan(planId, onDate), ct).ConfigureAwait(false);
            }
            catch (ErpException ex)
            {
                errors.Add($"Planul {planId}: {ex.Message}");
                continue;
            }

            invoices += created.Count;
            foreach (var invoice in created.Where(c => c.AutoValidate))
            {
                try
                {
                    await sender.Send(new ValidateInvoice(invoice.InvoiceId, invoice.RowVersion), ct).ConfigureAwait(false);
                    validated++;
                }
                catch (ErpException ex)
                {
                    errors.Add($"Planul {planId}, factura {invoice.InvoiceId} ({BillingCalendar.PeriodText(invoice.PeriodFrom, invoice.PeriodTo)}) a rămas ciornă: {ex.Message}");
                }
            }
        }

        return new BillingRunSummary(plans.Count, invoices, validated, errors);
    }
}
