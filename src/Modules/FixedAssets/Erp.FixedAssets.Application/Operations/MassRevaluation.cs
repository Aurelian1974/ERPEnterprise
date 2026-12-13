using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Operations;

// Reevaluarea in masa (02.15 M4 3.2, 4.5; MVM-REVM; macheta m4-05; pasul M4.5): ciorna cu fisele unui filtru (grupa, loc, gestiune), importul CSV din
// raportul evaluatorului (NrInventar;ValoareJusta;DurataRamasa;Nota; sau aceleasi coloane in prima foaie a unui .xlsx, D5) care completeaza liniile, previzualizarea efectului si a notei pe grupa, apoi
// validarea obisnuita a reevaluarii (M4.4), numai cu documentul intreg.

/// <summary>O fisa a filtrului (fa.usp_AssetValueChange_RevaluationCandidates).</summary>
public sealed record RevaluationCandidate(long AssetId, string InventoryNumber, string Name);

/// <summary>Un rand al importului: numarul de inventar, valoarea justa, durata ramasa (optionala) si nota (optionala).</summary>
public sealed record RevaluationImportRow(int RowNumber, string InventoryNumber, decimal FairValue, short? RemainingLifeMonths, string? Notes);

/// <summary>Randurile citite si erorile, pe rand (numerotarea fisierului, cu antetul).</summary>
public sealed record RevaluationImportParse(IReadOnlyList<RevaluationImportRow> Rows, IReadOnlyList<string> Errors);

/// <summary>Citirea primei foi a unui fisier .xlsx ca randuri de texte, de la randul 1 (Infrastructure, ClosedXML); null daca fisierul nu se poate citi.</summary>
public interface IRevaluationSpreadsheet
{
    IReadOnlyList<IReadOnlyList<string>>? Read(byte[] content);
}

public sealed record RevaluationImportResultDto(long Id, byte[] RowVersion, int ImportedRows, int LinesWithoutValue);

/// <summary>Efectul pe BOOK al unei linii cu valoarea justa: diferenta fata de valoarea neta, partea pe rezerva si cea pe rezultat.</summary>
public sealed record RevaluationPreviewLineData(long LineId, long AssetId, string InventoryNumber, decimal NetValue, decimal FairValue, decimal Difference,
    decimal ReserveDelta, decimal Result);

/// <summary>Un rand al notei pe grupa: operatia, conturile grupei (orientative; nota reala o da modelul MijlocFixModificat) si suma.</summary>
public sealed record RevaluationNoteLineData(string AssetGroupCode, string Operation, string? DebitAccount, string? CreditAccount, decimal Amount, int Assets);

public sealed record RevaluationPreviewData(int Assets, int WithoutValue, decimal NetValue, decimal FairValue, int Increases, decimal IncreaseAmount,
    int Decreases, decimal DecreaseAmount, IReadOnlyList<RevaluationPreviewLineData> Lines, IReadOnlyList<RevaluationNoteLineData> Note);

/// <summary>Ciorna MVM-REVM cu fisele filtrului, fara valori (vin din import sau se introduc pe linie).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.ValueChangeCreate)]
[Audited("FixedAssets.AssetValueChange.Create")]
public sealed record CreateMassRevaluation(int TransactionTypeId, DateOnly DocumentDate, DateOnly? EffectiveMonth, int? ReasonId, string? Notes,
    int? AssetGroupId, int? LocationId, int? CustodyId, string? ClassificationCode = null) : ICommand<SavedAssetValueChange>;

/// <summary>
/// Importa raportul evaluatorului in ciorna MVM-REVM: fiecare rand completeaza linia fisei lui; un numar de inventar care nu e in document (inexistent sau
/// in afara filtrului) da 65431, o valoare gresita 65406, si atunci nu se salveaza nimic.
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.RevaluationImport)]
[Audited("FixedAssets.Revaluation.Import")]
public sealed record ImportRevaluationReport(long Id, string FileName, byte[] Content, byte[] RowVersion) : ICommand<RevaluationImportResultDto>;

/// <summary>Previzualizarea reevaluarii (ciorna): efectul pe fiecare fisa cu valoare justa si nota pe grupa, cu rotunjirea firmei.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetRevaluationPreview(long Id) : IQuery<RevaluationPreviewDto>;

internal sealed class CreateMassRevaluationValidator : AbstractValidator<CreateMassRevaluation>
{
    public CreateMassRevaluationValidator()
    {
        RuleFor(x => x.Notes).MaximumLength(1000).WithName("notes").WithMessage("Observațiile au cel mult 1000 de caractere.");
        RuleFor(x => x.ClassificationCode).MaximumLength(20).WithName("classificationCode").WithMessage("Codul clasei are cel mult 20 de caractere.");
    }
}

