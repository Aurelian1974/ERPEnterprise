using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Darea in folosinta a obiectelor de inventar (02.15 M6 3.1; ecranele m6-01, m6-02; pasul M6.1). Documentul OBF: ciorna cu liniile (articolul,
// cantitatea, valoarea, primitorul), validarea creeaza pozitiile de evidenta (fa.InUseRecord, cu numar individual OB cand setarea e activa) si
// miscarile ISSUE, apoi evenimentul ObiectInventarDatInFolosinta. OBF-BC (din bonul de consum, M6.2) poarta nota extrabilantiera 8035 in partida
// simpla; OBF-INI (preluarea initiala) nu are nota: soldul 8035 vine din balanta de deschidere.

public sealed record InUseIssueLineData(long Id, short LineNumber, long? SourceLineId, int ItemId, string ItemCode, string ItemName, int? ItemVariantId,
    string UomCode, decimal Quantity, decimal UnitValue, decimal Amount, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
    int? CostCenterId, string? CostCenterName, string? Notes, DateOnly? PlacedOn = null);

/// <summary>O pozitie creata la validare: numarul individual (cand exista), cantitatea si valoarea curenta din jurnal.</summary>
public sealed record InUseIssueRecordData(long Id, long IssueLineId, string? IndividualNumber, decimal Quantity, decimal Value);

/// <summary>Darea in folosinta (m6-02). Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat. Behavior: InUse.FromStockIssue sau InUse.OpeningBalance.</summary>
public sealed record InUseIssueData(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string? Number, DateOnly DocumentDate,
    long? SourceStockIssueId, string? SourceNumber, bool PostsOffBalance, byte Status, string? Notes, DateTime? ValidatedAt, DateOnly? ReversalDate,
    string? ReversalReason, DateTime CreatedAt, int CreatedBy, IReadOnlyList<InUseIssueLineData> Lines, IReadOnlyList<InUseIssueRecordData> Records,
    byte[] RowVersion)
{
    public decimal Amount => Lines.Sum(l => l.Amount);
}

/// <summary>PendingCount: liniile fara persoana si fara locatie (lista „De dat in folosinta”).</summary>
public sealed record InUseIssueListItemDto(long Id, string? Number, DateOnly DocumentDate, string TransactionCode, byte Status, string? SourceNumber,
    int LineCount, int PendingCount, string Amount);

/// <summary>O pozitie in folosinta la data ceruta (m6-01): cantitatea si valoarea din jurnalul miscarilor.</summary>
public sealed record InUseRecordRow(long Id, int ItemId, string ItemCode, string ItemName, string UomCode, string? IndividualNumber, decimal Quantity,
    decimal UnitValue, decimal Value, DateOnly IssuedOn, DateOnly PlacedOn, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
    int? CostCenterId, string? CostCenterName, long IssueId, string? IssueNumber, string TransactionCode)
{
    /// <summary>Seria pozitiei (plan 5.1, E9), pentru cautarea etichetei deteriorate.</summary>
    public string? SerialNumber { get; init; }
}

/// <summary>Pagina obiectelor in folosinta; Value = valoarea tuturor pozitiilor filtrate (soldul 8035 al evidentei la data).</summary>
public sealed record InUseRecordPage(IReadOnlyList<InUseRecordRow> Rows, int Total, decimal Value);

public sealed record InUseItemOption(int Id, string Code, string Name, string UomCode);

public sealed record SavedInUseIssue(long Id, byte[] RowVersion);

/// <summary>O linie trimisa de ecran. Valoarea liniei se calculeaza pe server (cantitate × valoare unitara, rotunjita prin IPrecisionService).</summary>
public sealed record InUseIssueLineInput(short LineNumber, long? SourceLineId, int ItemId, int? ItemVariantId, decimal Quantity, decimal UnitValue,
    int? EmployeeId, int? LocationId, int? CostCenterId, string? Notes, DateOnly? PlacedOn = null);

public sealed record InUseIssueLineRecord(short LineNumber, long? SourceLineId, int ItemId, int? ItemVariantId, decimal Quantity, decimal UnitValue,
    decimal Amount, int? EmployeeId, int? LocationId, int? CostCenterId, string? Notes, DateOnly? PlacedOn = null);

public sealed record InUseIssueRecord(long? Id, int CompanyId, int TransactionTypeId, DateOnly DocumentDate, long? SourceStockIssueId, string? SourceNumber,
    bool PostsOffBalance, string? Notes, IReadOnlyList<InUseIssueLineRecord> Lines, byte[]? RowVersion);

/// <summary>Bucata unei linii trimisa la validare: Seq 1..n pe linie; cu numere individuale fiecare are cantitatea 1.</summary>
public sealed record InUsePiece(long IssueLineId, short Seq, decimal Quantity, decimal Value);

public sealed record PostedInUseIssue(IReadOnlyList<InUsePositionValue> Positions, byte[] RowVersion);

/// <summary>Contextul unui bon de consum pentru port: tranzactia OBF-BC activa, darea existenta (ciorna sau validata), articolele OB pe variante.</summary>
public sealed record InUseStockContext(int? TransactionTypeId, long? IssueId, IReadOnlyDictionary<int, int> Items);

/// <summary>
/// Portul darilor in folosinta (fa.usp_InUseIssue_*, fa.usp_InUseRecord_List, fa.usp_InUseItem_Search). Erorile SQL: 65015 inexistenta, 65016
/// versiunea, 65112 seria OB lipsa, 65750 starea, 65751 linie fara primitor, 65752 angajat inactiv, 65753 articolul nu e obiect de inventar, 65755
/// cantitate fractionara cu numere individuale, 65756 date invalide, 65780 pozitie mutata dupa dare (la stornare).
/// </summary>
public interface IInUseIssueStore
{
    Task<IReadOnlyList<InUseIssueListItemDto>> ListAsync(int companyId, byte? status, bool pending, CancellationToken ct);

    Task<InUseIssueData?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<SavedInUseIssue> SaveAsync(InUseIssueRecord record, int userId, CancellationToken ct);

    Task<PostedInUseIssue> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyList<InUsePiece> pieces,
        CancellationToken ct);

    Task<SavedInUseIssue> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct, bool fromSource = false);

    /// <summary>Stornarea darii validate (fa.usp_InUseIssue_Reverse; 65780 pozitie mutata): pozitiile cu valoarea stornata.</summary>
    Task<PostedInUseIssue> ReverseAsync(int companyId, int userId, long id, DateOnly reversalDate, string reason, CancellationToken ct);

    Task<InUseStockContext> StockContextAsync(int companyId, long stockIssueId, IReadOnlyCollection<int> variantIds, CancellationToken ct);

    Task<InUseRecordPage> ListRecordsAsync(int companyId, DateOnly atDate, int? employeeId, int? locationId, int? itemId, string? search, int skip, int take,
        CancellationToken ct);

    Task<IReadOnlyList<InUseItemOption>> SearchItemsAsync(string? search, int take, CancellationToken ct);

    /// <summary>Valoarea tuturor pozitiilor la sfarsitul datei (fa.usp_InUseSubledger_Balance).</summary>
    Task<decimal> SubledgerTotalAsync(int companyId, DateOnly asOf, CancellationToken ct);

    /// <summary>Evidenta pe persoana la sfarsitul datei (fa.usp_InUseSubledger_EmployeeBalance), pentru comparatia cu 8035 pe analitic.</summary>
    Task<IReadOnlyList<(int? EmployeeId, decimal Amount)>> SubledgerByEmployeeAsync(int companyId, DateOnly asOf, CancellationToken ct);

    /// <summary>Motivul diferentei preluarii initiale fata de 8035, pe darea validata (fa.usp_InUseIssue_SetOpeningReason); intoarce RowVersion.</summary>
    Task<byte[]> SetOpeningReasonAsync(int companyId, long id, string reason, CancellationToken ct);

    /// <summary>Seria unei pozitii (fa.usp_InUseRecord_SetSerial; plan 5.1, E9); 65015 pozitia inexistenta.</summary>
    Task SetSerialNumberAsync(int companyId, long id, string? serialNumber, CancellationToken ct);
}

