using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain.Accounting;
using FluentValidation;

namespace Erp.Finance.Application.Accounting;

public sealed record PostingModelItemDto(int Id, string EventType, string Name, string JournalCode, bool IsSystem, bool IsActive, int VariantCount);

public sealed record PostingModelLineDto(int LineNumber, string Component, string? FilterVatCategory, string? FilterOperationTypeCode, byte Side, short Sign,
    string AccountKey, string? DefaultAccountCode, byte CopyDimensions, byte GroupBy, string? DescriptionTemplate);

/// <summary>
/// O varianta (macheta c2-03), cu versiunea pe care o inlocuieste (PreviousVariantId, istoricul) si numarul notelor produse: o varianta
/// folosita primeste versiuni cu data de la care se aplica si se opreste, nu se sterge.
/// </summary>
public sealed record PostingVariantDto(int Id, int Priority, string Name, string? RequiredFlags, string? ForbiddenFlags, byte? PartnerKind, string? DocumentType,
    DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, byte[] RowVersion, IReadOnlyList<PostingModelLineDto> Lines, int? PreviousVariantId = null,
    long EntryCount = 0, DateTime? CreatedAt = null, DateTime? ModifiedAt = null);

public sealed record AccountKeyDto(string Code, string Name, string Chain);

public sealed record DocumentTypeOptionDto(string Code, string Name);

/// <summary>Un model de contare cu variantele si liniile lor (macheta c2-03) si cheile de cont disponibile.</summary>
public sealed record PostingModelDto(int Id, string EventType, string Name, string JournalCode, string JournalName, bool IsSystem, bool IsActive,
    IReadOnlyList<PostingVariantDto> Variants, IReadOnlyList<AccountKeyDto> AccountKeys, IReadOnlyList<DocumentTypeOptionDto> DocumentTypes);

public sealed record PostingModelLineInput(string Component, string? FilterVatCategory, string? FilterOperationTypeCode, byte Side, short Sign, string AccountKey,
    string? DefaultAccountCode, byte CopyDimensions = Dimensions.All, byte GroupBy = 1, string? DescriptionTemplate = null);

/// <summary>Linia simularii: contul, partea, suma, partenerul, centrul de cost si de unde vine contul.</summary>
public sealed record SimulatedLineDto(string AccountCode, byte Side, string AmountRon, int? PartnerId, int? CostCenterId, ResolvedFrom ResolvedFrom);

/// <summary>Simularea contarii unui document real (C2 4.2): liniile pe care le-ar scrie azi contarea, sau motivul de coada.</summary>
public sealed record PostingSimulationDto(string EventType, int? VariantId, IReadOnlyList<SimulatedLineDto> Lines, PostingFailureReason? Failure, string? Details);

/// <summary>Varianta creata: Id si RowVersion, cu care se scriu imediat liniile.</summary>
public sealed record CreatedVariant(int Id, byte[] RowVersion);

/// <summary>Modelele prin fin.usp_PostingModel_*, fin.usp_PostingModelVariant_*, fin.usp_JournalEntrySource_Get (NET-06).</summary>
public interface IPostingModelStore
{
    Task<IReadOnlyList<PostingModelItemDto>> ListAsync(CancellationToken ct);

    Task<PostingModelDto?> GetAsync(int id, CancellationToken ct);

    Task<int> CreateModelAsync(CreatePostingModel model, int userId, CancellationToken ct);

    Task<CreatedVariant> CreateVariantAsync(CreatePostingVariant variant, int userId, CancellationToken ct);

    Task<byte[]> SaveLinesAsync(int variantId, IReadOnlyList<PostingModelLineInput> lines, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Conditiile variantei, pe loc sau (cu EffectiveFrom) intr-o versiune noua cu aceleasi linii; intoarce varianta rezultata.</summary>
    Task<CreatedVariant> UpdateVariantAsync(UpdatePostingVariant variant, int userId, CancellationToken ct);

    Task<byte[]> SetVariantActiveAsync(int id, bool isActive, byte[] rowVersion, int userId, CancellationToken ct);

    Task DeleteVariantAsync(int id, byte[] rowVersion, int userId, CancellationToken ct);

    Task<IReadOnlyList<PostingModelExportRow>> ExportAsync(CancellationToken ct);

    /// <summary>Conditiile unei variante (fara linii), pentru versiunea noua creata la salvarea liniilor.</summary>
    Task<PostingVariantDto?> VariantAsync(int id, CancellationToken ct);

    Task<(string EventType, AccountingPayload Payload)?> SourceAsync(int companyId, long entryId, CancellationToken ct);
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelView)]
public sealed record GetPostingModels : IQuery<IReadOnlyList<PostingModelItemDto>>;

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelView)]
public sealed record GetPostingModel(int Id) : IQuery<PostingModelDto>;

