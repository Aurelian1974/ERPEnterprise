using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Intakes;

/// <summary>O linie de verificat: o fisa a intrarii sau un rand al importului de preluare initiala. Gross = valoarea liniei (regimul poate avea alta, la MFI-INI).</summary>
public sealed record IntakeCheckLine(short LineNumber, string Name, long AssetId, int AssetGroupId, int? ClassificationId, decimal Gross, short? ParentLineNumber,
    int? LocationId, int? ResponsibleEmployeeId, string? SerialNumber, IReadOnlyList<AssetIntakeBookData> Books)
{
    public static IntakeCheckLine Of(AssetIntakeLineData line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new(line.LineNumber, line.Name, line.AssetId, line.AssetGroupId, line.ClassificationId, line.IntakeValue + line.NonDeductibleVat + line.AdditionalCost,
            line.ParentLineNumber, line.LocationId, line.ResponsibleEmployeeId, line.SerialNumber, line.Books);
    }
}

/// <summary>
/// Regulile cu date ale fiecarei linii de intrare (M2 3.4 pasul 1): grupa, clasa (65101), regimurile (profilul pe regim, restrictiile fiscale 65004, durata in
/// intervalul clasei 65001 sau motivul si dreptul 65012), amortizarea preluata (65111), pragul (65007), locul (65102) si seria (65103). Folosite la validarea
/// intrarii si, rand cu rand, la importul preluarii initiale (M2.6), unde pragul nu se aplica (bunurile au intrat sub regulile vremii lor) si amortizarea
/// anterioara nu face din bun unul second-hand.
/// </summary>
public sealed class IntakeLineChecker(IFixedAssetConfigurationStore config, IAssetCatalogQueries catalog, IAssetThresholdPolicy thresholds, ICurrentContext context)
{
    /// <summary>Datele comune ale unei verificari: profilurile, pragul la data documentului, politica, grupele citite.</summary>
    public sealed class Scope
    {
        internal Scope(DateOnly date, bool opening, bool ifrs, decimal? threshold, BelowThresholdPolicy policy, Dictionary<int, DepreciationProfileDto> profiles)
        {
            Date = date;
            Opening = opening;
            Ifrs = ifrs;
            Threshold = threshold;
            Policy = policy;
            Profiles = profiles;
        }

        internal DateOnly Date { get; }

        internal bool Opening { get; }

        internal bool Ifrs { get; }

        internal decimal? Threshold { get; }

        internal BelowThresholdPolicy Policy { get; }

        internal Dictionary<int, DepreciationProfileDto> Profiles { get; }

        internal Dictionary<int, AssetGroupEditDto> Groups { get; } = [];
    }

    public async Task<Scope> BeginAsync(DateOnly documentDate, FixedAssetSettingsDto? settings, bool opening, CancellationToken ct)
    {
        var profiles = (await config.ListProfilesAsync(ct).ConfigureAwait(false)).Where(p => p.Id is not null).ToDictionary(p => p.Id!.Value);
        var threshold = opening ? null : await thresholds.GetThresholdAsync(context.CompanyId, documentDate, ct).ConfigureAwait(false);
        var policy = settings is null ? BelowThresholdPolicy.InventoryObject : (BelowThresholdPolicy)settings.BelowThresholdPolicy;
        return new Scope(documentDate, opening, settings?.IfrsBookEnabled ?? false, threshold, policy, profiles);
    }

