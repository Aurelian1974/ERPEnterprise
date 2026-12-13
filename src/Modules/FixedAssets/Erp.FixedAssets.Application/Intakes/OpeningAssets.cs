using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Reporting;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Contracts;
using FluentValidation;

namespace Erp.FixedAssets.Application.Intakes;

// Preluarea initiala (02.15 M2 3.8, pasul M2.6; ecranul m2-07): fisele existente la implementare se importa din Excel in ciorne MFI-INI cu data de deschidere
// (ultima zi inaintea primei luni din ERP), cu numerele de inventar pastrate; verificarea OPENING_ASSETS compara totalurile pe cont cu balanta de deschidere.

/// <summary>Foaia de import „Mijloace fixe” (M2 3.8): coloanele sablonului, in ordinea din tabel.</summary>
public static class OpeningAssetSheet
{
    public const string SheetName = "Mijloace fixe";
    public const int MaxRows = 5000;

    /// <summary>Cel mult atatea fise intr-o ciorna MFI-INI; fisierul mare se imparte in mai multe ciorne (o fisa cu componentele ei ramane intr-una).</summary>
    public const int MaxLinesPerIntake = 500;

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("InventoryNumber", "Număr de inventar", true, "MF 000123"),
        new("Name", "Denumire", true, "Strung CNC"),
        new("Group", "Grupă (cod)", true, "ECHIP"),
        new("Classification", "Clasă HG 2139 (cod; obligatorie la corporale)", false, "2.1.28"),
        new("IntakeDate", "Data intrării", true, "2021-03-15"),
        new("CommissioningDate", "Data PIF", true, "2021-03-20"),
        new("BookValue", "Valoare de intrare contabilă", true, "120000.00"),
        new("TaxValue", "Valoare de intrare fiscală (implicit cea contabilă)", false, ""),
        new("BookDepreciation", "Amortizare cumulată contabilă", true, "60000.00"),
        new("BookMonths", "Luni amortizate contabil", true, "68"),
        new("TaxDepreciation", "Amortizare cumulată fiscală", true, "60000.00"),
        new("TaxMonths", "Luni amortizate fiscal", true, "68"),
        new("BookMethod", "Metodă contabilă (codul profilului)", true, "LIN"),
        new("BookLife", "Durată totală contabilă (luni)", true, "136"),
        new("TaxMethod", "Metodă fiscală (codul profilului)", true, "LIN"),
        new("TaxLife", "Durată totală fiscală (luni)", true, "136"),
        new("Reserve", "Rezervă din reevaluare", false, ""),
        new("Impairment", "Depreciere", false, ""),
        new("Location", "Locație (cod)", false, ""),
        new("Responsible", "Responsabil (marcă)", false, ""),
        new("CostCenter", "Centru de cost (cod)", false, ""),
        new("Serial", "Serie", false, ""),
        new("ManufactureYear", "An de fabricație", false, ""),
        new("Supplier", "Furnizor (cod sau cod fiscal)", false, ""),
        new("Parent", "Componentă a (numărul de inventar al fișei principale)", false, ""),
        new("Custody", "Gestiune (cod)", false, ""),
    ];

    /// <summary>O data scrisa ca in Excel (aaaa-ll-zz) sau romaneste (zz.ll.aaaa).</summary>
    public static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value?.Trim(), ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    /// <summary>O suma cu punct sau cu virgula zecimala („1.234,56” sau „1234.56”); gol = null.</summary>
    public static decimal? Amount(string? value)
    {
        var text = value?.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Contains(',', StringComparison.Ordinal))
        {
            text = text.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }

        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount : null;
    }

    public static int? Integer(string? value) =>
        int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n
        : Amount(value) is { } d && d == decimal.Truncate(d) && d is >= 0 and <= int.MaxValue ? (int)d : null;
}

/// <summary>Un rand respins: numarul randului din Excel, numarul de inventar, codul erorii (65104 = FA_INVENTORY_NUMBER_DUPLICATE) si motivul.</summary>
public sealed record OpeningAssetIssueDto(int Row, string? InventoryNumber, string Code, string Message);

/// <summary>
/// Rezultatul importului: randurile citite, valide, respinse si importate (0 la verificare), ciornele MFI-INI create si fisierul cu randurile respinse,
/// cu motivul, de corectat si de reimportat.
/// </summary>
public sealed record OpeningAssetImportDto(int TotalRows, int ValidRows, int ErrorRows, int ImportedRows, IReadOnlyList<OpeningAssetIssueDto> Errors,
    IReadOnlyList<long> IntakeIds, ExportedFile? ErrorFile);

