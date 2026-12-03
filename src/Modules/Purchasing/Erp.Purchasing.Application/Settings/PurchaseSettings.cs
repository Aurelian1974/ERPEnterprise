using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Settings;

/// <summary>Accesul la date pentru setarile firmei (purch.usp_PurchaseSettings_*).</summary>
public interface IPurchaseSettingsStore
{
    /// <summary>Setarile firmei; firma fara rand primeste valorile implicite (fara a le scrie), cu RowVersion gol.</summary>
    Task<PurchaseSettingsDto> GetAsync(int companyId, CancellationToken ct);

    /// <summary>Creeaza setarile implicite si seriile documentelor pentru anul curent, daca lipsesc (A1 5.2, activarea modulului). Idempotent.</summary>
    Task EnsureAsync(int companyId, int userId, CancellationToken ct);

    Task<PurchasingSaved> SaveAsync(int companyId, SavePurchaseSettings settings, int userId, CancellationToken ct);
}

/// <summary>Setarile de achizitii ale firmei curente (A1 3.7); ecranul e Configurare › Achiziții (a1-06, A1.4).</summary>
[Module(PurchasingModule.Code)]
[AuthenticatedUser]
public sealed record GetPurchaseSettings : IQuery<PurchaseSettingsDto>;

/// <summary>Salveaza setarile de achizitii ale firmei curente. Versiune diferita: 53014 (modificat de alt utilizator).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SettingsManage)]
[Audited("Purch.PurchaseSettings.Save")]
public sealed record SavePurchaseSettings(bool AllowInvoiceWithReceipt, decimal ReceiptTolerancePct, decimal UnderDeliveryAutoClosePct,
    RequiresOrderPolicy RequiresOrder, decimal? RequiresOrderAboveAmount, bool BlindReceipt, byte ReceiptDateRule, decimal PriceVarianceTolerancePct,
    decimal PriceVarianceToleranceAmount, decimal QtyVarianceTolerancePct, bool EInvoiceAutoMatch, bool EInvoiceAutoLearn, bool EInvoiceAutoDraft,
    int? DefaultReceiptWarehouseId, int? OrderPdfTemplateId, byte[] RowVersion, bool OrderConfirmationRequired = false, byte OrderConfirmationReminderDays = 2,
    byte OverdueReminderDays = 1, decimal OrderReapprovalTolerancePct = 0m, byte OrderSendMode = 1, bool ReceiveServicesOnReceipt = false, decimal InvoiceApprovalWithoutOrderAboveRon = 5000m, bool PaymentBlockOnDifferences = true,
    byte DomesticEInvoiceRequired = 1, decimal VatRoundingToleranceRon = 1m, bool GoodsInTransitReclass = true, byte InboxAssignment = 1, byte RegistrationDeadlineDays = 5, byte ImportCostRate = 1, byte IntraEuCostRate = 1, bool WaitForCostsOnImportReceipt = false,
    bool ViesCheckOnInvoice = true, int? DefaultCustomsBrokerId = null, decimal LandedCostAutoValidateBelowRon = 500m)
    : ICommand<PurchasingSaved>;

internal sealed class SavePurchaseSettingsValidator : AbstractValidator<SavePurchaseSettings>
{
    public SavePurchaseSettingsValidator()
    {
        RuleFor(x => x.ReceiptTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța de recepție este între 0 și 100%.");
        RuleFor(x => x.UnderDeliveryAutoClosePct).InclusiveBetween(0m, 100m).WithMessage("Închiderea automată a livrărilor incomplete este între 0 și 100%.");
        RuleFor(x => x.PriceVarianceTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța de preț este între 0 și 100%.");
        RuleFor(x => x.QtyVarianceTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța de cantitate este între 0 și 100%.");
        RuleFor(x => x.PriceVarianceToleranceAmount).GreaterThanOrEqualTo(0m).WithMessage("Toleranța de preț în lei nu poate fi negativă.");
        RuleFor(x => x.RequiresOrderAboveAmount).GreaterThanOrEqualTo(0m).When(x => x.RequiresOrderAboveAmount is not null)
            .WithMessage("Pragul de la care comanda e cerută nu poate fi negativ.");
        RuleFor(x => x.RequiresOrder).IsInEnum().WithMessage("Alegeți dacă se cere comanda pentru facturile cu articole stocabile.");
        RuleFor(x => x.ReceiptDateRule).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți data NIR-ului: recepția fizică sau data facturii.");
        RuleFor(x => x.OrderReapprovalTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța de reaprobare a comenzii este între 0 și 100%.");
        RuleFor(x => x.OrderSendMode).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți trimiterea comenzii: la cerere sau automat după aprobare.");
        RuleFor(x => x.RowVersion).NotNull().WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetPurchaseSettingsHandler(IPurchaseSettingsStore store, ICurrentContext context) : IQueryHandler<GetPurchaseSettings, PurchaseSettingsDto>
{
    /// <summary>Firma neactivata primeste setarile implicite si seriile la prima deschidere (ca la Stocuri), ca ecranul sa aiba o versiune reala de salvat.</summary>
    public async Task<PurchaseSettingsDto> Handle(GetPurchaseSettings request, CancellationToken cancellationToken)
    {
        await store.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SavePurchaseSettingsHandler(IPurchaseSettingsStore store, IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SavePurchaseSettings, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SavePurchaseSettings request, CancellationToken cancellationToken)
    {
        // Gestiunea implicita a receptiei e propusa pe NIR-urile firmei: trebuie sa fie a firmei curente si activa (coloana n-are cheie straina).
        if (request.DefaultReceiptWarehouseId is { } warehouseId)
        {
            var warehouse = await warehouses.GetAsync(warehouseId, cancellationToken).ConfigureAwait(false);
            if (warehouse is null || warehouse.CompanyId != context.CompanyId || !warehouse.IsActive)
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_SETTINGS_WAREHOUSE_INVALID", "Gestiunea implicită a recepției nu există în firmă sau este inactivă.");
            }
        }

        await store.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        // Auditul pastreaza valoarea veche si pe cea noua (ca la setarile de stoc).
        audit.Describe("Purch.PurchaseSettings", saved.Id, new { Before = before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}
