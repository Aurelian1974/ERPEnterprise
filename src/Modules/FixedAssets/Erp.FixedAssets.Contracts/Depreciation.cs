using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Validarea fisei de amortizare lunare AML (02.15 M3 5): luna, totalurile pe regim (BOOK, TAX, IFRS) si transferul surplusului. Accounting numai pentru
/// BOOK: componenta Depreciation pe grupa si centru de cost, sau pe fisa (DepreciationPostingDetail); C2 o conteaza „6811 = 28xx”. Consumatori: C2, C3, 02.13.
/// </summary>
public sealed record AmortizareCalculata(long DepreciationRunId, string Number, DateOnly PeriodMonth, DateOnly AccountingDate, decimal BookAmount,
    decimal TaxAmount, decimal IfrsAmount, decimal SurplusAmount) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>Stornarea fisei AML (02.15 M3 3.4, 5): acelasi continut, Accounting cu IsReversal si sumele cu semn opus. Consumatori: C2, C3.</summary>
public sealed record AmortizareStornata(long DepreciationRunId, string Number, DateOnly PeriodMonth, DateOnly AccountingDate, decimal BookAmount,
    decimal TaxAmount, decimal IfrsAmount, decimal SurplusAmount, string Reason) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>O fisa a ajuns la valoarea reziduala pe toate regimurile (starea 4) prin validarea fisei AML (02.15 M3 5). Consumatori: M7, notificarea patrimoniului.</summary>
public sealed record MijlocFixAmortizatComplet(long AssetId, string InventoryNumber, DateOnly PeriodMonth, long DepreciationRunId) : IntegrationEvent;

/// <summary>
/// Starea amortizarii unei luni (02.15 M3 6), citita de C3 (verificarea DEPRECIATION): luna e acoperita cand documentul AML e validat si nu exista fise
/// eligibile neincluse.
/// </summary>
public interface IDepreciationStatusQuery
{
    Task<DepreciationMonthStatusDto> GetMonthStatusAsync(int companyId, DateOnly periodMonth, CancellationToken ct);
}

public sealed record DepreciationMonthStatusDto(bool IsValidated, string? RunNumber, int EligibleAssets, int MissingAssets, decimal BookAmount, decimal TaxAmount);

/// <summary>
/// Proiectia amortizarii (02.15 M3 3.7, 6): planurile curente si, optional, investitiile in curs cu data PIF estimata, pe luna, grupa si centru de cost,
/// pentru bugetul 02.13 si F5 (cheltuiala necash). Achizitiile planificate nu sunt inca incluse (necesarul A2 nu are felul imobilizarii).
/// </summary>
public interface IDepreciationForecast
{
    Task<IReadOnlyList<DepreciationForecastRowDto>> ForecastAsync(DepreciationForecastRequestDto request, CancellationToken ct);
}

public sealed record DepreciationForecastRequestDto(int CompanyId, DateOnly FromMonth, int Months, string BookCode, bool IncludeConstructionInProgress,
    bool IncludePlannedPurchases);

public sealed record DepreciationForecastRowDto(DateOnly PeriodMonth, int AssetGroupId, int? CostCenterId, decimal Amount);

/// <summary>
/// Amortizarea contabila si fiscala pentru D100/D101 (02.15 M3 3.6, 6; C4): cumulat de la inceputul anului pana la luna data inclusiv. BookDepreciation
/// merge integral la cheltuielile nedeductibile (D101 rd. 28), TaxDeductible la deduceri (rd. 11, plafonat pe luna de referinta). Null fara licenta
/// Mijloacelor fixe (Finantele nu adauga atunci randurile de amortizare).
/// </summary>
public interface IFiscalDepreciationQuery
{
    Task<FiscalDepreciationSummaryDto?> GetSummaryAsync(int companyId, int year, int throughMonth, CancellationToken ct);
}

/// <summary>RevaluationReserveTaxable: rezerva din reevaluare devenita impozabila in an, din transferul lunar de pe TAX (M4.4).</summary>
public sealed record FiscalDepreciationSummaryDto(int Year, int ThroughMonth, decimal BookDepreciation, decimal TaxDepreciation, decimal TaxNonDeductible,
    decimal TaxDeductible, decimal RevaluationReserveTaxable)
{
    /// <summary>Valoarea fiscala ramasa a fiselor vandute, transferate in grup, casate sau trecute in OB in perioada (deductibila; M5.7, raspunsul 2).</summary>
    public decimal DisposedTaxNetValue { get; init; }

    /// <summary>Valoarea fiscala ramasa a lipsurilor neimputabile (nedeductibila, cu exceptiile legii decise de C4; M5.7).</summary>
    public decimal ShortageNonDeductible { get; init; }

    /// <summary>Valoarea neta contabila a donatiilor marcate sponsorizare (baza creditului fiscal; M5.7).</summary>
    public decimal SponsorshipValue { get; init; }
}
