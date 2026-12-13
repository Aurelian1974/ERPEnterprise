using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.Counts;

// Inventarierea (02.15 M7 2, 3.1, 3.4; deciziile 1, 2, 4, 7; pasul M7.1; ecranul m7-01; M7-A1, M7-A4): documentul INV cu perimetrul si comisiile
// (ciorna), pornirea cu instantaneul evidentei la data inventarului (65851 la suprapunere), reimprospatarea liniilor nescanate, anularea, listele de
// inventariere tiparite (Cod 14-3-12/b) si avertismentul pentru miscarile in locatiile inventariate.

public static class AssetCountStatuses
{
    public const byte Draft = 1;
    public const byte Running = 2;
    public const byte Validated = 3;
    public const byte Closed = 4;
    public const byte Cancelled = 9;
}

public static class AssetCountLineKinds
{
    public const byte Asset = 1;
    public const byte InUse = 2;
    public const byte ThirdParty = 3;
}

/// <summary>
/// Data valorii contabile din listele de inventariere (raspunsul 12 al contabilului, plan 5.1): data inventarului cand e ultima zi a lunii (cu
/// amortizarea lunii), altfel sfarsitul lunii anterioare, ca valoarea sa se regaseasca in balanta. Aceeasi regula in fa.tvf_AssetCountSnapshot.
/// </summary>
public static class AssetCountValuation
{
    /// <summary>
    /// Valoarea de inventar pe lista tiparita (Cod 14-3-12/b; pasul 5.1): valoarea justa a deprecierii hotarate de comisie; altfel valoarea contabila
    /// (sau declarata) cand bunul s-a gasit in cantitatea scriptica; goala cand linia nu e constatata sau cantitatea difera (o completeaza comisia).
    /// </summary>
    public static decimal? InventoryValue(AssetCountLineData line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.FoundQuantity is not { } found)
        {
            return null;
        }

        return line.ImpairedValue ?? (found > 0m && found == line.ExpectedQuantity ? line.BookValue : null);
    }

    /// <summary>Deprecierea pe lista: valoarea contabila minus valoarea justa, cu motivul comisiei; null fara depreciere hotarata.</summary>
    public static (decimal Amount, string? Reason)? Impairment(AssetCountLineData line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.ImpairedValue is { } fair && fair < line.BookValue ? (line.BookValue - fair, line.ImpairmentReason) : null;
    }

    /// <summary>
    /// Valoarea de inventar a unei componente: urmeaza bunul principal (sesiunea 5, T4). Principalul gasit in cantitatea scriptica = valoarea
    /// contabila a componentei (deprecierea hotarata pe principal nu o schimba); nerezolvat sau lipsa = gol.
    /// </summary>
    public static decimal? ComponentInventoryValue(AssetCountLineData line, AssetCountComponentData component)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(component);
        return line.FoundQuantity is { } found && found > 0m && found == line.ExpectedQuantity ? component.BookValue : null;
    }

    /// <summary>Valoarea contabila a liniei cu componentele bunului principal (totalurile listei).</summary>
    public static decimal BookValueWithComponents(AssetCountLineData line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.BookValue + (line.Components?.Sum(c => c.BookValue) ?? 0m);
    }

    public static DateOnly ValueDate(DateOnly countDate) =>
        countDate.Day == DateTime.DaysInMonth(countDate.Year, countDate.Month) ? countDate : new DateOnly(countDate.Year, countDate.Month, 1).AddDays(-1);
}

public sealed record AssetCountMemberInput(int EmployeeId, bool IsChair);

public sealed record AssetCountCommitteeInput(short CommitteeNo, string Name, bool IsCentral, IReadOnlyList<AssetCountMemberInput> Members,
    IReadOnlyList<int> LocationIds);

public sealed record AssetCountRefDto(int Id, string Code, string Name);

public sealed record AssetCountMemberDto(int EmployeeId, string EmployeeName, bool IsChair);

public sealed record AssetCountCommitteeDto(short CommitteeNo, string Name, bool IsCentral, IReadOnlyList<AssetCountMemberDto> Members,
    IReadOnlyList<AssetCountRefDto> Locations);

public sealed record AssetCountProgressData(int? LocationId, string? LocationName, int Lines, int Checked, int Assets, int InUseRecords, int ThirdParty,
    int Documentary, decimal BookValue, DateTime? FinishedAt = null);

