using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Accounts;

namespace Erp.Finance.Application.Accounts;

/// <summary>
/// Foaia de import a regulilor de mapare (C1 3.5, 4.2): prioritatea, tipul sursei (Cont, Interval, Lista), sursa (cod, „6000-6999”, coduri separate prin „;”),
/// partea (Oricare, Debit, Credit), semnul soldului (Oricare, Debitor, Creditor), vigoarea si tintele „cod:procent” separate prin „;” (un cod singur
/// inseamna 100%). Conditiile pe partener, dimensiune, grupa de articole si moneda se pun din ecran.
/// </summary>
public static class MappingRuleSheet
{
    public const string SheetName = "Reguli de mapare";

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("Priority", "Prioritate", true, "10"),
        new("SourceKind", "Tip sursă", true, "Cont"),
        new("Source", "Sursă", true, "371"),
        new("Side", "Parte", false, "Oricare"),
        new("BalanceSign", "Semn sold", false, "Oricare"),
        new("ValidFrom", "Valabil de la", true, "2026-01-01"),
        new("ValidTo", "Valabil până la", false, string.Empty),
        new("Targets", "Ținte (cod:procent)", true, "1300"),
        new("Note", "Notă", false, "Stocuri"),
    ];

    public static readonly IReadOnlyList<SpreadsheetList> Lists =
    [
        new("Tip sursă", ["Cont", "Interval", "Listă"], ["SourceKind"]),
        new("Parte", ["Oricare", "Debit", "Credit"], ["Side"]),
        new("Semn sold", ["Oricare", "Debitor", "Creditor"], ["BalanceSign"]),
    ];
}

/// <summary>Sablonul Excel pentru importul regulilor de mapare.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
public sealed record GetMappingRuleImportTemplate : IQuery<DownloadedFile>;

internal sealed class GetMappingRuleImportTemplateHandler(ISpreadsheetFiles files) : IQueryHandler<GetMappingRuleImportTemplate, DownloadedFile>
{
    public Task<DownloadedFile> Handle(GetMappingRuleImportTemplate request, CancellationToken cancellationToken) =>
        Task.FromResult(new DownloadedFile("Reguli de mapare.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(MappingRuleSheet.SheetName, MappingRuleSheet.Columns, [MappingRuleSheet.Columns.Select(c => (string?)c.Example).ToList()],
                MappingRuleSheet.Lists)));
}

/// <summary>
/// Importa regulile de mapare ale unui plan alternativ din Excel (C1 4.2, 4.6): sursa se cauta in planul statutar, tintele in planul alternativ,
/// prioritatea trebuie sa fie libera (in plan si in fisier) si procentele tintelor sa faca 100. Randurile gresite se resping cu motiv (raport
/// descarcabil), celelalte se importa in ordinea prioritatii. Confirm = false doar verifica fisierul. Regulile se adauga; cele existente nu se modifica.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.MappingManage)]
[Audited("Fin.MappingRule.Import")]
public sealed record ImportMappingRulesFromExcel(int ChartId, string FileName, string FileBase64, bool Confirm) : ICommand<GlAccountImportDto>;

