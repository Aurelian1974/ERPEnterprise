using System.Text.Json;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Documents;

// Configurare › Documente › Tranzactii (02.01, 3.6; a1-01): lista, copierea, drepturile pe roluri, implicita rolului, 50047 si 50048 (pasul A0.2).

public sealed record TransactionSourceAdminDto(string SourceDocumentType, bool IsPrimary, LinkLevel Level, LinkMeasure Measure,
    IReadOnlyList<byte> AllowedStatuses, string? FilterCode, bool IsRequired);

public sealed record TransactionRoleDto(int RoleId, bool IsDefault);

/// <summary>
/// O tranzactie pentru ecranul de configurare. UsedDocuments: documentele create cu ea (legaturile din Nucleu si probele modulelor);
/// BehaviorKnown: comportamentul e declarat de o versiune a modulului incarcata acum.
/// </summary>
public sealed record TransactionAdminDto(int Id, int? CompanyId, string? CompanyName, string Module, string DocumentType, string Behavior,
    bool BehaviorKnown, string Code, string Name, TransactionMode Mode, string? ConsumptionGroup, decimal OverTolerancePct, bool LimitsConsumption,
    bool AllowManualLines, bool AllowCostCenter, IReadOnlyList<string> PostingFlags, string? DefaultsJson, string? Description, bool IsSystem,
    bool IsActive, int SortOrder, int? CopiedFromId, string? CopiedFromCode, int UsedDocuments, IReadOnlyList<TransactionSourceAdminDto> Sources,
    IReadOnlyList<TransactionRoleDto> Roles, DateTime CreatedAt, DateTime? ModifiedAt, byte[] RowVersion);

/// <summary>Un comportament declarat in cod: ce se poate restrange pe o tranzactie creata pe el.</summary>
public sealed record TransactionBehaviorDto(string Behavior, string Module, string DocumentType, TransactionMode Mode, string? ConsumptionGroup,
    IReadOnlyList<SourceSpec> Sources, IReadOnlyList<string> AllowedDefaults, bool ForbidsTolerance, bool LimitsConsumption);

public sealed record TransactionRoleOptionDto(int Id, string Code, string Name);

public sealed record TransactionsPageDto(IReadOnlyList<TransactionAdminDto> Transactions, IReadOnlyList<TransactionBehaviorDto> Behaviors,
    IReadOnlyList<TransactionRoleOptionDto> Roles);

/// <summary>Parametrii procedurii de salvare, dupa validarea si completarea din comportament.</summary>
public sealed record TransactionSaveArgs(int? Id, int? CopiedFromId, int? CompanyId, string Module, string DocumentType, string Behavior, string Code,
    string Name, TransactionMode Mode, string? ConsumptionGroup, decimal OverTolerancePct, bool LimitsConsumption, bool AllowManualLines,
    bool AllowCostCenter, string? PostingFlagsJson, string? DefaultsJson, string? Description, bool IsActive, int SortOrder, string SourcesJson,
    string RolesJson, int UsedDocuments, byte[]? RowVersion, int ContextCompanyId = 0);

public interface ITransactionTypeAdminStore
{
    Task<TransactionsPageDto> ListAsync(int companyId, CancellationToken ct);

    Task<SavedEntity> SaveAsync(TransactionSaveArgs args, int userId, CancellationToken ct);
}

[Module("Core")]
[RequiresPermission(CorePermissions.TransactionTypeManage)]
public sealed record GetTransactionTypes : IQuery<TransactionsPageDto>;

/// <summary>Restrangerea unei surse a tranzactiei: starile permise (gol = ale comportamentului) si filtrul din lista comportamentului.</summary>
public sealed record TransactionSourceInput(string SourceDocumentType, IReadOnlyList<byte>? AllowedStatuses, string? FilterCode);

/// <summary>
/// Salveaza o tranzactie: noua, prin copierea alteia (CopiedFromId, fara Id), sau una existenta. Comportamentul vine din cod; tranzactia isi
/// schimba denumirea, toleranta, valorile implicite, semnalele de contare, starile surselor si drepturile pe roluri.
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.TransactionTypeManage)]
[Audited("Core.TransactionType.Save")]
public sealed record SaveTransactionType(int? Id, int? CopiedFromId, int? CompanyId, string DocumentType, string Behavior, string Code, string Name,
    decimal OverTolerancePct, bool AllowManualLines, bool AllowCostCenter, IReadOnlyList<string> PostingFlags, string? DefaultsJson, string? Description,
    bool IsActive, int SortOrder, IReadOnlyList<TransactionSourceInput> Sources, IReadOnlyList<TransactionRoleDto> Roles, byte[]? RowVersion)
    : ICommand<SavedEntity>;

