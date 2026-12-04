using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Settings;

/// <summary>Accesul la date pentru setarile firmei (sales.usp_SalesSettings_*).</summary>
public interface ISalesSettingsStore
{
    /// <summary>Setarile firmei; firma fara rand primeste valorile implicite (fara a le scrie), cu RowVersion gol.</summary>
    Task<SalesSettingsDto> GetAsync(int companyId, CancellationToken ct);

    /// <summary>Creeaza setarile implicite si seriile documentelor pentru anul curent, daca lipsesc (V1 5.2, activarea modulului). Idempotent.</summary>
    Task EnsureAsync(int companyId, int userId, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveSalesSettings settings, int userId, CancellationToken ct);
}

/// <summary>Setarile de vanzari ale firmei curente (V1 3.9); ecranul e Configurare › Vânzări (v1-06).</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesSettings : IQuery<SalesSettingsDto>;

/// <summary>Salveaza setarile de vanzari ale firmei curente. Versiune diferita: 52017 (modificat de alt utilizator).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.SettingsManage)]
[Audited("Sales.SalesSettings.Save")]
public sealed record SaveSalesSettings(bool AllowInvoiceWithDelivery, bool AllowAdvanceInvoices, decimal DeliveryTolerancePct, decimal UnderDeliveryAutoClosePct,
    bool ReserveOnConfirm, short ReservationExpiryDays, CreditCheckMode CreditCheckMode, CreditCheckPoint CreditCheckPoints, bool CreditExposureIncludesOrders,
    short OverdueBlockDays, short CreditReleaseValidHours, short QuoteValidityDays, bool RequiresCustomerOrderRef, InvoiceGrouping DefaultInvoiceGrouping,
    short UninvoicedDeliveryAlertDays, short MaxPaymentTermDays, int? DefaultDeliveryWarehouseId, int? DefaultPaymentMethodId, byte EInvoiceSendDeadlineDays,
    byte EInvoiceDeadlineKind, short EInvoiceCreditNoteFormat, byte[] RowVersion, PriceDateBasis PriceDateBasis = PriceDateBasis.DocumentDate) : ICommand<SalesSaved>;

internal sealed class SaveSalesSettingsValidator : AbstractValidator<SaveSalesSettings>
{
    public SaveSalesSettingsValidator()
    {
        RuleFor(x => x.DeliveryTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța la livrare este între 0 și 100%.");
        RuleFor(x => x.UnderDeliveryAutoClosePct).InclusiveBetween(0m, 100m).WithMessage("Închiderea automată a liniilor livrate incomplet este între 0 și 100%.");
        RuleFor(x => x.ReservationExpiryDays).InclusiveBetween((short)1, (short)365).WithMessage("Durata rezervării este între 1 și 365 de zile.");
        RuleFor(x => x.CreditCheckMode).IsInEnum().WithMessage("Alegeți modul de verificare a creditului.");
        // Modul blocare fara niciun punct de verificare nu ar bloca nimic (52011).
        RuleFor(x => x.CreditCheckPoints).Must((s, p) => s.CreditCheckMode != CreditCheckMode.Block || p != CreditCheckPoint.None)
            .WithMessage("Cu blocarea pentru credit, bifați cel puțin un moment de verificare.");
        RuleFor(x => x.CreditCheckPoints).Must(p => (p & ~(CreditCheckPoint.OrderConfirm | CreditCheckPoint.DeliveryOrder | CreditCheckPoint.Delivery)) == 0)
            .WithMessage("Momentele de verificare a creditului nu sunt valide.");
        RuleFor(x => x.OverdueBlockDays).GreaterThanOrEqualTo((short)0).WithMessage("Pragul de restanță nu poate fi negativ.");
        RuleFor(x => x.CreditReleaseValidHours).InclusiveBetween((short)1, (short)720).WithMessage("Valabilitatea deblocării este între 1 și 720 de ore.");
        RuleFor(x => x.QuoteValidityDays).InclusiveBetween((short)1, (short)365).WithMessage("Valabilitatea ofertei este între 1 și 365 de zile.");
        RuleFor(x => x.DefaultInvoiceGrouping).IsInEnum().WithMessage("Alegeți gruparea implicită a avizelor în facturi.");
        RuleFor(x => x.UninvoicedDeliveryAlertDays).InclusiveBetween((short)0, (short)60).WithMessage("Alerta avizelor nefacturate este între 0 și 60 de zile.");
        RuleFor(x => x.MaxPaymentTermDays).InclusiveBetween((short)0, (short)365).WithMessage("Termenul maxim de plată este între 0 și 365 de zile.");
        RuleFor(x => x.EInvoiceSendDeadlineDays).InclusiveBetween((byte)1, (byte)30).WithMessage("Termenul de transmitere în e-Factura este între 1 și 30 de zile.");
        RuleFor(x => x.EInvoiceDeadlineKind).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți tipul zilelor: lucrătoare sau calendaristice.");
        RuleFor(x => x.EInvoiceCreditNoteFormat).Must(f => f is 380 or 381).WithMessage("Stornarea în e-Factura este nota de credit (381) sau factura negativă (380).");
        RuleFor(x => x.PriceDateBasis).IsInEnum().WithMessage("Alegeți data prețului: data documentului sau data de livrare cerută.");
        RuleFor(x => x.RowVersion).NotNull().WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetSalesSettingsHandler(ISalesSettingsStore store, ICurrentContext context) : IQueryHandler<GetSalesSettings, SalesSettingsDto>
{
    /// <summary>Firma neactivata primeste setarile implicite si seriile la prima deschidere (ca la Achizitii), ca ecranul sa aiba o versiune reala de salvat.</summary>
    public async Task<SalesSettingsDto> Handle(GetSalesSettings request, CancellationToken cancellationToken)
    {
        await store.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SaveSalesSettingsHandler(ISalesSettingsStore store, IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesSettings, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesSettings request, CancellationToken cancellationToken)
    {
        // Gestiunea de livrare propusa pe documentele firmei: a firmei curente si activa (coloana n-are cheie straina, gestiunile sunt ale Stocurilor).
        if (request.DefaultDeliveryWarehouseId is { } warehouseId)
        {
            var warehouse = await warehouses.GetAsync(warehouseId, cancellationToken).ConfigureAwait(false);
            if (warehouse is null || warehouse.CompanyId != context.CompanyId || !warehouse.IsActive)
            {
                throw new ErpException(ErpErrorKind.Validation, "SALES_SETTINGS_INVALID", "Gestiunea de livrare implicită nu există în firmă sau este inactivă.");
            }
        }

        await store.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.SalesSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}