public static class InUseBehaviors
{
    public const string FromStockIssue = "InUse.FromStockIssue";
    public const string OpeningBalance = "InUse.OpeningBalance";
    public const string Transfer = "InUse.Transfer";
    public const string Return = "InUse.Return";
    public const string WriteOff = "InUse.WriteOff";
    public const string Shortage = "InUse.Shortage";
}

public static class InUseErrorCodes
{
    public const string Status = "FA_INUSE_STATUS";
    public const string ReceiverRequired = "FA_INUSE_RECEIVER_REQUIRED";
    public const string Invalid = "FA_INUSE_INVALID";
    public const string OpeningMismatch = "FA_INUSE_OPENING_MISMATCH";
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseIssues(byte? Status = null, bool Pending = false) : IQuery<IReadOnlyList<InUseIssueListItemDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseIssue(long Id) : IQuery<InUseIssueDto>;

/// <summary>Obiectele in folosinta la data (implicit azi), pe persoana, locatie, articol sau cautare, paginat pe server.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseRecords(DateOnly? AtDate = null, int? EmployeeId = null, int? LocationId = null, int? ItemId = null, string? Search = null,
    int Skip = 0, int Take = 100) : IQuery<InUseRecordPage>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
public sealed record SearchInUseItems(string? Search = null) : IQuery<IReadOnlyList<InUseItemOption>>;