/// <summary>
/// Simularea contarii unei note automate existente (C2 4.2, C2-A10): contractul ei pastrat, trecut prin aceeasi functie ca la contarea reala, cu
/// modelul si conturile de azi. Fara scriere.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelView)]
public sealed record SimulatePosting(long EntryId) : IQuery<PostingSimulationDto>;

/// <summary>
/// Inlocuieste liniile unei variante (C2 3.2). Cu EffectiveFrom, liniile noi intra intr-o versiune noua a variantei, valabila de la acea data,
/// iar versiunea veche ramane pentru notele ei (C2 3.2 „Versiuni”); fara data, liniile se inlocuiesc pe loc. Notele scrise raman; recontarea le
/// reface la cerere (4.6). Intoarce varianta rezultata (aceeasi sau versiunea noua) cu RowVersion.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelManage)]
[Audited("Fin.PostingModel.SaveLines")]
public sealed record SavePostingVariantLines(int VariantId, IReadOnlyList<PostingModelLineInput> Lines, byte[] RowVersion, DateOnly? EffectiveFrom = null) :
    ICommand<CreatedVariant>;

/// <summary>
/// Un model nou creat de utilizator (Contabil sef, Contabil, administrator) pentru un tip de eveniment care nu are model (C2 3.2: un model pe
/// tip de eveniment), cu prima varianta si liniile ei. Pentru un document anume al unui eveniment care are deja model (de exemplu chitanta, in
/// modelul incasarilor) se adauga o varianta (CreatePostingVariant). Intoarce Id-ul modelului.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelManage)]
[Audited("Fin.PostingModel.Create")]
public sealed record CreatePostingModel(string EventType, string Name, string JournalCode, string VariantName, IReadOnlyList<PostingModelLineInput> Lines) :
    ICommand<int>;

/// <summary>
/// O varianta noua a unui model (C2 3.2), cu conditiile ei si liniile; prima varianta potrivita, in ordinea prioritatii, produce nota. Exemplu:
/// varianta „Chitanta” (DocumentType = Finance.Receipt, prioritate 10) in modelul IncasareInregistrata. Intoarce Id-ul variantei.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PostingModelManage)]
[Audited("Fin.PostingModel.CreateVariant")]
public sealed record CreatePostingVariant(int ModelId, int Priority, string Name, string? RequiredFlags, string? ForbiddenFlags, byte? PartnerKind,
    string? DocumentType, DateOnly ValidFrom, DateOnly? ValidTo, IReadOnlyList<PostingModelLineInput> Lines) : ICommand<int>;

/// <summary>O linie de varianta (C2 3.2): parte, semn, grupare si dimensiuni valide; cheia Fixed cere contul implicit.</summary>
internal sealed class PostingModelLineValidator : AbstractValidator<PostingModelLineInput>
{
    public PostingModelLineValidator()
    {
        RuleFor(x => x.Component).NotEmpty().MaximumLength(40);
        RuleFor(x => x.AccountKey).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Side).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.Sign).Must(s => s is 1 or -1).WithMessage("Semnul liniei e plus sau minus.");
        RuleFor(x => x.GroupBy).InclusiveBetween((byte)0, (byte)2);
        RuleFor(x => x.CopyDimensions).LessThanOrEqualTo(Dimensions.All);
        RuleFor(x => x.DefaultAccountCode).NotEmpty().When(x => x.AccountKey == "Fixed").WithMessage("Cheia Fixed cere contul implicit.");
        RuleFor(x => x.DescriptionTemplate).MaximumLength(200);
    }
}

internal sealed class SavePostingVariantLinesValidator : AbstractValidator<SavePostingVariantLines>
{
    public SavePostingVariantLinesValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().Must(l => l.Count <= 50).WithMessage("O variantă are cel mult 50 de linii.");
        RuleForEach(x => x.Lines).SetValidator(new PostingModelLineValidator());
    }
}