internal sealed class SaveTransactionTypeValidator : AbstractValidator<SaveTransactionType>
{
    public SaveTransactionTypeValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Codul este obligatoriu.")
            .Matches("^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$").WithMessage("Codul are 1–20 de caractere: litere, cifre, „.”, „_” sau „-”.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(150).WithMessage("Denumirea are cel mult 150 de caractere.");
        RuleFor(x => x.Description).MaximumLength(1000).WithMessage("Descrierea are cel mult 1000 de caractere.");
        RuleFor(x => x.DocumentType).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Behavior).NotEmpty().MaximumLength(60);
        RuleFor(x => x.OverTolerancePct).InclusiveBetween(0m, 100m).WithMessage("Toleranța are între 0 și 100%.")
            .Must(t => decimal.Round(t, 4) == t).WithMessage("Toleranța are cel mult patru zecimale.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
        RuleFor(x => x.CopiedFromId).NotNull().When(x => x.Id is null).WithMessage("O tranzacție nouă se creează prin copierea uneia existente.");
        RuleForEach(x => x.PostingFlags).Matches("^[A-Za-z][A-Za-z0-9_]{0,39}$").WithMessage("Semnalul de contare conține doar litere, cifre și „_”.");
        RuleFor(x => x.PostingFlags).Must(f => JsonSerializer.Serialize(f).Length <= 200).WithMessage("Semnalele de contare sunt prea multe.");
        RuleFor(x => x.Roles).Must(r => r.Select(x => x.RoleId).Distinct().Count() == r.Count).WithMessage("Un rol apare o singură dată.");
    }
}

internal sealed class GetTransactionTypesHandler(
    ITransactionTypeAdminStore store,
    ITransactionBehaviorCatalog behaviors,
    IEnumerable<ITransactionUsageProbe> probes,
    ICurrentContext context) : IQueryHandler<GetTransactionTypes, TransactionsPageDto>
{
    public async Task<TransactionsPageDto> Handle(GetTransactionTypes request, CancellationToken cancellationToken)
    {
        var page = await store.ListAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var probeList = probes.ToList();
        var transactions = new List<TransactionAdminDto>(page.Transactions.Count);
        foreach (var t in page.Transactions)
        {
            var used = t.UsedDocuments;
            foreach (var probe in probeList)
            {
                used += await probe.CountDocumentsAsync(t.Id, cancellationToken).ConfigureAwait(false);
            }

            transactions.Add(t with { BehaviorKnown = behaviors.Find(t.Behavior) is not null, UsedDocuments = used });
        }

        var declared = behaviors.All.OrderBy(b => b.Module).ThenBy(b => b.DocumentType).ThenBy(b => b.Behavior)
            .Select(b => new TransactionBehaviorDto(b.Behavior, b.Module, b.DocumentType, b.Mode, b.ConsumptionGroup, b.Sources, b.AllowedDefaults,
                b.ForbidsTolerance, b.LimitsConsumption))
            .ToList();
        return page with { Transactions = transactions, Behaviors = declared };
    }
}