public sealed record AssetCountData(long Id, string Number, int TransactionTypeId, string TransactionCode, DateOnly CountDate, DateOnly? DueDate,
    bool IncludeAssets, bool IncludeInUse, bool IncludeThirdParty, string? DecisionReference, byte Status, string? Notes, DateTime? StartedAt, int Lines,
    int Checked, decimal BookValue, int ChangedLines, IReadOnlyList<AssetCountRefDto> Locations, IReadOnlyList<AssetCountRefDto> Groups,
    IReadOnlyList<AssetCountCommitteeDto> Committees, IReadOnlyList<AssetCountProgressData> Progress, byte[] RowVersion,
    int? DecisionAttachmentId = null, string? DecisionFileName = null);

public sealed record AssetCountListItemDto(long Id, string Number, string TransactionCode, DateOnly CountDate, DateOnly? DueDate, byte Status, int Lines,
    int Checked);

public sealed record AssetCountLineData(long Id, byte LineKind, long? AssetId, long? InUseRecordId, long? ThirdPartyAssetId, string LabelCode, string Name,
    string UomCode, int? ExpectedLocationId, string? ExpectedLocationName, int? ExpectedEmployeeId, string? ExpectedEmployeeName, decimal ExpectedQuantity,
    decimal BookValue, byte CheckMode, bool IsConserved, decimal? FoundQuantity, int? FoundLocationId, string? FoundLocationName, byte? Condition,
    bool LabelRenewal, DateTime? ScannedAt, string? OwnerName, string? ContractNumber, DateOnly? ContractStart, decimal? ImpairedValue = null,
    string? ImpairmentReason = null, IReadOnlyList<AssetCountComponentData>? Components = null);

/// <summary>
/// O componenta (fisa cu parinte) a bunului principal de pe linie, la data inventarului (pasul 5.1, sesiunea 5 T4): afisata informativ sub linie,
/// fara scanare si fara diferente proprii; valoarea ei intra in totaluri si urmeaza constatarea bunului principal.
/// </summary>
public sealed record AssetCountComponentData(long AssetId, string? InventoryNumber, string Name, decimal BookValue);

public sealed record RunningAssetCountDto(long Id, string Number, DateOnly CountDate, bool IncludeAssets, bool IncludeInUse);

public sealed record SavedAssetCount(long Id, byte[] RowVersion);

public sealed record StartedAssetCount(long Id, byte[] RowVersion, int Assets, int InUseRecords, int ThirdParty);

public sealed record RefreshedAssetCount(long Id, byte[] RowVersion, int Added, int Updated, int Removed);

public sealed record AssetCountRecord(long? Id, string? Number, int TransactionTypeId, DateOnly CountDate, DateOnly? DueDate, bool IncludeAssets,
    bool IncludeInUse, bool IncludeThirdParty, string? DecisionReference, string? Notes, IReadOnlyList<int> LocationIds, IReadOnlyList<int> GroupIds,
    IReadOnlyList<AssetCountCommitteeInput> Committees, byte[]? RowVersion);

/// <summary>Portul inventarului (fa.usp_AssetCount_*).</summary>
public interface IAssetCountStore
{
    Task<IReadOnlyList<AssetCountListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct);

    Task<AssetCountData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<AssetCountLineData>> LinesAsync(int companyId, long id, int? locationId, byte? lineKind, CancellationToken ct);

    Task<SavedAssetCount> SaveAsync(int companyId, int userId, AssetCountRecord record, CancellationToken ct);

    Task<StartedAssetCount> StartAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<RefreshedAssetCount> RefreshAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    Task<byte[]> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Decizia de inventariere atasata (fa.usp_AssetCount_SetDecision; pasul 5.1).</summary>
    Task<byte[]> SetDecisionAsync(int companyId, int userId, long id, int attachmentId, CancellationToken ct);

    Task<IReadOnlyList<RunningAssetCountDto>> RunningAsync(int companyId, IReadOnlyList<int> locationIds, CancellationToken ct);

    /// <summary>Formatul si locatiile perimetrului pentru etichetele locatiilor (fa.usp_AssetCount_LocationLabels; plan 5.1, E20); Format null = inexistent.</summary>
    Task<(Register.LabelFormatRow? Format, IReadOnlyList<AssetCountRefDto> Locations)> LocationLabelsAsync(int companyId, long id, int? labelFormatId,
        CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record GetAssetCounts(byte? Status = null) : IQuery<IReadOnlyList<AssetCountListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record GetAssetCount(long Id) : IQuery<AssetCountDto>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record GetAssetCountLines(long Id, int? LocationId = null, byte? LineKind = null) : IQuery<IReadOnlyList<AssetCountLineDto>>;

/// <summary>Listele de inventariere tiparite (Cod 14-3-12/b), pe locatie; LocationId null le tipareste pe toate.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountView)]
public sealed record PrintAssetCountLists(long Id, int? LocationId = null) : IQuery<ExportedFile>;

/// <summary>Inventarele in desfasurare care cuprind locatiile date: avertismentul pe bonul de miscare si pe transferul OB (M7 regula 3).</summary>
[Module(FixedAssetsModule.Code)]
[AuthenticatedUser]
public sealed record GetRunningAssetCounts(IReadOnlyList<int> LocationIds) : IQuery<IReadOnlyList<RunningAssetCountDto>>;

/// <summary>Ciorna inventarului (Id null o creeaza, cu numarul din seria INV): perimetrul si comisiile, inlocuite la fiecare salvare.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountCreate)]
[Audited("FixedAssets.AssetCount.Save")]
public sealed record SaveAssetCount(long? Id, int TransactionTypeId, DateOnly CountDate, DateOnly? DueDate, bool IncludeAssets, bool IncludeInUse,
    bool IncludeThirdParty, string? DecisionReference, string? Notes, IReadOnlyList<int> LocationIds, IReadOnlyList<int> GroupIds,
    IReadOnlyList<AssetCountCommitteeInput> Committees, byte[]? RowVersion) : ICommand<SavedAssetCount>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountStart)]
