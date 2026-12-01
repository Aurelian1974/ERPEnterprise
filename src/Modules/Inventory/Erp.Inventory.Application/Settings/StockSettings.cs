using Erp.Core.Contracts;
using Erp.Inventory.Application.Lots;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Application.Warehouses;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Settings;

/// <summary>Setarile de stoc ale firmei (02.05, S1 3.3); ecranul e Configurare › Stocuri (S7).</summary>
public sealed record StockSettingsDto(ValuationMethod DefaultValuationMethod, StockKeepingLevel StockKeepingLevel,
    NegativeStockPolicy DefaultNegativeStockPolicy, bool RequireCountOnHandover, short BackdatingDays, bool BackdatingWithRight, byte TransferMode,
    byte CostRecalcScope, byte LandedCostAllocation, byte ExpiryPickRule, short ExpiryWarningDays, short ReservationExpiryDays, byte CountFreezeMode,
    byte[] RowVersion, bool AutoAllocateWaiting = true, byte ReservationWarnDays = 2, StockSettingsExtras? Extras = null, byte RetailDischargeMethod = 1);

/// <summary>
/// Setarile adaugate de S4, S6 si S7 (Configurare › Stocuri, S7 3.8): numararea oarba, pragurile de renumarare si de aprobare a inventarului,
/// verificarea loturilor neidentificate la inchidere, ora concordantei („HH:mm”), zilele fara miscare. Sumele si procentele ca text.
/// </summary>
public sealed record StockSettingsExtras(bool CountBlind, string CountRecountPct, string CountRecountValue, string? CountApprovalThreshold,
    byte UnidentifiedLotCloseCheck, string ReconciliationTime, short NoMovementDays);

/// <summary>Accesul la date pentru setarile firmei (inv.usp_StockSettings_*, inv.usp_StockConfiguration_Get).</summary>
public interface IStockSettingsStore
{
    Task<StockSettingsDto?> GetAsync(int companyId, CancellationToken ct);

    Task<InventorySaved> SaveAsync(int companyId, SaveStockSettings settings, int userId, CancellationToken ct);

    Task<StockConfigurationDto> ConfigurationAsync(int companyId, CancellationToken ct);
}

/// <summary>Un tip de identificator pe unitate (IMEI, MAC, VIN…).</summary>
public sealed record SerialIdentifierTypeDto(string Code, string Name, bool IsActive);

/// <summary>O regula de identificator pe model sau pe grupa, cu denumirile lor.</summary>
public sealed record SerialIdentifierRuleViewDto(int Id, int? ItemId, string? ItemName, int? ItemGroupId, string? ItemGroupName, string TypeCode, int SortOrder,
    bool RequiredAtReceipt, bool RequiredAtIssue, bool IsUnique, bool OnDocuments);

/// <summary>Regulile din tab-urile Loturi si serii si Clienti ale Configurare › Stocuri (S7 3.8).</summary>
public sealed record StockConfigurationDto(IReadOnlyList<SerialIdentifierTypeDto> IdentifierTypes, IReadOnlyList<SerialIdentifierRuleViewDto> SerialRules,
    IReadOnlyList<PartnerShelfLifeRuleDto> ShelfLifeRules, IReadOnlyList<PartnerReservationRuleDto> ReservationRules);

/// <summary>Regulile pe model, grupa si client din Configurare › Stocuri (S7 3.8).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
public sealed record GetStockConfiguration : IQuery<StockConfigurationDto>;

internal sealed class GetStockConfigurationHandler(IStockSettingsStore store, ICurrentContext context) : IQueryHandler<GetStockConfiguration, StockConfigurationDto>
{
    public Task<StockConfigurationDto> Handle(GetStockConfiguration request, CancellationToken cancellationToken) =>
        store.ConfigurationAsync(context.CompanyId, cancellationToken);
}

/// <summary>Setarile de stoc ale firmei curente; firma neinitializata primeste valorile implicite si gestiunea TRANZIT.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.WarehouseView)]
public sealed record GetStockSettings : IQuery<StockSettingsDto>;

/// <summary>Salveaza setarile de stoc ale firmei curente (S1 3.3). Nivelul de evidenta se schimba separat (S1 3.8).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.SettingsManage)]
[Audited("Inv.StockSettings.Save")]
public sealed record SaveStockSettings(ValuationMethod DefaultValuationMethod, NegativeStockPolicy DefaultNegativeStockPolicy,
    bool RequireCountOnHandover, short BackdatingDays, bool BackdatingWithRight, byte TransferMode, byte CostRecalcScope, byte LandedCostAllocation,
    byte ExpiryPickRule, short ExpiryWarningDays, short ReservationExpiryDays, byte CountFreezeMode, byte[] RowVersion, bool AutoAllocateWaiting = true,
    byte ReservationWarnDays = 2, StockSettingsExtras? Extras = null) : ICommand<InventorySaved>;