internal sealed class ImportRevaluationReportValidator : AbstractValidator<ImportRevaluationReport>
{
    public ImportRevaluationReportValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithName("file").WithMessage("Alegeți fișierul.");
        RuleFor(x => x.Content).Must(c => c is { Length: > 0 and <= RevaluationImport.MaxBytes }).WithName("file")
            .WithMessage("Fișierul este gol sau mai mare de 2 MB.");
    }
}

/// <summary>
/// Citirea raportului (pur): CSV cu separatorul ';' (sau ',' / tab, dupa antet) ori randurile foii Excel, cu aceleasi coloane; sumele in format romanesc
/// sau cu punct zecimal.
/// </summary>
public static class RevaluationImport
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public const string Header = "NrInventar;ValoareJusta;DurataRamasa;Nota";

    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public static RevaluationImportParse Parse(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var text = new UTF8Encoding(false).GetString(content).TrimStart('﻿');
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var separator = lines.FirstOrDefault(l => l.Trim().Length > 0) is { } first
            ? (first.Contains(';', StringComparison.Ordinal) ? ';' : first.Contains('\t', StringComparison.Ordinal) ? '\t' : ',')
            : ';';
        return ParseRows(lines.Select(l => (IReadOnlyList<string>)Split(l, separator)).ToList());
    }

    /// <summary>Un fisier .xlsx (arhiva zip: semnatura „PK\x03\x04”).</summary>
    public static bool IsXlsx(byte[] content) =>
        content is { Length: >= 4 } && content[0] == 0x50 && content[1] == 0x4B && content[2] == 0x03 && content[3] == 0x04;

    /// <summary>Randurile deja impartite pe celule (indicele + 1 = numarul randului din fisier); randurile goale se sar.</summary>
    public static RevaluationImportParse ParseRows(IReadOnlyList<IReadOnlyList<string>> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = new List<RevaluationImportRow>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lines.Count; i++)
        {
            var cells = lines[i];
            if (cells.All(c => c.Trim().Length == 0))
            {
                continue;
            }

            var number = cells[0].Trim();
            var row = i + 1;
            if (rows.Count == 0 && errors.Count == 0 && number.Equals("NrInventar", StringComparison.OrdinalIgnoreCase))
            {
                continue; // antetul
            }

            if (number.Length == 0)
            {
                errors.Add($"Rândul {row}: lipsește numărul de inventar.");
                continue;
            }

            if (!Amount(Cell(cells, 1), out var fair) || fair < 0m)
            {
                errors.Add($"Rândul {row} ({number}): valoarea justă lipsește sau nu este o sumă pozitivă.");
                continue;
            }

            short? life = null;
            var lifeText = Cell(cells, 2);
            if (lifeText.Length > 0)
            {
                if (!short.TryParse(lifeText, NumberStyles.None, CultureInfo.InvariantCulture, out var months) || months is < 1 or > 1200)
                {
                    errors.Add($"Rândul {row} ({number}): durata rămasă este un număr întreg de luni, între 1 și 1200.");
                    continue;
                }

                life = months;
            }

            var notes = Cell(cells, 3);
            if (notes.Length > 400)
            {
                errors.Add($"Rândul {row} ({number}): nota are cel mult 400 de caractere.");
                continue;
            }

            if (!seen.Add(number))
            {
                errors.Add($"Rândul {row}: fișa {number} apare de mai multe ori în fișier.");
                continue;
            }

            rows.Add(new RevaluationImportRow(row, number, fair, life, notes.Length == 0 ? null : notes));
        }

        return new RevaluationImportParse(rows, errors);
    }

    private static string Cell(IReadOnlyList<string> cells, int index) => index < cells.Count ? cells[index].Trim() : string.Empty;

    /// <summary>„1.080.000,00” sau „1080000,00” (romanesc), „1080000.00” (punct zecimal, fara separator de mii).</summary>
    internal static bool Amount(string text, out decimal value)
    {
        value = 0m;
        if (text.Length == 0)
        {
            return false;
        }

        var normalized = text.Replace(" ", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
        return normalized.Contains(',', StringComparison.Ordinal)
            ? decimal.TryParse(normalized, NumberStyles.Number, Romanian, out value)
            : normalized.Count(c => c == '.') <= 1 && decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    internal static List<string> Split(string line, char separator)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (c == separator && !quoted)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString());
        return cells;
    }
}