    /// <summary>Verifica linia (ErpException la prima regula incalcata); true daca fisa intra sub prag cu politica grupei (marcata BelowThreshold).</summary>
    public async Task<bool> CheckAsync(Scope scope, IntakeCheckLine line, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(line);
        var where = $"Linia {line.LineNumber} ({line.Name})";
        if (!scope.Groups.TryGetValue(line.AssetGroupId, out var group))
        {
            group = await config.GetGroupAsync(context.CompanyId, line.AssetGroupId, ct).ConfigureAwait(false)
                ?? throw IntakeRules.Invalid(FixedAssetErrorCodes.NotFound, $"{where}: grupa nu există.");
            scope.Groups[line.AssetGroupId] = group;
        }

        var nature = (AssetNature)group.Nature;
        if (!group.IsActive || nature is AssetNature.Construction or AssetNature.InventoryObject)
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid,
                $"{where}: grupa {group.Code} nu primește mijloace fixe (este inactivă, de investiții în curs sau de obiecte de inventar).");
        }

        ClassificationDto? classification = null;
        if (line.ClassificationId is { } classId)
        {
            classification = await catalog.GetClassificationAsync(classId, ct).ConfigureAwait(false);
            if (classification is null || !classification.IsSelectable || classification.ValidTo < scope.Date)
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.ClassificationNotSelectable,
                    $"{where}: clasa aleasă nu are durată de amortizare sau este abrogată.");
            }
        }
        else if (nature == AssetNature.Tangible)
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.ClassificationRequired, $"{where}: alegeți clasa din catalogul HG 2139/2004.");
        }

        CheckBooks(scope, line, where, group, nature, classification);

        if (line.ParentLineNumber is not null)
        {
            return false;
        }

        var below = false;
        if (nature == AssetNature.Tangible && scope.Threshold is { } t && line.Gross < t)
        {
            if (!ThresholdRules.MayEnterBelowThreshold(scope.Policy, group.AllowBelowThreshold))
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.BelowThreshold,
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"{where}: valoarea de {line.Gross:N2} lei este sub pragul de {t:N2} lei; bunul se înregistrează ca obiect de inventar."));
            }

            below = true;
        }

        if ((group.RequireLocation && line.LocationId is null) || (group.RequireResponsible && line.ResponsibleEmployeeId is null))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.PlacementRequired, $"{where}: grupa {group.Code} cere locația și responsabilul.");
        }

        if (group.TrackSerialNumber && string.IsNullOrWhiteSpace(line.SerialNumber))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.SerialRequired, $"{where}: grupa {group.Code} cere seria de fabricație.");
        }

        return below;
    }

    private void CheckBooks(Scope scope, IntakeCheckLine line, string where, AssetGroupEditDto group, AssetNature nature, ClassificationDto? classification)
    {
        var codes = line.Books.Select(b => b.BookCode).ToHashSet(StringComparer.Ordinal);
        if ((IntakeRules.IsDepreciable(nature) || nature == AssetNature.Land) && (!codes.Contains(AssetBooks.Book) || !codes.Contains(AssetBooks.Tax)))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, $"{where}: fișa cere regimul contabil și regimul fiscal.");
        }

        if (codes.Contains(AssetBooks.Ifrs) && !scope.Ifrs)
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, $"{where}: regimul IFRS nu este activ în firmă.");
        }

        var category = classification is null ? (FiscalCategory?)null : (FiscalCategory)classification.FiscalCategory;
        foreach (var book in line.Books)
        {
            var isTax = book.BookCode == AssetBooks.Tax;
            var mask = book.BookCode switch { AssetBooks.Book => 1, AssetBooks.Tax => 2, _ => 4 };
            if (!scope.Profiles.TryGetValue(book.DepreciationProfileId, out var profile) || !profile.IsActive)
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.NotFound, $"{where}: profilul de amortizare ales nu există sau este inactiv.");
            }

            var allowed = group.Books.FirstOrDefault(b => b.BookCode == book.BookCode)?.AllowedProfileIds ?? [];
            if ((profile.AllowedBooks & mask) == 0 || (allowed.Count > 0 && !allowed.Contains(profile.Id!.Value)
                && group.Books.FirstOrDefault(b => b.BookCode == book.BookCode)?.DepreciationProfileId != profile.Id))
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.ProfileBookNotAllowed, $"{where}: profilul {profile.Code} nu se folosește pe regimul {book.BookCode}.");
            }

            var super = FiscalRules.IsSuperAccelerated((DepreciationMethod)profile.Method, profile.AcceleratedFirstYearPct);
            if (isTax && super && (nature != AssetNature.Tangible || !FiscalRules.IsSuperAcceleratedClass(classification?.Code)
                || (!scope.Opening && book.PriorDepreciationMonths > 0)))
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.TaxMethodNotAllowed,
                    $"{where}: metoda superaccelerată (profilul {profile.Code}) se aplică numai activelor noi din subgrupele 2.1 sau 2.4 (Codul fiscal art. 28 alin. (8^1)).");
            }

            if (isTax && !super && !FiscalRules.IsTaxMethodAllowed((DepreciationMethod)profile.Method, nature, category, (IntangibleKind)group.IntangibleKind))
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.TaxMethodNotAllowed, $"{where}: metoda profilului {profile.Code} nu este permisă fiscal.");
            }

            if (profile.Method == (byte)DepreciationMethod.Degressive
                && DepreciationPlanCalculator.DegressiveCoefficient(profile.DegressiveCoefficients ?? string.Empty, book.UsefulLifeMonths / 12m) is null)
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.DegressiveLifeUnsupported,
                    $"{where}: profilul {profile.Code} nu are coeficient pentru o durată de {book.UsefulLifeMonths} luni.");
            }

            if (isTax && !scope.Opening && (IntangibleKind)group.IntangibleKind == IntangibleKind.Software && book.UsefulLifeMonths != FiscalRules.SoftwareTaxLifeMonths)
            {
                throw IntakeRules.Invalid(FixedAssetErrorCodes.TaxLifeOutOfRange,
                    $"{where}: pe regimul fiscal programele informatice se amortizează pe {FiscalRules.SoftwareTaxLifeMonths} de luni (Codul fiscal art. 28 alin. (9)).");
            }

            switch (FiscalRules.CheckLife(isTax, book.UsefulLifeMonths, classification?.MinLifeYears, classification?.MaxLifeYears,
                secondHand: !scope.Opening && book.PriorDepreciationMonths > 0))
            {
                case LifeCheck.TaxOutOfRange:
                    throw IntakeRules.Invalid(FixedAssetErrorCodes.TaxLifeOutOfRange,
                        $"{where}: pe regimul fiscal durata este între {classification!.MinLifeYears:0.##} și {classification.MaxLifeYears:0.##} ani (clasa {classification.Code}).");
                case LifeCheck.ReasonRequired when book.LifeReasonId is null || !context.HasPermission(FixedAssetsPermissions.UsefulLifeOutOfRange):
                    throw IntakeRules.Invalid(FixedAssetErrorCodes.UsefulLifeReasonRequired,
                        $"{where}: durata de {book.UsefulLifeMonths} luni pe regimul {book.BookCode} este în afara intervalului clasei; cere motivul și dreptul de durată în afara intervalului.");
            }

            var gross = book.OpeningGrossValue ?? line.Gross;
            if (!RegisterRules.IsPriorDepreciationValid(gross, book.PriorAccumulatedDepreciation + book.OpeningImpairment, book.UsefulLifeMonths,
                    book.PriorDepreciationMonths))
            {
                throw IntakeRules.Invalid(IntakeErrorCodes.PriorDepreciationInvalid,
                    $"{where}: amortizarea anterioară pe regimul {book.BookCode} depășește valoarea sau lunile anterioare depășesc durata.");
            }
        }
    }
}