internal sealed class SaveStockSettingsValidator : AbstractValidator<SaveStockSettings>
{
    public SaveStockSettingsValidator()
    {
        RuleFor(x => x.DefaultValuationMethod).IsInEnum().WithMessage("Alegeți metoda de evaluare implicită.");
        RuleFor(x => x.DefaultNegativeStockPolicy).IsInEnum().WithMessage("Alegeți politica implicită de stoc negativ.");
        RuleFor(x => x.BackdatingDays).InclusiveBetween((short)0, (short)366).WithMessage("Zilele în urmă sunt între 0 și 366.");
        RuleFor(x => x.TransferMode).InclusiveBetween((byte)1, (byte)3).WithMessage("Alegeți modul transferurilor.");
        RuleFor(x => x.CostRecalcScope).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți modul de recalculare a costului.");
        RuleFor(x => x.LandedCostAllocation).InclusiveBetween((byte)1, (byte)3).WithMessage("Alegeți repartizarea costurilor adăugate.");
        RuleFor(x => x.ExpiryPickRule).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți ordinea de ieșire a loturilor.");
        RuleFor(x => x.ExpiryWarningDays).InclusiveBetween((short)0, (short)3650).WithMessage("Zilele de avertizare sunt între 0 și 3650.");
        RuleFor(x => x.ReservationExpiryDays).InclusiveBetween((short)0, (short)3650).WithMessage("Durata rezervării este între 0 și 3650 de zile.");
        RuleFor(x => x.ReservationWarnDays).InclusiveBetween((byte)0, (byte)30).WithMessage("Avertizarea rezervării este între 0 și 30 de zile.");
        RuleFor(x => x.CountFreezeMode).InclusiveBetween((byte)1, (byte)2).WithMessage("Alegeți ce se întâmplă cu mișcările în timpul inventarului.");
        RuleFor(x => x.RowVersion).NotNull().WithMessage("Lipsește versiunea înregistrării.");
        When(x => x.Extras is not null, () =>
        {
            RuleFor(x => x.Extras!.CountRecountPct).Must(v => Quantity.ParseOptional(v) is >= 0 and <= 100)
                .WithMessage("Pragul de renumărare în procente este între 0 și 100.");
            RuleFor(x => x.Extras!.CountRecountValue).Must(v => Quantity.ParseOptional(v) is >= 0).WithMessage("Pragul valoric de renumărare nu e negativ.");
            RuleFor(x => x.Extras!.CountApprovalThreshold).Must(v => Quantity.ParseOptional(v) is >= 0)
                .When(x => !string.IsNullOrWhiteSpace(x.Extras!.CountApprovalThreshold)).WithMessage("Pragul de aprobare nu e negativ.");
            RuleFor(x => x.Extras!.UnidentifiedLotCloseCheck).InclusiveBetween((byte)0, (byte)2).WithMessage("Alegeți verificarea loturilor neidentificate.");
            RuleFor(x => x.Extras!.ReconciliationTime).Must(v => TimeOnly.TryParseExact(v, "HH:mm", out _))
                .WithMessage("Ora concordanței are forma HH:mm.");
            RuleFor(x => x.Extras!.NoMovementDays).InclusiveBetween((short)1, (short)3650).WithMessage("Zilele fără mișcare sunt între 1 și 3650.");
        });
    }
}

internal sealed class GetStockSettingsHandler(IStockSettingsStore store, IStockCompanySetup setup, ICurrentContext context)
    : IQueryHandler<GetStockSettings, StockSettingsDto>
{
    public async Task<StockSettingsDto> Handle(GetStockSettings request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false) is { } settings)
        {
            return settings;
        }

        await setup.EnsureAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        return await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Setările de stoc nu au fost create.");
    }
}

internal sealed class SaveStockSettingsHandler(IStockSettingsStore store, IStockCompanySetup setup, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveStockSettings, InventorySaved>
{
    public async Task<InventorySaved> Handle(SaveStockSettings request, CancellationToken cancellationToken)
    {
        await setup.EnsureAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var before = await store.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        // S7-A10: auditul pastreaza valoarea veche si pe cea noua.
        audit.Describe("Inv.StockSettings", saved.Id, new { Before = before is null ? null : before with { RowVersion = [] }, After = request with { RowVersion = [] } });
        return saved;
    }
}
