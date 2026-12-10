using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Register;
using FluentValidation;

namespace Erp.FixedAssets.Application.Depreciation;

// Citirile pentru amortizarea pe unitati produse (02.15 M3 3.3; pasul M3.3, ecranul m3-04): salvarea (manual sau din CSV) inlocuieste citirea lunii
// si rescrie planul pe unitati al fiselor in aceeasi tranzactie; luna amortizata nu se mai schimba.

/// <summary>Sursa citirii (fa.AssetUsageReading.Source).</summary>
public enum UsageReadingSource : byte
{
    Manual = 1,
    Import = 2,
    Event = 3,
}

/// <summary>O citire de salvat: fisa dupa Id sau dupa numarul de inventar (importul CSV), luna (prima zi), unitatile si contorul optional.</summary>
public sealed record UsageReadingInput(long? AssetId, string? InventoryNumber, DateOnly PeriodMonth, decimal Units, decimal? MeterValue = null);

/// <summary>O fisa pe unitati produse in luna ceruta (m3-04): estimarea, cumulatul, citirile, cota din plan pe BOOK (text; null fara dreptul de valori).</summary>
public sealed record UsageReadingRowDto(long AssetId, string? InventoryNumber, string Name, string? UnitsBasis, string? UnitsTotal, string UnitsBefore,
    string? PreviousUnits, string? Units, string? MeterValue, byte? Source, string? EnteredBy, string? BookAmount, bool IsLocked);

public sealed record UsageReadingRecord(long AssetId, string? InventoryNumber, string Name, string? UnitsBasis, decimal? UnitsTotal, decimal UnitsBefore,
    decimal? PreviousUnits, decimal? Units, decimal? MeterValue, byte? Source, string? EnteredBy, decimal? BookAmount, bool IsLocked);

/// <summary>Portul citirilor (fa.usp_AssetUsageReading_Save, _Month). Erorile SQL: 65254 peste estimare, 65258 fisa sau luna invalida, 65259 luna amortizata.</summary>
public interface IUsageReadingStore
{
    Task<IReadOnlyList<long>> SaveAsync(int companyId, int userId, UsageReadingSource source, IReadOnlyList<UsageReadingInput> readings, CancellationToken ct);

    Task<IReadOnlyList<UsageReadingRecord>> MonthAsync(int companyId, DateOnly periodMonth, CancellationToken ct);
}

/// <summary>Fisele pe unitati produse ale lunii, cu citirile lor.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetUsageReadings(DateOnly PeriodMonth) : IQuery<IReadOnlyList<UsageReadingRowDto>>;

/// <summary>Salveaza citirile (manual sau importul CSV) si rescrie planul pe unitati al fiselor; intoarce numarul fiselor atinse.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.UsageReadingEnter)]
[Audited("FixedAssets.UsageReading.Save")]
public sealed record SaveUsageReadings(IReadOnlyList<UsageReadingInput> Readings, UsageReadingSource Source = UsageReadingSource.Manual) : ICommand<int>;

internal sealed class GetUsageReadingsValidator : AbstractValidator<GetUsageReadings>
{
    public GetUsageReadingsValidator() =>
        RuleFor(x => x.PeriodMonth).Must(m => m.Day == 1).WithName("periodMonth").WithMessage("Luna se dă prin prima zi a lunii.");
}

internal sealed class SaveUsageReadingsValidator : AbstractValidator<SaveUsageReadings>
{
    public SaveUsageReadingsValidator()
    {
        RuleFor(x => x.Readings).NotEmpty().Must(r => r.Count <= 5_000).WithName("readings").WithMessage("Trimiteți între 1 și 5.000 de citiri.");
        RuleFor(x => x.Source).Must(s => s is UsageReadingSource.Manual or UsageReadingSource.Import).WithName("source")
            .WithMessage("Citirile se introduc manual sau din import.");
        RuleForEach(x => x.Readings).ChildRules(r =>
        {
            r.RuleFor(x => x).Must(x => x.AssetId is > 0 || !string.IsNullOrWhiteSpace(x.InventoryNumber)).WithName("assetId")
                .WithMessage("Alegeți fișa (sau numărul de inventar).");
            r.RuleFor(x => x.PeriodMonth).Must(m => m.Day == 1).WithName("periodMonth").WithMessage("Luna se dă prin prima zi a lunii.");
            r.RuleFor(x => x.Units).GreaterThanOrEqualTo(0m).LessThan(1_000_000_000m).WithName("units").WithMessage("Unitățile sunt un număr pozitiv.");
            r.RuleFor(x => x.MeterValue).GreaterThanOrEqualTo(0m).When(x => x.MeterValue is not null).WithName("meterValue")
                .WithMessage("Contorul este un număr pozitiv.");
        });
    }
}

internal sealed class UsageReadingHandlers(IUsageReadingStore store, DepreciationPlanService plans, ICurrentContext context, IAuditScope audit)
    : IQueryHandler<GetUsageReadings, IReadOnlyList<UsageReadingRowDto>>, ICommandHandler<SaveUsageReadings, int>
{
    public async Task<IReadOnlyList<UsageReadingRowDto>> Handle(GetUsageReadings request, CancellationToken cancellationToken)
    {
        var rows = await store.MonthAsync(context.CompanyId, request.PeriodMonth, cancellationToken).ConfigureAwait(false);
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        return [.. rows.Select(r => new UsageReadingRowDto(r.AssetId, r.InventoryNumber, r.Name, r.UnitsBasis, Units(r.UnitsTotal), Units(r.UnitsBefore)!,
            Units(r.PreviousUnits), Units(r.Units), Units(r.MeterValue), r.Source, r.EnteredBy, RegisterMoney.Text(r.BookAmount, visible), r.IsLocked))];
    }

    public async Task<int> Handle(SaveUsageReadings request, CancellationToken cancellationToken)
    {
        var readings = request.Readings.Select(r => r with { InventoryNumber = string.IsNullOrWhiteSpace(r.InventoryNumber) ? null : r.InventoryNumber.Trim() })
            .ToList();
        var assets = await store.SaveAsync(context.CompanyId, context.UserId, request.Source, readings, cancellationToken).ConfigureAwait(false);
        await plans.RebuildAsync(assets, null, null, cancellationToken, unitsOnly: true).ConfigureAwait(false);
        audit.Describe("FixedAssets.UsageReading", null, new { request.Source, Readings = readings.Count, Assets = assets.Count });
        return assets.Count;
    }

    /// <summary>Unitatile ca text invariant, fara zerourile de dupa virgula („412”, „412.5”).</summary>
    private static string? Units(decimal? value) => value?.ToString("0.####", CultureInfo.InvariantCulture);
}
