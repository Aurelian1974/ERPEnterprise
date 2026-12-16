using Erp.Core.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Configuration;

// Profilurile de amortizare si previzualizarea planului (02.15 M1 3.6; ecranul m1-04). Profilurile sunt la nivel de instalare.

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetDepreciationProfiles : IQuery<IReadOnlyList<DepreciationProfileDto>>;

/// <summary>Profil propriu nou (Id null, de exemplu copia unui profil livrat) sau modificat; cele livrate sunt refuzate (65008).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.DepreciationProfile.Save")]
public sealed record SaveDepreciationProfile(DepreciationProfileDto Profile) : ICommand<SavedItem>;

/// <summary>Previzualizarea planului pe o valoare si o durata (m1-04, exemplul stivuitorului de 98.400 lei pe 96 de luni).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record PreviewDepreciationPlan(int ProfileId, decimal Value, short LifeMonths) : IQuery<DepreciationPreviewDto>;

/// <summary>Planul previzualizat: totalurile pe ani de functionare, lunile si luna trecerii pe liniar (null daca nu exista).</summary>
public sealed record DepreciationPreviewDto(IReadOnlyList<string> YearTotals, IReadOnlyList<DepreciationPreviewMonthDto> Months, int? SwitchMonth);

public sealed record DepreciationPreviewMonthDto(int MonthNo, int OperatingYear, string OpeningNet, string Amount, string ClosingNet, byte Phase);

internal sealed class PreviewDepreciationPlanValidator : AbstractValidator<PreviewDepreciationPlan>
{
    // Vine din adresa, deci nu trece prin limita comuna a zecimalelor din corpul cererii (DecimalText).
    public PreviewDepreciationPlanValidator() => RuleFor(x => x.Value).Must(PreviewLimits.Fits).WithName("value").WithMessage("Valoarea este prea mare.");
}

