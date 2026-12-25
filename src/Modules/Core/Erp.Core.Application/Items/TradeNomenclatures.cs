using System.Globalization;
using System.Text;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Items;

// Nomenclatoarele INS de comert exterior (02.04 A6 3.6 si 3.7, pasul A6.1): NC8 pe niveluri, termenii de livrare, natura tranzactiei,
// modurile de transport, importul anual cu propuneri (analiza, decizia, aplicarea) si codul NC8 pe variante.

/// <summary>Un rand din nomenclatura combinata. Kind: 1 sectiune, 2 capitol, 3 pozitie, 4 subpozitie, 5 cod NC8, 9 grupare.</summary>
public sealed record InsCnRow(string Key, string? Code, byte Kind, string? ParentKey, byte? DashLevel, int SortOrder, string NameRo, string NameEn,
    string? SupplementaryUom);

/// <summary>Un rand dintr-un nomenclator mic (termen de livrare, natura tranzactiei, mod de transport).</summary>
public sealed record InsSimpleRow(string Code, string? ParentCode, string NameRo, string NameEn);

/// <summary>Continutul unui fisier INS: doar nomenclatoarele cerute; DeletedCodes = foaia „CODURI NC STERSE”, pentru control.</summary>
public sealed record InsNomenclatureFile(short Year, byte SourceKind, IReadOnlyList<InsCnRow>? CnCodes, IReadOnlyList<InsSimpleRow>? DeliveryTerms,
    IReadOnlyList<InsSimpleRow>? TransactionNatures, IReadOnlyList<InsSimpleRow>? TransportModes, IReadOnlyList<string>? DeletedCodes);

/// <summary>Cititorul fisierelor INS (XLS: registrul cu foile lui; XML: un nomenclator pe fisier). Fisier nerecunoscut: 50049.</summary>
public interface IInsNomenclatureReader
{
    InsNomenclatureFile Read(string fileName, Stream content, short year, IReadOnlyCollection<string> nomenclatures);
}

public static class TradeNomenclatureCodes
{
    public const string Cn = "CN";
    public const string DeliveryTerm = "DT";
    public const string TransactionNature = "TN";
    public const string TransportMode = "TM";

    public static readonly IReadOnlyList<string> All = [Cn, DeliveryTerm, TransactionNature, TransportMode];

    public const string FileInvalid = "CORE_NOMENCLATURE_FILE_INVALID";
    public const string ReplacementRequired = "CORE_NOMENCLATURE_REPLACEMENT_REQUIRED";
    public const string ItemCnInvalid = "CORE_CN_CODE_INVALID";

    public static ErpException InvalidFile(string message) => new(ErpErrorKind.Validation, FileInvalid, message);
}

/// <summary>O propunere a analizei. ChangeKind: 1 nou, 2 eliminat, 3 modificat.</summary>
public sealed record NomenclatureProposal(string Nomenclature, byte ChangeKind, string Key, string? Code, byte? Kind, string? ParentKey, byte? DashLevel,
    int? SortOrder, string? OldNameRo, string? NewNameRo, string? NewNameEn, string? OldSupplementaryUom, string? NewSupplementaryUom, string? OldParentKey,
    string? Replacements, string? ReplacementCode);

/// <summary>
/// Compararea fisierului cu baza (3.7 pasul 2), ca logica pura. Diferentele doar de forma nu sunt modificari: descrierile in romana se
/// compara fara diacritice, majuscule si spatii multiple, cu apostrofurile si literele grecesti transliterate; UM suplimentara fara
/// majuscule, spatii si separatorul de mii. Descrierea in engleza nu se compara (XML-ul INS o trunchiaza), ci se ia odata cu propunerea.
/// </summary>
public static class NomenclatureComparer
{
    private static readonly Dictionary<char, char> Greek = new()
    {
        ['α'] = 'a', ['β'] = 'b', ['ß'] = 'b', ['γ'] = 'g', ['δ'] = 'd', ['ε'] = 'e', ['ω'] = 'o', ['Ω'] = 'o', ['μ'] = 'm', ['π'] = 'p',
        ['λ'] = 'l', ['κ'] = 'k', ['ψ'] = 'p', ['χ'] = 'c', ['σ'] = 's',
        ['‘'] = '\'', ['’'] = '\'', ['′'] = '\'', ['`'] = '\'', ['´'] = '\'', [' '] = ' ',
    };

    public static string NormalizeName(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var mapped = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            mapped.Append(Greek.TryGetValue(ch, out var replacement) ? replacement : ch);
        }