/// <summary>Darea in folosinta manuala (OBF-INI, preluarea initiala): articolele, cantitatile, valorile si primitorii. OBF-BC se creeaza din bonul de consum.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
[Audited("FixedAssets.InUseIssue.Create")]
public sealed record CreateInUseIssue(int TransactionTypeId, DateOnly DocumentDate, string? Notes, IReadOnlyList<InUseIssueLineInput> Lines)
    : ICommand<SavedInUseIssue>;

/// <summary>
/// Salvarea ciornei. La OBF-BC articolele, cantitatile si valorile raman ale bonului: se completeaza primitorii, iar o linie se poate imparti
/// intre mai multi primitori (liniile cu acelasi SourceLineId insumeaza cantitatea bonului).
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
[Audited("FixedAssets.InUseIssue.Save")]
public sealed record SaveInUseIssue(long Id, DateOnly DocumentDate, string? Notes, IReadOnlyList<InUseIssueLineInput> Lines, byte[] RowVersion)
    : ICommand<SavedInUseIssue>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
[Audited("FixedAssets.InUseIssue.Validate")]
/// <summary>OpeningMismatchReason: motivul confirmat cand preluarea initiala nu se potriveste cu soldul 8035 (65790, pasul M6.4).</summary>
public sealed record ValidateInUseIssue(long Id, byte[] RowVersion, string? OpeningMismatchReason = null) : ICommand<SavedInUseIssue>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
[Audited("FixedAssets.InUseIssue.Cancel")]
public sealed record CancelInUseIssue(long Id, byte[] RowVersion) : ICommand<SavedInUseIssue>;

internal static class InUseRules
{
    public static void Lines<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> notes,
        System.Linq.Expressions.Expression<Func<T, IEnumerable<InUseIssueLineInput>>> lines)
    {
        validator.RuleFor(notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        validator.RuleFor(lines).NotEmpty().WithName("lines").WithMessage("Adăugați cel puțin o linie.");
        validator.RuleFor(lines).Must(l => l is null || l.Count() <= 1000).WithName("lines").WithMessage("O dare în folosință are cel mult 1000 de linii.");
        validator.RuleFor(lines).Must(l => l is null || l.Select(x => x.LineNumber).Distinct().Count() == l.Count()).WithName("lines")
            .WithMessage("Numerele liniilor se repetă.");
        validator.RuleForEach(lines).ChildRules(line =>
        {
            line.RuleFor(x => x.ItemId).GreaterThan(0).WithName("itemId").WithMessage("Alegeți articolul.");
            line.RuleFor(x => x.Quantity).GreaterThan(0).WithName("quantity").WithMessage("Cantitatea este mai mare decât zero.");
            line.RuleFor(x => x.UnitValue).GreaterThanOrEqualTo(0).WithName("unitValue").WithMessage("Valoarea unitară nu poate fi negativă.");
            line.RuleFor(x => x.Notes).MaximumLength(500).WithName("notes").WithMessage("Observațiile liniei au cel mult 500 de caractere.");
        });
    }

    public static ErpException NotFound() => ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Darea în folosință nu există în firma curentă.");

    public static ErpException Invalid(string message) => new(ErpErrorKind.Validation, InUseErrorCodes.Invalid, message);
}

