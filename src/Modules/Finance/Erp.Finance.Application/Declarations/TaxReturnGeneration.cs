using Erp.Core.Contracts;
using Erp.Finance.Domain;

namespace Erp.Finance.Application.Declarations;

/// <summary>Starea generarii in fundal a fisierului (C4.5b): 1 in coada, 2 in lucru, 3 gata, 4 esuata; progresul (0-100), etapa, segmentele, eroarea.</summary>
public sealed record TaxReturnGenerationDto(int Id, byte Status, byte Progress, string? Stage, int? Segments, string? Error, DateTime RequestedAt,
    DateTime? FinishedAt);

/// <summary>O cerere de generare din coada, pentru jobul din Worker; ReturnVersion = versiunea declaratiei la cerere.</summary>
public sealed record QueuedTaxReturnGeneration(int Id, int CompanyId, int ReturnId, int RequestedBy, byte[] ReturnVersion);

/// <summary>Un segment scris al fisierului (C4 3.5): numele din declaratie si fisierul temporar din care se salveaza in flux.</summary>
public sealed record GeneratedTaxFile(string FileName, string Path);

/// <summary>Coada generarii prin fin.usp_TaxReturnGeneration_* (NET-06).</summary>
public interface ITaxReturnGenerationStore
{
    /// <summary>Cererea de generare, cu conditiile pasului Generate (51941-51948) si o singura cerere activa (51955).</summary>
    Task<int> QueueAsync(int companyId, int returnId, byte[] rowVersion, int hash, int userId, CancellationToken ct);

    Task<IReadOnlyList<QueuedTaxReturnGeneration>> NextAsync(int take, CancellationToken ct);

    /// <summary>Starea si progresul; false daca trecerea nu se aplica (de exemplu cererea preluata deja de alt job).</summary>
    Task<bool> UpdateAsync(int id, byte status, byte progress, string? stage, int? segments, string? error, CancellationToken ct);
}

/// <summary>
/// Un generator care scrie singur fisierul, in flux si pe segmente (D406, C4 3.5): verificarile blocante inaintea cererii si scrierea in fisiere
/// temporare, cu progresul raportat, in jobul din Worker.
/// </summary>
public interface IStreamingTaxFileGenerator
{
    string FormCode { get; }

    /// <summary>Problemele care opresc fisierul (ErpException cu codul primei probleme).</summary>
    Task CheckAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct);

    Task<IReadOnlyList<GeneratedTaxFile>> WriteAsync(int companyId, TaxReturnDto taxReturn, string directory, Func<byte, string, Task> progress,
        CancellationToken ct);
}

/// <summary>
/// Incheierea generarii in fundal (C4.5b), trimisa de jobul din Worker dupa scrierea segmentelor: pasul Generate cu versiunea de la cerere si
/// datele neschimbate (51942, 51944), segmentele salvate in flux, DeclaratieGenerata si cererea marcata gata, in aceeasi tranzactie.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxGenerate)]
[Audited("Fin.Tax.Generate")]
public sealed record CompleteTaxReturnGeneration(int GenerationId, int ReturnId, byte[] ReturnVersion, int RequestedBy, IReadOnlyList<GeneratedTaxFile> Files)
    : ICommand<byte[]>;

internal sealed class CompleteTaxReturnGenerationHandler(TaxReturnService service, ITaxReturnStore store, ITaxReturnGenerationStore generations,
    ICurrentContext context, IAuditScope audit) : ICommandHandler<CompleteTaxReturnGeneration, byte[]>
{
    public async Task<byte[]> Handle(CompleteTaxReturnGeneration request, CancellationToken cancellationToken)
    {
        var current = await store.GetAsync(context.CompanyId, request.ReturnId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Declarația nu există.");
        var hash = (await service.ComputeAsync(context.CompanyId, current.FormCode, current.PeriodFrom, current.PeriodTo, TaxReturnService.Manual(current),
            cancellationToken).ConfigureAwait(false)).Hash;
        var state = await store.TransitionAsync(context.CompanyId, request.ReturnId, request.ReturnVersion, "Generate", hash, null, request.RequestedBy,
            cancellationToken).ConfigureAwait(false);
        var append = false;
        foreach (var file in request.Files)
        {
            await using var read = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
            await store.SaveFileStreamAsync(context.CompanyId, request.ReturnId, file.FileName, read, append, request.RequestedBy, cancellationToken).ConfigureAwait(false);
            append = true;
        }

        await service.PublishGeneratedAsync(context.CompanyId, current, cancellationToken).ConfigureAwait(false);
        await generations.UpdateAsync(request.GenerationId, 3, 100, "Gata", request.Files.Count, null, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.TaxReturn", request.ReturnId, new { Files = request.Files.Select(f => f.FileName) });
        return state.RowVersion;
    }
}