[Audited("FixedAssets.AssetCount.Start")]
public sealed record StartAssetCount(long Id, byte[] RowVersion) : ICommand<StartedAssetCount>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountStart)]
[Audited("FixedAssets.AssetCount.Refresh")]
public sealed record RefreshAssetCount(long Id, byte[] RowVersion) : ICommand<RefreshedAssetCount>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.CountCreate)]
[Audited("FixedAssets.AssetCount.Cancel")]
public sealed record CancelAssetCount(long Id, byte[] RowVersion) : ICommand<SavedAssetCount>;

public sealed class SaveAssetCountValidator : AbstractValidator<SaveAssetCount>
{
    public SaveAssetCountValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithMessage("Alegeți tranzacția inventarului.");
        RuleFor(x => x).Must(x => x.IncludeAssets || x.IncludeInUse || x.IncludeThirdParty).WithName("includeAssets")
            .WithMessage("Alegeți ce se inventariază: mijloace fixe, obiecte în folosință sau bunuri ale terților.");
        RuleFor(x => x.DueDate).Must((x, due) => due is null || due >= x.CountDate).WithMessage("Termenul este înaintea datei inventarului.");
        RuleFor(x => x.DecisionReference).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.LocationIds).NotNull().Must(l => l.Distinct().Count() == l.Count).WithMessage("O locație apare de două ori.");
        RuleFor(x => x.GroupIds).NotNull().Must(l => l.Distinct().Count() == l.Count).WithMessage("O grupă apare de două ori.");
        RuleFor(x => x.Committees).NotNull()
            .Must(c => c.Select(x => x.CommitteeNo).Distinct().Count() == c.Count).WithMessage("Două comisii au același număr.")
            .Must(c => c.Count(x => x.IsCentral) <= 1).WithMessage("Inventarul are o singură comisie centrală.");
        RuleForEach(x => x.Committees).ChildRules(c =>
        {
            c.RuleFor(x => x.Name).NotEmpty().WithMessage("Comisia are un nume.").MaximumLength(100);
            c.RuleFor(x => x.Members).NotEmpty().WithMessage("Comisia are cel puțin un membru.")
                .Must(m => m.Count(x => x.IsChair) == 1).WithMessage("Comisia are exact un președinte.")
                .Must(m => m.Select(x => x.EmployeeId).Distinct().Count() == m.Count).WithMessage("Un membru apare de două ori în comisie.");
            c.RuleFor(x => x.LocationIds).NotNull();
        });
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

/// <summary>Listele de inventariere tiparite (QuestPDF, in Infrastructure).</summary>
public interface IAssetCountPrinter
{
    byte[] PrintLists(AssetCountData count, IReadOnlyList<AssetCountLineData> lines, CompanySnapshotDto company);

    /// <summary>Procesul-verbal de inventariere (M7 3.4, pasul M7.3): perimetrul, comisiile, rezultatele pe locatii, diferentele cu rezolvarea si documentul.</summary>
    byte[] PrintReport(AssetCountData count, IReadOnlyList<AssetCountDifferenceData> differences, CompanySnapshotDto company);
}