/// <summary>Suma unei grupe pe un cont al verificarii.</summary>
public sealed record OpeningGroupAmountData(string AssetGroupCode, int AssetCount, decimal Amount);

/// <summary>
/// Un cont al verificarii OPENING_ASSETS. Kind: 1 valoarea de intrare (sold debitor), 2 amortizarea, 3 deprecierea, 4 rezerva din reevaluare (sold creditor).
/// AccountCode null: grupa nu are cont pentru o suma preluata. Difference = registru − balanta.
/// </summary>
public sealed record OpeningAccountCheckData(string? AccountCode, byte Kind, decimal RegisterAmount, decimal LedgerAmount, decimal Difference,
    IReadOnlyList<OpeningGroupAmountData> Groups);

/// <summary>Verificarea la data de deschidere: conturile, fisele preluate (din care ciorne) si daca totul e egal.</summary>
public sealed record OpeningAssetsCheckData(DateOnly OpeningDate, int AssetCount, int DraftCount, bool Balanced, IReadOnlyList<OpeningAccountCheckData> Accounts);

/// <summary>Totalurile preluarii pe grupa (fa.usp_AssetOpening_Totals).</summary>
public sealed record OpeningGroupTotals(int AssetGroupId, string AssetGroupCode, string AssetAccountCode, string? DepreciationAccountCode,
    string? ImpairmentAccountCode, string? RevaluationReserveAccountCode, int AssetCount, int DraftCount, decimal GrossValue, decimal Depreciation,
    decimal Impairment, decimal RevaluationReserve);

/// <summary>Datele clientului pe o linie a ciornei: numarul pastrat, data intrarii, data PIF si valorile pe regim.</summary>
public sealed record OpeningLineData(short LineNumber, string InventoryNumber, DateOnly IntakeDate, DateOnly CommissioningDate,
    IReadOnlyList<OpeningBookData> Books);

public sealed record OpeningBookData(string BookCode, decimal GrossValue, decimal Impairment, decimal RevaluationReserve);

/// <summary>O cheie gasita de fa.usp_AssetOpening_Resolve (Kind: LOC, EMP, CC, SUP, INV).</summary>
public sealed record OpeningKey(string Kind, string Key, long Id, bool Ambiguous);

/// <summary>Portul preluarii initiale (fa.usp_AssetOpening_*). Erorile SQL: 65104 numar existent, 65115 starea, 65116 date invalide.</summary>
public interface IAssetOpeningStore
{
    Task<IReadOnlyList<OpeningKey>> ResolveAsync(int companyId, IReadOnlyCollection<(string Kind, string Key)> keys, CancellationToken ct);

    Task<SavedIntake> ApplyAsync(int companyId, int userId, long intakeId, IReadOnlyList<OpeningLineData> lines, CancellationToken ct);

    Task<IReadOnlyList<OpeningGroupTotals>> TotalsAsync(int companyId, DateOnly openingDate, CancellationToken ct);
}

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.OpeningImport)]
public sealed record GetOpeningAssetTemplate : IQuery<ExportedFile>;

/// <summary>
/// Importa fisele din Excel (M2 3.8) in ciorne MFI-INI cu data de deschidere: fiecare rand se verifica (codurile, datele, sumele, numarul de inventar unic
/// in fisier si in firma, 65104, regulile intrarii), randurile gresite se resping cu motivul, celelalte se importa. Confirm = false doar verifica fisierul.
/// Rows (preluarea manuala, M2.7c): randurile introduse in ecran, cu valorile in ordinea coloanelor sablonului, in locul fisierului (FileBase64 gol).
/// </summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.OpeningImport)]
[Audited("FixedAssets.Opening.Import")]
public sealed record ImportOpeningAssets(DateOnly OpeningDate, string FileName, string FileBase64, bool Confirm,
    IReadOnlyList<IReadOnlyList<string?>>? Rows = null) : ICommand<OpeningAssetImportDto>;

/// <summary>Verificarea OPENING_ASSETS (M2 3.8; C3 concordante): totalurile preluarii pe cont fata de balanta la sfarsitul zilei de deschidere, pe grupe.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.OpeningImport)]
public sealed record GetOpeningAssetsCheck(DateOnly OpeningDate) : IQuery<OpeningAssetsCheckDto>;

