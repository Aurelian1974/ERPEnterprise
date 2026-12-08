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
    bool ViesCheckOnInvoice = true, int? DefaultCustomsBrokerId = null, decimal LandedCostAutoValidateBelowRon = 500m,
    // Setarile A2 (necesar si oferte, 3.6; grupul „Necesar și oferte” din a1-06). Lipsa (null) pastreaza valoarea curenta a firmei.
    short? NeedReviewDays = null, decimal? RfqRequiredAboveRon = null, decimal? MinQuotesAboveRon = null, byte? MinQuotesCount = null, byte? RfqResponseDays = null,
    byte? QuoteComparisonBasis = null, byte? QuoteWeightPrice = null, byte? QuoteWeightLeadTime = null, byte? QuoteWeightPaymentTerm = null,
    byte? QuoteWeightRating = null, short? ApprovalReminderHours = null,
    // Articolul de transport al comenzilor CF-OF: null pastreaza valoarea, 0 o sterge.
    int? FreightItemVariantId = null)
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
        RuleFor(x => x.NeedReviewDays).InclusiveBetween((short)1, (short)365).When(x => x.NeedReviewDays is not null)
            .WithMessage("Intervalul de calcul al necesarului este între 1 și 365 de zile.");
        RuleFor(x => x.RfqRequiredAboveRon).GreaterThanOrEqualTo(0m).When(x => x.RfqRequiredAboveRon is not null)
            .WithMessage("Pragul cererii de ofertă nu poate fi negativ.");
        RuleFor(x => x.MinQuotesAboveRon).GreaterThanOrEqualTo(0m).When(x => x.MinQuotesAboveRon is not null)
            .WithMessage("Pragul numărului minim de oferte nu poate fi negativ.");
        RuleFor(x => x.MinQuotesCount).InclusiveBetween((byte)1, (byte)20).When(x => x.MinQuotesCount is not null)
            .WithMessage("Numărul minim de oferte este între 1 și 20.");
        RuleFor(x => x.RfqResponseDays).InclusiveBetween((byte)1, (byte)60).When(x => x.RfqResponseDays is not null)
            .WithMessage("Termenul de răspuns la cererea de ofertă este între 1 și 60 de zile lucrătoare.");
        RuleFor(x => x.QuoteComparisonBasis).InclusiveBetween((byte)1, (byte)2).When(x => x.QuoteComparisonBasis is not null)
            .WithMessage("Alegeți baza comparării ofertelor: cel mai mic preț sau scorul ponderat.");
        RuleFor(x => x.ApprovalReminderHours).InclusiveBetween((short)1, (short)720).When(x => x.ApprovalReminderHours is not null)
            .WithMessage("Reamintirea aprobării este între 1 și 720 de ore.");
        RuleFor(x => x.FreightItemVariantId).GreaterThanOrEqualTo(0).When(x => x.FreightItemVariantId is not null)
            .WithMessage("Alegeți articolul de transport sau lăsați-l gol.");
        RuleFor(x => x.QuoteWeightPrice).Must((x, _) => QuoteWeightsValid(x))
            .WithMessage("Ponderile scorului ofertelor (preț, termen de livrare, termen de plată, rating) se dau toate și însumează 100.");
    }

    /// <summary>Ponderile vin împreună (toate sau niciuna) și însumează 100 (A2 3.6, 53008).</summary>
    internal static bool QuoteWeightsValid(SavePurchaseSettings x)
    {
        byte?[] weights = [x.QuoteWeightPrice, x.QuoteWeightLeadTime, x.QuoteWeightPaymentTerm, x.QuoteWeightRating];
        if (weights.All(w => w is null)) return true;
        return weights.All(w => w is not null) && weights.Sum(w => (int)w!.Value) == 100;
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