internal sealed class CreateInUseIssueValidator : AbstractValidator<CreateInUseIssue>
{
    public CreateInUseIssueValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția.");
        InUseRules.Lines(this, x => x.Notes, x => x.Lines);
    }
}

internal sealed class SaveInUseIssueValidator : AbstractValidator<SaveInUseIssue>
{
    public SaveInUseIssueValidator()
    {
        RuleFor(x => x.RowVersion).NotEmpty().WithName("rowVersion").WithMessage("Lipsește versiunea înregistrării.");
        InUseRules.Lines(this, x => x.Notes, x => x.Lines);
    }
}

internal sealed class GetInUseRecordsValidator : AbstractValidator<GetInUseRecords>
{
    public GetInUseRecordsValidator()
    {
        RuleFor(x => x.Skip).GreaterThanOrEqualTo(0).WithName("skip").WithMessage("Deplasarea paginii nu poate fi negativă.");
        RuleFor(x => x.Take).InclusiveBetween(1, 500).WithName("take").WithMessage("Pagina are între 1 și 500 de rânduri.");
        RuleFor(x => x.Search).MaximumLength(100).WithName("search").WithMessage("Căutarea are cel mult 100 de caractere.");
    }
}

/// <summary>Regulile pure ale darii in folosinta: impartirea liniilor in bucati si nota extrabilantiera.</summary>
public static class InUseCalculations
{
    /// <summary>
    /// Bucatile liniilor la validare. Cu numere individuale, o linie de n bucati da n pozitii de cantitate 1, fiecare cu valoarea unitara rotunjita, iar
    /// ultima preia diferenta pana la valoarea liniei (suma bucatilor = valoarea liniei). Fara numere individuale, o pozitie pe linie.
    /// </summary>
    public static IReadOnlyList<InUsePiece> Pieces(IEnumerable<InUseIssueLineData> lines, bool individualNumbers, Func<decimal, decimal> roundAmount)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(roundAmount);
        var pieces = new List<InUsePiece>();
        foreach (var line in lines)
        {
            if (!individualNumbers)
            {
                pieces.Add(new InUsePiece(line.Id, 1, line.Quantity, line.Amount));
                continue;
            }

            if (line.Quantity != decimal.Truncate(line.Quantity))
            {
                throw new ErpException(ErpErrorKind.Validation, "FA_INUSE_INDIVIDUAL_QTY",
                    $"Linia {line.LineNumber} ({line.ItemName}) are cantitate fracționară; cu numere individuale cantitatea este întreagă.");
            }

            var count = (int)line.Quantity;
            var unit = roundAmount(line.UnitValue);
            var remaining = line.Amount;
            for (var seq = 1; seq <= count; seq++)
            {
                var value = seq == count ? remaining : Math.Min(unit, remaining);
                remaining -= value;
                pieces.Add(new InUsePiece(line.Id, (short)seq, 1m, value));
            }
        }

        return pieces;
    }

    /// <summary>
    /// Nota extrabilantiera (C2, modelul ObiectInventarDatInFolosinta): o componenta InUseValue pe pozitie, cu centrul de cost si articolul. Analiticul
    /// pe persoana (setarea InUsePersonAnalytics) se pune pe fiecare componenta (angajatul pozitiei), si cand documentul are mai multi primitori.
    /// </summary>
    public static AccountingPayload? Accounting(long id, string number, DateOnly date, IReadOnlyList<InUsePositionValue> positions, bool reversal,
        bool personAnalytics)
    {
        ArgumentNullException.ThrowIfNull(positions);
        var sign = reversal ? -1m : 1m;
        var components = positions.Where(p => p.Value != 0).Select(p => new AccountingComponent("InUseValue", sign * p.Value, sign * p.Value)
        {
            ItemId = p.ItemId, CostCenterId = p.CostCenterId, SourceLineRef = p.InUseRecordId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            EmployeeId = personAnalytics ? p.EmployeeId : null,
        }).ToList();
        if (components.Count == 0)
        {
            return null;
        }

        return new AccountingPayload(FixedAssetDocumentTypes.InUseIssue, number, date, date, "RON", 1m, [], components)
        {
            SourceModule = FixedAssetsModule.Code, DocumentId = id, IsReversal = reversal, ReversedDocumentId = reversal ? id : null,
        };
    }
}