/// <summary>Previzualizarea (pura): efectele calculatorului pe BOOK, totalurile si nota pe grupa, cu conturile grupei pe fiecare operatie REV_*.</summary>
public static class RevaluationPreview
{
    public static RevaluationPreviewData Build(IReadOnlyList<RevaluationInputRow> rows, IReadOnlyList<RevaluationBookDelta> deltas, int lineCount)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(deltas);
        var book = rows.Where(r => r.BookCode == AssetBooks.Book).ToList();
        var deltaOf = deltas.Where(d => d.BookCode == AssetBooks.Book).ToDictionary(d => d.LineId);
        var lines = book.Select(r =>
        {
            var d = deltaOf[r.LineId];
            var net = r.GrossValue - r.AccumulatedDepreciation - r.Impairment;
            return new RevaluationPreviewLineData(r.LineId, r.AssetId, r.InventoryNumber, net, r.FairValue, r.FairValue - net, d.ReserveDelta, d.Result);
        }).ToList();

        var note = book
            .SelectMany(r => RevaluationCalculator.Components(deltaOf[r.LineId], r.AssetGroupId, r.AssetId, r.InventoryNumber, null, reversal: false)
                .Select(c => (Row: r, c.OperationTypeCode, c.AmountRon)))
            .GroupBy(x => (Group: x.Row.AssetGroupCode ?? string.Empty, Operation: x.OperationTypeCode ?? string.Empty))
            .OrderBy(g => g.Key.Group, StringComparer.Ordinal).ThenBy(g => Order(g.Key.Operation))
            .Select(g =>
            {
                var (debit, credit) = Accounts(g.First().Row, g.Key.Operation);
                return new RevaluationNoteLineData(g.Key.Group, g.Key.Operation, debit, credit, g.Sum(x => x.AmountRon), g.Select(x => x.Row.LineId).Distinct().Count());
            }).ToList();

        var increases = lines.Where(l => l.Difference > 0m).ToList();
        var decreases = lines.Where(l => l.Difference < 0m).ToList();
        return new RevaluationPreviewData(lineCount, lineCount - lines.Count, lines.Sum(l => l.NetValue), lines.Sum(l => l.FairValue), increases.Count,
            increases.Sum(l => l.Difference), decreases.Count, -decreases.Sum(l => l.Difference), lines, note);
    }

    private static readonly string[] Operations = ["REV_DEP_OFF", "REV_DEP_ON", "REV_IMP_OFF", "REV_RESERVE_UP", "REV_RESERVE_DOWN", "REV_GAIN", "REV_LOSS"];

    private static int Order(string operation) => Array.IndexOf(Operations, operation);

    private static (string? Debit, string? Credit) Accounts(RevaluationInputRow r, string operation) => operation switch
    {
        "REV_DEP_OFF" => (r.DepreciationAccountCode, r.AssetAccountCode),
        "REV_DEP_ON" => (r.AssetAccountCode, r.DepreciationAccountCode),
        "REV_IMP_OFF" => (r.ImpairmentAccountCode, r.AssetAccountCode),
        "REV_RESERVE_UP" => (r.AssetAccountCode, r.ReserveAccountCode),
        "REV_RESERVE_DOWN" => (r.ReserveAccountCode, r.AssetAccountCode),
        "REV_GAIN" => (r.AssetAccountCode, "7813"),
        "REV_LOSS" => ("6813", r.AssetAccountCode),
        _ => (null, null),
    };
}