internal sealed class SaveTransactionTypeHandler(
    ITransactionTypeAdminStore store,
    ITransactionBehaviorCatalog behaviors,
    IEnumerable<ITransactionUsageProbe> probes,
    ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SaveTransactionType, SavedEntity>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SavedEntity> Handle(SaveTransactionType request, CancellationToken cancellationToken)
    {
        // Firma tranzactiei: toate firmele sau firma curenta; o tranzactie a altei firme nu se vede si nu se modifica de aici.
        if (request.CompanyId is { } companyId)
        {
            CompanyScope.Ensure(context, companyId);
        }

        var behavior = behaviors.Find(request.Behavior)
            ?? throw Invalid("behavior", $"Comportamentul {request.Behavior} nu există în această versiune.");
        if (!string.Equals(behavior.DocumentType, request.DocumentType, StringComparison.Ordinal))
        {
            throw Invalid("behavior", $"Comportamentul {behavior.Behavior} aparține tipului de document {behavior.DocumentType}, nu {request.DocumentType}.");
        }

        if (request.OverTolerancePct > 0m && (behavior.ForbidsTolerance || !behavior.LimitsConsumption))
        {
            throw Invalid("overTolerancePct", behavior.ForbidsTolerance
                ? "Comportamentul nu admite toleranță (rămâne 0)."
                : "Comportamentul nu limitează consumul, deci toleranța nu are sens.");
        }

        var defaults = NormalizeDefaults(request.DefaultsJson, behavior);
        var sources = BuildSources(request, behavior);

        var used = 0;
        if (request.Id is { } id)
        {
            foreach (var probe in probes)
            {
                used += await probe.CountDocumentsAsync(id, cancellationToken).ConfigureAwait(false);
            }
        }

        var args = new TransactionSaveArgs(request.Id, request.CopiedFromId, request.CompanyId, behavior.Module, behavior.DocumentType, behavior.Behavior,
            request.Code.Trim().ToUpperInvariant(), request.Name.Trim(), behavior.Mode, behavior.ConsumptionGroup, request.OverTolerancePct,
            behavior.LimitsConsumption, request.AllowManualLines, request.AllowCostCenter,
            request.PostingFlags.Count == 0 ? null : JsonSerializer.Serialize(request.PostingFlags.Distinct(StringComparer.Ordinal)),
            defaults, string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(), request.IsActive, request.SortOrder,
            JsonSerializer.Serialize(sources, Json), JsonSerializer.Serialize(request.Roles, Json), used, request.RowVersion, context.CompanyId);
        var saved = await store.SaveAsync(args, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.TransactionType", saved.Id, new
        {
            args.Code, args.Name, args.Behavior, args.CompanyId, args.OverTolerancePct, args.AllowManualLines, args.AllowCostCenter,
            args.PostingFlagsJson, args.IsActive, request.CopiedFromId, Roles = request.Roles.Select(r => new { r.RoleId, r.IsDefault }),
        });
        return saved;
    }

    /// <summary>Sursele vin din comportament; clientul doar restrange starile (in cele ale comportamentului) si alege un filtru din lista lui.</summary>
    private static List<object> BuildSources(SaveTransactionType request, ITransactionBehavior behavior)
    {
        var result = new List<object>();
        foreach (var spec in behavior.Sources)
        {
            var input = request.Sources.FirstOrDefault(s => s.SourceDocumentType == spec.SourceDocumentType);
            var statuses = input?.AllowedStatuses is { Count: > 0 } chosen ? chosen.Distinct().ToList() : spec.DefaultStatuses.ToList();
            if (spec.DefaultStatuses.Count > 0 && statuses.Any(s => !spec.DefaultStatuses.Contains(s)))
            {
                throw Invalid("sources", $"Sursa {spec.SourceDocumentType}: se pot restrânge doar stările permise de comportament.");
            }

            var filter = string.IsNullOrWhiteSpace(input?.FilterCode) ? null : input.FilterCode.Trim();
            if (filter is not null && !spec.AllowedFilters.Contains(filter))
            {
                throw Invalid("sources", $"Sursa {spec.SourceDocumentType}: filtrul {filter} nu e permis de comportament.");
            }

            result.Add(new
            {
                type = spec.SourceDocumentType, isPrimary = spec.IsPrimary, level = (byte)spec.Level, measure = (byte)spec.Measure,
                statuses, filter, required = spec.IsPrimary,
            });
        }

        return result;
    }

    /// <summary>Valorile implicite sunt un obiect JSON cu cheile permise de comportament (SQL-10).</summary>
    private static string? NormalizeDefaults(string? json, ITransactionBehavior behavior)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("defaultsJson", "Valorile implicite sunt un obiect JSON.");
            }

            var names = document.RootElement.EnumerateObject().Select(p => p.Name).ToList();
            if (names.Count == 0)
            {
                return null;
            }

            if (names.FirstOrDefault(n => !behavior.AllowedDefaults.Contains(n, StringComparer.Ordinal)) is { } unknown)
            {
                throw Invalid("defaultsJson", $"Cheia „{unknown}” nu e permisă de comportamentul {behavior.Behavior}.");
            }

            return document.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            throw Invalid("defaultsJson", "Valorile implicite nu sunt un JSON valid.");
        }
    }

    private static ErpValidationException Invalid(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}
