using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Preluarea initiala a obiectelor de inventar in folosinta (02.15 M6 3.1; pasul M6.4): importul CSV intr-o ciorna OBF-INI si comparatia evidentei cu
// soldul 8035 din balanta (65790, confirmabila cu motivul la validare).

/// <summary>
/// Evidenta in folosinta (cu ciorna, daca e data) fata de soldul contului 8035 la data. Employees: cu analiticul pe persoana, persoanele cu diferenta
/// (EmployeeId null = fara persoana); fara analitic, null.
/// </summary>
public sealed record InUseOpeningCheckData(DateOnly Date, decimal Register, decimal Ledger, decimal Difference, bool Balanced,
    IReadOnlyList<InUseOpeningEmployeeData>? Employees = null);

/// <summary>Diferenta pe o persoana: evidenta, soldul analiticului 8035 al persoanei si diferenta.</summary>
public sealed record InUseOpeningEmployeeData(int? EmployeeId, decimal Register, decimal Ledger, decimal Difference);

/// <summary>Rezultatul importului: ciorna creata (numai fara erori), randurile, valoarea si erorile pe rand.</summary>
public sealed record InUseOpeningImportDto(long? Id, byte[]? RowVersion, int Rows, string Total, IReadOnlyList<string> Errors);

/// <summary>Un rand al preluarii; PlacedOn = data darii (coloana optionala DataDarii, ceruta de un client; plan 5.1), null = data documentului.</summary>
public sealed record InUseOpeningRow(int RowNumber, string ItemCode, string? EmployeeNo, string? LocationCode, string? CostCenterCode, decimal Quantity,
    decimal UnitValue, string? Notes, DateOnly? PlacedOn = null);

public sealed record InUseOpeningParse(IReadOnlyList<InUseOpeningRow> Rows, IReadOnlyList<string> Errors);

/// <summary>Fisierul preluarii initiale (pur): CSV UTF-8 cu separatorul „;” (sau „,” / tab), un rand pe pozitie, sumele romanesti sau cu punct.</summary>
public static class InUseOpeningImport
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public const int MaxRows = 1000;

    public const string Header = "CodArticol;Marca;Locatie;CentruCost;Cantitate;ValoareUnitara;Nota;DataDarii";

    /// <summary>Rolul contabil al obiectelor in folosinta (contul 8035, modelul ObiectInventarDatInFolosinta).</summary>
    public const string LedgerRole = "InventoryObjectInUse";

    public static InUseOpeningParse Parse(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var text = new UTF8Encoding(false).GetString(content).TrimStart('﻿');
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var separator = lines.FirstOrDefault(l => l.Trim().Length > 0) is { } first
            ? (first.Contains(';', StringComparison.Ordinal) ? ';' : first.Contains('\t', StringComparison.Ordinal) ? '\t' : ',')
            : ';';
        var rows = new List<InUseOpeningRow>();
        var errors = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim().Length == 0)
            {
                continue;
            }

            var cells = RevaluationImport.Split(lines[i], separator);
            var item = Cell(cells, 0);
            var row = i + 1;
            if (rows.Count == 0 && errors.Count == 0 && item.Equals("CodArticol", StringComparison.OrdinalIgnoreCase))
            {
                continue; // antetul
            }

            if (item.Length == 0)
            {
                errors.Add($"Rândul {row}: lipsește codul articolului.");
                continue;
            }

            var (employee, location, costCenter) = (Optional(cells, 1), Optional(cells, 2), Optional(cells, 3));
            if (employee is null && location is null)
            {
                errors.Add($"Rândul {row} ({item}): lipsesc marca persoanei și locația; completați cel puțin una.");
                continue;
            }

            if (!RevaluationImport.Amount(Cell(cells, 4), out var quantity) || quantity <= 0m)
            {
                errors.Add($"Rândul {row} ({item}): cantitatea lipsește sau nu este un număr pozitiv.");
                continue;
            }

            if (!RevaluationImport.Amount(Cell(cells, 5), out var unit) || unit < 0m || decimal.Round(unit, 6) != unit)
            {
                errors.Add($"Rândul {row} ({item}): valoarea unitară lipsește sau nu este o sumă pozitivă cu cel mult 6 zecimale.");
                continue;
            }

            var notes = Optional(cells, 6);
            if (notes is { Length: > 500 })
            {
                errors.Add($"Rândul {row} ({item}): nota are cel mult 500 de caractere.");
                continue;
            }

            DateOnly? placed = null;
            if (Optional(cells, 7) is { } day)
            {
                if (!DateOnly.TryParseExact(day, ["dd.MM.yyyy", "yyyy-MM-dd", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDay))
                {
                    errors.Add($"Rândul {row} ({item}): data dării „{day}” nu este o dată (zz.ll.aaaa).");
                    continue;
                }

                placed = parsedDay;
            }

            rows.Add(new InUseOpeningRow(row, item, employee, location, costCenter, quantity, unit, notes, placed));
        }

        if (rows.Count + errors.Count > MaxRows)
        {
            errors.Add($"Fișierul are cel mult {MaxRows} de rânduri; împărțiți preluarea în mai multe fișiere.");
        }

        return new InUseOpeningParse(rows, errors);
    }

    private static string Cell(IReadOnlyList<string> cells, int index) => index < cells.Count ? cells[index].Trim() : string.Empty;

    private static string? Optional(IReadOnlyList<string> cells, int index) => Cell(cells, index) is { Length: > 0 } value ? value : null;
}

