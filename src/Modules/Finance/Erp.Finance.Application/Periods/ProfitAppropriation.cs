using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain;
using FluentValidation;

namespace Erp.Finance.Application.Periods;

/// <summary>O linie a repartizarii: contul creditat (457 dividende, 106x rezerve, 1012 capital) si suma, cu partenerul (asociatul) la 457.</summary>
public sealed record AppropriationLineInput(int AccountId, string AmountRon, int? PartnerId = null);

/// <summary>O repartizare a profitului (C3 3.6 pasul 6): hotararea AGA, suma, nota (ciorna sau validata) si fisierul hotararii.</summary>
public sealed record ProfitAppropriationDto(int Id, DateOnly DecisionDate, string DecisionNumber, string AmountRon, long EntryId, int? EntryNumber,
    byte EntryStatus, int? AttachmentId, string? AttachmentName);

public sealed record ProfitAppropriationSaved(int Id, long EntryId);

/// <summary>Anul financiar, contul rolului RetainedEarnings si profitul ramas de repartizat la data hotararii, cu conturile planului romanesc.</summary>
public sealed record ProfitAppropriationData(int? FiscalYearId, DateOnly? YearEnd, byte? YearStatus, int? RetainedAccountId, decimal Available,
    IReadOnlyDictionary<int, (string Code, bool IsPostable, bool IsActive)> Accounts);

/// <summary>Repartizarile profitului (fin.usp_ProfitAppropriation_*, NET-06).</summary>
public interface IProfitAppropriationStore
{
    Task<ProfitAppropriationData> DataAsync(int companyId, int year, DateOnly decisionDate, CancellationToken ct);

    Task<int> SaveAsync(int companyId, int fiscalYearId, DateOnly decisionDate, string decisionNumber, decimal amount, long entryId, int userId, CancellationToken ct);

    Task SetAttachmentAsync(int companyId, int id, int attachmentId, int userId, CancellationToken ct);

    Task<IReadOnlyList<ProfitAppropriationDto>> ListAsync(int companyId, int year, CancellationToken ct);
}

/// <summary>
/// Sablonul „Repartizarea profitului” (C3 3.6 pasul 6; Fin 1.27): dupa inchiderea anului, profitul ramas in contul rolului RetainedEarnings
/// (1171) se repartizeaza prin hotararea AGA in dividende (457), rezerve (106x) sau capital (1012), cu nota manuala ciorna validata apoi de om.
/// </summary>
public static class ProfitAppropriationRules
{
    public const string DocumentType = "Fin.ProfitAppropriation";

    /// <summary>Conturile creditate permise (prefixele planului romanesc).</summary>
    public static IReadOnlyList<string> AllowedPrefixes { get; } = ["457", "106", "1012"];

    public static bool IsAllowed(string code) => AllowedPrefixes.Any(p => code.StartsWith(p, StringComparison.Ordinal));
}

/// <summary>
/// Scrie repartizarea profitului unui an inchis din hotararea AGA (C3 3.6 pasul 6): nota manuala ciorna, datata la hotarare, 1171 = conturile
/// alese, cel mult profitul ramas de repartizat, si fisierul hotararii atasat (obligatoriu). Nota se valideaza prin fluxul notelor manuale.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.FiscalYearClose)]
[Audited("Fin.ProfitAppropriation.Draft")]
public sealed record DraftProfitAppropriation(int Year, int JournalId, DateOnly DecisionDate, string DecisionNumber, IReadOnlyList<AppropriationLineInput> Lines,
    string FileName, byte[] Content) : ICommand<ProfitAppropriationSaved>;

internal sealed class DraftProfitAppropriationValidator : AbstractValidator<DraftProfitAppropriation>
{
    public DraftProfitAppropriationValidator()
    {
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
        RuleFor(x => x.DecisionNumber).NotEmpty().WithMessage("Scrieți numărul hotărârii AGA.").MaximumLength(50);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Adăugați cel puțin o destinație a profitului.")
            .Must(l => l.Count <= 100).WithMessage("Repartizarea are cel mult 100 de destinații.");
        RuleForEach(x => x.Lines).ChildRules(l =>
            l.RuleFor(x => x.AmountRon).Must(a => Money.ParseOptional(a) is > 0).WithMessage("Suma e pozitivă."));
        RuleFor(x => x.FileName).NotEmpty().WithMessage("Atașați hotărârea AGA.").MaximumLength(255);
        RuleFor(x => x.Content).NotEmpty().WithMessage("Atașați hotărârea AGA.");
    }
}

