using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Declarations;

/// <summary>
/// Setarile de TVA ale firmei (C4.3b): pro-rata provizorie a anului (art. 300 Cod fiscal), null cand firma nu aplica pro-rata; pentru propunerea
/// de OP a obligatiilor fiscale (C4.2b), contul bancar platitor si IBAN-ul contului unic al Trezoreriei (lipsind, obligatia doar se notifica); persoana
/// de contact din antetul SAF-T (D406 active, 02.15 M7.6); declarantul (nume, prenume, functie) si codul CAEN ceruti de D101 (validarea DUKIntegrator,
/// 02.15 plan 5.4).
/// </summary>
public sealed record VatSettingsDto(string? ProrataPercent, int? TaxPaymentAccountId = null, string? BudgetIban = null, string? SaftContactPerson = null,
    string? DeclarantLastName = null, string? DeclarantFirstName = null, string? DeclarantFunction = null, string? Caen = null);

/// <summary>Setarile de TVA prin fin.usp_CompanySetting_* (NET-06).</summary>
public interface IVatSettingsStore
{
    Task<string?> GetAsync(int companyId, string code, CancellationToken ct);

    Task SaveAsync(int companyId, string code, string? value, int userId, CancellationToken ct);
}

public static class VatSettings
{
    /// <summary>Pro-rata provizorie (procent, 0-100) aplicata achizitiilor marcate Prorata; lipsind, achizitiile se deduc integral.</summary>
    public const string ProrataSetting = "Fin.Vat.ProrataPercent";

    /// <summary>Contul bancar din care se propun OP-urile obligatiilor fiscale (C4.2b).</summary>
    public const string PaymentAccountSetting = "Fin.Tax.PaymentAccountId";

    /// <summary>IBAN-ul contului unic al Trezoreriei in care se platesc obligatiile la bugetul de stat (F2 regula 6, C4.2b).</summary>
    public const string BudgetIbanSetting = "Fin.Tax.BudgetIban";

    /// <summary>Persoana de contact (numele complet) din antetul SAF-T (Header/Company/Contact; D406 active, 02.15 M7.6).</summary>
    public const string SaftContactPersonSetting = "Fin.Saft.ContactPerson";

    /// <summary>Numele declarantului din D101 (nume_declar, obligatoriu la DUKIntegrator).</summary>
    public const string DeclarantLastNameSetting = "Fin.Tax.DeclarantLastName";

    /// <summary>Prenumele declarantului din D101 (prenume_declar).</summary>
    public const string DeclarantFirstNameSetting = "Fin.Tax.DeclarantFirstName";

    /// <summary>Functia declarantului din D101 (functie_declar).</summary>
    public const string DeclarantFunctionSetting = "Fin.Tax.DeclarantFunction";

