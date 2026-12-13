using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounts;
using Erp.FixedAssets.Application.Setup;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Configuration;

// Grupele de mijloace fixe ale firmei (02.15 M1 3.5; ecranul m1-03): conturile validate prin Finante (65003), clasa aleasa din catalog (65002),
// profilurile pe TAX dupa restrictiile legale (65004), durata propusa in intervalul clasei (65001 pe TAX, dreptul de durata in afara intervalului pe rest).

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetAssetGroups : IQuery<IReadOnlyList<AssetGroupListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationView)]
public sealed record GetAssetGroup(int Id) : IQuery<AssetGroupEditDto>;

/// <summary>Grupa noua (Id null) sau modificata; IsActive = false o dezactiveaza (fara stergere).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ConfigurationManage)]
[Audited("FixedAssets.AssetGroup.Save")]
public sealed record SaveAssetGroup(AssetGroupEditDto Group) : ICommand<SavedItem>;

internal sealed class SaveAssetGroupValidator : AbstractValidator<SaveAssetGroup>
{
    private static readonly string[] Books = [AssetBooks.Book, AssetBooks.Tax, AssetBooks.Ifrs];

    public SaveAssetGroupValidator()
    {
        RuleFor(x => x.Group).NotNull();
        RuleFor(x => x.Group.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9_.-]+$").WithName("code")
            .WithMessage("Codul are litere, cifre, „.”, „-” și „_”, cel mult 20 de caractere.");
        RuleFor(x => x.Group.Name).NotEmpty().MaximumLength(100).WithName("name").WithMessage("Denumirea este obligatorie (cel mult 100 de caractere).");
        RuleFor(x => x.Group.Nature).InclusiveBetween((byte)1, (byte)5).WithName("nature").WithMessage("Natura grupei nu este recunoscută.");
        RuleFor(x => x.Group.AssetAccountCode).NotEmpty().MaximumLength(20).WithName("assetAccountCode").WithMessage("Contul de imobilizare este obligatoriu.");
        RuleFor(x => x.Group.DepreciationAccountCode).NotEmpty().When(x => IsDepreciable(x.Group.Nature)).WithName("depreciationAccountCode")
            .WithMessage("Contul de amortizare este obligatoriu pentru o grupă amortizabilă.");
        RuleFor(x => x.Group.DepreciationExpenseAccountCode).NotEmpty().When(x => IsDepreciable(x.Group.Nature)).WithName("depreciationExpenseAccountCode")
            .WithMessage("Contul de cheltuială cu amortizarea este obligatoriu pentru o grupă amortizabilă.");
        RuleFor(x => x.Group.DefaultClassificationId).NotNull().When(x => x.Group.Nature == (byte)AssetNature.Tangible).WithName("defaultClassificationId")
            .WithMessage("Alegeți clasa din catalogul HG 2139/2004.");
        RuleFor(x => x.Group.NonDeductibleShare).InclusiveBetween(0m, 100m).When(x => x.Group.NonDeductibleShare is not null)
            .WithName("nonDeductibleShare").WithMessage("Procentul nedeductibil este între 0 și 100.");
        RuleFor(x => x.Group.FiscalDepreciationCap).GreaterThan(0m).When(x => x.Group.FiscalDepreciationCap is not null)
            .WithName("fiscalDepreciationCap").WithMessage("Plafonul fiscal este pozitiv.");
        RuleFor(x => x.Group.MinCapitalizationAmount).GreaterThanOrEqualTo(0m).When(x => x.Group.MinCapitalizationAmount is not null)
            .WithName("minCapitalizationAmount").WithMessage("Pragul propriu nu poate fi negativ.");
        RuleFor(x => x.Group.IntangibleKind).LessThanOrEqualTo((byte)2).WithName("intangibleKind")
            .WithMessage("Felul necorporalei este 0 (altele), 1 (brevet de invenție) sau 2 (program informatic).");
        RuleFor(x => x.Group.IntangibleKind).Equal((byte)0).When(x => x.Group.Nature != (byte)AssetNature.Intangible).WithName("intangibleKind")
            .WithMessage("Felul necorporalei se alege numai pe o grupă de imobilizări necorporale.");
        RuleFor(x => x.Group.ComponentPolicy).LessThanOrEqualTo((byte)2).WithName("componentPolicy").WithMessage("Politica componentelor este 0, 1 sau 2.");
        RuleFor(x => x.Group.Books).NotNull();
        RuleForEach(x => x.Group.Books).ChildRules(b =>
        {
            b.RuleFor(x => x.BookCode).Must(Books.Contains).WithMessage("Regimul nu este recunoscut.");
            b.RuleFor(x => x.DefaultLifeMonths).GreaterThan((short)0).When(x => x.DefaultLifeMonths is not null).WithMessage("Durata propusă este pozitivă.");
            b.RuleFor(x => x.StartConvention).InclusiveBetween((byte)1, (byte)3).When(x => x.StartConvention is not null)
                .WithMessage("Convenția de start este 1, 2 sau 3.");
        }).OverridePropertyName("books");
        RuleFor(x => x.Group.Books).Must(b => b is null || b.Select(x => x.BookCode).Distinct(StringComparer.Ordinal).Count() == b.Count)
            .WithName("books").WithMessage("Un regim apare de două ori.");
        RuleFor(x => x.Group.Books).Must(b => b is not null && b.Any(x => x.BookCode == AssetBooks.Book) && b.Any(x => x.BookCode == AssetBooks.Tax))
            .When(x => IsDepreciable(x.Group.Nature) || x.Group.Nature == (byte)AssetNature.Land).WithName("books")
            .WithMessage("Grupa cere regimul contabil și regimul fiscal.");
        RuleFor(x => x.Group.RowVersion).NotEmpty().When(x => x.Group.Id is not null).WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }

