using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Prices;

/// <summary>Un fisier de descarcat (sablonul sau randurile respinse, cu motivul lor).</summary>
public sealed record ImportFile(string FileName, string ContentType, byte[] Content);

public sealed record SupplierImportIssueDto(int Row, string Key, string Message);

/// <summary>
/// Rezultatul unui import (A1 4.4): randurile citite, cele valide, cele care actualizeaza un rand existent, cele cu erori si cele importate (0 la verificare);
/// fisierul cu randurile respinse, cu motivul, de descarcat. PriceListId e lista creata de importul listei de preturi.
/// </summary>
public sealed record SupplierImportDto(int TotalRows, int ValidRows, int UpdatedRows, int ErrorRows, int ImportedRows, IReadOnlyList<SupplierImportIssueDto> Errors,
    IReadOnlyList<SupplierImportIssueDto> Warnings, ImportFile? ErrorFile, int? PriceListId);

/// <summary>Foaia de import a catalogului furnizorului (A1 4.4): furnizorul dupa cod, SKU-ul nostru, codul si denumirea de la furnizor, GTIN, UM, minim, multiplu, termen.</summary>
public static class SupplierCatalogSheet
{
    public const string SheetName = "Catalog furnizor";
    public const int MaxRows = 5000;

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("Partner", "Furnizor (cod)", true, "IC-APA"),
        new("Variant", "SKU", true, "APA05"),
        new("SupplierCode", "Cod la furnizor", false, "AP-05"),
        new("SupplierName", "Denumire la furnizor", false, "Apă plată 0,5 L"),
        new("Gtin", "GTIN", false, "5941234500011"),
        new("Uom", "UM (cod)", true, "BUC"),
        new("MinOrderQty", "Cantitate minimă", false, "24"),
        new("OrderMultiple", "Multiplu de comandă", false, "6"),
        new("LeadTimeDays", "Termen de livrare (zile)", false, "5"),
    ];
}

/// <summary>Foaia de import a liniilor unei liste de preturi (A1 4.4); antetul listei (furnizor, cod, moneda, perioada) vine din comanda, ca din formular.</summary>
public static class SupplierPriceSheet
{
    public const string SheetName = "Listă de prețuri";
    public const int MaxRows = 20000;

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("Variant", "SKU", true, "APA05"),
        new("Uom", "UM (cod)", true, "BUC"),
        new("MinQty", "Prag (cantitate minimă)", false, "0"),
        new("UnitPrice", "Preț unitar", true, "1,2100"),
        new("DiscountPct", "Reducere %", false, "0"),
        new("ValidFrom", "Valabil de la (linie)", false, ""),
        new("ValidTo", "Valabil până la (linie)", false, ""),
    ];
}

/// <summary>Sablonul Excel al catalogului furnizorului.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
public sealed record GetSupplierCatalogImportTemplate : IQuery<ImportFile>;

/// <summary>Sablonul Excel al unei liste de preturi.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
public sealed record GetSupplierPriceImportTemplate : IQuery<ImportFile>;

/// <summary>
/// Importa catalogul furnizorilor din Excel (A1 4.4). Randurile se valideaza ca in interfata (furnizor activ cu rol de furnizor, SKU activ, UM din setul
/// articolului, aceleasi limite); un rand fara probleme se salveaza, celelalte se raporteaza. Reluarea fisierului actualizeaza randul existent (aceeasi
/// varianta, cod si UM; din mai multe, cel activ si general), nu il dubleaza. Acelasi cod activ in acelasi UM la alta varianta se respinge ca la salvarea manuala (53001).
/// Confirm = false doar verifica.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierItemManage)]
[Audited("Purch.SupplierItem.Import")]
public sealed record ImportSupplierCatalog(string FileName, string FileBase64, bool Confirm) : ICommand<SupplierImportDto>;