internal sealed class ImportOpeningAssetsValidator : AbstractValidator<ImportOpeningAssets>
{
    public ImportOpeningAssetsValidator()
    {
        RuleFor(x => x.OpeningDate).Must(d => d.AddDays(1).Day == 1).WithName("openingDate")
            .WithMessage("Data de deschidere este ultima zi a lunii dinaintea primei luni gestionate în ERP.");
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(260).WithName("file").WithMessage("Alegeți fișierul.");
        RuleFor(x => x.FileBase64).NotEmpty().When(x => x.Rows is null).WithName("file").WithMessage("Alegeți fișierul.");
        RuleFor(x => x.Rows).Must(r => r!.Count is > 0 and <= OpeningAssetSheet.MaxRows).When(x => x.Rows is not null).WithName("rows")
            .WithMessage($"Introduceți între 1 și {OpeningAssetSheet.MaxRows} de rânduri.");
        RuleFor(x => x.Rows).Must(r => r!.All(v => v.Count <= OpeningAssetSheet.Columns.Count && v.All(c => c is null || c.Length <= 200)))
            .When(x => x.Rows is not null).WithName("rows").WithMessage("Un rând are prea multe valori sau o valoare prea lungă.");
    }
}

internal sealed class GetOpeningAssetsCheckValidator : AbstractValidator<GetOpeningAssetsCheck>
{
    public GetOpeningAssetsCheckValidator() =>
        RuleFor(x => x.OpeningDate).Must(d => d.AddDays(1).Day == 1).WithName("openingDate")
            .WithMessage("Data de deschidere este ultima zi a lunii dinaintea primei luni gestionate în ERP.");
}

internal sealed class GetOpeningAssetTemplateHandler(ISpreadsheetFiles files) : IQueryHandler<GetOpeningAssetTemplate, ExportedFile>
{
    public Task<ExportedFile> Handle(GetOpeningAssetTemplate request, CancellationToken cancellationToken) =>
        Task.FromResult(new ExportedFile("Mijloace fixe - preluare initiala.xlsx", OpeningAssetImport.Xlsx,
            files.Write(OpeningAssetSheet.SheetName, OpeningAssetSheet.Columns, [OpeningAssetSheet.Columns.Select(c => (string?)c.Example).ToList()], [])));
}

/// <summary>Un rand citit si verificat, gata de importat.</summary>
internal sealed record OpeningRow(int Row, string InventoryNumber, string? ParentNumber, AssetIntakeLineInput Line, DateOnly IntakeDate, DateOnly CommissioningDate,
    IReadOnlyList<OpeningBookData> Books, IReadOnlyList<AssetIntakeBookData> CheckBooks);