    internal static bool IsDepreciable(byte nature) => nature is (byte)AssetNature.Tangible or (byte)AssetNature.Intangible;
}

/// <summary>
/// Firma fara grupe (creata fara FirmaModificata, de exemplu de datele demonstrative ale bazelor de dezvoltare si E2E) primeste configurarea
/// livrata la prima citire, ca la setari: altfel intrarile nu au grupe pana la deschiderea setarilor. Activarea nu schimba o firma initializata.
/// </summary>
internal sealed class GetAssetGroupsHandler(IFixedAssetConfigurationStore store, IFixedAssetCompanySetup setup, ICurrentContext context)
    : IQueryHandler<GetAssetGroups, IReadOnlyList<AssetGroupListItemDto>>
{
    public async Task<IReadOnlyList<AssetGroupListItemDto>> Handle(GetAssetGroups request, CancellationToken cancellationToken)
    {
        var groups = await store.ListGroupsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (groups.Count > 0)
        {
            return groups;
        }

        await setup.EnsureAsync(context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        return await store.ListGroupsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetAssetGroupHandler(IFixedAssetConfigurationStore store, ICurrentContext context) : IQueryHandler<GetAssetGroup, AssetGroupEditDto>
{
    public async Task<AssetGroupEditDto> Handle(GetAssetGroup request, CancellationToken cancellationToken) =>
        await store.GetGroupAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Grupa nu există.");
}

internal sealed class SaveAssetGroupHandler(IFixedAssetConfigurationStore store, IAssetCatalogQueries catalog, IGlAccountValidator accounts,
    IOutbox outbox, ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<SaveAssetGroup, SavedItem>
{
    public async Task<SavedItem> Handle(SaveAssetGroup request, CancellationToken cancellationToken)
    {
        var g = Normalize(request.Group);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        await CheckAccountsAsync(g, today, cancellationToken).ConfigureAwait(false);

        var nature = (AssetNature)g.Nature;
        ClassificationDto? classification = null;
        if (g.DefaultClassificationId is { } classId)
        {
            classification = await catalog.GetClassificationAsync(classId, cancellationToken).ConfigureAwait(false);
            if (classification is null || !classification.IsSelectable || classification.ValidTo < today)
            {
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.ClassificationNotSelectable,
                    "Clasa aleasă nu are durată de amortizare sau este abrogată; alegeți altă clasă din catalog.");
            }
        }

        var profiles = (await store.ListProfilesAsync(cancellationToken).ConfigureAwait(false)).Where(p => p.Id is not null)
            .ToDictionary(p => p.Id!.Value);
        foreach (var book in g.Books)
        {
            CheckBook(book, nature, (IntangibleKind)g.IntangibleKind, classification, profiles);
        }

        var saved = await store.SaveGroupAsync(context.CompanyId, g, context.UserId, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new GrupaMijloaceFixeModificata(saved.Id, g.Code, g.Nature, g.AssetAccountCode, g.DepreciationAccountCode, g.IsActive)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetGroup", saved.Id, g with { RowVersion = null });
        return saved;
    }

    private static AssetGroupEditDto Normalize(AssetGroupEditDto g)
    {
        static string? Account(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        var depreciable = SaveAssetGroupValidator.IsDepreciable(g.Nature);
        return g with
        {
            Code = g.Code.Trim(),
            Name = g.Name.Trim(),
            AssetAccountCode = g.AssetAccountCode.Trim(),
            DepreciationAccountCode = Account(g.DepreciationAccountCode),
            DepreciationExpenseAccountCode = Account(g.DepreciationExpenseAccountCode),
            ImpairmentAccountCode = Account(g.ImpairmentAccountCode),
            RevaluationReserveAccountCode = Account(g.RevaluationReserveAccountCode),
            // Investitiile in curs si obiectele de inventar nu au regimuri de amortizare (3.5, grupele livrate INC si OB).
            Books = depreciable || g.Nature == (byte)AssetNature.Land ? g.Books : [],
        };
    }

    private async Task CheckAccountsAsync(AssetGroupEditDto g, DateOnly today, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (field, code) in new[]
        {
            ("assetAccountCode", g.AssetAccountCode), ("depreciationAccountCode", g.DepreciationAccountCode),
            ("depreciationExpenseAccountCode", g.DepreciationExpenseAccountCode), ("impairmentAccountCode", g.ImpairmentAccountCode),
            ("revaluationReserveAccountCode", g.RevaluationReserveAccountCode),
        })
        {
            // Obiectele de inventar: 303 in magazie, 8035 in afara bilantului; ambele trebuie sa fie conturi frunza ale firmei.
            if (code is null)
            {
                continue;
            }

            var check = await accounts.ValidateAsync(context.CompanyId, code, today, ct).ConfigureAwait(false);
            if (!check.IsValid)
            {
                errors[field] = [check.Reason ?? $"Contul {code} nu poate fi folosit."];
            }
        }

        if (errors.Count > 0)
        {
            throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.GroupAccountInvalid, string.Join(' ', errors.Values.SelectMany(e => e)));
        }
    }

    private void CheckBook(AssetGroupBookDto book, AssetNature nature, IntangibleKind intangible, ClassificationDto? classification,
        Dictionary<int, DepreciationProfileDto> profiles)
    {
        var isTax = book.BookCode == AssetBooks.Tax;
        var mask = book.BookCode switch { AssetBooks.Book => 1, AssetBooks.Tax => 2, _ => 4 };
        foreach (var profileId in book.AllowedProfileIds.Append(book.DepreciationProfileId).Distinct())
        {
            if (!profiles.TryGetValue(profileId, out var profile) || !profile.IsActive)
            {
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.NotFound, "Profilul de amortizare ales nu există sau este inactiv.");
            }

            if ((profile.AllowedBooks & mask) == 0)
            {
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.ProfileBookNotAllowed,
                    $"Profilul {profile.Code} nu se folosește pe regimul {book.BookCode}.");
            }

            var category = classification is null ? (FiscalCategory?)null : (FiscalCategory)classification.FiscalCategory;
            var super = FiscalRules.IsSuperAccelerated((DepreciationMethod)profile.Method, profile.AcceleratedFirstYearPct);
            if (isTax && (super ? nature != AssetNature.Tangible || !FiscalRules.IsSuperAcceleratedClass(classification?.Code)
                    : !FiscalRules.IsTaxMethodAllowed((DepreciationMethod)profile.Method, nature, category, intangible)))
            {
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.TaxMethodNotAllowed,
                    $"Metoda profilului {profile.Code} nu este permisă fiscal pentru {(classification is null ? "această natură" : "clasa " + classification.Code)}.");
            }
        }

        if (book.DefaultLifeMonths is not { } life)
        {
            return;
        }

        if (isTax && intangible == IntangibleKind.Software && life != FiscalRules.SoftwareTaxLifeMonths)
        {
            throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.TaxLifeOutOfRange,
                $"Pe regimul fiscal programele informatice se amortizează pe {FiscalRules.SoftwareTaxLifeMonths} de luni (Codul fiscal art. 28 alin. (9)).");
        }

        var main = profiles[book.DepreciationProfileId];
        if (main.Method == (byte)DepreciationMethod.Degressive
            && DepreciationPlanCalculator.DegressiveCoefficient(main.DegressiveCoefficients ?? string.Empty, life / 12m) is null)
        {
            throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.DegressiveLifeUnsupported,
                $"Profilul {main.Code} nu are coeficient pentru o durată de {life} luni.");
        }

        switch (FiscalRules.CheckLife(isTax, life, classification?.MinLifeYears, classification?.MaxLifeYears))
        {
            case LifeCheck.TaxOutOfRange:
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.TaxLifeOutOfRange,
                    $"Pe regimul fiscal durata este între {classification!.MinLifeYears:0.##} și {classification.MaxLifeYears:0.##} ani (clasa {classification.Code}).");
            case LifeCheck.ReasonRequired when !context.HasPermission(FixedAssetsPermissions.UsefulLifeOutOfRange):
                throw new ErpException(ErpErrorKind.Validation, FixedAssetErrorCodes.UsefulLifeReasonRequired,
                    $"Durata de {life} luni este în afara intervalului clasei {classification!.Code}; cere dreptul de durată în afara intervalului.");
        }
    }
}