    /// <summary>Codul CAEN al activitatii principale din D101 (caen, patru cifre, verificat de DUKIntegrator pe nomenclatorul in vigoare).</summary>
    public const string CaenSetting = "Fin.Tax.Caen";
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetVatSettings : IQuery<VatSettingsDto>;

/// <summary>
/// Salveaza pro-rata firmei (C4.3b; null o sterge, se aplica achizitiilor contate de acum incolo, marcate Prorata), contul platitor si IBAN-ul
/// contului unic pentru propunerea de OP a obligatiilor fiscale (C4.2b).
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.VatSettings")]
/// SaftContactPerson, declarantul si CAEN null pastreaza valoarea salvata (clientii care nu le trimit nu le sterg); textul gol o sterge.
public sealed record SaveVatSettings(string? ProrataPercent, int? TaxPaymentAccountId = null, string? BudgetIban = null, string? SaftContactPerson = null,
    string? DeclarantLastName = null, string? DeclarantFirstName = null, string? DeclarantFunction = null, string? Caen = null)
    : ICommand<VatSettingsDto>;

internal sealed class SaveVatSettingsValidator : AbstractValidator<SaveVatSettings>
{
    public SaveVatSettingsValidator()
    {
        RuleFor(x => x.ProrataPercent)
            .Must(v => string.IsNullOrWhiteSpace(v) || (Money.TryParse(v, out var p) && p is >= 0 and <= 100))
            .WithMessage("Pro-rata este un procent între 0 și 100, cu cel mult două zecimale.");
        RuleFor(x => x.BudgetIban)
            .Must(v => string.IsNullOrWhiteSpace(v) || Domain.Bank.PaymentOrderRules.IsValidIban(Domain.Bank.BankStatementRules.NormalizeIban(v)))
            .WithMessage("IBAN-ul contului unic nu este valid.");
        RuleFor(x => x.SaftContactPerson).MaximumLength(200);
        RuleFor(x => x.DeclarantLastName).MaximumLength(75);
        RuleFor(x => x.DeclarantFirstName).MaximumLength(75);
        RuleFor(x => x.DeclarantFunction).MaximumLength(50);
        RuleFor(x => x.Caen)
            .Must(v => string.IsNullOrWhiteSpace(v) || (v.Trim().Length == 4 && v.Trim().All(char.IsAsciiDigit)))
            .WithMessage("Codul CAEN are patru cifre.");
    }
}

/// <summary>
/// Opțiunea de rambursare a soldului negativ al D300 (C4 3.3, 3.4; C4.3b): cerută, soldul nu se mai reportează în decontul următor; altfel se
/// reportează (randul CARRIED). Doar pe D300 cu sold de rambursat, înainte de depunere.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.RefundOption")]
public sealed record SetVatRefundOption(int Id, byte[] RowVersion, bool RequestRefund) : ICommand<byte[]>;

internal sealed class VatSettingsHandlers(IVatSettingsStore settings, ITaxReturnStore returns, ICurrentContext context, IAuditScope audit) :
    IQueryHandler<GetVatSettings, VatSettingsDto>, ICommandHandler<SaveVatSettings, VatSettingsDto>, ICommandHandler<SetVatRefundOption, byte[]>
{
    public async Task<VatSettingsDto> Handle(GetVatSettings request, CancellationToken cancellationToken)
    {
        var prorata = Money.ParseOptional(await settings.GetAsync(context.CompanyId, VatSettings.ProrataSetting, cancellationToken).ConfigureAwait(false));
        var account = await settings.GetAsync(context.CompanyId, VatSettings.PaymentAccountSetting, cancellationToken).ConfigureAwait(false);
        var iban = await settings.GetAsync(context.CompanyId, VatSettings.BudgetIbanSetting, cancellationToken).ConfigureAwait(false);
        var contact = await settings.GetAsync(context.CompanyId, VatSettings.SaftContactPersonSetting, cancellationToken).ConfigureAwait(false);
        return new VatSettingsDto(prorata is { } p ? Money.Format(p) : null,
            int.TryParse(account, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var a) ? a : null,
            string.IsNullOrEmpty(iban) ? null : iban, string.IsNullOrEmpty(contact) ? null : contact,
            await Text(VatSettings.DeclarantLastNameSetting, cancellationToken).ConfigureAwait(false),
            await Text(VatSettings.DeclarantFirstNameSetting, cancellationToken).ConfigureAwait(false),
            await Text(VatSettings.DeclarantFunctionSetting, cancellationToken).ConfigureAwait(false),
            await Text(VatSettings.CaenSetting, cancellationToken).ConfigureAwait(false));
    }

    private async Task<string?> Text(string code, CancellationToken ct)
    {
        var value = await settings.GetAsync(context.CompanyId, code, ct).ConfigureAwait(false);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Valoarea trimisa (taiata; textul gol sterge setarea) sau, la null, cea salvata.</summary>
    private async Task<string?> Keep(string code, string? sent, CancellationToken ct)
    {
        if (sent is null)
        {
            return await Text(code, ct).ConfigureAwait(false);
        }

        var value = sent.Trim();
        await settings.SaveAsync(context.CompanyId, code, value, context.UserId, ct).ConfigureAwait(false);
        return value.Length == 0 ? null : value;
    }

    public async Task<VatSettingsDto> Handle(SaveVatSettings request, CancellationToken cancellationToken)
    {
        var value = string.IsNullOrWhiteSpace(request.ProrataPercent) ? null : Money.Format(Money.ParseOptional(request.ProrataPercent)!.Value);
        var iban = Domain.Bank.BankStatementRules.NormalizeIban(request.BudgetIban);
        await settings.SaveAsync(context.CompanyId, VatSettings.ProrataSetting, value, context.UserId, cancellationToken).ConfigureAwait(false);
        await settings.SaveAsync(context.CompanyId, VatSettings.PaymentAccountSetting,
            request.TaxPaymentAccountId?.ToString(System.Globalization.CultureInfo.InvariantCulture), context.UserId, cancellationToken).ConfigureAwait(false);
        await settings.SaveAsync(context.CompanyId, VatSettings.BudgetIbanSetting, iban, context.UserId, cancellationToken).ConfigureAwait(false);
        var contact = request.SaftContactPerson is null
            ? await settings.GetAsync(context.CompanyId, VatSettings.SaftContactPersonSetting, cancellationToken).ConfigureAwait(false)
            : request.SaftContactPerson.Trim();
        if (request.SaftContactPerson is not null)
        {
            await settings.SaveAsync(context.CompanyId, VatSettings.SaftContactPersonSetting, contact, context.UserId, cancellationToken).ConfigureAwait(false);
        }

        var lastName = await Keep(VatSettings.DeclarantLastNameSetting, request.DeclarantLastName, cancellationToken).ConfigureAwait(false);
        var firstName = await Keep(VatSettings.DeclarantFirstNameSetting, request.DeclarantFirstName, cancellationToken).ConfigureAwait(false);
        var function = await Keep(VatSettings.DeclarantFunctionSetting, request.DeclarantFunction, cancellationToken).ConfigureAwait(false);
        var caen = await Keep(VatSettings.CaenSetting, request.Caen, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.VatSettings", context.CompanyId, new { ProrataPercent = value, request.TaxPaymentAccountId, BudgetIban = iban, SaftContactPerson = contact,
            DeclarantLastName = lastName, DeclarantFirstName = firstName, DeclarantFunction = function, Caen = caen });
        return new VatSettingsDto(value, request.TaxPaymentAccountId, iban, string.IsNullOrEmpty(contact) ? null : contact, lastName, firstName, function, caen);
    }

    public async Task<byte[]> Handle(SetVatRefundOption request, CancellationToken cancellationToken)
    {
        var current = await returns.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Declarația nu există.");
        if (request.RequestRefund && (current.FormCode != "D300" || (Money.ParseOptional(current.AmountRefundable) ?? 0) == 0))
        {
            throw new ErpValidationException(new Dictionary<string, string[]>
            {
                ["requestRefund"] = ["Rambursarea se cere doar pe un decont de TVA cu sold de rambursat."],
            });
        }

        var version = await returns.SetRefundOptionAsync(context.CompanyId, request.Id, request.RowVersion, request.RequestRefund, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.Id, new { request.RequestRefund });
        return version;
    }
}

/// <summary>
/// Pasul VAT_CLOSING al listei de verificari (C3 3.3, 3.5; C4 3.4; C4.3b): in ultima luna a perioadei de TVA, TVA colectata si deductibila din
/// D300 calculat de C4 pentru perioada trebuie sa fie egale cu soldurile 4427 si 4426 pe care le regularizeaza nota de inchidere; o diferenta
/// blocheaza inchiderea (FIN_VAT_CLOSING_MISMATCH), cu randurile care difera. In celelalte luni pasul nu se aplica.
/// </summary>
public sealed class VatClosingCheck(TaxReturnService service, ITaxReturnStore store) : IPeriodCloseCheck
{
    public string Code => "VAT_CLOSING";

