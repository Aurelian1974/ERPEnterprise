using Erp.Core.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Settings;

/// <summary>
/// Setarile livrarii (02.03, V4 3.11; macheta v4-10): documentul de pregatire, lipsurile la pregatire, plecarea si confirmarea, e-Transport, plus pragul de
/// inchidere automata si zilele de alerta ale avizelor nefacturate (V1). Acelasi rand ca setarile generale (aceeasi versiune).
/// </summary>
public sealed record SalesDeliverySettingsDto(byte PickingDocument, byte ShortPickAction, bool TrackDispatchAndPod, bool PodRequiredForInvoice,
    byte ETransportCheck, byte ETransportRequestAt, decimal UnderDeliveryAutoClosePct, short UninvoicedDeliveryAlertDays, byte[] RowVersion);

public interface ISalesDeliverySettingsStore
{
    Task<SalesDeliverySettingsDto> GetAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveSalesDeliverySettings settings, int userId, CancellationToken ct);
}

[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesDeliverySettings : IQuery<SalesDeliverySettingsDto>;

/// <summary>Salveaza setarile livrarii. Valori in afara listelor: 52011; versiune diferita: 52017.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.DeliverySettings.Save")]
public sealed record SaveSalesDeliverySettings(byte PickingDocument, byte ShortPickAction, bool TrackDispatchAndPod, bool PodRequiredForInvoice,
    byte ETransportCheck, byte ETransportRequestAt, byte[] RowVersion) : ICommand<SalesSaved>;

internal sealed class SaveSalesDeliverySettingsValidator : AbstractValidator<SaveSalesDeliverySettings>
{
    public SaveSalesDeliverySettingsValidator()
    {
        RuleFor(x => x.PickingDocument).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.ShortPickAction).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.ETransportCheck).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.ETransportRequestAt).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetSalesDeliverySettingsHandler(ISalesSettingsStore settings, ISalesDeliverySettingsStore store, ICurrentContext context)
    : IQueryHandler<GetSalesDeliverySettings, SalesDeliverySettingsDto>
{
    public async Task<SalesDeliverySettingsDto> Handle(GetSalesDeliverySettings request, CancellationToken cancellationToken)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveSalesDeliverySettingsHandler(ISalesDeliverySettingsStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesDeliverySettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesDeliverySettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.SalesSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}

/// <summary>Setarile livrarii citite de cazurile de utilizare (rand creat la nevoie, ca la setarile generale).</summary>
public sealed class DeliverySettingsReader(ISalesSettingsStore settings, ISalesDeliverySettingsStore store, ICurrentContext context)
{
    public async Task<SalesDeliverySettingsDto> GetAsync(CancellationToken ct)
    {
        await settings.EnsureAsync(context.CompanyId, context.UserId, ct).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, ct).ConfigureAwait(false);
    }
}
