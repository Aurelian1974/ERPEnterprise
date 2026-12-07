using System.Globalization;
using System.Text.RegularExpressions;
using Erp.Core.Contracts;
using Erp.Finance.Application.Bank;
using Erp.Finance.Contracts.Declarations;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Bank;

namespace Erp.Finance.Application.Declarations;

/// <summary>O obligatie de plata (C4 3.7) cu declaratia ei, pentru propunerea de OP; OperationTypeId = tipul bancar BANK-PLATA-BUGET.</summary>
public sealed record TaxObligationInfo(int Id, int ReturnId, byte BudgetKind, decimal Amount, DateOnly DueDate, decimal PaidAmount, int? PaymentOrderId,
    string FormCode, DateOnly PeriodFrom, string? RegistrationNumber, int? OperationTypeId);

/// <summary>Obligatiile fiscale prin fin.usp_TaxObligation_* (NET-06).</summary>
public interface ITaxObligationStore
{
    Task<TaxObligationInfo?> GetAsync(int companyId, int id, CancellationToken ct);

    Task LinkPaymentOrderAsync(int companyId, int id, int paymentOrderId, CancellationToken ct);

    /// <summary>Plata cu documentul (o data pe document); obligatia se stinge cand platile ajung la suma ei (fin.usp_TaxObligation_Pay).</summary>
    Task PayAsync(int companyId, int id, string documentType, int documentId, decimal amount, DateOnly date, CancellationToken ct);

    /// <summary>Platile facute cu documentul stornat se anuleaza, obligatia redevine deschisa (fin.usp_TaxObligation_Unpay).</summary>
    Task UnpayAsync(int companyId, string? documentType, int documentId, CancellationToken ct);
}

/// <summary>
/// Legatura obligatiilor fiscale cu trezoreria (C4 3.7, 5.1; C4.2b). La ObligatieFiscalaCreata: propunerea de OP in F2 — un OP ciorna din contul
/// platitor al firmei catre contul unic al Trezoreriei (setarile Fin.Tax.PaymentAccountId, Fin.Tax.BudgetIban), cu CUI-ul firmei, numarul de
/// inregistrare al declaratiei ca referinta a obligatiei si linia BANK-PLATA-BUGET „TAX:{obligatie}” — si notificarea Contabilului sef (fara
/// setari, doar notificarea). La PlataInregistrata, liniile cu referinta „TAX:{obligatie}” (din OP-ul propus sau tastata pe orice plata) sting
/// obligatia; DocumentTrezorerieStornat o redeschide.
/// </summary>
public sealed partial class TaxObligationService(ITaxObligationStore store, IVatSettingsStore settings, IPaymentOrderStore orders, ICompanyDirectory companies,
    INotificationService notifications, ICurrentContext context, TimeProvider clock)
{
    public const string TypeCode = "Fin.TaxObligation";
    private const string ChiefRole = "CONTABIL_SEF";
    private const string AdministratorRole = "ADMIN";
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    [GeneratedRegex(@"TAX:(\d{1,9})", RegexOptions.CultureInvariant)]
    private static partial Regex ReferencePattern();

    /// <summary>Referinta unei obligatii pe linia platii (SettlementRef).</summary>
    public static string Reference(int obligationId) => string.Create(CultureInfo.InvariantCulture, $"TAX:{obligationId}");

    /// <summary>Obligatiile la care trimite referinta unei linii de plata.</summary>
    public static IReadOnlyList<int> References(string? settlementRef) => string.IsNullOrEmpty(settlementRef) ? []
        : ReferencePattern().Matches(settlementRef).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().ToList();

    public async Task ProposePaymentAsync(ObligatieFiscalaCreata evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var obligation = await store.GetAsync(evt.CompanyId, evt.ObligationId, ct).ConfigureAwait(false);
        if (obligation is null || obligation.PaymentOrderId is not null || obligation.PaidAmount >= obligation.Amount)
        {
            return;
        }

        var account = await settings.GetAsync(evt.CompanyId, VatSettings.PaymentAccountSetting, ct).ConfigureAwait(false);
        var iban = await settings.GetAsync(evt.CompanyId, VatSettings.BudgetIbanSetting, ct).ConfigureAwait(false);
        int? orderId = null;
        if (int.TryParse(account, NumberStyles.None, CultureInfo.InvariantCulture, out var accountId) && !string.IsNullOrEmpty(iban)
            && obligation.OperationTypeId is { } operationType)
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var company = await companies.GetAtAsync(evt.CompanyId, today, ct).ConfigureAwait(false);
            var reference = Reference(obligation.Id);
            var remittance = string.Create(CultureInfo.InvariantCulture, $"{obligation.FormCode} {obligation.PeriodFrom:MM.yyyy}");
            var amount = obligation.Amount - obligation.PaidAmount;
            var draft = new PaymentOrderDraft(null, accountId, today, obligation.DueDate < today ? today : obligation.DueDate, false, PaymentOrderOrigin.OtherModule,
                PaymentPurpose.StateBudget, null, null, null, "Trezoreria Statului - contul unic", iban, null, company.FiscalCode, true, remittance,
                obligation.RegistrationNumber is { Length: > 50 } registration ? registration[..50] : obligation.RegistrationNumber, null,
                [new PaymentOrderLineRecord(1, operationType, reference, amount, null, null)], null);
            orderId = (await orders.SaveAsync(evt.CompanyId, draft, context.UserId, ct).ConfigureAwait(false)).Id;
            await store.LinkPaymentOrderAsync(evt.CompanyId, obligation.Id, orderId.Value, ct).ConfigureAwait(false);
        }

        var body = string.Create(Romanian, $"{obligation.FormCode} {obligation.PeriodFrom:MM.yyyy}: {obligation.Amount:N2} lei de plată până la {obligation.DueDate:dd.MM.yyyy}.")
            + (orderId is null ? " Setați contul plătitor și IBAN-ul contului unic în Decont TVA › Setări pentru propunerea automată a OP-ului."
                : " Ordinul de plată propus e în ciornă, de verificat și validat.");
        var notification = new NotificationDto(TypeCode, $"Obligație fiscală {obligation.FormCode}", body,
            orderId is null ? "/finante/declaratii/calendar" : "/finante/banca/ordine-de-plata", "TaxObligation", obligation.Id,
            $"tax-obligation:{obligation.Id}");
        await notifications.NotifyRoleOrFallbackAsync(evt.CompanyId, ChiefRole, AdministratorRole, notification, ct).ConfigureAwait(false);
    }

    public async Task PayAsync(PlataInregistrata evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        // O linie care trimite la o singura obligatie; liniile aceleiasi obligatii se aduna (plata se retine o data pe document).
        foreach (var paid in evt.Lines.Select(l => (Ids: References(l.SettlementRef), l.AmountRon)).Where(l => l.Ids.Count == 1 && l.AmountRon > 0)
            .GroupBy(l => l.Ids[0], l => l.AmountRon))
        {
            await store.PayAsync(evt.CompanyId, paid.Key, evt.DocumentType, evt.DocumentId, paid.Sum(), evt.DocumentDate, ct).ConfigureAwait(false);
        }
    }

    public Task UnpayAsync(DocumentTrezorerieStornat evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return store.UnpayAsync(evt.CompanyId, evt.DocumentType, evt.OriginalDocumentId, ct);
    }
}
