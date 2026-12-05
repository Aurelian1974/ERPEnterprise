using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Settings;

/// <summary>
/// Setarile facturarii (02.03, V5 3.10; macheta v5-09): facturarea in masa automata (ora, validarea), emailul la validare, e-Factura (modul de trimitere,
/// orele, clientii nerezidenti, PDF-ul in UBL, termenul), TVA-ul avizelor nefacturate la sfarsitul lunii, termenul autoritatilor publice si plafonul de numerar.
/// Acelasi rand ca setarile generale (aceeasi versiune).
/// </summary>
public sealed record SalesInvoicingSettingsDto(byte MassInvoicingMode, string MassInvoicingTime, bool MassInvoicingAutoValidate, bool EmailOnValidation,
    byte EInvoiceSendMode, string? EInvoiceSendTimes, bool EInvoiceForeignPartners, bool EInvoiceAttachPdf, byte EInvoiceSendDeadlineDays,
    byte UninvoicedVatAtMonthEnd, short PublicAuthorityMaxTermDays, bool CashPaymentLimitCheck, decimal CashPaymentLimitAmount, byte[] RowVersion);

public interface ISalesInvoicingSettingsStore
{
    Task<SalesInvoicingSettingsDto> GetAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveSalesInvoicingSettings settings, int userId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesInvoicingSettings : IQuery<SalesInvoicingSettingsDto>;

/// <summary>Salveaza setarile facturarii. Valori in afara listelor: 52011; versiune diferita: 52017.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.InvoicingSettings.Save")]
public sealed record SaveSalesInvoicingSettings(byte MassInvoicingMode, string MassInvoicingTime, bool MassInvoicingAutoValidate, bool EmailOnValidation,
    byte EInvoiceSendMode, string? EInvoiceSendTimes, bool EInvoiceForeignPartners, bool EInvoiceAttachPdf, byte EInvoiceSendDeadlineDays,
    byte UninvoicedVatAtMonthEnd, short PublicAuthorityMaxTermDays, bool CashPaymentLimitCheck, decimal CashPaymentLimitAmount, byte[] RowVersion)
    : ICommand<SalesSaved>;

internal sealed class SaveSalesInvoicingSettingsValidator : AbstractValidator<SaveSalesInvoicingSettings>
{
    public SaveSalesInvoicingSettingsValidator()
    {
        RuleFor(x => x.MassInvoicingMode).InclusiveBetween((byte)0, (byte)1);
        RuleFor(x => x.MassInvoicingTime).Must(v => TimeOnly.TryParseExact(v, "HH:mm", out _)).WithMessage("Ora facturării în masă are forma HH:mm.");
        RuleFor(x => x.EInvoiceSendMode).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.EInvoiceSendTimes).NotEmpty().When(x => x.EInvoiceSendMode == 2).WithMessage("Alegeți orele de trimitere e-Factura.");
        RuleFor(x => x.EInvoiceSendTimes).MaximumLength(50)
            .Must(v => string.IsNullOrWhiteSpace(v) || v.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).All(t => TimeOnly.TryParseExact(t, "HH:mm", out _)))
            .WithMessage("Orele de trimitere au forma HH:mm, separate prin virgulă.");
        RuleFor(x => x.EInvoiceSendDeadlineDays).InclusiveBetween((byte)1, (byte)30);
        RuleFor(x => x.UninvoicedVatAtMonthEnd).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.PublicAuthorityMaxTermDays).InclusiveBetween((short)0, (short)365);
        RuleFor(x => x.CashPaymentLimitAmount).GreaterThanOrEqualTo(0m);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetSalesInvoicingSettingsHandler(ISalesSettingsStore settings, ISalesInvoicingSettingsStore store, ICurrentContext context)
    : IQueryHandler<GetSalesInvoicingSettings, SalesInvoicingSettingsDto>
{
    public async Task<SalesInvoicingSettingsDto> Handle(GetSalesInvoicingSettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveSalesInvoicingSettingsHandler(ISalesInvoicingSettingsStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesInvoicingSettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesInvoicingSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.SalesSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}