internal sealed class InUseIssueQueryHandlers(IInUseIssueStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetInUseIssues, IReadOnlyList<InUseIssueListItemDto>>, IQueryHandler<GetInUseIssue, InUseIssueDto>,
    IQueryHandler<GetInUseRecords, InUseRecordPage>, IQueryHandler<SearchInUseItems, IReadOnlyList<InUseItemOption>>
{
    public Task<IReadOnlyList<InUseIssueListItemDto>> Handle(GetInUseIssues request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.Status, request.Pending, cancellationToken);

    public async Task<InUseIssueDto> Handle(GetInUseIssue request, CancellationToken cancellationToken) =>
        (await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InUseRules.NotFound()).ToDto();

    public Task<InUseRecordPage> Handle(GetInUseRecords request, CancellationToken cancellationToken) =>
        store.ListRecordsAsync(context.CompanyId, request.AtDate ?? BusinessDay.Today(time), request.EmployeeId, request.LocationId, request.ItemId,
            TransferErrors.Text(request.Search), request.Skip, request.Take, cancellationToken);

    public Task<IReadOnlyList<InUseItemOption>> Handle(SearchInUseItems request, CancellationToken cancellationToken) =>
        store.SearchItemsAsync(TransferErrors.Text(request.Search), 30, cancellationToken);
}

internal sealed class InUseIssueCommandHandlers(IInUseIssueStore store, InUseIssueService service, ITransactionTypeService transactions,
    IPrecisionService precision, ICurrentContext context, IAuditScope audit, InUseOpeningCheck opening)
    : ICommandHandler<CreateInUseIssue, SavedInUseIssue>, ICommandHandler<SaveInUseIssue, SavedInUseIssue>,
    ICommandHandler<ValidateInUseIssue, SavedInUseIssue>, ICommandHandler<CancelInUseIssue, SavedInUseIssue>
{
    public async Task<SavedInUseIssue> Handle(CreateInUseIssue request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.InUseIssue || tx.Behavior != InUseBehaviors.OpeningBalance)
        {
            throw InUseRules.Invalid($"Tranzacția {tx.Code} nu se folosește manual; darea în folosință din bonul de consum vine din Stocuri.");
        }

        var lines = await PricedAsync(request.Lines, cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(new InUseIssueRecord(null, context.CompanyId, tx.Id, request.DocumentDate, null, null, PostsOffBalance: false,
            TransferErrors.Text(request.Notes), lines, null), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseIssue", saved.Id, new { tx.Code, request.DocumentDate, Lines = lines.Count, Amount = lines.Sum(l => l.Amount) });
        return saved;
    }

    public async Task<SavedInUseIssue> Handle(SaveInUseIssue request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InUseRules.NotFound();
        IReadOnlyList<InUseIssueLineRecord> lines;
        var date = request.DocumentDate;
        if (document.SourceStockIssueId is null)
        {
            lines = await PricedAsync(request.Lines, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            lines = await FromSourceAsync(document, request.Lines, cancellationToken).ConfigureAwait(false);
            date = document.DocumentDate;
        }

        var saved = await store.SaveAsync(new InUseIssueRecord(document.Id, context.CompanyId, document.TransactionTypeId, date, document.SourceStockIssueId,
            document.SourceNumber, document.PostsOffBalance, TransferErrors.Text(request.Notes), lines, request.RowVersion), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseIssue", saved.Id, new { DocumentDate = date, Lines = lines.Count });
        return saved;
    }

    public async Task<SavedInUseIssue> Handle(ValidateInUseIssue request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw InUseRules.NotFound();
        if (document.Status != 1)
        {
            throw ErpException.Conflict(InUseErrorCodes.Status, "Numai ciorna se validează.");
        }

        var rowVersion = await service.ValidateAsync(document, request.RowVersion, cancellationToken).ConfigureAwait(false);

        // Preluarea initiala (pasul M6.4, 65790), dupa celelalte verificari: evidenta cu pozitiile noi trebuie sa fie egala cu soldul 8035, altfel
        // diferenta se confirma cu motivul; fara motiv eroarea anuleaza tranzactia validarii.
        var reason = string.IsNullOrWhiteSpace(request.OpeningMismatchReason) ? null : request.OpeningMismatchReason.Trim();
        var check = document.Behavior == InUseBehaviors.OpeningBalance
            ? await opening.CheckAsync(document.DocumentDate, [], cancellationToken).ConfigureAwait(false)
            : null;
        if (check is { Balanced: false } && reason is null)
        {
            throw InUseOpeningCheck.Mismatch(check);
        }

        if (check is { Balanced: false })
        {
            rowVersion = await store.SetOpeningReasonAsync(context.CompanyId, document.Id, reason!, cancellationToken).ConfigureAwait(false);
            audit.Describe("FixedAssets.InUseIssue", document.Id, new { OpeningMismatch = check.Difference, Reason = reason });
        }

        return new SavedInUseIssue(document.Id, rowVersion);
    }

    public async Task<SavedInUseIssue> Handle(CancelInUseIssue request, CancellationToken cancellationToken)
    {
        var saved = await store.CancelAsync(context.CompanyId, context.UserId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseIssue", request.Id, new { Cancelled = true });
        return saved;
    }

    /// <summary>Liniile manuale: valoarea = cantitate × valoare unitara, rotunjita cu precizia firmei si a articolului.</summary>
    private async Task<IReadOnlyList<InUseIssueLineRecord>> PricedAsync(IReadOnlyList<InUseIssueLineInput> input, CancellationToken ct)
    {
        var lines = new List<InUseIssueLineRecord>(input.Count);
        foreach (var l in input.OrderBy(l => l.LineNumber))
        {
            var info = await precision.ResolveAsync(context.CompanyId, l.ItemId, null, ct).ConfigureAwait(false);
            var quantity = precision.RoundQuantity(l.Quantity, info);
            var unit = precision.RoundPrice(l.UnitValue, info);
            lines.Add(new InUseIssueLineRecord(l.LineNumber, null, l.ItemId, l.ItemVariantId, quantity, unit, precision.RoundAmount(quantity * unit, info),
                l.EmployeeId, l.LocationId, l.CostCenterId, TransferErrors.Text(l.Notes), l.PlacedOn));
        }

        return lines;
    }

    /// <summary>
    /// Liniile unei dari din bonul de consum: articolul, valoarea unitara si cantitatea raman ale bonului. O linie a bonului (SourceLineId) se poate
    /// imparti intre primitori: cantitatile insumeaza cantitatea ei, iar valorile se rotunjesc cu ultima linie care preia diferenta pana la valoarea ei.
    /// </summary>
    private async Task<IReadOnlyList<InUseIssueLineRecord>> FromSourceAsync(InUseIssueData document, IReadOnlyList<InUseIssueLineInput> input,
        CancellationToken ct)
    {
        var sources = document.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key ?? 0, g => g.ToList());
        var lines = new List<InUseIssueLineRecord>(input.Count);
        foreach (var group in input.GroupBy(l => l.SourceLineId ?? 0))
        {
            if (!sources.TryGetValue(group.Key, out var source))
            {
                throw InUseRules.Invalid("Liniile unei dări din bonul de consum sunt numai ale bonului.");
            }

            var first = source[0];
            var quantity = source.Sum(l => l.Quantity);
            var amount = source.Sum(l => l.Amount);
            var parts = group.OrderBy(l => l.LineNumber).ToList();
            if (parts.Sum(p => p.Quantity) != quantity)
            {
                throw InUseRules.Invalid($"Liniile articolului {first.ItemName} însumează cantitatea bonului ({quantity}).");
            }

            var info = await precision.ResolveAsync(context.CompanyId, first.ItemId, null, ct).ConfigureAwait(false);
            var remaining = amount;
            for (var i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var value = i == parts.Count - 1 ? remaining : precision.RoundAmount(p.Quantity * first.UnitValue, info);
                remaining -= value;
                lines.Add(new InUseIssueLineRecord(p.LineNumber, group.Key, first.ItemId, first.ItemVariantId, p.Quantity, first.UnitValue, value,
                    p.EmployeeId, p.LocationId, p.CostCenterId, TransferErrors.Text(p.Notes)));
            }
        }

        if (lines.Select(l => l.SourceLineId).Distinct().Count() != sources.Count)
        {
            throw InUseRules.Invalid("Toate liniile bonului de consum se dau în folosință.");
        }

        return lines;
    }
}