internal sealed class ImportMappingRulesFromExcelHandler(ISpreadsheetFiles files, IChartOfAccountsStore accounts, IAltMappingStore store, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<ImportMappingRulesFromExcel, GlAccountImportDto>
{
    private const int MaxFileBytes = 10 * 1024 * 1024;
    private const int MaxRows = 2000;

    public async Task<GlAccountImportDto> Handle(ImportMappingRulesFromExcel request, CancellationToken cancellationToken)
    {
        var chart = await store.GetChartAsync(request.ChartId, cancellationToken).ConfigureAwait(false);
        if (chart is not { Kind: 2 })
        {
            throw new ErpException(ErpErrorKind.Forbidden, "FIN_CHART_STATUTORY_READONLY", "Regulile de mapare sunt ale unui plan alternativ.");
        }

        byte[] content;
        try
        {
            content = Convert.FromBase64String(request.FileBase64);
        }
        catch (FormatException)
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["file"] = ["Fișierul nu a putut fi citit."] });
        }

        if (content.Length > MaxFileBytes)
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["file"] = ["Fișierul depășește 10 MB."] });
        }

        var rows = files.Read(MappingRuleSheet.SheetName, MappingRuleSheet.Columns, content);
        if (rows.Count > MaxRows)
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["file"] = [$"Fișierul are cel mult {MaxRows} de rânduri."] });
        }

        var statutory = (await accounts.ChartsAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.Kind == 1);
        var sourceAccounts = statutory is null ? new Dictionary<string, int>(StringComparer.Ordinal)
            : (await accounts.AccountsAsync(statutory.Id, context.CompanyId, true, cancellationToken).ConfigureAwait(false))
                .ToDictionary(a => a.Code.ToUpperInvariant(), a => a.Id, StringComparer.Ordinal);
        var targetAccounts = (await accounts.AccountsAsync(request.ChartId, context.CompanyId, true, cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => a.Code.ToUpperInvariant(), a => a.Id, StringComparer.Ordinal);
        var usedPriorities = (await store.RulesAsync(request.ChartId, cancellationToken).ConfigureAwait(false)).Select(r => r.Priority).ToHashSet();

        var errors = new List<GlAccountImportIssueDto>();
        var errorRows = new List<(IReadOnlyList<string?> Values, string Message)>();
        var valid = new List<(int Row, string Code, MappingRuleRecord Rule)>();
        var seen = new HashSet<int>();
        foreach (var row in rows)
        {
            var (rule, problem) = Parse(row.Values, request.ChartId, sourceAccounts, targetAccounts);
            var label = (row.Values[0] ?? string.Empty).Trim();
            if (problem is null && rule is not null)
            {
                if (usedPriorities.Contains(rule.Priority))
                {
                    problem = $"Prioritatea {rule.Priority} există deja în plan.";
                }
                else if (!seen.Add(rule.Priority))
                {
                    problem = $"Prioritatea {rule.Priority} apare de mai multe ori în fișier.";
                }
            }

            if (problem is not null || rule is null)
            {
                errors.Add(new GlAccountImportIssueDto(row.RowNumber, label, problem ?? "Rând invalid."));
                errorRows.Add((row.Values, problem ?? "Rând invalid."));
            }
            else
            {
                valid.Add((row.RowNumber, label, rule));
            }
        }

        var imported = 0;
        if (request.Confirm)
        {
            foreach (var (_, _, rule) in valid.OrderBy(v => v.Rule.Priority))
            {
                await store.SaveRuleAsync(rule, context.UserId, cancellationToken).ConfigureAwait(false);
                imported++;
            }

            audit.Describe("Fin.MappingRule", request.ChartId, new { request.FileName, Rows = rows.Count, Imported = imported, Errors = errors.Count });
        }

        var errorFile = errorRows.Count == 0 ? null : new DownloadedFile("Erori reguli de mapare.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(MappingRuleSheet.SheetName, MappingRuleSheet.Columns, [.. errorRows.Select(r => r.Values)], MappingRuleSheet.Lists,
                [.. errorRows.Select(r => r.Message)]));
        return new GlAccountImportDto(rows.Count, valid.Count, 0, errors.Count, imported, [.. errors.OrderBy(e => e.Row)], [], errorFile);
    }

    private static (MappingRuleRecord? Rule, string? Problem) Parse(IReadOnlyList<string?> v, int chartId, IReadOnlyDictionary<string, int> sources,
        IReadOnlyDictionary<string, int> targets)
    {
        static string Cell(IReadOnlyList<string?> values, int i) => (values[i] ?? string.Empty).Trim();
        if (!int.TryParse(Cell(v, 0), NumberStyles.None, CultureInfo.InvariantCulture, out var priority) || priority <= 0)
        {
            return (null, "Prioritatea este un număr întreg pozitiv.");
        }

        var kindText = Cell(v, 1).ToUpperInvariant();
        var kind = (byte)(kindText switch { "CONT" => 1, "INTERVAL" => 2, "LISTĂ" or "LISTA" => 3, _ => 0 });
        if (kind == 0)
        {
            return (null, "Tipul sursei este Cont, Interval sau Listă.");
        }

        var side = (byte)(Cell(v, 3).ToUpperInvariant() switch { "" or "ORICARE" => 0, "DEBIT" => 1, "CREDIT" => 2, _ => 255 });
        if (side == 255)
        {
            return (null, "Partea este Oricare, Debit sau Credit.");
        }

        var sign = (byte)(Cell(v, 4).ToUpperInvariant() switch { "" or "ORICARE" => 0, "DEBITOR" => 1, "CREDITOR" => 2, _ => 255 });
        if (sign == 255)
        {
            return (null, "Semnul soldului este Oricare, Debitor sau Creditor.");
        }

        if (sign != 0 && side != 0)
        {
            return (null, "O regulă pe semnul soldului nu are condiții de linie (parte).");
        }

        var source = Cell(v, 2);
        int? sourceAccountId = null;
        string? from = null;
        string? to = null;
        List<int> list = [];
        switch (kind)
        {
            case 1:
                if (!sources.TryGetValue(source.ToUpperInvariant(), out var one))
                {
                    return (null, $"Contul sursă {source} nu există în planul statutar.");
                }

                sourceAccountId = one;
                break;
            case 2:
                var ends = source.Split('-', 2, StringSplitOptions.TrimEntries);
                if (ends.Length != 2 || !IsCode(ends[0]) || !IsCode(ends[1]))
                {
                    return (null, "Intervalul are forma 6000-6999 (simboluri de cont de până la 6 cifre).");
                }

                (from, to) = (MappingRules.Normalize(ends[0]), MappingRules.Normalize(ends[1]));
                if (string.CompareOrdinal(from, to) > 0)
                {
                    return (null, "Sfârșitul intervalului e înaintea începutului.");
                }

                break;
            default:
                foreach (var code in source.Split([';', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!sources.TryGetValue(code.ToUpperInvariant(), out var id))
                    {
                        return (null, $"Contul sursă {code} nu există în planul statutar.");
                    }

                    if (!list.Contains(id))
                    {
                        list.Add(id);
                    }
                }

                if (list.Count == 0)
                {
                    return (null, "Lista conturilor sursă e goală.");
                }

                break;
        }

        if (!TryDate(Cell(v, 5), out var validFrom))
        {
            return (null, "Data „Valabil de la” are forma 2026-01-01 sau 01.01.2026.");
        }

        DateOnly? validTo = null;
        if (Cell(v, 6).Length > 0)
        {
            if (!TryDate(Cell(v, 6), out var end))
            {
                return (null, "Data „Valabil până la” are forma 2026-12-31 sau 31.12.2026.");
            }

            if (end < validFrom)
            {
                return (null, "„Valabil până la” e înaintea datei de început.");
            }

            validTo = end;
        }

        var parsedTargets = new List<(int AccountId, decimal Percent)>();
        var parts = Cell(v, 7).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return (null, "Alegeți cel puțin un cont țintă.");
        }

        foreach (var part in parts)
        {
            var pair = part.Split(':', 2, StringSplitOptions.TrimEntries);
            if (!targets.TryGetValue(pair[0].ToUpperInvariant(), out var targetId))
            {
                return (null, $"Contul țintă {pair[0]} nu există în planul alternativ.");
            }

            var percent = pair.Length == 1 ? 100m : Money.ParseOptional(pair[1].Replace(',', '.')) ?? 0m;
            if (percent is <= 0 or > 100)
            {
                return (null, $"Procentul țintei {pair[0]} e între 0 și 100.");
            }

            parsedTargets.Add((targetId, percent));
        }

        if (parsedTargets.Sum(t => t.Percent) != 100m || parsedTargets.Select(t => t.AccountId).Distinct().Count() != parsedTargets.Count)
        {
            return (null, "Țintele au conturi diferite, iar procentele lor fac 100.");
        }

        var note = Cell(v, 8);
        if (note.Length > 500)
        {
            return (null, "Nota are cel mult 500 de caractere.");
        }

        return (new MappingRuleRecord(null, chartId, priority, kind, sourceAccountId, from, to, list, null, side, null, null, null, null, 0, null, null, null, sign,
            validFrom, validTo, true, note.Length == 0 ? null : note, parsedTargets, null), null);
    }

    private static bool IsCode(string value) => value.Length is >= 1 and <= 6 && value.All(char.IsAsciiDigit);

    private static bool TryDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
