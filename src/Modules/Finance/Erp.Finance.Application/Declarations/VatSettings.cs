using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Declarations;

/// <summary>Setarile de TVA ale firmei (C4.3b): pro-rata provizorie a anului (art. 300 Cod fiscal), null cand firma nu aplica pro-rata.</summary>
public sealed record VatSettingsDto(string? ProrataPercent);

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
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetVatSettings : IQuery<VatSettingsDto>;

/// <summary>Salveaza pro-rata firmei (C4.3b); null o sterge. Se aplica achizitiilor contate de acum incolo, marcate Prorata.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxPrepare)]
[Audited("Fin.Tax.VatSettings")]
public sealed record SaveVatSettings(string? ProrataPercent) : ICommand<VatSettingsDto>;

internal sealed class SaveVatSettingsValidator : AbstractValidator<SaveVatSettings>
{
    public SaveVatSettingsValidator() => RuleFor(x => x.ProrataPercent)
        .Must(v => string.IsNullOrWhiteSpace(v) || (Money.TryParse(v, out var p) && p is >= 0 and <= 100))
        .WithMessage("Pro-rata este un procent între 0 și 100, cu cel mult două zecimale.");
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
    public async Task<VatSettingsDto> Handle(GetVatSettings request, CancellationToken cancellationToken) =>
        new(Money.ParseOptional(await settings.GetAsync(context.CompanyId, VatSettings.ProrataSetting, cancellationToken).ConfigureAwait(false)) is { } p
            ? Money.Format(p) : null);

    public async Task<VatSettingsDto> Handle(SaveVatSettings request, CancellationToken cancellationToken)
    {
        var value = string.IsNullOrWhiteSpace(request.ProrataPercent) ? null : Money.Format(Money.ParseOptional(request.ProrataPercent)!.Value);
        await settings.SaveAsync(context.CompanyId, VatSettings.ProrataSetting, value, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.VatSettings", context.CompanyId, new { ProrataPercent = value });
        return new VatSettingsDto(value);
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