/// <summary>
/// Importa liniile unei liste de preturi din Excel in stare de ciorna (A1 4.4); antetul vine din comanda. Importul e „totul sau nimic”: daca un rand
/// are erori, nu se creeaza nimic si se returneaza fisierul cu erorile. Un cod de lista existent in stare de ciorna se rescrie; in alta stare e refuzat.
/// Activate = true activeaza lista dupa import (cu inlocuirea listei vechi). Confirm = false doar verifica.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
[Audited("Purch.SupplierPriceList.Import")]
public sealed record ImportSupplierPriceList(string FileName, string FileBase64, int PartnerId, string Code, string Name, string CurrencyCode, bool PricesIncludeVat,
    DateOnly ValidFrom, DateOnly? ValidTo, bool Activate, bool Confirm) : ICommand<SupplierImportDto>;

internal static class ImportCells
{
    public const int MaxFileBytes = 10 * 1024 * 1024;

    public static ErpValidationException FileError(string message) => new(new Dictionary<string, string[]> { ["file"] = [message] });

    public static byte[] Decode(string base64)
    {
        byte[] content;
        try
        {
            content = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw FileError("Fișierul nu a putut fi citit.");
        }

        return content.Length is 0 or > MaxFileBytes ? throw FileError("Fișierul este gol sau depășește 10 MB.") : content;
    }

    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Numar cu virgula sau punct zecimal; gol = null cu ok = true; text nevalid = ok = false.</summary>
    public static decimal? Number(string? value, out bool ok)
    {
        ok = true;
        var text = Text(value);
        if (text is null)
        {
            return null;
        }

        if (decimal.TryParse(text.Replace(" ", string.Empty, StringComparison.Ordinal).Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        ok = false;
        return null;
    }

    /// <summary>Data ISO (cum o scrie cititorul pentru celulele de tip data) sau zz.ll.aaaa / zz/ll/aaaa.</summary>
    public static DateOnly? Date(string? value, out bool ok)
    {
        ok = true;
        var text = Text(value);
        if (text is null)
        {
            return null;
        }

        string[] formats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-ddTHH:mm:ss"];
        if (DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        ok = false;
        return null;
    }

    public static string CodeKey(string? code) => code is null ? string.Empty : code.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
}

internal sealed class GetSupplierCatalogImportTemplateHandler(ISpreadsheetFiles files) : IQueryHandler<GetSupplierCatalogImportTemplate, ImportFile>
{
    public Task<ImportFile> Handle(GetSupplierCatalogImportTemplate request, CancellationToken cancellationToken) =>
        Task.FromResult(new ImportFile("Catalog furnizor.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns, [SupplierCatalogSheet.Columns.Select(c => (string?)c.Example).ToList()], [])));
}

internal sealed class GetSupplierPriceImportTemplateHandler(ISpreadsheetFiles files) : IQueryHandler<GetSupplierPriceImportTemplate, ImportFile>
{
    public Task<ImportFile> Handle(GetSupplierPriceImportTemplate request, CancellationToken cancellationToken) =>
        Task.FromResult(new ImportFile("Listă de prețuri furnizor.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(SupplierPriceSheet.SheetName, SupplierPriceSheet.Columns, [SupplierPriceSheet.Columns.Select(c => (string?)c.Example).ToList()], [])));
}

internal sealed class ImportSupplierCatalogHandler(ISpreadsheetFiles files, ISupplierPriceStore lookups, ISupplierCatalogStore catalog, ICurrentContext context,
    IAuditScope audit, IOutbox outbox) : ICommandHandler<ImportSupplierCatalog, SupplierImportDto>
{
    private sealed record Planned(int? ExistingId, byte[]? RowVersion, bool AllCompanies, bool IsPreferred, string? CountryOfOrigin, SaveSupplierItem Item);

    public async Task<SupplierImportDto> Handle(ImportSupplierCatalog request, CancellationToken cancellationToken)
    {
        var rows = files.Read(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns, ImportCells.Decode(request.FileBase64));
        if (rows.Count > SupplierCatalogSheet.MaxRows)
        {
            throw ImportCells.FileError($"Fișierul are peste {SupplierCatalogSheet.MaxRows} de rânduri.");
        }

        string Cell(SpreadsheetRow r, int i) => r.Values[i] ?? string.Empty;
        var resolved = await lookups.ResolveImportAsync(
            [.. rows.Select(r => Cell(r, 0).Trim()).Where(c => c.Length > 0).Distinct()],
            [.. rows.Select(r => Cell(r, 1).Trim()).Where(c => c.Length > 0).Distinct()],
            [.. rows.Select(r => Cell(r, 5).Trim()).Where(c => c.Length > 0).Distinct()], cancellationToken).ConfigureAwait(false);
        var partners = resolved.Partners.ToDictionary(p => p.Code, StringComparer.Ordinal);
        var variants = resolved.Variants.ToDictionary(v => v.Code, StringComparer.Ordinal);
        var uoms = resolved.Uoms.ToDictionary(u => u.Code, StringComparer.Ordinal);
        var variantUoms = resolved.VariantUoms.Select(v => (v.ItemVariantId, v.UomId)).ToHashSet();

        var existing = new Dictionary<int, List<SupplierItemRow>>();
        foreach (var partnerId in resolved.Partners.Where(p => p.IsSupplier && p.IsActive).Select(p => p.Id))
        {
            existing[partnerId] = [.. await catalog.ListItemsAsync(context.CompanyId, partnerId, null, true, cancellationToken).ConfigureAwait(false)];
        }

        var errors = new List<SupplierImportIssueDto>();
        var errorRows = new List<(IReadOnlyList<string?> Values, string Message)>();
        var planned = new List<(int Row, Planned Plan)>();
        var seen = new List<(int PartnerId, int VariantId, string Key, int UomId)>();
        var updated = 0;

        foreach (var row in rows)
        {
            var problem = Validate(row, partners, variants, uoms, variantUoms, out var partner, out var variantId, out var uomId, out var item);
            if (problem is null)
            {
                var key = ImportCells.CodeKey(item!.SupplierCode);
                var activeRows = existing[partner!.Id].Where(e => e.IsActive).ToList();
                var match = existing[partner.Id].Where(e => e.ItemVariantId == variantId && e.PurchaseUomId == uomId
                    && ImportCells.CodeKey(e.SupplierCode) == key && (key.Length > 0 || string.Equals(e.SupplierName, item.SupplierName, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(e => !e.IsActive).ThenBy(e => e.CompanyId is not null).FirstOrDefault();
                // Randul invatat numai pentru firma sta langa cel general, ca la salvarea manuala.
                bool IsBeside(SupplierItemRow other) => match is { CompanyId: null } && other is { CompanyId: not null, Source: SupplierMatcher.LearnedSource };
                if (key.Length > 0 && seen.Any(s => s.PartnerId == partner.Id && s.Key == key && s.UomId == uomId))
                {
                    problem = seen.Any(s => s.PartnerId == partner.Id && s.Key == key && s.UomId == uomId && s.VariantId == variantId)
                        ? "Rândul apare de mai multe ori în fișier."
                        : "Același cod la furnizor, în aceeași unitate de măsură, apare la două variante în fișier.";
                }
                else if (key.Length > 0 && activeRows.Any(e => e.Id != match?.Id && ImportCells.CodeKey(e.SupplierCode) == key && e.PurchaseUomId == uomId && !IsBeside(e)))
                {
                    problem = "Acest cod al furnizorului este deja activ, în aceeași unitate de măsură, la altă variantă (53001); dezactivați întâi rândul vechi.";
                }
                else
                {
                    seen.Add((partner.Id, variantId, key, uomId));
                    var plan = match is null
                        ? new Planned(null, null, false, false, null, item with { Id = null })
                        : new Planned(match.Id, match.RowVersion, match.CompanyId is null, match.IsPreferred, match.CountryOfOriginCode,
                            item with { Id = match.Id, RowVersion = match.RowVersion, AllCompanies = match.CompanyId is null, IsPreferred = match.IsPreferred,
                                CountryOfOriginCode = match.CountryOfOriginCode });
                    updated += match is null ? 0 : 1;
                    planned.Add((row.RowNumber, plan));
                    continue;
                }
            }

            errors.Add(new SupplierImportIssueDto(row.RowNumber, Cell(row, 0) + " / " + Cell(row, 1), problem));
            errorRows.Add((row.Values, problem));
        }

        var imported = 0;
        if (request.Confirm)
        {
            foreach (var (_, plan) in planned)
            {
                var item = plan.Item;
                var name = SupplierMatcher.Normalize(item.SupplierName);
                var saved = await catalog.SaveItemAsync(context.CompanyId, item, name.Length == 0 ? null : name, context.UserId, cancellationToken).ConfigureAwait(false);
                await outbox.EnqueueAsync(new CatalogFurnizorModificat(item.PartnerId, item.ItemVariantId, item.SupplierCode, item.PurchaseUomId, item.IsPreferred, item.IsActive)
                    { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
                _ = saved;
                imported++;
            }

            audit.Describe("Purch.SupplierItem", context.CompanyId, new { request.FileName, Rows = rows.Count, Imported = imported, Updated = updated, Errors = errors.Count });
        }

        var errorFile = errorRows.Count == 0 ? null : new ImportFile("Erori catalog furnizor.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns, [.. errorRows.Select(r => r.Values)], [], [.. errorRows.Select(r => r.Message)]));
        return new SupplierImportDto(rows.Count, planned.Count, updated, errors.Count, imported, [.. errors.OrderBy(e => e.Row)], [], errorFile, null);
    }

    /// <summary>Valideaza un rand ca in interfata; intoarce motivul respingerii sau null si randul de salvat.</summary>
    private static string? Validate(SpreadsheetRow row, Dictionary<string, ImportPartner> partners, Dictionary<string, ImportVariant> variants, Dictionary<string, ImportUom> uoms,
        HashSet<(int, int)> variantUoms, out ImportPartner? partner, out int variantId, out int uomId, out SaveSupplierItem? item)
    {
        partner = null;
        variantId = 0;
        uomId = 0;
        item = null;
        var partnerCode = ImportCells.Text(row.Values[0]);
        var sku = ImportCells.Text(row.Values[1]);
        var uomCode = ImportCells.Text(row.Values[5]);
        if (partnerCode is null || sku is null || uomCode is null)
        {
            return "Furnizorul, SKU-ul și UM sunt obligatorii.";
        }

        if (!partners.TryGetValue(partnerCode, out partner))
        {
            return $"Furnizorul {partnerCode} nu există.";
        }

        if (!partner.IsActive || !partner.IsSupplier)
        {
            return $"Partenerul {partnerCode} nu este furnizor activ.";
        }

        if (!variants.TryGetValue(sku, out var variant) || !variant.IsActive)
        {
            return $"SKU-ul {sku} nu există sau este inactiv.";
        }

        if (!uoms.TryGetValue(uomCode, out var uom))
        {
            return $"UM {uomCode} nu există.";
        }

        variantId = variant.Id;
        uomId = uom.Id;
        if (!variantUoms.Contains((variant.Id, uom.Id)))
        {
            return $"UM {uomCode} nu face parte din setul articolului {sku}.";
        }

        var code = ImportCells.Text(row.Values[2]);
        var name = ImportCells.Text(row.Values[3]);
        var gtin = ImportCells.Text(row.Values[4]);
        if (code is null && name is null && gtin is null)
        {
            return "Completați codul, denumirea sau GTIN-ul de la furnizor.";
        }

        if (code is { Length: > 60 })
        {
            return "Codul furnizorului are cel mult 60 de caractere.";
        }

        if (name is { Length: > 300 })
        {
            return "Denumirea de la furnizor are cel mult 300 de caractere.";
        }

        if (gtin is not null && (gtin.Length is < 8 or > 14 || !gtin.All(char.IsAsciiDigit)))
        {
            return "GTIN-ul are între 8 și 14 cifre.";
        }

        var minQty = ImportCells.Number(row.Values[6], out var okMin);
        var multiple = ImportCells.Number(row.Values[7], out var okMultiple);
        var lead = ImportCells.Number(row.Values[8], out var okLead);
        if (!okMin || minQty is <= 0)
        {
            return "Cantitatea minimă trebuie să fie un număr pozitiv.";
        }

        if (!okMultiple || multiple is <= 0)
        {
            return "Multiplul de comandă trebuie să fie un număr pozitiv.";
        }

        if (!okLead || lead is { } l && (l is < 0 or > 730 || l != decimal.Truncate(l)))
        {
            return "Termenul de livrare este un număr întreg de zile între 0 și 730.";
        }

        item = new SaveSupplierItem(null, partner.Id, variant.Id, false, code, name, gtin, uom.Id, minQty, multiple, lead is { } d ? (short)d : null, false, null, 2, true, null);
        return null;
    }
}

internal sealed class ImportSupplierPriceListHandler(ISpreadsheetFiles files, ISupplierPriceStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<ImportSupplierPriceList, SupplierImportDto>
{
    public async Task<SupplierImportDto> Handle(ImportSupplierPriceList request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.Name) || request.CurrencyCode?.Length != 3 || request.PartnerId <= 0)
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["Code"] = ["Furnizorul, codul, denumirea și moneda listei sunt obligatorii."] });
        }

        if (request.ValidTo is { } to && to < request.ValidFrom)
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["ValidTo"] = ["Sfârșitul valabilității nu poate fi înaintea începutului."] });
        }

        var rows = files.Read(SupplierPriceSheet.SheetName, SupplierPriceSheet.Columns, ImportCells.Decode(request.FileBase64));
        if (rows.Count > SupplierPriceSheet.MaxRows)
        {
            throw ImportCells.FileError($"Fișierul are peste {SupplierPriceSheet.MaxRows} de rânduri.");
        }

        string Cell(SpreadsheetRow r, int i) => r.Values[i] ?? string.Empty;
        var resolved = await store.ResolveImportAsync([], [.. rows.Select(r => Cell(r, 0).Trim()).Where(c => c.Length > 0).Distinct()],
            [.. rows.Select(r => Cell(r, 1).Trim()).Where(c => c.Length > 0).Distinct()], cancellationToken).ConfigureAwait(false);
        var variants = resolved.Variants.ToDictionary(v => v.Code, StringComparer.Ordinal);
        var uoms = resolved.Uoms.ToDictionary(u => u.Code, StringComparer.Ordinal);
        var variantUoms = resolved.VariantUoms.Select(v => (v.ItemVariantId, v.UomId)).ToHashSet();

        var errors = new List<SupplierImportIssueDto>();
        var errorRows = new List<(IReadOnlyList<string?> Values, string Message)>();
        var lines = new List<PriceLineInput>();
        var seen = new HashSet<(int, int, decimal, DateOnly?)>();
        foreach (var row in rows)
        {
            var problem = Validate(row, variants, uoms, variantUoms, out var line);
            if (problem is null && !seen.Add((line!.ItemVariantId, line.UomId, line.MinQty, line.ValidFrom)))
            {
                problem = "Același prag apare de mai multe ori pentru aceeași variantă și UM (53006).";
            }

            if (problem is null)
            {
                lines.Add(line!);
                continue;
            }

            errors.Add(new SupplierImportIssueDto(row.RowNumber, Cell(row, 0) + " / " + Cell(row, 1), problem));
            errorRows.Add((row.Values, problem));
        }

        if (rows.Count == 0)
        {
            errors.Add(new SupplierImportIssueDto(0, string.Empty, "Fișierul nu are niciun rând."));
        }

        var importedId = (int?)null;
        var imported = 0;
        if (request.Confirm && errors.Count == 0)
        {
            // O ciorna cu acelasi cod se rescrie (reluarea importului); o lista in alta stare nu se atinge.
            var existing = (await store.ListAsync(context.CompanyId, request.PartnerId, null, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(l => string.Equals(l.Code, request.Code.Trim(), StringComparison.OrdinalIgnoreCase));
            if (existing is { Status: not PriceListStatus.Draft })
            {
                throw new ErpValidationException(new Dictionary<string, string[]> { ["Code"] = ["Există deja o listă cu acest cod care nu mai este ciornă; alegeți alt cod."] });
            }

            var currency = request.CurrencyCode.ToUpperInvariant();
            var saved = await store.SaveAsync(context.CompanyId, new SaveSupplierPriceList(existing?.Id, request.PartnerId, request.Code.Trim(), request.Name.Trim(), currency,
                request.PricesIncludeVat, request.ValidFrom, request.ValidTo, null, existing?.Notes, lines, existing?.RowVersion), context.UserId, cancellationToken).ConfigureAwait(false);
            importedId = saved.Id;
            imported = lines.Count;
            if (request.Activate)
            {
                var change = await store.ActivateAsync(context.CompanyId, saved.Id, context.UserId, cancellationToken).ConfigureAwait(false);
                await outbox.EnqueueAsync(new PreturiFurnizorModificate(change.PartnerId, change.PriceListId, change.ValidFrom, change.ValidTo, change.CurrencyCode, change.LineCount)
                    { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
            }

            audit.Describe("Purch.SupplierPriceList", saved.Id, new { request.FileName, Rows = rows.Count, Imported = imported, request.Activate });
        }

        var errorFile = errorRows.Count == 0 ? null : new ImportFile("Erori listă de prețuri.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(SupplierPriceSheet.SheetName, SupplierPriceSheet.Columns, [.. errorRows.Select(r => r.Values)], [], [.. errorRows.Select(r => r.Message)]));
        return new SupplierImportDto(rows.Count, lines.Count, 0, errors.Count, imported, [.. errors.OrderBy(e => e.Row)], [], errorFile, importedId);
    }

    private static string? Validate(SpreadsheetRow row, Dictionary<string, ImportVariant> variants, Dictionary<string, ImportUom> uoms, HashSet<(int, int)> variantUoms,
        out PriceLineInput? line)
    {
        line = null;
        var sku = ImportCells.Text(row.Values[0]);
        var uomCode = ImportCells.Text(row.Values[1]);
        if (sku is null || uomCode is null)
        {
            return "SKU-ul și UM sunt obligatorii.";
        }

        if (!variants.TryGetValue(sku, out var variant) || !variant.IsActive)
        {
            return $"SKU-ul {sku} nu există sau este inactiv.";
        }

        if (!uoms.TryGetValue(uomCode, out var uom))
        {
            return $"UM {uomCode} nu există.";
        }

        if (!variantUoms.Contains((variant.Id, uom.Id)))
        {
            return $"UM {uomCode} nu face parte din setul articolului {sku}.";
        }

        var minQty = ImportCells.Number(row.Values[2], out var okMin);
        var price = ImportCells.Number(row.Values[3], out var okPrice);
        var discount = ImportCells.Number(row.Values[4], out var okDiscount);
        var from = ImportCells.Date(row.Values[5], out var okFrom);
        var to = ImportCells.Date(row.Values[6], out var okTo);
        if (!okMin || minQty is < 0)
        {
            return "Pragul trebuie să fie un număr pozitiv sau zero.";
        }

        if (!okPrice || price is null or < 0)
        {
            return "Prețul unitar este obligatoriu și nu poate fi negativ.";
        }

        if (!okDiscount || discount is < 0 or > 100)
        {
            return "Reducerea este un număr între 0 și 100.";
        }

        if (!okFrom || !okTo || (from is { } f && to is { } t && t < f))
        {
            return "Perioada liniei nu este validă (aaaa-ll-zz sau zz.ll.aaaa).";
        }

        line = new PriceLineInput(variant.Id, uom.Id, minQty ?? 0m, price.Value, discount ?? 0m, from, to);
        return null;
    }
}