internal sealed class SaveDepreciationProfileValidator : AbstractValidator<SaveDepreciationProfile>
{
    public SaveDepreciationProfileValidator()
    {
        RuleFor(x => x.Profile).NotNull();
        RuleFor(x => x.Profile.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9_.-]+$").WithName("code")
            .WithMessage("Codul are litere, cifre, „.”, „-” și „_”, cel mult 20 de caractere.");
        RuleFor(x => x.Profile.Name).NotEmpty().MaximumLength(100).WithName("name").WithMessage("Denumirea este obligatorie (cel mult 100 de caractere).");
        RuleFor(x => x.Profile.Method).InclusiveBetween((byte)1, (byte)5).WithName("method").WithMessage("Metoda nu este recunoscută.");
        RuleFor(x => x.Profile.DegressiveCoefficients).Must(DepreciationPlanCalculator.IsValidCoefficientList)
            .When(x => x.Profile.Method == (byte)DepreciationMethod.Degressive).WithName("degressiveCoefficients")
            .WithMessage("Coeficienții au forma „2-5:1.5;5-10:2.0;10-:2.5” (durata în ani, intervale închise la stânga).");
        RuleFor(x => x.Profile.AcceleratedFirstYearPct).NotNull().GreaterThan(0m).LessThanOrEqualTo(FiscalRules.SuperAcceleratedFirstYearMaxPct)
            .When(x => x.Profile.Method == (byte)DepreciationMethod.Accelerated).WithName("acceleratedFirstYearPct")
            .WithMessage("Procentul din primul an este între 0 și 50 % (maximul legal), sau până la 65 % pentru metoda superaccelerată.");
        // Peste 50 %: metoda superaccelerata (art. 28 alin. (8^1)), numai pe regimul fiscal.
        RuleFor(x => x.Profile.AllowedBooks).Equal((byte)2)
            .When(x => FiscalRules.IsSuperAccelerated((DepreciationMethod)x.Profile.Method, x.Profile.AcceleratedFirstYearPct)).WithName("allowedBooks")
            .WithMessage("Profilul cu peste 50 % în primul an (metoda superaccelerată) se folosește numai pe regimul fiscal.");
        RuleFor(x => x.Profile.UnitsBasis).NotEmpty().MaximumLength(50).When(x => x.Profile.Method == (byte)DepreciationMethod.UnitsOfProduction)
            .WithName("unitsBasis").WithMessage("Unitatea producției este obligatorie la metoda pe unități produse.");
        RuleFor(x => x.Profile.AllowedBooks).InclusiveBetween((byte)1, (byte)7).WithName("allowedBooks").WithMessage("Alegeți cel puțin un regim.");
        RuleFor(x => x.Profile.AllowedBooks).Must(b => (b & 2) == 0).When(x => x.Profile.Method == (byte)DepreciationMethod.UnitsOfProduction)
            .WithName("allowedBooks").WithMessage("Metoda pe unități produse nu se folosește pe regimul fiscal.");
        RuleFor(x => x.Profile.StartConvention).InclusiveBetween((byte)1, (byte)3).WithName("startConvention").WithMessage("Convenția de start este 1, 2 sau 3.");
        RuleFor(x => x.Profile.StartConvention).NotEqual((byte)3).When(x => x.Profile.AllowedBooks != 4).WithName("startConvention")
            .WithMessage("Jumătatea de lună se folosește doar pe regimul IFRS.");
        RuleFor(x => x.Profile.StopConvention).Must(v => v is 1 or 2).WithName("stopConvention").WithMessage("Convenția de oprire este 1 sau 2.");
        RuleFor(x => x.Profile.RoundingMode).Must(v => v is 1 or 2).WithName("roundingMode").WithMessage("Rotunjirea este lunară sau anuală.");
        RuleFor(x => x.Profile.DefaultLifeMonths).GreaterThan((short)0).When(x => x.Profile.DefaultLifeMonths is not null).WithName("defaultLifeMonths")
            .WithMessage("Durata propusă este pozitivă.");
        RuleFor(x => x.Profile.RowVersion).NotEmpty().When(x => x.Profile.Id is not null).WithName("rowVersion")
            .WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetDepreciationProfilesHandler(IFixedAssetConfigurationStore store)
    : IQueryHandler<GetDepreciationProfiles, IReadOnlyList<DepreciationProfileDto>>
{
    public Task<IReadOnlyList<DepreciationProfileDto>> Handle(GetDepreciationProfiles request, CancellationToken cancellationToken) =>
        store.ListProfilesAsync(cancellationToken);
}

internal sealed class SaveDepreciationProfileHandler(IFixedAssetConfigurationStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveDepreciationProfile, SavedItem>
{
    public async Task<SavedItem> Handle(SaveDepreciationProfile request, CancellationToken cancellationToken)
    {
        var p = request.Profile;
        // Campurile care nu tin de metoda se curata, ca profilul sa nu poarte parametri fara efect.
        var clean = p with
        {
            Code = p.Code.Trim(),
            Name = p.Name.Trim(),
            DegressiveCoefficients = p.Method == (byte)DepreciationMethod.Degressive ? p.DegressiveCoefficients?.Trim() : null,
            AcceleratedFirstYearPct = p.Method == (byte)DepreciationMethod.Accelerated ? p.AcceleratedFirstYearPct : null,
            UnitsBasis = p.Method == (byte)DepreciationMethod.UnitsOfProduction ? p.UnitsBasis?.Trim() : null,
            SwitchToLinear = p.Method == (byte)DepreciationMethod.Degressive && p.SwitchToLinear,
        };
        var saved = await store.SaveProfileAsync(clean, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.DepreciationProfile", saved.Id, clean with { RowVersion = null });
        return saved;
    }
}

internal sealed class PreviewDepreciationPlanHandler(IFixedAssetConfigurationStore store, IPrecisionService precision, ICurrentContext context)
    : IQueryHandler<PreviewDepreciationPlan, DepreciationPreviewDto>
{
    public async Task<DepreciationPreviewDto> Handle(PreviewDepreciationPlan request, CancellationToken cancellationToken)
    {
        var profile = (await store.ListProfilesAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == request.ProfileId)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Profilul de amortizare nu există.");
        if (request.Value <= 0m || request.LifeMonths <= 0)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["value"] = ["Valoarea și durata sunt pozitive."],
            });
        }

        var method = (DepreciationMethod)profile.Method;
        if (method == DepreciationMethod.Degressive
            && DepreciationPlanCalculator.DegressiveCoefficient(profile.DegressiveCoefficients ?? string.Empty, request.LifeMonths / 12m) is null)
        {
            throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.DegressiveLifeUnsupported,
                $"Profilul {profile.Code} nu are coeficient pentru o durată de {request.LifeMonths} luni.");
        }

        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var plan = DepreciationPlanCalculator.Calculate(new DepreciationPlanInput(method, request.Value, request.LifeMonths, request.LifeMonths,
            profile.DegressiveCoefficients, profile.AcceleratedFirstYearPct, profile.SwitchToLinear, profile.RoundingMode),
            v => precision.RoundAmount(v, info));
        var switchMonth = method == DepreciationMethod.Degressive ? plan.FirstOrDefault(m => m.Phase == DepreciationPhase.Linear)?.MonthNo : null;
        return new DepreciationPreviewDto([.. DepreciationPlanCalculator.YearTotals(plan).Select(FaAmounts.Money)],
            [.. plan.Select(m => new DepreciationPreviewMonthDto(m.MonthNo, m.OperatingYear, FaAmounts.Money(m.OpeningNet), FaAmounts.Money(m.Amount),
                FaAmounts.Money(m.ClosingNet), (byte)m.Phase))],
            switchMonth);
    }
}