internal sealed class OpeningAssetImport(ISpreadsheetFiles files, IAssetOpeningStore openings, IAssetIntakeStore intakes, IFixedAssetConfigurationStore config,
    IntakeLineChecker checker, IntakeLineBuilder lineBuilder, ITransactionTypeService transactions, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<ImportOpeningAssets, OpeningAssetImportDto>
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaxFileBytes = 10 * 1024 * 1024;
    private const string Duplicate = "FA_INVENTORY_NUMBER_DUPLICATE";

    public async Task<OpeningAssetImportDto> Handle(ImportOpeningAssets request, CancellationToken cancellationToken)
    {
        var rows = request.Rows is { } typed ? Typed(typed) : Read(request.FileBase64);
        var groups = (await config.ListGroupsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false))
            .ToDictionary(g => g.Code.ToUpperInvariant(), StringComparer.Ordinal);
        var profiles = (await config.ListProfilesAsync(cancellationToken).ConfigureAwait(false)).Where(p => p.Id is not null && p.IsActive)
            .ToDictionary(p => p.Code.ToUpperInvariant(), StringComparer.Ordinal);
        var classes = (await config.ListClassificationsAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(c => c.Code.ToUpperInvariant(), StringComparer.Ordinal);
        var keys = await openings.ResolveAsync(context.CompanyId, Keys(rows), cancellationToken).ConfigureAwait(false);
        var found = keys.GroupBy(k => (k.Kind, k.Key.ToUpperInvariant())).ToDictionary(g => g.Key, g => g.First());
        var settings = await config.GetSettingsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var scope = await checker.BeginAsync(request.OpeningDate, settings, opening: true, cancellationToken).ConfigureAwait(false);
        var groupBooks = new Dictionary<int, AssetGroupEditDto>();

        var errors = new List<OpeningAssetIssueDto>();
        var errorRows = new List<(IReadOnlyList<string?> Values, string Message)>();
        var valid = new List<OpeningRow>();
        var inFile = rows.GroupBy(r => Text(r, 0)?.ToUpperInvariant() ?? string.Empty, StringComparer.Ordinal)
            .Where(g => g.Key.Length > 0 && g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            var (parsed, code, problem) = await ParseAsync(row, request.OpeningDate, groups, profiles, classes, found, inFile, groupBooks, settings, cancellationToken)
                .ConfigureAwait(false);
            if (parsed is not null)
            {
                try
                {
                    await checker.CheckAsync(scope, new IntakeCheckLine((short)Math.Min(row.RowNumber, short.MaxValue), parsed.Line.Name, 0, parsed.Line.AssetGroupId,
                        parsed.Line.ClassificationId, parsed.Line.IntakeValue, parsed.ParentNumber is null ? null : (short)1, parsed.Line.LocationId,
                        parsed.Line.ResponsibleEmployeeId, parsed.Line.SerialNumber, parsed.CheckBooks), cancellationToken).ConfigureAwait(false);
                }
                catch (ErpException ex)
                {
                    (parsed, code, problem) = (null, ex.Code, ex.Message);
                }
            }

            if (parsed is null)
            {
                errors.Add(new OpeningAssetIssueDto(row.RowNumber, Text(row, 0), code!, problem!));
                errorRows.Add((row.Values, problem!));
                continue;
            }

            valid.Add(parsed);
        }

        // Componentele cer fisa principala in acelasi fisier, valida si fara parinte la randul ei.
        var mains = valid.Where(v => v.ParentNumber is null).Select(v => v.InventoryNumber.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        foreach (var orphan in valid.Where(v => v.ParentNumber is { } p && !mains.Contains(p.ToUpperInvariant())).ToList())
        {
            const string message = "Fișa principală a componentei nu este în fișier, are erori sau este ea însăși componentă.";
            valid.Remove(orphan);
            errors.Add(new OpeningAssetIssueDto(orphan.Row, orphan.InventoryNumber, IntakeErrorCodes.IntakeInvalid, message));
            errorRows.Add((rows.First(r => r.RowNumber == orphan.Row).Values, message));
        }

        var intakeIds = new List<long>();
        if (request.Confirm && valid.Count > 0)
        {
            intakeIds = await ImportAsync(request.OpeningDate, request.FileName, valid, cancellationToken).ConfigureAwait(false);
            audit.Describe("FixedAssets.Opening", context.CompanyId, new
            {
                request.FileName, request.OpeningDate, Rows = rows.Count, Imported = valid.Count, Errors = errors.Count, Intakes = intakeIds,
            });
        }

        var errorFile = errorRows.Count == 0 ? null : new ExportedFile("Erori preluare mijloace fixe.xlsx", Xlsx,
            files.Write(OpeningAssetSheet.SheetName, OpeningAssetSheet.Columns, [.. errorRows.Select(r => r.Values)], [], [.. errorRows.Select(r => r.Message)]));
        return new OpeningAssetImportDto(rows.Count, valid.Count, errors.Count, request.Confirm ? valid.Count : 0, [.. errors.OrderBy(e => e.Row)], intakeIds,
            errorFile);
    }

    /// <summary>Randurile introduse in ecran, numerotate de la 1, completate cu null pana la numarul de coloane; randurile goale se ignora.</summary>
    internal static IReadOnlyList<SpreadsheetRow> Typed(IReadOnlyList<IReadOnlyList<string?>> rows) =>
        [.. rows.Select((r, i) => new SpreadsheetRow(i + 1, [.. Enumerable.Range(0, OpeningAssetSheet.Columns.Count)
                .Select(c => c < r.Count && !string.IsNullOrWhiteSpace(r[c]) ? r[c]!.Trim() : null)]))
            .Where(r => r.Values.Any(v => v is not null))];

    private IReadOnlyList<SpreadsheetRow> Read(string base64)
    {
        byte[] content;
        try
        {
            content = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw File("Fișierul nu a putut fi citit.");
        }

        if (content.Length == 0 || content.Length > MaxFileBytes)
        {
            throw File("Fișierul este gol sau depășește 10 MB.");
        }

        var rows = files.Read(OpeningAssetSheet.SheetName, OpeningAssetSheet.Columns, content);
        return rows.Count > OpeningAssetSheet.MaxRows ? throw File($"Fișierul are peste {OpeningAssetSheet.MaxRows} de rânduri.") : rows;
    }

    private static List<(string Kind, string Key)> Keys(IReadOnlyList<SpreadsheetRow> rows)
    {
        var keys = new List<(string, string)>();
        foreach (var row in rows)
        {
            foreach (var (kind, column) in new[] { ("INV", 0), ("LOC", 18), ("EMP", 19), ("CC", 20), ("SUP", 23), ("CUS", 25) })
            {
                if (Text(row, column) is { } value)
                {
                    keys.Add((kind, value));
                }
            }
        }

        return keys;
    }

    private async Task<(OpeningRow? Row, string? Code, string? Problem)> ParseAsync(SpreadsheetRow row, DateOnly openingDate,
        Dictionary<string, AssetGroupListItemDto> groups, Dictionary<string, DepreciationProfileDto> profiles, Dictionary<string, ClassificationNodeDto> classes,
        Dictionary<(string Kind, string Key), OpeningKey> found, HashSet<string> inFile, Dictionary<int, AssetGroupEditDto> groupBooks,
        FixedAssetSettingsDto? settings, CancellationToken ct)
    {
        static (OpeningRow?, string?, string?) Fail(string message, string code = IntakeErrorCodes.IntakeInvalid) => (null, code, message);

        var number = Text(row, 0);
        var name = Text(row, 1);
        if (number is null || number.Length > 30)
        {
            return Fail("Numărul de inventar lipsește sau depășește 30 de caractere.");
        }

        if (inFile.Contains(number.ToUpperInvariant()))
        {
            return Fail($"Numărul de inventar {number} apare de mai multe ori în fișier.", Duplicate);
        }

        if (found.ContainsKey(("INV", number.ToUpperInvariant())))
        {
            return Fail($"Numărul de inventar {number} există deja în firmă.", Duplicate);
        }

        if (name is null || name.Length > 200)
        {
            return Fail("Denumirea lipsește sau depășește 200 de caractere.");
        }

        if (Text(row, 2) is not { } groupCode || !groups.TryGetValue(groupCode.ToUpperInvariant(), out var group))
        {
            return Fail("Grupa lipsește sau nu există în firmă.");
        }

        int? classificationId = null;
        if (Text(row, 3) is { } classCode)
        {
            if (!classes.TryGetValue(classCode.ToUpperInvariant(), out var node))
            {
                return Fail($"Clasa {classCode} nu există în catalogul HG 2139/2004.");
            }

            classificationId = node.Id;
        }

        var intakeDate = OpeningAssetSheet.Date(Text(row, 4));
        var commissioningDate = OpeningAssetSheet.Date(Text(row, 5));
        if (intakeDate is null || commissioningDate is null)
        {
            return Fail("Data intrării și data PIF sunt obligatorii (aaaa-ll-zz sau zz.ll.aaaa).");
        }

        if (commissioningDate < intakeDate || commissioningDate > openingDate)
        {
            return Fail($"Data PIF este între data intrării și data de deschidere ({openingDate:dd.MM.yyyy}).");
        }

        var bookValue = OpeningAssetSheet.Amount(Text(row, 6));
        var taxValue = Text(row, 7) is null ? bookValue : OpeningAssetSheet.Amount(Text(row, 7));
        var bookDepreciation = OpeningAssetSheet.Amount(Text(row, 8));
        var bookMonths = OpeningAssetSheet.Integer(Text(row, 9));
        var taxDepreciation = OpeningAssetSheet.Amount(Text(row, 10));
        var taxMonths = OpeningAssetSheet.Integer(Text(row, 11));
        var bookLife = OpeningAssetSheet.Integer(Text(row, 13));
        var taxLife = OpeningAssetSheet.Integer(Text(row, 15));
        var reserve = Text(row, 16) is null ? 0m : OpeningAssetSheet.Amount(Text(row, 16));
        var impairment = Text(row, 17) is null ? 0m : OpeningAssetSheet.Amount(Text(row, 17));
        if (bookValue is not > 0m || taxValue is not > 0m || bookDepreciation is not >= 0m || taxDepreciation is not >= 0m || reserve is not >= 0m
            || impairment is not >= 0m)
        {
            return Fail("Valorile de intrare sunt pozitive; amortizarea, rezerva și deprecierea nu pot fi negative.");
        }

        if (bookMonths is null || taxMonths is null || bookLife is not (> 0 and <= short.MaxValue) || taxLife is not (> 0 and <= short.MaxValue)
            || bookMonths > short.MaxValue || taxMonths > short.MaxValue)
        {
            return Fail("Lunile amortizate și duratele totale (în luni) sunt numere întregi; duratele sunt pozitive.");
        }

        if (Text(row, 12) is not { } bookMethod || !profiles.TryGetValue(bookMethod.ToUpperInvariant(), out var bookProfile)
            || Text(row, 14) is not { } taxMethod || !profiles.TryGetValue(taxMethod.ToUpperInvariant(), out var taxProfile))
        {
            return Fail("Metoda contabilă și cea fiscală sunt coduri de profil de amortizare active (de exemplu LIN).");
        }

        if (!Lookup(found, "LOC", Text(row, 18), out var location) || !Lookup(found, "EMP", Text(row, 19), out var employee)
            || !Lookup(found, "CC", Text(row, 20), out var costCenter) || !Lookup(found, "SUP", Text(row, 23), out var supplier)
            || !Lookup(found, "CUS", Text(row, 25), out var custody))
        {
            return Fail("Locația, responsabilul, centrul de cost, furnizorul sau gestiunea nu există (sau furnizorul nu e unic după codul fiscal).");
        }

        short? year = null;
        if (Text(row, 22) is { } yearText)
        {
            var parsedYear = OpeningAssetSheet.Integer(yearText);
            if (parsedYear is not >= 1900 || parsedYear > openingDate.Year)
            {
                return Fail("Anul de fabricație este un an până la data de deschidere.");
            }

            year = (short)parsedYear.Value;
        }

        var serial = Text(row, 21);
        if (serial is { Length: > 100 })
        {
            return Fail("Seria are cel mult 100 de caractere.");
        }

        var parent = Text(row, 24);
        if (parent is not null && string.Equals(parent, number, StringComparison.OrdinalIgnoreCase))
        {
            return Fail("Fișa nu poate fi propria componentă.");
        }

        // Regimurile: contabil, fiscal si, daca e activ, IFRS (profilul grupei, cu valorile contabile).
        var books = new List<(AssetIntakeBookInput Input, OpeningBookData Data)>
        {
            (new(AssetBooks.Book, bookProfile.Id!.Value, (short)bookLife, null, (short)bookMonths, bookDepreciation.Value),
                new(AssetBooks.Book, bookValue.Value, impairment.Value, reserve.Value)),
            (new(AssetBooks.Tax, taxProfile.Id!.Value, (short)taxLife, null, (short)taxMonths, taxDepreciation.Value),
                new(AssetBooks.Tax, taxValue.Value, 0m, 0m)),
        };
        if (settings?.IfrsBookEnabled == true)
        {
            if (!groupBooks.TryGetValue(group.Id, out var edit))
            {
                edit = await config.GetGroupAsync(context.CompanyId, group.Id, ct).ConfigureAwait(false);
                groupBooks[group.Id] = edit!;
            }

            var ifrs = edit?.Books.FirstOrDefault(b => b.BookCode == AssetBooks.Ifrs);
            books.Add((new(AssetBooks.Ifrs, ifrs?.DepreciationProfileId ?? bookProfile.Id!.Value, (short)bookLife, null, (short)bookMonths, bookDepreciation.Value),
                new(AssetBooks.Ifrs, bookValue.Value, impairment.Value, 0m)));
        }

        var line = new AssetIntakeLineInput(name, group.Id, classificationId, bookValue.Value, LocationId: (int?)location, ResponsibleEmployeeId: (int?)employee,
            CostCenterId: (int?)costCenter, SerialNumber: serial, ManufactureYear: year, SupplierPartnerId: (int?)supplier,
            Books: [.. books.Select(b => b.Input)], CustodyId: (int?)custody);
        var checkBooks = books.Select(b => new AssetIntakeBookData(b.Input.BookCode, b.Input.DepreciationProfileId, b.Input.UsefulLifeMonths, null,
            b.Input.PriorDepreciationMonths, b.Input.PriorAccumulatedDepreciation, 0m, null, null, b.Data.GrossValue, b.Data.Impairment,
            b.Data.RevaluationReserve)).ToList();
        return (new OpeningRow(row.RowNumber, number, parent, line, intakeDate.Value, commissioningDate.Value, [.. books.Select(b => b.Data)], checkBooks),
            null, null);
    }

    /// <summary>Ciornele MFI-INI: fisele in ordinea fisierului, cate o fisa principala cu componentele ei, cel mult MaxLinesPerIntake pe ciorna.</summary>
    private async Task<List<long>> ImportAsync(DateOnly openingDate, string fileName, List<OpeningRow> valid, CancellationToken ct)
    {
        var tx = await Constructions.ConstructionWorkflow.TransactionAsync(transactions, context.CompanyId, FixedAssetDocumentTypes.AssetIntake,
            IntakeOperations.OpeningBehavior, null, ct).ConfigureAwait(false);
        var mode = await IntakeRules.ModeAsync(config, context.CompanyId, tx, ct).ConfigureAwait(false);
        var components = valid.Where(v => v.ParentNumber is not null).ToLookup(v => v.ParentNumber!.ToUpperInvariant(), StringComparer.Ordinal);
        var families = valid.Where(v => v.ParentNumber is null).Select(m => (IReadOnlyList<OpeningRow>)[m, .. components[m.InventoryNumber.ToUpperInvariant()]]).ToList();

        var chunks = new List<List<OpeningRow>>();
        foreach (var family in families)
        {
            if (chunks.Count == 0 || chunks[^1].Count + family.Count > OpeningAssetSheet.MaxLinesPerIntake)
            {
                chunks.Add([]);
            }

            chunks[^1].AddRange(family);
        }

        var ids = new List<long>();
        foreach (var chunk in chunks)
        {
            var position = chunk.Select((r, i) => (r, i)).ToDictionary(x => x.r.InventoryNumber.ToUpperInvariant(), x => (short)(x.i + 1), StringComparer.Ordinal);
            var inputs = chunk.Select(r => r.ParentNumber is { } p ? r.Line with { ParentLineNumber = position[p.ToUpperInvariant()] } : r.Line).ToList();
            var lines = await lineBuilder.BuildAsync(inputs, null, ct).ConfigureAwait(false);
            var saved = await intakes.SaveAsync(new AssetIntakeRecord(null, context.CompanyId, tx.Id, openingDate, openingDate, mode, null,
                fileName.Length > 100 ? fileName[..100] : fileName, null, null, false, false, "Preluare inițială din Excel", lines, null), context.UserId, ct)
                .ConfigureAwait(false);
            await openings.ApplyAsync(context.CompanyId, context.UserId, saved.Id,
                [.. chunk.Select((r, i) => new OpeningLineData((short)(i + 1), r.InventoryNumber, r.IntakeDate, r.CommissioningDate, r.Books))], ct)
                .ConfigureAwait(false);
            ids.Add(saved.Id);
        }

        return ids;
    }

    private static bool Lookup(Dictionary<(string Kind, string Key), OpeningKey> found, string kind, string? key, out long? id)
    {
        id = null;
        if (key is null)
        {
            return true;
        }

        if (found.TryGetValue((kind, key.ToUpperInvariant()), out var hit) && !hit.Ambiguous)
        {
            id = hit.Id;
            return true;
        }

        return false;
    }

    private static string? Text(SpreadsheetRow row, int column) =>
        column < row.Values.Count && !string.IsNullOrWhiteSpace(row.Values[column]) ? row.Values[column]!.Trim() : null;

    private static ErpValidationException File(string message) => new(new Dictionary<string, string[]> { ["file"] = [message] });
}

/// <summary>
/// Verificarea OPENING_ASSETS: totalurile preluarii pe contul grupei, fata de soldul balantei la sfarsitul zilei de deschidere (notele de deschidere si rulajele
/// cumulate importate de Finante, C3.4): imobilizarea pe sold debitor, amortizarea, deprecierea si rezerva pe sold creditor. Conturile grupelor pot fi sintetice:
/// soldul lor e suma analiticelor.
/// </summary>
internal sealed class GetOpeningAssetsCheckHandler(OpeningAssetsCheck check, ICurrentContext context)
    : IQueryHandler<GetOpeningAssetsCheck, OpeningAssetsCheckDto>
{
    public async Task<OpeningAssetsCheckDto> Handle(GetOpeningAssetsCheck request, CancellationToken cancellationToken) =>
        (await check.RunAsync(context.CompanyId, request.OpeningDate, cancellationToken).ConfigureAwait(false)).ToDto();
}

/// <summary>
/// Calculul verificarii OPENING_ASSETS, folosit de ecran si de validarea MFI-INI: cand setarea OpeningRequiresBalance cere egalitatea (M2 7, 5.1), o diferenta
/// pe un cont opreste validarea cu 65105 FA_OPENING_BALANCE_MISMATCH.
/// </summary>
public sealed class OpeningAssetsCheck(IAssetOpeningStore openings, IBalanceQuery balances)
{
    public const string MismatchCode = "FA_OPENING_BALANCE_MISMATCH";

    public async Task EnsureBalancedAsync(int companyId, DateOnly openingDate, CancellationToken cancellationToken)
    {
        var result = await RunAsync(companyId, openingDate, cancellationToken).ConfigureAwait(false);
        if (!result.Balanced)
        {
            var differences = string.Join(", ", result.Accounts.Where(a => a.Difference != 0m)
                .Select(a => $"{a.AccountCode ?? "fără cont"}: {a.Difference.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"))}"));
            throw ErpException.Conflict(MismatchCode,
                $"Totalurile preluării diferă de balanța de deschidere ({differences}); setările cer egalitatea înainte de validare.");
        }
    }

    public async Task<OpeningAssetsCheckData> RunAsync(int companyId, DateOnly openingDate, CancellationToken cancellationToken)
    {
        var totals = await openings.TotalsAsync(companyId, openingDate, cancellationToken).ConfigureAwait(false);
        var next = openingDate.AddDays(1);
        var ledger = await balances.GetBalanceAsync(new BalanceRequest(companyId, null, next, next, 3, true, null, false, false, false), cancellationToken)
            .ConfigureAwait(false);

        var parts = totals.SelectMany(t => new (string? Account, byte Kind, OpeningGroupTotals Group, decimal Amount)[]
        {
            (t.AssetAccountCode, 1, t, t.GrossValue),
            (t.DepreciationAccountCode, 2, t, t.Depreciation),
            (t.ImpairmentAccountCode, 3, t, t.Impairment),
            (t.RevaluationReserveAccountCode ?? (t.RevaluationReserve != 0m ? "105" : null), 4, t, t.RevaluationReserve),
        }).Where(p => p.Account is not null || p.Amount != 0m);

        var accounts = parts.GroupBy(p => (p.Account, p.Kind)).Select(g =>
        {
            var register = g.Sum(p => p.Amount);
            var ledgerAmount = g.Key.Account is { } code ? Balance(ledger, code, g.Key.Kind == 1) : 0m;
            return new OpeningAccountCheckData(g.Key.Account, g.Key.Kind, register, ledgerAmount, register - ledgerAmount,
                [.. g.Where(p => p.Amount != 0m).Select(p => new OpeningGroupAmountData(p.Group.AssetGroupCode, p.Group.AssetCount, p.Amount))]);
        })
        .Where(a => a.RegisterAmount != 0m || a.LedgerAmount != 0m)
        .OrderBy(a => a.Kind).ThenBy(a => a.AccountCode, StringComparer.Ordinal)
        .ToList();

        return new OpeningAssetsCheckData(openingDate, totals.Sum(t => t.AssetCount), totals.Sum(t => t.DraftCount), accounts.All(a => a.Difference == 0m),
            accounts);
    }

    /// <summary>Soldul la inceputul zilei urmatoare (initial + rulaje precedente) al contului si al analiticelor lui, pe partea lui fireasca.</summary>
    private static decimal Balance(IReadOnlyList<BalanceRow> rows, string account, bool debit)
    {
        var net = rows.Where(r => r.AccountCode == account || r.AccountCode.StartsWith(account + ".", StringComparison.Ordinal))
            .Sum(r => r.OpeningDebit + r.PriorDebit - r.OpeningCredit - r.PriorCredit);
        return debit ? net : -net;
    }
}