    public CloseCheckSeverity Severity => CloseCheckSeverity.Blocking;

    public bool AllowOverride => true;

    public async Task<CloseCheckResult> RunAsync(int companyId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct)
    {
        var ledger = await store.VatClosingAsync(companyId, periodStart, periodEnd, ct).ConfigureAwait(false);
        if (!ledger.IsVatPeriodEnd)
        {
            return new CloseCheckResult(CloseCheckOutcome.NotApplicable, "Luna nu încheie o perioadă de TVA.", []);
        }

        var d300 = (await service.ComputeAsync(companyId, "D300", ledger.VatFrom, periodEnd, ct).ConfigureAwait(false)).Computation.Lines
            .Where(l => l.RowCode == "TOTAL").ToDictionary(l => l.ColumnCode, l => l.Value, StringComparer.Ordinal);
        var issues = new List<CloseCheckIssue>();
        Compare("TVA colectată", "4427", d300.GetValueOrDefault("COLLECTED"), ledger.Collected);
        Compare("TVA deductibilă", "4426", d300.GetValueOrDefault("DEDUCTIBLE"), ledger.Deductible);
        return issues.Count == 0
            ? new CloseCheckResult(CloseCheckOutcome.Ok, "Nota de regularizare a TVA e egală cu D300 calculat.", [])
            : new CloseCheckResult(CloseCheckOutcome.Failed, "FIN_VAT_CLOSING_MISMATCH: nota de regularizare a TVA diferă de D300 calculat.", issues);

        void Compare(string label, string account, decimal declared, decimal booked)
        {
            if (declared != booked)
            {
                issues.Add(new CloseCheckIssue(
                    $"{label}: D300 {Money.Format(declared)}, contul {account} {Money.Format(booked)}", account, declared - booked));
            }
        }
    }
}