/// <summary>
/// Comparatia preluarii initiale cu balanta (65790): evidenta (toate pozitiile la sfarsitul datei, plus ciorna data) fata de soldul debitor al
/// rolului InventoryObjectInUse (8035), citit prin Finante pe toate liniile contului (ISubledgerLedgerQuery.GetEmployeeBalancesAsync; 8035 nu are
/// gestiune). Cu analiticul pe persoana (InUsePersonAnalytics), si pe fiecare persoana (plan 5.1).
/// </summary>
public sealed class InUseOpeningCheck(IInUseIssueStore store, ISubledgerLedgerQuery ledger, IFixedAssetConfigurationStore configuration, ICurrentContext context)
{
    public async Task<InUseOpeningCheckData> CheckAsync(DateOnly date, IReadOnlyList<(int? EmployeeId, decimal Amount)> pending, CancellationToken ct)
    {
        var register = await store.SubledgerByEmployeeAsync(context.CompanyId, date, ct).ConfigureAwait(false);
        var balances = await ledger.GetEmployeeBalancesAsync(context.CompanyId, date, [InUseOpeningImport.LedgerRole], ct).ConfigureAwait(false);
        var byEmployee = (await configuration.GetSettingsAsync(context.CompanyId, ct).ConfigureAwait(false))?.InUsePersonAnalytics ?? false;
        return Compare(date, [.. register, .. pending], [.. balances.Select(b => (b.EmployeeId, b.Amount))], byEmployee);
    }

    /// <summary>Totalul si, cu analiticul pe persoana, diferentele pe persoana; echilibrat numai daca totalul si fiecare persoana sunt egale.</summary>
    public static InUseOpeningCheckData Compare(DateOnly date, IReadOnlyList<(int? EmployeeId, decimal Amount)> register,
        IReadOnlyList<(int? EmployeeId, decimal Amount)> ledger, bool byEmployee)
    {
        ArgumentNullException.ThrowIfNull(register);
        ArgumentNullException.ThrowIfNull(ledger);
        var total = register.Sum(r => r.Amount);
        var ledgerTotal = ledger.Sum(l => l.Amount);
        List<InUseOpeningEmployeeData>? employees = null;
        if (byEmployee)
        {
            employees = [.. register.Select(r => r.EmployeeId).Concat(ledger.Select(l => l.EmployeeId)).Distinct()
                .Select(e => (Employee: e, Register: register.Where(r => r.EmployeeId == e).Sum(r => r.Amount),
                    Ledger: ledger.Where(l => l.EmployeeId == e).Sum(l => l.Amount)))
                .Where(e => e.Register != e.Ledger)
                .OrderBy(e => e.Employee ?? 0)
                .Select(e => new InUseOpeningEmployeeData(e.Employee, e.Register, e.Ledger, e.Register - e.Ledger))];
        }

        return new InUseOpeningCheckData(date, total, ledgerTotal, total - ledgerTotal, total == ledgerTotal && (employees is null || employees.Count == 0),
            employees);
    }

    public static ErpException Mismatch(InUseOpeningCheckData check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var ro = CultureInfo.GetCultureInfo("ro-RO");
        return new ErpException(ErpErrorKind.Validation, InUseErrorCodes.OpeningMismatch,
            $"Obiectele în folosință ({check.Register.ToString("N2", ro)} lei) nu se potrivesc cu soldul 8035 din balanță "
            + $"({check.Ledger.ToString("N2", ro)} lei); diferența {check.Difference.ToString("N2", ro)} lei"
            + (check.Employees is { Count: > 0 } persons ? $", cu diferențe pe analiticul a {persons.Count} persoane" : string.Empty)
            + ". Confirmați preluarea cu motivul diferenței.");
    }
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseIssue)]
[Audited("FixedAssets.InUseIssue.Import")]
public sealed record ImportInUseOpening(int TransactionTypeId, DateOnly OpeningDate, string FileName, byte[] Content) : ICommand<InUseOpeningImportDto>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseOpeningCheck(DateOnly Date, long? IssueId = null) : IQuery<InUseOpeningCheckDto>;

internal sealed class ImportInUseOpeningValidator : AbstractValidator<ImportInUseOpening>
{
    public ImportInUseOpeningValidator()
    {
        RuleFor(x => x.TransactionTypeId).GreaterThan(0).WithName("transactionTypeId").WithMessage("Alegeți tranzacția de preluare inițială.");
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithName("file").WithMessage("Alegeți fișierul.");
        RuleFor(x => x.Content).Must(c => c is { Length: > 0 and <= InUseOpeningImport.MaxBytes }).WithName("file")
            .WithMessage("Fișierul este gol sau mai mare de 2 MB.");
    }
}