internal sealed class CreatePostingModelValidator : AbstractValidator<CreatePostingModel>
{
    public CreatePostingModelValidator()
    {
        RuleFor(x => x.EventType).NotEmpty().MaximumLength(80).Matches("^[A-Z][A-Za-z0-9]+$")
            .WithMessage("Tipul de eveniment e numele tehnic al evenimentului (de exemplu IncasareInregistrata), fără spații.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.JournalCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.VariantName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Lines).NotEmpty().Must(l => l.Count <= 50).WithMessage("O variantă are cel mult 50 de linii.");
        RuleForEach(x => x.Lines).SetValidator(new PostingModelLineValidator());
    }
}

internal sealed class CreatePostingVariantValidator : AbstractValidator<CreatePostingVariant>
{
    public CreatePostingVariantValidator()
    {
        RuleFor(x => x.Priority).InclusiveBetween(1, 999);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.RequiredFlags).MaximumLength(200);
        RuleFor(x => x.ForbiddenFlags).MaximumLength(200);
        RuleFor(x => x.PartnerKind).InclusiveBetween((byte)1, (byte)4).When(x => x.PartnerKind is not null);
        RuleFor(x => x.DocumentType).MaximumLength(50);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null)
            .WithMessage("Sfârșitul valabilității nu poate fi înaintea începutului.");
        RuleFor(x => x.Lines).NotEmpty().Must(l => l.Count <= 50).WithMessage("O variantă are cel mult 50 de linii.");
        RuleForEach(x => x.Lines).SetValidator(new PostingModelLineValidator());
    }
}

internal sealed class PostingModelHandlers(IPostingModelStore store, PostingService posting, ICurrentContext context, IAuditScope audit) :
    IQueryHandler<GetPostingModels, IReadOnlyList<PostingModelItemDto>>, IQueryHandler<GetPostingModel, PostingModelDto>,
    IQueryHandler<SimulatePosting, PostingSimulationDto>, ICommandHandler<SavePostingVariantLines, CreatedVariant>, ICommandHandler<CreatePostingModel, int>,
    ICommandHandler<CreatePostingVariant, int>
{
    public Task<IReadOnlyList<PostingModelItemDto>> Handle(GetPostingModels request, CancellationToken cancellationToken) => store.ListAsync(cancellationToken);

    public async Task<PostingModelDto> Handle(GetPostingModel request, CancellationToken cancellationToken) =>
        await store.GetAsync(request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_POSTING_MODEL_MISSING", "Modelul nu există.");

    public async Task<PostingSimulationDto> Handle(SimulatePosting request, CancellationToken cancellationToken)
    {
        var source = await store.SourceAsync(context.CompanyId, request.EntryId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_ENTRY_NOT_FOUND", "Nota nu e automată sau nu are contractul de contare păstrat.");
        var result = await posting.PreviewAsync(context.CompanyId, source.EventType, source.Payload, cancellationToken).ConfigureAwait(false);
        return new PostingSimulationDto(source.EventType, result.VariantId, result.Lines.Select(l => new SimulatedLineDto(l.AccountCode, l.Side,
            Domain.Money.Format(l.AmountRon), l.PartnerId, l.CostCenterId, l.ResolvedFrom)).ToList(), result.Failure, result.Details);
    }

    public async Task<CreatedVariant> Handle(SavePostingVariantLines request, CancellationToken cancellationToken)
    {
        var target = new CreatedVariant(request.VariantId, request.RowVersion);
        if (request.EffectiveFrom is { } from)
        {
            // Versiunea noua copiaza conditiile si liniile versiunii vechi, apoi primeste liniile noi.
            var model = await store.VariantAsync(request.VariantId, cancellationToken).ConfigureAwait(false)
                ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_POSTING_VARIANT_MISSING", "Varianta nu există.");
            target = await store.UpdateVariantAsync(new UpdatePostingVariant(model.Id, model.Priority, model.Name, model.RequiredFlags, model.ForbiddenFlags,
                model.PartnerKind, model.DocumentType, model.ValidTo, from, request.RowVersion), context.UserId, cancellationToken).ConfigureAwait(false);
        }

        var version = await store.SaveLinesAsync(target.Id, request.Lines, target.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PostingModelVariant", target.Id, request);
        return new CreatedVariant(target.Id, version);
    }

    /// <summary>Modelul, apoi prima lui varianta (Standard, prioritate 90, fara conditii) cu liniile, in aceeasi tranzactie.</summary>
    public async Task<int> Handle(CreatePostingModel request, CancellationToken cancellationToken)
    {
        var id = await store.CreateModelAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        await AddVariantAsync(new CreatePostingVariant(id, 90, request.VariantName, null, null, null, null, new DateOnly(2000, 1, 1), null, request.Lines),
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PostingModel", id, request);
        return id;
    }

    public async Task<int> Handle(CreatePostingVariant request, CancellationToken cancellationToken)
    {
        var id = await AddVariantAsync(request, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.PostingModelVariant", id, request);
        return id;
    }

    private async Task<int> AddVariantAsync(CreatePostingVariant request, CancellationToken ct)
    {
        var created = await store.CreateVariantAsync(request, context.UserId, ct).ConfigureAwait(false);
        await store.SaveLinesAsync(created.Id, request.Lines, created.RowVersion, context.UserId, ct).ConfigureAwait(false);
        return created.Id;
    }
}
