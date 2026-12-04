using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Settings;

/// <summary>
/// Setarile ofertelor si comenzilor (02.03, V3 3.12; macheta v3-12): valabilitatea si urmarirea ofertei, orizonturile rezervarii si promisiunii,
/// referinta dubla, aprobarea pe valoare, trimiterea confirmarii, avansul, proforma si importul. Acelasi rand ca setarile generale (aceeasi versiune).
/// </summary>
public sealed record SalesDocumentSettingsDto(short QuoteValidityDays, short QuoteMaxValidityDays, bool QuoteSendOnApproval, short QuoteFollowUpDays,
    short QuoteExpiryReminderDays, short ReservationHorizonDays, short PromiseHorizonDays, short PickLeadDays, byte PromiseMode, byte DuplicateCustomerRefAction,
    bool OrderValueApproval, decimal ReapprovalTolerancePct, byte OrderConfirmationSendMode, bool AutoProformaOnAdvance, decimal NewCustomerAdvancePct,
    short ProformaDueDays, bool ImportAutoConfirm, decimal ImportPriceTolerancePct, byte[] RowVersion);

public interface ISalesDocumentSettingsStore
{
    Task<SalesDocumentSettingsDto> GetAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveSalesDocumentSettings settings, int userId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesDocumentSettings : IQuery<SalesDocumentSettingsDto>;

/// <summary>Salveaza setarile ofertelor si comenzilor. Valori in afara intervalelor: 52011; versiune diferita: 52017.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.DocumentSettings.Save")]
public sealed record SaveSalesDocumentSettings(short QuoteValidityDays, short QuoteMaxValidityDays, bool QuoteSendOnApproval, short QuoteFollowUpDays,
    short QuoteExpiryReminderDays, short ReservationHorizonDays, short PromiseHorizonDays, short PickLeadDays, byte PromiseMode, byte DuplicateCustomerRefAction,
    bool OrderValueApproval, decimal ReapprovalTolerancePct, byte OrderConfirmationSendMode, bool AutoProformaOnAdvance, decimal NewCustomerAdvancePct,
    short ProformaDueDays, bool ImportAutoConfirm, decimal ImportPriceTolerancePct, byte[] RowVersion) : ICommand<SalesSaved>;

internal sealed class SaveSalesDocumentSettingsValidator : AbstractValidator<SaveSalesDocumentSettings>
{
    public SaveSalesDocumentSettingsValidator()
    {
        RuleFor(x => x.QuoteValidityDays).GreaterThan((short)0);
        RuleFor(x => x.QuoteMaxValidityDays).GreaterThanOrEqualTo(x => x.QuoteValidityDays);
        RuleFor(x => x.QuoteFollowUpDays).GreaterThanOrEqualTo((short)0);
        RuleFor(x => x.QuoteExpiryReminderDays).GreaterThanOrEqualTo((short)0);
        RuleFor(x => x.ReservationHorizonDays).GreaterThanOrEqualTo((short)0);
        RuleFor(x => x.PromiseHorizonDays).GreaterThan((short)0);
        RuleFor(x => x.PickLeadDays).GreaterThanOrEqualTo((short)0);
        RuleFor(x => x.PromiseMode).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.DuplicateCustomerRefAction).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.OrderConfirmationSendMode).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.ReapprovalTolerancePct).InclusiveBetween(0m, 100m);
        RuleFor(x => x.NewCustomerAdvancePct).InclusiveBetween(0m, 100m);
        RuleFor(x => x.ImportPriceTolerancePct).InclusiveBetween(0m, 100m);
        RuleFor(x => x.ProformaDueDays).InclusiveBetween((short)0, (short)365);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetSalesDocumentSettingsHandler(ISalesSettingsStore settings, ISalesDocumentSettingsStore store, ICurrentContext context)
    : IQueryHandler<GetSalesDocumentSettings, SalesDocumentSettingsDto>
{
    public async Task<SalesDocumentSettingsDto> Handle(GetSalesDocumentSettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveSalesDocumentSettingsHandler(ISalesDocumentSettingsStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesDocumentSettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesDocumentSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.SalesSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}