internal sealed class InUseOpeningHandlers(IInUseIssueStore store, IAssetOpeningStore keys, ITransactionTypeService transactions, InUseOpeningCheck check,
    IPrecisionService precision, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ImportInUseOpening, InUseOpeningImportDto>, IQueryHandler<GetInUseOpeningCheck, InUseOpeningCheckDto>
{
    public async Task<InUseOpeningImportDto> Handle(ImportInUseOpening request, CancellationToken cancellationToken)
    {
        var tx = await transactions.GetForCompanyAsync(request.TransactionTypeId, context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (tx.DocumentType != FixedAssetDocumentTypes.InUseIssue || tx.Behavior != InUseBehaviors.OpeningBalance)
        {
            throw InUseRules.Invalid($"Tranzacția {tx.Code} nu este o preluare inițială în folosință.");
        }

        var parsed = InUseOpeningImport.Parse(request.Content);
        var errors = parsed.Errors.ToList();
        var wanted = parsed.Rows.SelectMany(r => new (string Kind, string? Key)[] { ("OBI", r.ItemCode), ("EMP", r.EmployeeNo), ("LOC", r.LocationCode), ("CC", r.CostCenterCode) })
            .Where(k => k.Key is not null).Select(k => (k.Kind, k.Key!)).Distinct().ToList();
        var found = (await keys.ResolveAsync(context.CompanyId, wanted, cancellationToken).ConfigureAwait(false))
            .GroupBy(k => (k.Kind, k.Key.ToUpperInvariant())).ToDictionary(g => g.Key, g => g.First());
        var info = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        var lines = new List<InUseIssueLineRecord>(parsed.Rows.Count);
        foreach (var r in parsed.Rows)
        {
            int? Find(string kind, string? key, string label)
            {
                if (key is null)
                {
                    return null;
                }

                if (!found.TryGetValue((kind, key.ToUpperInvariant()), out var k) || k.Ambiguous)
                {
                    errors.Add($"Rândul {r.RowNumber} ({r.ItemCode}): {label} „{key}” nu există sau nu este activ{(k?.Ambiguous == true ? " (ambiguu)" : string.Empty)}.");
                    return -1;
                }

                return (int)k.Id;
            }

            var count = errors.Count;
            var item = Find("OBI", r.ItemCode, "articolul obiect de inventar");
            var employee = Find("EMP", r.EmployeeNo, "marca");
            var location = Find("LOC", r.LocationCode, "locația");
            var costCenter = Find("CC", r.CostCenterCode, "centrul de cost");
            if (errors.Count > count)
            {
                continue;
            }

            if (r.PlacedOn > request.OpeningDate)
            {
                errors.Add($"Rândul {r.RowNumber} ({r.ItemCode}): data dării {r.PlacedOn:dd.MM.yyyy} este după data preluării.");
                continue;
            }

            lines.Add(new InUseIssueLineRecord((short)(lines.Count + 1), null, item!.Value, null, r.Quantity, r.UnitValue,
                precision.RoundAmount(r.Quantity * r.UnitValue, info), employee, location, costCenter, r.Notes, r.PlacedOn));
        }

        var total = lines.Sum(l => l.Amount);
        if (errors.Count > 0 || lines.Count == 0)
        {
            if (lines.Count == 0 && errors.Count == 0)
            {
                errors.Add("Fișierul nu are nicio poziție.");
            }

            return new InUseOpeningImportDto(null, null, parsed.Rows.Count, FaAmounts.Money(total), errors);
        }

        var saved = await store.SaveAsync(new InUseIssueRecord(null, context.CompanyId, tx.Id, request.OpeningDate, null, null, PostsOffBalance: false,
            $"Import {request.FileName}", lines, null), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("FixedAssets.InUseIssue", saved.Id, new { Imported = request.FileName, request.OpeningDate, Lines = lines.Count, Value = total });
        return new InUseOpeningImportDto(saved.Id, saved.RowVersion, parsed.Rows.Count, FaAmounts.Money(total), []);
    }

    public async Task<InUseOpeningCheckDto> Handle(GetInUseOpeningCheck request, CancellationToken cancellationToken)
    {
        IReadOnlyList<(int? EmployeeId, decimal Amount)> pending = [];
        if (request.IssueId is { } id && await store.GetAsync(context.CompanyId, id, cancellationToken).ConfigureAwait(false) is { Status: 1 } draft)
        {
            pending = [.. draft.Lines.Select(l => (l.EmployeeId, l.Amount))];
        }

        return (await check.CheckAsync(request.Date, pending, cancellationToken).ConfigureAwait(false)).ToDto();
    }
}

internal sealed class ValidateInUseIssueValidator : AbstractValidator<ValidateInUseIssue>
{
    public ValidateInUseIssueValidator() =>
        RuleFor(x => x.OpeningMismatchReason).MaximumLength(500).WithName("openingMismatchReason").WithMessage("Motivul are cel mult 500 de caractere.");
}
