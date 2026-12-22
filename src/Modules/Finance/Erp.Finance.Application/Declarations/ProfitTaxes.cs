using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Declarations;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.Finance.Application.Declarations;

public sealed record ProfitTaxLineDto(string RowCode, string Label, bool IsManual, string Amount, string? Reason);

/// <summary>Fisa de calcul a unui trimestru (macheta c4-05): regimul, cota, impozitul, nota contata si randurile.</summary>
public sealed record ProfitTaxDto(int Id, int Year, byte Quarter, byte Regime, decimal TaxRate, string TaxDue, long? EntryId, int? EntryNumber, string? PostedAmount,
    DateTime CalculatedAt, DateTime? PostedAt, int Hash, IReadOnlyList<ProfitTaxLineDto> Lines);

/// <summary>
/// Datele fisei (C4 3.6; C4.6b): rulajele, perioada, regimul si cota in vigoare, impozitul anterior, randurile manuale, conturile notei, bazele
/// limitelor (salariile, cifra de afaceri, cursul EUR de la sfarsitul anului precedent), regulile in vigoare si anii anteriori (pierderea fiscala).
/// </summary>
public sealed record ProfitTaxData(IReadOnlyList<ProfitTaxTurnover> Turnover, DateOnly YearStart, DateOnly QuarterEnd, byte? LastMonthStatus, byte Regime,
    decimal? Rate, decimal PriorTax, IReadOnlyList<ProfitTaxManualRow> Manual, int? ExpenseAccountId, int? PayableAccountId, decimal SalaryExpense = 0,
    decimal NetTurnover = 0, decimal? EurRate = null, IReadOnlyDictionary<string, decimal>? Rules = null, IReadOnlyList<ProfitTaxYear>? History = null);

/// <summary>Regimul firmei de la o data (C4.6b): 1 impozit pe profit, 2 microintreprindere; cota proprie optionala (altfel cea legala).</summary>
public sealed record ProfitTaxRegimeDto(int Id, DateOnly ValidFrom, byte Regime, decimal? Rate, string? Note, byte[] RowVersion);

/// <summary>O regula versionata in vigoare (C4.6b).</summary>
public sealed record ProfitTaxRuleDto(string Code, decimal Value, DateOnly ValidFrom, string Description);

/// <summary>Un cont care a contribuit la un rand al fisei (C4.6b), cu suma in sensul randului.</summary>
public sealed record ProfitTaxRowAccountDto(string AccountCode, string AccountName, byte TaxTreatment, string Amount);

/// <summary>Setarile regimului: istoricul firmei si regulile in vigoare azi.</summary>
public sealed record ProfitTaxSettingsDto(IReadOnlyList<ProfitTaxRegimeDto> Regimes, IReadOnlyList<ProfitTaxRuleDto> Rules);

/// <summary>Fisa impozitului pe profit prin fin.usp_ProfitTax_* si nota prin fin.usp_SystemEntry_Write.</summary>
public interface IProfitTaxStore
{
    Task<ProfitTaxData> DataAsync(int companyId, int year, byte quarter, CancellationToken ct);

    Task<int> SaveAsync(int companyId, int year, byte quarter, byte regime, decimal rate, ProfitTaxResult result, int userId, CancellationToken ct);

    Task<ProfitTaxDto?> GetAsync(int companyId, int? year, byte? quarter, DateOnly? periodTo, CancellationToken ct);

    Task<long> WriteEntryAsync(int companyId, long? entryId, DateOnly date, int computationId, IReadOnlyList<SystemLine> lines, string reason, int userId,
        CancellationToken ct);

    Task SetPostedAsync(int companyId, int id, long entryId, decimal amount, int userId, CancellationToken ct);

    Task<IReadOnlyDictionary<string, decimal>> RulesAsync(DateOnly at, CancellationToken ct);

    Task<IReadOnlyList<ProfitTaxRuleDto>> RuleListAsync(DateOnly at, CancellationToken ct);

    Task<IReadOnlyList<ProfitTaxRegimeDto>> RegimesAsync(int companyId, CancellationToken ct);

    Task<int> SaveRegimeAsync(int companyId, DateOnly validFrom, byte regime, decimal? rate, string? note, int userId, CancellationToken ct);

