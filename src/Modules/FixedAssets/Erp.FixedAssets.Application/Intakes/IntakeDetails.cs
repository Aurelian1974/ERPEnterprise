using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Constructions;
using FluentValidation;

namespace Erp.FixedAssets.Application.Intakes;

// Ciorna generata din sursa (MFI-FF, MFI-NIR din coada, MFI-INC din decontare; 02.15 M2 3.4, pasul M2.7b) se completeaza pe loc: denumirea, grupa, clasa,
// locul, responsabilul, centrul de cost, seria, anul, garantia, observatiile si regimurile fiecarei fise, plus data contabila, PIF-ul la intrare si observatiile.
// Valorile, bucatile, componentele si sursele raman cele generate (legaturile core.DocumentLink refera liniile); pentru ele ciorna se anuleaza si se regenereaza.

/// <summary>Detaliile unei linii a ciornei generate; Books null = regimurile propuse de grupa.</summary>
public sealed record AssetIntakeLineDetailInput(short LineNumber, string Name, int AssetGroupId, int? ClassificationId, int? LocationId = null,
    int? ResponsibleEmployeeId = null, int? CostCenterId = null, int? DepartmentId = null, string? SerialNumber = null, short? ManufactureYear = null,
    DateOnly? WarrantyUntil = null, string? Notes = null, IReadOnlyList<AssetIntakeBookInput>? Books = null, int? CustodyId = null);

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.IntakeCreate)]
[Audited("FixedAssets.AssetIntake.SaveDetails")]
public sealed record SaveAssetIntakeDetails(long Id, DateOnly? AccountingDate, bool CommissionImmediately, string? Notes,
    IReadOnlyList<AssetIntakeLineDetailInput> Lines, byte[] RowVersion) : ICommand<SavedIntake>;

/// <summary>Portul detaliilor (fa.usp_AssetIntake_SaveDetails): 65015, 65016, 65115, 65116.</summary>
public interface IAssetIntakeDetailsStore
{
    Task<SavedIntake> SaveDetailsAsync(int companyId, int userId, long id, DateOnly accountingDate, bool commissionImmediately, string? notes,
        IReadOnlyList<AssetIntakeLineRecord> lines, byte[] rowVersion, CancellationToken ct);
}

internal sealed class SaveAssetIntakeDetailsValidator : AbstractValidator<SaveAssetIntakeDetails>
{
    public SaveAssetIntakeDetailsValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithName("lines").WithMessage("Ciorna are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Name).NotEmpty().MaximumLength(200).WithName("name").WithMessage("Denumirea bunului este obligatorie (cel mult 200 de caractere).");
            line.RuleFor(l => l.AssetGroupId).GreaterThan(0).WithName("assetGroupId").WithMessage("Grupa este obligatorie.");
            line.RuleFor(l => l.SerialNumber).MaximumLength(100).WithName("serialNumber").WithMessage("Seria are cel mult 100 de caractere.");
            line.RuleFor(l => l.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
            line.RuleFor(l => l.ManufactureYear).InclusiveBetween((short)1900, (short)2200).When(l => l.ManufactureYear is not null).WithName("manufactureYear")
                .WithMessage("Anul de fabricație este între 1900 și 2200.");
        });
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveAssetIntakeDetailsHandler(IAssetIntakeStore intakes, IAssetIntakeDetailsStore store, IntakeLineBuilder lineBuilder, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SaveAssetIntakeDetails, SavedIntake>
{
    /// <summary>Comportamentele cu ciorna generata din sursa, completata pe loc (plusul de inventar MFI-PLS: locul, responsabilul, centrul de cost; din
    /// 13.12.2026 si MFI-GRP din transferul in grup: grupa, locul si regimurile primitorului, plan 5.1).</summary>
    public static bool Generated(string behavior) => behavior is IntakeOperations.FromSupplierInvoiceBehavior or IntakeOperations.FromReceiptBehavior
        or ConstructionWorkflow.SettleBehavior or IntakeOperations.CountSurplusBehavior or IntakeOperations.IntraGroupBehavior;

    public async Task<SavedIntake> Handle(SaveAssetIntakeDetails request, CancellationToken cancellationToken)
    {
        var intake = await intakes.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw IntakeRules.NotFound();
        if (!Generated(intake.Behavior))
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.TransactionNotSupported,
                $"Intrarea {intake.TransactionCode} se modifică din formularul ei; completarea pe loc e doar pentru ciornele generate din sursă.");
        }

        var current = intake.Lines.OrderBy(l => l.LineNumber).ToList();
        var requested = request.Lines.ToDictionary(l => l.LineNumber);
        if (requested.Count != current.Count || current.Where((l, i) => l.LineNumber != i + 1 || !requested.ContainsKey(l.LineNumber)).Any())
        {
            throw IntakeRules.Invalid(IntakeErrorCodes.IntakeInvalid, "Liniile trimise nu sunt cele ale ciornei; reîncărcați documentul.");
        }

        // O linie pe fisa (bucatile sunt deja desfacute), in ordinea numerelor: indexul cererii coincide cu numarul liniei, deci si cu linia principala a componentei.
        var inputs = current.Select(l =>
        {
            var d = requested[l.LineNumber];
            return new AssetIntakeLineInput(d.Name.Trim(), d.AssetGroupId, d.ClassificationId, l.IntakeValue, 1, l.NonDeductibleVat, l.AdditionalCost, l.ItemId,
                l.ItemVariantId, d.LocationId, d.ResponsibleEmployeeId, d.CostCenterId, d.DepartmentId, Blank(d.SerialNumber), d.ManufactureYear, d.WarrantyUntil,
                l.ParentLineNumber, l.SupplierPartnerId, Blank(d.Notes), d.Books, d.CustodyId);
        }).ToList();
        var sources = current.Select(l => l.SourceDocumentType is { } type && l.SourceDocumentId is { } id ? new IntakeLineSource(type, id, l.SourceLineId) : null).ToList();
        var lines = await lineBuilder.BuildAsync(inputs, sources, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveDetailsAsync(context.CompanyId, context.UserId, intake.Id, request.AccountingDate ?? intake.AccountingDate,
            request.CommissionImmediately, Blank(request.Notes), lines, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetIntake", intake.Id, new { intake.TransactionCode, Lines = lines.Count, request.CommissionImmediately });
        return saved;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