internal sealed class AssetCountHandlers(IAssetCountStore store, INumberSeriesService numbers, IOutbox outbox, IAssetCountPrinter printer,
    ICompanyDirectory companies, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : IQueryHandler<GetAssetCounts, IReadOnlyList<AssetCountListItemDto>>, IQueryHandler<GetAssetCount, AssetCountDto>,
    IQueryHandler<GetAssetCountLines, IReadOnlyList<AssetCountLineDto>>, IQueryHandler<PrintAssetCountLists, ExportedFile>,
    IQueryHandler<GetRunningAssetCounts, IReadOnlyList<RunningAssetCountDto>>, ICommandHandler<SaveAssetCount, SavedAssetCount>,
    ICommandHandler<StartAssetCount, StartedAssetCount>, ICommandHandler<RefreshAssetCount, RefreshedAssetCount>,
    ICommandHandler<CancelAssetCount, SavedAssetCount>
{
    public Task<IReadOnlyList<AssetCountListItemDto>> Handle(GetAssetCounts request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, cancellationToken);

    public async Task<AssetCountDto> Handle(GetAssetCount request, CancellationToken cancellationToken) =>
        (await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false)).ToDto();

    public async Task<IReadOnlyList<AssetCountLineDto>> Handle(GetAssetCountLines request, CancellationToken cancellationToken)
    {
        await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var lines = await store.LinesAsync(context.CompanyId, request.Id, request.LocationId, request.LineKind, cancellationToken).ConfigureAwait(false);
        return [.. lines.Select(l => l.ToDto())];
    }

    public async Task<ExportedFile> Handle(PrintAssetCountLists request, CancellationToken cancellationToken)
    {
        var count = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        var lines = await store.LinesAsync(context.CompanyId, request.Id, request.LocationId, null, cancellationToken).ConfigureAwait(false);
        var company = await companies.GetAtAsync(context.CompanyId, count.CountDate, cancellationToken).ConfigureAwait(false);
        var name = string.Concat(count.Number.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-'));
        return new ExportedFile($"liste-inventariere-{name}.pdf", "application/pdf", printer.PrintLists(count, lines, company));
    }

    public Task<IReadOnlyList<RunningAssetCountDto>> Handle(GetRunningAssetCounts request, CancellationToken cancellationToken) =>
        store.RunningAsync(context.CompanyId, [.. request.LocationIds.Where(l => l > 0).Distinct()], cancellationToken);

    public async Task<SavedAssetCount> Handle(SaveAssetCount request, CancellationToken cancellationToken)
    {
        string? number = null;
        if (request.Id is null)
        {
            number = (await numbers.NextAsync(context.CompanyId, FixedAssetDocumentTypes.AssetCount, BusinessDay.Today(time), cancellationToken)
                .ConfigureAwait(false)).Formatted;
        }

        var saved = await store.SaveAsync(context.CompanyId, context.UserId, new AssetCountRecord(request.Id, number, request.TransactionTypeId,
            request.CountDate, request.DueDate, request.IncludeAssets, request.IncludeInUse, request.IncludeThirdParty, request.DecisionReference,
            request.Notes, request.LocationIds, request.GroupIds, request.Committees, request.RowVersion), cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", saved.Id, new { request.CountDate, Number = number, Locations = request.LocationIds.Count });
        return saved;
    }

    public async Task<StartedAssetCount> Handle(StartAssetCount request, CancellationToken cancellationToken)
    {
        var started = await store.StartAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        var count = await LoadAsync(request.Id, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new InventariereMfPornita(count.Id, count.Number, count.CountDate, [.. count.Locations.Select(l => l.Id)],
            count.IncludeAssets, count.IncludeInUse, count.IncludeThirdParty, count.Lines), cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { started.Assets, started.InUseRecords, started.ThirdParty });
        return started;
    }

    public async Task<RefreshedAssetCount> Handle(RefreshAssetCount request, CancellationToken cancellationToken)
    {
        var refreshed = await store.RefreshAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetCount", request.Id, new { refreshed.Added, refreshed.Updated, refreshed.Removed });
        return refreshed;
    }

    public async Task<SavedAssetCount> Handle(CancelAssetCount request, CancellationToken cancellationToken)
    {
        var version = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        return new SavedAssetCount(request.Id, version);
    }

    private async Task<AssetCountData> LoadAsync(long id, CancellationToken ct) =>
        await store.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false)
        ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Inventarul nu există în firma curentă.");
}