    Task<IReadOnlyList<ProfitTaxRowAccountDto>> RowAccountsAsync(int companyId, int year, byte quarter, string rowCode, CancellationToken ct);
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetProfitTaxSettings : IQuery<ProfitTaxSettingsDto>;

/// <summary>Regimul si cota firmei de la o data de vigoare (C4.6b); aceeasi data se inlocuieste.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ProfitTaxManage)]
[Audited("Fin.ProfitTax.Regime")]
public sealed record SaveProfitTaxRegime(DateOnly ValidFrom, byte Regime, string? Rate, string? Note) : ICommand<int>;

internal sealed class SaveProfitTaxRegimeValidator : AbstractValidator<SaveProfitTaxRegime>
{
    public SaveProfitTaxRegimeValidator()
    {
        RuleFor(x => x.ValidFrom).Must(d => d.Day == 1).WithMessage("Regimul se aplică de la începutul unei luni.");
        RuleFor(x => x.Regime).InclusiveBetween((byte)1, (byte)2).WithMessage("Regimul este impozit pe profit sau microîntreprindere.");
        RuleFor(x => x.Rate).Must(r => string.IsNullOrWhiteSpace(r) || (Money.TryParse(r, out var v) && v is >= 0 and <= 100))
            .WithMessage("Cota este un procent între 0 și 100.");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

/// <summary>Detalierea unui rand al fisei pe conturi (C4.6b), cu legatura spre fisa contului.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetProfitTaxRowAccounts(int Year, byte Quarter, string RowCode) : IQuery<IReadOnlyList<ProfitTaxRowAccountDto>>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetProfitTax(int Year, byte Quarter) : IQuery<ProfitTaxDto?>;

/// <summary>Calculeaza fisa trimestrului (C4 3.6, 4.4 pasul 1), cumulat de la inceputul anului; randurile manuale raman.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ProfitTaxManage)]
[Audited("Fin.ProfitTax.Calculate")]
public sealed record CalculateProfitTax(int Year, byte Quarter) : ICommand<int>;

/// <summary>Un rand manual al fisei (deduceri, pierderea de recuperat, credite fiscale), cu motiv (decizia 6).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ProfitTaxManage)]
[Audited("Fin.ProfitTax.ManualRow")]
public sealed record SetProfitTaxManualRow(int Year, byte Quarter, string RowCode, string Amount, string Reason) : ICommand<int>;

internal sealed class SetProfitTaxManualRowValidator : AbstractValidator<SetProfitTaxManualRow>
{
    public SetProfitTaxManualRowValidator()
    {
        RuleFor(x => x.RowCode).Must(r => ProfitTax.ManualRows.Contains(r)).WithMessage("Rândul nu se completează manual.");
        RuleFor(x => x.Amount).Must(a => Money.TryParse(a, out _)).WithMessage("Suma are cel mult două zecimale.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Scrieți motivul rândului manual.").MaximumLength(300);
    }
}

/// <summary>Conteaza impozitul trimestrului (C4 4.4 pasul 2): nota 691 = 4411 in ultima zi a trimestrului, dupa inchiderea operativa a lunii (51954).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.ProfitTaxManage)]
[Audited("Fin.ProfitTax.Post")]
public sealed record PostProfitTax(int Year, byte Quarter) : ICommand<long?>;

internal sealed class ProfitTaxQuarterValidator : AbstractValidator<CalculateProfitTax>
{
    public ProfitTaxQuarterValidator() => RuleFor(x => x.Quarter).InclusiveBetween((byte)1, (byte)4);
}

internal sealed class ProfitTaxHandlers(IProfitTaxStore store, IPrecisionService precision, ICurrentContext context, IAuditScope audit, TimeProvider time,
    IEnumerable<IFiscalDepreciationQuery> fiscalDepreciation) :
    IQueryHandler<GetProfitTax, ProfitTaxDto?>, ICommandHandler<CalculateProfitTax, int>, ICommandHandler<SetProfitTaxManualRow, int>,
    ICommandHandler<PostProfitTax, long?>, IQueryHandler<GetProfitTaxSettings, ProfitTaxSettingsDto>, ICommandHandler<SaveProfitTaxRegime, int>,
    IQueryHandler<GetProfitTaxRowAccounts, IReadOnlyList<ProfitTaxRowAccountDto>>
{
    public async Task<ProfitTaxSettingsDto> Handle(GetProfitTaxSettings request, CancellationToken cancellationToken) =>
        new(await store.RegimesAsync(context.CompanyId, cancellationToken).ConfigureAwait(false),
            await store.RuleListAsync(RomaniaTime.Today(time), cancellationToken).ConfigureAwait(false));

    public async Task<int> Handle(SaveProfitTaxRegime request, CancellationToken cancellationToken)
    {
        var rate = string.IsNullOrWhiteSpace(request.Rate) ? (decimal?)null : Money.ParseOptional(request.Rate);
        var id = await store.SaveRegimeAsync(context.CompanyId, request.ValidFrom, request.Regime, rate, string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.ProfitTaxRegime", id, new { request.ValidFrom, request.Regime, Rate = rate });
        return id;
    }

    public Task<IReadOnlyList<ProfitTaxRowAccountDto>> Handle(GetProfitTaxRowAccounts request, CancellationToken cancellationToken) =>
        store.RowAccountsAsync(context.CompanyId, request.Year, request.Quarter, request.RowCode, cancellationToken);

    public Task<ProfitTaxDto?> Handle(GetProfitTax request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, request.Year, request.Quarter, null, cancellationToken);

    public Task<int> Handle(CalculateProfitTax request, CancellationToken cancellationToken) => Calculate(request.Year, request.Quarter, null, cancellationToken);

    public Task<int> Handle(SetProfitTaxManualRow request, CancellationToken cancellationToken) =>
        Calculate(request.Year, request.Quarter, new ProfitTaxManualRow(request.RowCode, Money.ParseOptional(request.Amount) ?? 0, request.Reason.Trim()),
            cancellationToken);

    public async Task<long?> Handle(PostProfitTax request, CancellationToken cancellationToken)
    {
        var data = await store.DataAsync(context.CompanyId, request.Year, request.Quarter, cancellationToken).ConfigureAwait(false);
        if (data.LastMonthStatus is null or < 2)
        {
            throw new ErpException(ErpErrorKind.Conflict, "FIN_PROFIT_TAX_PERIOD_NOT_SOFT_CLOSED",
                "Impozitul se contează după închiderea operativă a ultimei luni din trimestru.");
        }

        var id = await Calculate(request.Year, request.Quarter, null, cancellationToken).ConfigureAwait(false);
        var sheet = (await store.GetAsync(context.CompanyId, request.Year, request.Quarter, null, cancellationToken).ConfigureAwait(false))!;
        var amount = Money.ParseOptional(sheet.TaxDue) ?? 0;
        if (amount == 0 && sheet.EntryId is null)
        {
            return null;
        }

        if (data.ExpenseAccountId is not { } expense || data.PayableAccountId is not { } payable)
        {
            throw new ErpException(ErpErrorKind.Conflict, "FIN_ACCOUNT_NOT_FOUND", "Conturile 691 și 4411 lipsesc din plan.");
        }

        var entry = await store.WriteEntryAsync(context.CompanyId, sheet.EntryId, data.QuarterEnd, id,
            [new SystemLine(expense, 1, amount), new SystemLine(payable, 2, amount)], $"Impozit pe profit T{request.Quarter} {request.Year}", context.UserId,
            cancellationToken).ConfigureAwait(false);
        await store.SetPostedAsync(context.CompanyId, id, entry, amount, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.ProfitTax", id, new { request.Year, request.Quarter, Amount = amount, EntryId = entry });
        return entry;
    }

    private async Task<int> Calculate(int year, byte quarter, ProfitTaxManualRow? change, CancellationToken ct)
    {
        var data = await store.DataAsync(context.CompanyId, year, quarter, ct).ConfigureAwait(false);
        var manual = data.Manual.Where(m => change is null || m.RowCode != change.RowCode).ToList();
        if (change is not null)
        {
            manual.Add(change);
        }

        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var rules = ProfitTaxRulesOf(data, amounts);
        var rate = data.Rate ?? (data.Regime == 2 ? rules.MicroRate : rules.ProfitRate);
        // Amortizarea mijloacelor fixe (02.15 M3.7): cumulat pana la sfarsitul trimestrului; fara sume (sau fara modul) randurile lipsesc.
        var depreciation = data.Regime == 2 ? null : fiscalDepreciation.FirstOrDefault() is { } fixedAssets
            ? await fixedAssets.GetSummaryAsync(context.CompanyId, year, quarter * 3, ct).ConfigureAwait(false) : null;
        var withDepreciation = depreciation is not null
            && (depreciation.BookDepreciation != 0m || depreciation.TaxDeductible != 0m || depreciation.RevaluationReserveTaxable != 0m);
        var bases = new ProfitTaxBases(data.SalaryExpense, data.NetTurnover, ProfitTax.AvailableLoss(year, data.History ?? []),
            withDepreciation ? depreciation!.BookDepreciation : null, withDepreciation ? depreciation!.TaxDeductible : null,
            withDepreciation ? depreciation!.RevaluationReserveTaxable : null);
        var result = ProfitTax.Compute(data.Turnover, manual, data.Regime, rate, data.PriorTax, rules, bases, amounts);
        var id = await store.SaveAsync(context.CompanyId, year, quarter, data.Regime, rate, result, context.UserId, ct).ConfigureAwait(false);
        audit.Describe("Fin.ProfitTax", id, new { year, quarter, result.TaxDue });
        return id;
    }

    /// <summary>Regulile in vigoare (C4.6b), cu valorile de dinainte pentru codurile lipsa; plafonul microintreprinderii in lei la cursul EUR.</summary>
    internal static ProfitTaxRules ProfitTaxRulesOf(ProfitTaxData data, PrecisionInfo amounts)
    {
        var r = data.Rules ?? new Dictionary<string, decimal>();
        var l = ProfitTaxRules.Legacy;
        decimal V(string code, decimal fallback) => r.TryGetValue(code, out var v) ? v : fallback;
        var threshold = data.EurRate is { } eur && r.TryGetValue("MICRO_THRESHOLD_EUR", out var t) ? PrecisionRounding.Amount(t * eur, amounts) : 0m;
        return new ProfitTaxRules(V("PROFIT_RATE", l.ProfitRate), V("MICRO_RATE", l.MicroRate), V("PROTOCOL_PCT", l.ProtocolPercent), V("SOCIAL_PCT", l.SocialPercent),
            V("SPONSORSHIP_TURNOVER_PCT", l.SponsorshipTurnoverPercent), V("SPONSORSHIP_TAX_PCT", l.SponsorshipTaxPercent), V("LOSS_PROFIT_PCT", l.LossProfitPercent),
            threshold);
    }
}