        var decomposed = mapped.ToString().Normalize(NormalizationForm.FormKD);
        var result = new StringBuilder(decomposed.Length);
        var space = false;
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                space = result.Length > 0;
                continue;
            }

            if (space)
            {
                result.Append(' ');
                space = false;
            }

            result.Append(char.ToLowerInvariant(ch));
        }

        return result.ToString();
    }

    public static string NormalizeUom(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim() == "-"
            ? string.Empty
            : value.Replace(".", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    /// <summary>UM suplimentara de pastrat: „-” din fisier inseamna fara UM.</summary>
    public static string? CleanUom(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == "-" ? null : value.Trim();

    public static IReadOnlyList<NomenclatureProposal> CompareCn(IReadOnlyList<InsCnRow> current, IReadOnlyList<InsCnRow> incoming)
    {
        var before = current.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var after = incoming.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var proposals = new List<NomenclatureProposal>();
        var newCodes = incoming.Where(r => r.Kind == 5 && !before.ContainsKey(r.Key)).Select(r => r.Code!).ToList();
        var allCodes = incoming.Where(r => r.Kind == 5).Select(r => r.Code!).ToList();

        foreach (var row in incoming)
        {
            if (!before.TryGetValue(row.Key, out var old))
            {
                proposals.Add(new(TradeNomenclatureCodes.Cn, 1, row.Key, row.Code, row.Kind, row.ParentKey, row.DashLevel, row.SortOrder, null, row.NameRo,
                    row.NameEn, null, CleanUom(row.SupplementaryUom), null, null, null));
            }
            else if (NormalizeName(old.NameRo) != NormalizeName(row.NameRo) || NormalizeUom(old.SupplementaryUom) != NormalizeUom(row.SupplementaryUom)
                || !string.Equals(old.ParentKey, row.ParentKey, StringComparison.Ordinal))
            {
                proposals.Add(new(TradeNomenclatureCodes.Cn, 3, row.Key, row.Code, row.Kind, row.ParentKey, row.DashLevel, row.SortOrder, old.NameRo,
                    row.NameRo, row.NameEn, old.SupplementaryUom, CleanUom(row.SupplementaryUom), old.ParentKey, null, null));
            }
        }

        foreach (var row in current.Where(r => !after.ContainsKey(r.Key)))
        {
            string? replacements = null;
            string? single = null;
            if (row.Kind == 5)
            {
                var prefix = row.Code![..6];
                var candidates = newCodes.Where(c => c.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                if (candidates.Count == 0)
                {
                    candidates = [.. allCodes.Where(c => c.StartsWith(prefix, StringComparison.Ordinal))];
                }

                replacements = candidates.Count == 0 ? null : string.Join(',', candidates.Take(20));
                single = candidates.Count == 1 ? candidates[0] : null;
            }

            proposals.Add(new(TradeNomenclatureCodes.Cn, 2, row.Key, row.Code, row.Kind, row.ParentKey, row.DashLevel, row.SortOrder, row.NameRo, null, null,
                row.SupplementaryUom, null, null, replacements, single));
        }

        return proposals;
    }

    public static IReadOnlyList<NomenclatureProposal> CompareSimple(string nomenclature, IReadOnlyList<InsSimpleRow> current, IReadOnlyList<InsSimpleRow> incoming)
    {
        var before = current.ToDictionary(r => r.Code, StringComparer.Ordinal);
        var after = incoming.ToDictionary(r => r.Code, StringComparer.Ordinal);
        var proposals = new List<NomenclatureProposal>();
        var order = 0;
        foreach (var row in incoming)
        {
            order++;
            if (!before.TryGetValue(row.Code, out var old))
            {
                proposals.Add(new(nomenclature, 1, row.Code, row.Code, null, row.ParentCode, null, order, null, row.NameRo, row.NameEn, null, null, null, null, null));
            }
            else if (NormalizeName(old.NameRo) != NormalizeName(row.NameRo) || !string.Equals(old.ParentCode, row.ParentCode, StringComparison.Ordinal))
            {
                proposals.Add(new(nomenclature, 3, row.Code, row.Code, null, row.ParentCode, null, order, old.NameRo, row.NameRo, row.NameEn, null, null,
                    old.ParentCode, null, null));
            }
        }

        proposals.AddRange(current.Where(r => !after.ContainsKey(r.Code))
            .Select(r => new NomenclatureProposal(nomenclature, 2, r.Code, r.Code, null, r.ParentCode, null, null, r.NameRo, null, null, null, null, null, null, null)));
        return proposals;
    }
}

public sealed record CnCodeDto(string Key, string? Code, byte Kind, string? ParentKey, byte? DashLevel, string NameRo, string NameEn, string? SupplementaryUom,
    DateOnly ValidFrom, DateOnly? ValidTo, bool HasChildren);

/// <summary>O perioada a unei chei din nomenclatura combinata (istoricul, N1.5).</summary>
public sealed record CnCodeVersionDto(string? Code, string NameRo, string NameEn, string? SupplementaryUom, DateOnly ValidFrom, DateOnly? ValidTo,
    short SourceVersion);

public sealed record DeliveryTermDto(string Code, string NameRo, string NameEn, bool MainCarriagePaidBySeller, bool InsurancePaidBySeller, bool IsActive);

public sealed record TradeCodeDto(string Code, string? ParentCode, string NameRo, string NameEn, bool IsActive);

/// <summary>Ecranul a6-09: termenii de livrare cu marcajele, natura tranzactiei si modurile de transport.</summary>
public sealed record TradeNomenclaturesDto(IReadOnlyList<DeliveryTermDto> DeliveryTerms, IReadOnlyList<TradeCodeDto> TransactionNatures,
    IReadOnlyList<TradeCodeDto> TransportModes);

public sealed record NomenclatureImportBatchDto(int Id, short Year, byte SourceKind, string FileName, string Nomenclatures, byte Status, DateTime CreatedAt,
    IReadOnlyList<NomenclatureImportLineDto> Lines);

/// <summary>Propunerea cu decizia ei; UsageCount = articolele si variantele care folosesc codul (pentru codurile eliminate).</summary>
public sealed record NomenclatureImportLineDto(int Id, string Nomenclature, byte ChangeKind, string Key, string? Code, byte? Kind, string? OldNameRo,
    string? NewNameRo, string? OldSupplementaryUom, string? NewSupplementaryUom, string? OldParentKey, string? ParentKey, string? Replacements,
    string? ReplacementCode, bool ReviewItems, byte Decision, string? DecisionReason, int UsageCount);

/// <summary>Un articol sau o varianta cu codul NC8 de revizuit: lipsa (stocabil), scos din nomenclator sau necunoscut.</summary>
public sealed record CnReviewRowDto(int ItemId, int? VariantId, string ItemCode, string? VariantCode, string Name, string? CnCode, byte Reason,
    string? ProposedCodes);

public interface ITradeNomenclatureStore
{
    Task<IReadOnlyList<CnCodeDto>> SearchCnAsync(string? query, string? parentKey, bool onlyNc8, int top, CancellationToken ct);

    Task<IReadOnlyList<CnCodeVersionDto>> GetCnHistoryAsync(string key, CancellationToken ct);

    Task<TradeNomenclaturesDto> GetTradeNomenclaturesAsync(CancellationToken ct);

    Task SaveDeliveryTermFlagsAsync(string code, bool mainCarriage, bool insurance, int userId, CancellationToken ct);

    Task<IReadOnlyList<InsCnRow>> ListActiveCnAsync(CancellationToken ct);

    Task<int> CreateImportBatchAsync(short year, byte sourceKind, string fileName, string nomenclatures, IReadOnlyList<NomenclatureProposal> lines, int userId,
        CancellationToken ct);

    Task<NomenclatureImportBatchDto?> GetImportBatchAsync(int batchId, CancellationToken ct);

    Task<int> DecideImportLinesAsync(DecideNomenclatureImport request, int userId, CancellationToken ct);

    Task ApplyImportAsync(int batchId, int userId, CancellationToken ct);

    /// <summary>Schimba codul si intoarce articolul variantei.</summary>
    Task<int> SetVariantCnCodeAsync(int variantId, string? cnCode, int userId, CancellationToken ct);

    Task<IReadOnlyList<CnReviewRowDto>> ListCnReviewAsync(int userId, int companyId, CancellationToken ct);
}

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record SearchCnCodes(string? Query, string? ParentKey, bool OnlyNc8 = false, int Top = 100) : IQuery<IReadOnlyList<CnCodeDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetCnCodeHistory(string Key) : IQuery<IReadOnlyList<CnCodeVersionDto>>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record GetTradeNomenclatures : IQuery<TradeNomenclaturesDto>;

/// <summary>Marcajele ERP-ului pe un termen de livrare (transportul principal si asigurarea in pretul furnizorului); importul nu le atinge.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CnNomenclatureManage)]
[Audited("Core.DeliveryTerm.Save")]
public sealed record SaveDeliveryTermFlags(string Code, bool MainCarriagePaidBySeller, bool InsurancePaidBySeller) : ICommand<int>;

/// <summary>Pasii 1 si 2 ai importului: citirea fisierului (Base64) si propunerile, scrise intr-un lot; nomenclatoarele nu se ating.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CnNomenclatureManage)]
[Audited("Core.NomenclatureImport.Analyze")]
public sealed record AnalyzeNomenclatureImport(short Year, string FileName, string FileBase64, IReadOnlyList<string> Nomenclatures) : ICommand<NomenclatureImportBatchDto>;

[Module("Core")]
[RequiresPermission(CorePermissions.CnNomenclatureManage)]
public sealed record GetNomenclatureImport(int BatchId) : IQuery<NomenclatureImportBatchDto>;

/// <summary>
/// Decizia pe o propunere (LineId) sau pe un grup (Nomenclature + ChangeKind, LineId null). Decision 1 accepta, 2 respinge (cu motiv).
/// La un cod NC8 eliminat: ReplacementCode = inlocuitorul ales; ReviewItems = articolele raman in „Coduri NC8 de revizuit”.
/// </summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CnNomenclatureManage)]
[Audited("Core.NomenclatureImport.Decide")]
public sealed record DecideNomenclatureImport(int BatchId, int? LineId, string? Nomenclature, byte? ChangeKind, byte Decision, string? Reason,
    string? ReplacementCode, bool ReviewItems) : ICommand<int>;

/// <summary>Pasul 3: doar propunerile acceptate, intr-o singura tranzactie; respinsele raman in lot pentru audit (50050).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CnNomenclatureManage)]
[Audited("Core.NomenclatureImport.Apply")]
public sealed record ApplyNomenclatureImport(int BatchId) : ICommand<NomenclatureImportBatchDto>;

/// <summary>Codul NC8 propriu al unei variante (gol = codul articolului); doar coduri NC8 valabile (50051).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.ItemManage)]
[Audited("Core.ItemVariant.SetCnCode")]
public sealed record SetItemVariantCnCode(int VariantId, string? CnCode) : ICommand<int>;

[Module("Core")]
[RequiresPermission(CorePermissions.ItemView)]
public sealed record ListCnCodesToReview : IQuery<IReadOnlyList<CnReviewRowDto>>;

internal sealed class SearchCnCodesHandler(ITradeNomenclatureStore store) : IQueryHandler<SearchCnCodes, IReadOnlyList<CnCodeDto>>
{
    public Task<IReadOnlyList<CnCodeDto>> Handle(SearchCnCodes request, CancellationToken cancellationToken) =>
        store.SearchCnAsync(string.IsNullOrWhiteSpace(request.Query) ? null : request.Query.Trim(), request.ParentKey, request.OnlyNc8,
            Math.Clamp(request.Top, 1, 500), cancellationToken);
}

internal sealed class GetCnCodeHistoryHandler(ITradeNomenclatureStore store) : IQueryHandler<GetCnCodeHistory, IReadOnlyList<CnCodeVersionDto>>
{
    public Task<IReadOnlyList<CnCodeVersionDto>> Handle(GetCnCodeHistory request, CancellationToken cancellationToken) =>
        store.GetCnHistoryAsync(request.Key, cancellationToken);
}

internal sealed class GetTradeNomenclaturesHandler(ITradeNomenclatureStore store) : IQueryHandler<GetTradeNomenclatures, TradeNomenclaturesDto>
{
    public Task<TradeNomenclaturesDto> Handle(GetTradeNomenclatures request, CancellationToken cancellationToken) =>
        store.GetTradeNomenclaturesAsync(cancellationToken);
}

internal sealed class SaveDeliveryTermFlagsHandler(ITradeNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveDeliveryTermFlags, int>
{
    public async Task<int> Handle(SaveDeliveryTermFlags request, CancellationToken cancellationToken)
    {
        await store.SaveDeliveryTermFlagsAsync(request.Code.Trim().ToUpperInvariant(), request.MainCarriagePaidBySeller, request.InsurancePaidBySeller,
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.DeliveryTerm", null, new { request.Code, request.MainCarriagePaidBySeller, request.InsurancePaidBySeller });
        return 1;
    }
}

internal sealed class AnalyzeNomenclatureImportValidator : AbstractValidator<AnalyzeNomenclatureImport>
{
    public AnalyzeNomenclatureImportValidator()
    {
        RuleFor(x => x.Year).InclusiveBetween((short)2000, (short)2100).WithMessage("Anul nomenclatorului e între 2000 și 2100.");
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(260).WithMessage("Numele fișierului este obligatoriu.");
        RuleFor(x => x.FileBase64).NotEmpty().WithMessage("Fișierul este obligatoriu.");
        RuleFor(x => x.Nomenclatures).NotEmpty().WithMessage("Alegeți cel puțin un nomenclator.")
            .Must(n => n.All(TradeNomenclatureCodes.All.Contains)).WithMessage("Nomenclator necunoscut.");
    }
}

internal sealed class AnalyzeNomenclatureImportHandler(IInsNomenclatureReader reader, ITradeNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<AnalyzeNomenclatureImport, NomenclatureImportBatchDto>
{
    private const int MaxFileBytes = 10 * 1024 * 1024;

    public async Task<NomenclatureImportBatchDto> Handle(AnalyzeNomenclatureImport request, CancellationToken cancellationToken)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(request.FileBase64);
        }
        catch (FormatException)
        {
            throw TradeNomenclatureCodes.InvalidFile("Conținutul fișierului nu e Base64 valid.");
        }

        if (bytes.Length > MaxFileBytes)
        {
            throw TradeNomenclatureCodes.InvalidFile("Fișierul depășește 10 MB.");
        }

        using var stream = new MemoryStream(bytes);
        var file = reader.Read(request.FileName, stream, request.Year, request.Nomenclatures);
        var proposals = new List<NomenclatureProposal>();
        if (file.CnCodes is { } cn)
        {
            proposals.AddRange(NomenclatureComparer.CompareCn(await store.ListActiveCnAsync(cancellationToken).ConfigureAwait(false), cn));
        }

        if (file.DeliveryTerms is not null || file.TransactionNatures is not null || file.TransportModes is not null)
        {
            var current = await store.GetTradeNomenclaturesAsync(cancellationToken).ConfigureAwait(false);
            if (file.DeliveryTerms is { } dt)
            {
                proposals.AddRange(NomenclatureComparer.CompareSimple(TradeNomenclatureCodes.DeliveryTerm,
                    [.. current.DeliveryTerms.Where(t => t.IsActive).Select(t => new InsSimpleRow(t.Code, null, t.NameRo, t.NameEn))], dt));
            }

            if (file.TransactionNatures is { } tn)
            {
                proposals.AddRange(NomenclatureComparer.CompareSimple(TradeNomenclatureCodes.TransactionNature,
                    [.. current.TransactionNatures.Where(t => t.IsActive).Select(t => new InsSimpleRow(t.Code, t.ParentCode, t.NameRo, t.NameEn))], tn));
            }

            if (file.TransportModes is { } tm)
            {
                proposals.AddRange(NomenclatureComparer.CompareSimple(TradeNomenclatureCodes.TransportMode,
                    [.. current.TransportModes.Where(t => t.IsActive).Select(t => new InsSimpleRow(t.Code, null, t.NameRo, t.NameEn))], tm));
            }
        }

        var included = string.Join(',', TradeNomenclatureCodes.All.Where(request.Nomenclatures.Contains));
        var id = await store.CreateImportBatchAsync(file.Year, file.SourceKind, request.FileName.Trim(), included, proposals, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Core.NomenclatureImport", id, new { request.Year, request.FileName, included, Proposals = proposals.Count });
        return (await store.GetImportBatchAsync(id, cancellationToken).ConfigureAwait(false))!;
    }
}

internal sealed class GetNomenclatureImportHandler(ITradeNomenclatureStore store) : IQueryHandler<GetNomenclatureImport, NomenclatureImportBatchDto>
{
    public async Task<NomenclatureImportBatchDto> Handle(GetNomenclatureImport request, CancellationToken cancellationToken) =>
        await store.GetImportBatchAsync(request.BatchId, cancellationToken).ConfigureAwait(false)
        ?? throw ErpException.NotFound("CORE_ENTITY_NOT_FOUND", "Lotul de import nu există.");
}

internal sealed class DecideNomenclatureImportValidator : AbstractValidator<DecideNomenclatureImport>
{
    public DecideNomenclatureImportValidator()
    {
        RuleFor(x => x.Decision).InclusiveBetween((byte)1, (byte)2).WithMessage("Decizia este „acceptă” sau „respinge”.");
        RuleFor(x => x.Reason).NotEmpty().When(x => x.Decision == 2).WithMessage("Motivul respingerii este obligatoriu.");
        RuleFor(x => x.Reason).MaximumLength(500);
        RuleFor(x => x).Must(x => x.LineId is not null || x.Nomenclature is not null).WithMessage("Alegeți o propunere sau un grup.")
            .OverridePropertyName("LineId");
        RuleFor(x => x.ReplacementCode).Matches("^[0-9]{8}$").When(x => x.ReplacementCode is not null).WithMessage("Înlocuitorul e un cod NC8 de 8 cifre.");
    }
}

internal sealed class DecideNomenclatureImportHandler(ITradeNomenclatureStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DecideNomenclatureImport, int>
{
    public async Task<int> Handle(DecideNomenclatureImport request, CancellationToken cancellationToken)
    {
        var count = await store.DecideImportLinesAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.NomenclatureImport", request.BatchId, new { request.LineId, request.Nomenclature, request.ChangeKind, request.Decision,
            request.Reason, request.ReplacementCode, request.ReviewItems, Count = count });
        return count;
    }
}

internal sealed class ApplyNomenclatureImportHandler(ITradeNomenclatureStore store, IItemStore items, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<ApplyNomenclatureImport, NomenclatureImportBatchDto>
{
    public async Task<NomenclatureImportBatchDto> Handle(ApplyNomenclatureImport request, CancellationToken cancellationToken)
    {
        // Codurile inlocuite pe articole si variante (cele acceptate cu inlocuitor) publica CodNcArticolModificat cu sursa Import (N5.2).
        var cnCodes = await CnCodeChanges.ForAllAsync(items, cancellationToken).ConfigureAwait(false);
        await store.ApplyImportAsync(request.BatchId, context.UserId, cancellationToken).ConfigureAwait(false);
        await cnCodes.PublishAsync(outbox, CnCodeChangeSources.Import, context.CompanyId, cancellationToken).ConfigureAwait(false);
        var batch = (await store.GetImportBatchAsync(request.BatchId, cancellationToken).ConfigureAwait(false))!;
        var accepted = batch.Lines.Count(l => l.Decision == 1);
        audit.Describe("Core.NomenclatureImport", request.BatchId, new { Applied = accepted });
        return batch;
    }
}

internal sealed class SetItemVariantCnCodeValidator : AbstractValidator<SetItemVariantCnCode>
{
    public SetItemVariantCnCodeValidator() =>
        RuleFor(x => x.CnCode).Must(c => c is null || c.Replace(" ", string.Empty, StringComparison.Ordinal).Length == 8
                && c.Replace(" ", string.Empty, StringComparison.Ordinal).All(char.IsAsciiDigit))
            .WithMessage("Codul NC8 are 8 cifre.");
}

internal sealed class SetItemVariantCnCodeHandler(ITradeNomenclatureStore store, IItemStore items, IOwnerAccess owners, ICurrentContext context, IAuditScope audit,
    IOutbox outbox)
    : ICommandHandler<SetItemVariantCnCode, int>
{
    public async Task<int> Handle(SetItemVariantCnCode request, CancellationToken cancellationToken)
    {
        var code = string.IsNullOrWhiteSpace(request.CnCode) ? null : request.CnCode.Replace(" ", string.Empty, StringComparison.Ordinal);
        // Proprietarul articolului (3.4) se verifica dupa ce procedura afla articolul variantei; refuzul anuleaza tranzactia comenzii.
        var cnCodes = await CnCodeChanges.ForVariantAsync(items, request.VariantId, cancellationToken).ConfigureAwait(false);
        var itemId = await store.SetVariantCnCodeAsync(request.VariantId, code, context.UserId, cancellationToken).ConfigureAwait(false);
        await owners.EnsureManageAsync(OwnedEntities.Item, itemId, null, CorePermissions.ItemManage, cancellationToken).ConfigureAwait(false);
        await cnCodes.PublishAsync(outbox, CnCodeChangeSources.Item, context.CompanyId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.ItemVariant", request.VariantId, new { CnCode = code });
        return 1;
    }
}

internal sealed class ListCnCodesToReviewHandler(ITradeNomenclatureStore store, ICurrentContext context)
    : IQueryHandler<ListCnCodesToReview, IReadOnlyList<CnReviewRowDto>>
{
    public Task<IReadOnlyList<CnReviewRowDto>> Handle(ListCnCodesToReview request, CancellationToken cancellationToken) =>
        store.ListCnReviewAsync(context.UserId, context.CompanyId, cancellationToken);
}