internal sealed class MassRevaluationHandlers(IAssetValueChangeStore store, ITransactionTypeService transactions, IPrecisionService precision,
    ICurrentContext context, IAuditScope audit, IRevaluationSpreadsheet spreadsheet)
    : ICommandHandler<CreateMassRevaluation, SavedAssetValueChange>, ICommandHandler<ImportRevaluationReport, RevaluationImportResultDto>,
    IQueryHandler<GetRevaluationPreview, RevaluationPreviewDto>
{
    private const int MaxLines = 1000;

    public async Task<SavedAssetValueChange> Handle(CreateMassRevaluation request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetAsync(request.TransactionTypeId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.AssetValueChange || tx.Behavior != ValueChangeKinds.MassRevaluationBehavior)
        {
            throw ValueChangeRules.Invalid($"Tranzacția {tx.Code} nu este o reevaluare în masă.");
        }

        var classification = string.IsNullOrWhiteSpace(request.ClassificationCode) ? null : request.ClassificationCode.Trim();
        var candidates = await store.RevaluationCandidatesAsync(context.CompanyId, request.AssetGroupId, request.LocationId, request.CustodyId, classification,
            cancellationToken).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            throw ValueChangeRules.Invalid("Nicio fișă în funcțiune, în conservare sau amortizată complet nu se încadrează în filtru.");
        }

        if (candidates.Count > MaxLines)
        {
            throw ValueChangeRules.Invalid($"Filtrul are {candidates.Count} de fișe; un document are cel mult {MaxLines}. Restrângeți filtrul.");
        }

        var lines = candidates.Select((c, i) => new ValueChangeLineRecord((short)(i + 1), c.AssetId, null, null, null, false, null, null, null, null, null, null,
            null, null, null, null)).ToList();
        var saved = await store.SaveAsync(new AssetValueChangeRecord(null, context.CompanyId, tx.Id, ValueChangeKinds.Revaluation, request.DocumentDate,
            ValueChangeRules.EffectiveMonth(request.DocumentDate, request.EffectiveMonth), request.ReasonId, null, ValueChangeRules.Text(request.Notes), lines, null),
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", saved.Id, new
        {
            tx.Code, request.DocumentDate, request.AssetGroupId, request.LocationId, request.CustodyId, ClassificationCode = classification, Assets = lines.Count,
        });
        return saved;
    }

    public async Task<RevaluationImportResultDto> Handle(ImportRevaluationReport request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        if (document.Behavior != ValueChangeKinds.MassRevaluationBehavior)
        {
            throw ValueChangeRules.Invalid("Importul raportului se face pe o reevaluare în masă (MVM-REVM).");
        }

        if (document.Status != 1)
        {
            throw new ErpException(ErpErrorKind.Conflict, OperationErrorCodes.Status, "Importul se face numai pe ciornă.");
        }

        var parsed = RevaluationImport.IsXlsx(request.Content)
            ? RevaluationImport.ParseRows(spreadsheet.Read(request.Content) ?? throw ValueChangeRules.Invalid("Fișierul Excel nu se poate citi."))
            : RevaluationImport.Parse(request.Content);
        var byNumber = document.Lines.ToDictionary(l => l.InventoryNumber, StringComparer.OrdinalIgnoreCase);
        var unknown = parsed.Rows.Where(r => !byNumber.ContainsKey(r.InventoryNumber))
            .Select(r => $"Rândul {r.RowNumber}: fișa {r.InventoryNumber} nu există sau nu e în filtrul documentului.").ToList();
        if (unknown.Count > 0 || parsed.Errors.Count > 0)
        {
            var all = parsed.Errors.Concat(unknown).ToList();
            var message = "Importul nu s-a făcut: " + string.Join(" ", all.Take(10)) + (all.Count > 10 ? $" (încă {all.Count - 10} erori)" : string.Empty);
            throw new ErpException(ErpErrorKind.Validation, unknown.Count > 0 ? RevaluationErrorCodes.ImportUnknownAsset : OperationErrorCodes.Invalid, message);
        }

        if (parsed.Rows.Count == 0)
        {
            throw ValueChangeRules.Invalid($"Fișierul nu are rânduri. Formatul (CSV sau prima foaie Excel): {RevaluationImport.Header}.");
        }

        var imported = parsed.Rows.ToDictionary(r => r.InventoryNumber, StringComparer.OrdinalIgnoreCase);
        var lines = document.Lines.Select((l, i) =>
        {
            var row = imported.GetValueOrDefault(l.InventoryNumber);
            return new ValueChangeLineRecord((short)(i + 1), l.AssetId, null, null, row is null ? l.RemainingLifeMonths : row.RemainingLifeMonths, false, null,
                null, null, null, null, null, null, null, row is null ? l.Notes : row.Notes, row?.FairValue ?? l.RecoverableValue);
        }).ToList();
        var saved = await store.SaveAsync(new AssetValueChangeRecord(document.Id, context.CompanyId, document.TransactionTypeId, document.ChangeKind,
            document.DocumentDate, document.EffectiveMonth, document.ReasonId, null, document.Notes, lines, request.RowVersion), context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("FixedAssets.AssetValueChange", document.Id, new { Imported = parsed.Rows.Count, request.FileName });
        return new RevaluationImportResultDto(saved.Id, saved.RowVersion, parsed.Rows.Count, lines.Count(l => l.RecoverableValue is null));
    }

    public async Task<RevaluationPreviewDto> Handle(GetRevaluationPreview request, CancellationToken cancellationToken)
    {
        var document = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw ValueChangeRules.NotFound();
        if (document.ChangeKind != ValueChangeKinds.Revaluation)
        {
            throw ValueChangeRules.Invalid("Previzualizarea este pentru reevaluări.");
        }

        var (method, rows) = await store.RevaluationInputsAsync(context.CompanyId, document.Id, cancellationToken, preview: true).ConfigureAwait(false);
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var deltas = rows.Select(r => RevaluationCalculator.Compute(r, method, v => precision.RoundAmount(v, info))).ToList();
        return RevaluationPreview.Build(rows, deltas, document.Lines.Count).ToDto();
    }
}

public static class RevaluationErrorCodes
{
    public const string ImportUnknownAsset = "FA_REVALUATION_IMPORT_UNKNOWN_ASSET";
}