internal sealed class ProfitAppropriationHandlers(IProfitAppropriationStore store, IJournalEntryStore entries, IAttachmentStore attachments,
    ICurrentContext context, TimeProvider time, IAuditScope audit) :
    ICommandHandler<DraftProfitAppropriation, ProfitAppropriationSaved>, IQueryHandler<GetProfitAppropriations, IReadOnlyList<ProfitAppropriationDto>>,
    IQueryHandler<GetProfitAppropriationDecision, DownloadedFile>
{
    public async Task<ProfitAppropriationSaved> Handle(DraftProfitAppropriation request, CancellationToken cancellationToken)
    {
        var data = await store.DataAsync(context.CompanyId, request.Year, request.DecisionDate, cancellationToken).ConfigureAwait(false);
        if (data is not { FiscalYearId: { } yearId, YearEnd: { } yearEnd, YearStatus: { } status })
        {
            throw ErpException.NotFound("FIN_FISCAL_YEAR_NOT_FOUND", "Anul financiar nu există.");
        }

        if (status < 2)
        {
            throw ErpException.Conflict("FIN_APPROPRIATION_YEAR_OPEN", "Profitul se repartizează după închiderea anului (preluarea rezultatului în 117).");
        }

        if (request.DecisionDate <= yearEnd)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>
            {
                [nameof(request.DecisionDate)] = ["Hotărârea AGA e ulterioară sfârșitului anului."],
            });
        }

        var retained = data.RetainedAccountId ?? throw ErpException.Conflict("FIN_APPROPRIATION_NO_ACCOUNT",
            "Rolul RetainedEarnings (1171) nu are cont la data hotărârii.");
        var errors = request.Lines.Select((l, i) => (l, i))
            .Where(x => !data.Accounts.TryGetValue(x.l.AccountId, out var a) || !a.IsPostable || !a.IsActive || !ProfitAppropriationRules.IsAllowed(a.Code))
            .ToDictionary(x => $"Lines[{x.i}].AccountId", _ => new[] { "Alegeți un cont analitic activ de dividende (457), rezerve (106) sau capital (1012)." });
        if (errors.Count > 0)
        {
            throw new ErpValidationException(errors);
        }

        var total = request.Lines.Sum(l => Money.ParseOptional(l.AmountRon)!.Value);
        if (total > data.Available)
        {
            throw ErpException.Conflict("FIN_APPROPRIATION_EXCEEDS", string.Create(CultureInfo.InvariantCulture,
                $"Suma repartizată ({Money.Format(total)}) depășește profitul rămas de repartizat ({Money.Format(Math.Max(0, data.Available))})."));
        }

        var description = string.Create(CultureInfo.InvariantCulture,
            $"Repartizarea profitului {request.Year}, hotărârea AGA nr. {request.DecisionNumber.Trim()} din {request.DecisionDate:dd.MM.yyyy}");
        var lines = new List<JournalLineRecord> { new(retained, 1, total, null, null, null, null, null, null, null, null, description) };
        lines.AddRange(request.Lines.Select(l => new JournalLineRecord(l.AccountId, 2, Money.ParseOptional(l.AmountRon)!.Value, null, null, l.PartnerId, null, null,
            null, null, null, description)));
        var entry = await entries.SaveDraftAsync(null, context.CompanyId, request.JournalId, Treasury.BusinessDay.Today(time), request.DecisionDate,
            EntrySourceKind.Manual, description, request.DecisionNumber.Trim(), lines, null, context.UserId, cancellationToken).ConfigureAwait(false);
        var id = await store.SaveAsync(context.CompanyId, yearId, request.DecisionDate, request.DecisionNumber.Trim(), total, entry.Id, context.UserId,
            cancellationToken).ConfigureAwait(false);

        using var content = new MemoryStream(request.Content, writable: false);
        var attachment = await attachments.SaveAsync(ProfitAppropriationRules.DocumentType, id, request.FileName, "application/octet-stream", content,
            cancellationToken).ConfigureAwait(false);
        await store.SetAttachmentAsync(context.CompanyId, id, attachment, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.ProfitAppropriation", id, new { request.Year, request.DecisionDate, request.DecisionNumber, Total = total, EntryId = entry.Id, AttachmentId = attachment });
        return new ProfitAppropriationSaved(id, entry.Id);
    }

    public Task<IReadOnlyList<ProfitAppropriationDto>> Handle(GetProfitAppropriations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Year, cancellationToken);

    public async Task<DownloadedFile> Handle(GetProfitAppropriationDecision request, CancellationToken cancellationToken)
    {
        var item = (await store.ListAsync(context.CompanyId, request.Year, cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == request.Id)
            ?? throw ErpException.NotFound("FIN_APPROPRIATION_NOT_FOUND", "Repartizarea nu există.");
        var id = item.AttachmentId ?? throw ErpException.NotFound("CORE_ATTACHMENT_NOT_FOUND", "Hotărârea AGA nu a fost atașată.");
        var info = await attachments.GetInfoAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound("CORE_ATTACHMENT_NOT_FOUND", "Atașamentul nu există.");
        await using var stream = await attachments.OpenAsync(id, cancellationToken).ConfigureAwait(false);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
        return new DownloadedFile(info.FileName, info.ContentType, copy.ToArray());
    }
}

/// <summary>Repartizarile profitului unui an (macheta c3-05).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodView)]
public sealed record GetProfitAppropriations(int Year) : IQuery<IReadOnlyList<ProfitAppropriationDto>>;

/// <summary>Descarca hotararea AGA atasata unei repartizari.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PeriodView)]
public sealed record GetProfitAppropriationDecision(int Year, int Id) : IQuery<DownloadedFile>;