// Raspunsul HTTP al verificarii preluarii cu sumele ca text (UI-05; plan 5.1, E19i); validarea MFI-INI foloseste tipurile *Data cu decimal.
public sealed record OpeningGroupAmountDto(string AssetGroupCode, int AssetCount, string Amount);

public sealed record OpeningAccountCheckDto(string? AccountCode, byte Kind, string RegisterAmount, string LedgerAmount, string Difference,
    IReadOnlyList<OpeningGroupAmountDto> Groups);

public sealed record OpeningAssetsCheckDto(DateOnly OpeningDate, int AssetCount, int DraftCount, bool Balanced, IReadOnlyList<OpeningAccountCheckDto> Accounts);

internal static class OpeningCheckResponses
{
    public static OpeningAssetsCheckDto ToDto(this OpeningAssetsCheckData c) => new(c.OpeningDate, c.AssetCount, c.DraftCount, c.Balanced,
        [.. c.Accounts.Select(a => new OpeningAccountCheckDto(a.AccountCode, a.Kind, FaAmounts.Money(a.RegisterAmount), FaAmounts.Money(a.LedgerAmount),
            FaAmounts.Money(a.Difference), [.. a.Groups.Select(g => new OpeningGroupAmountDto(g.AssetGroupCode, g.AssetCount, FaAmounts.Money(g.Amount)))]))]);
}
