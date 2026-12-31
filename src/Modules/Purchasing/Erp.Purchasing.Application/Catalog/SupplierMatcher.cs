using System.Globalization;
using System.Text;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Catalog;

/// <summary>
/// Un rand activ din catalogul furnizorului, pentru potrivire (variantele inactive nu se incarca, A1 4.5). Source: 1 scris de om, 2 importat, 3 invatat.
/// CompanyId gol = randul e al tuturor firmelor.
/// </summary>
public sealed record CatalogRow(int Id, int ItemVariantId, string? SupplierCode, string? SupplierNameSearch, string? Gtin, int PurchaseUomId, byte Source,
    int? CompanyId = null);

/// <summary>
/// O unitate a furnizorului (goala: linia fara unitate) tinuta minte pe un rand de catalog: linia cu codul (fara cod: denumirea) randului si unitatea aceasta e a lui.
/// </summary>
public sealed record CatalogUnitRow(int SupplierItemId, string SupplierUomCode);

/// <summary>Regula de potrivire pe denumire; tiparul e deja normalizat (PatternSearch).</summary>
public sealed record MatchRuleRow(int Id, string PatternSearch, int ItemVariantId, int Priority, int? CostCenterId, int? ProjectId);

/// <summary>Maparea UM-ului furnizorului; ItemVariantId gol = valabila pentru toate variantele furnizorului.</summary>
public sealed record UomMapRow(string SupplierUomCode, int? ItemVariantId, int UomId);

/// <summary>Codul UN/ECE al unui UM din Nucleu.</summary>
public sealed record UomCodeRow(int UomId, string UneceCode);

/// <summary>Un cod cautat in Nucleu (codul variantei sau cod de bare) si varianta lui; un cod de bare cu mai multe variante apare de mai multe ori.</summary>
public sealed record CodeVariantRow(string Code, int ItemVariantId);

/// <summary>Un articol legat de aceeasi denumire in catalogul altui furnizor (pasul 8).</summary>
public sealed record OtherSupplierNameRow(string SupplierNameSearch, int ItemVariantId, int PurchaseUomId);

/// <summary>Datele furnizorului incarcate o singura data pentru toate liniile unui document (o cursa spre baza de date).</summary>
public sealed record SupplierMatchData(IReadOnlyList<CatalogRow> Catalog, IReadOnlyList<MatchRuleRow> Rules, IReadOnlyList<UomMapRow> UomMaps,
    IReadOnlyList<UomCodeRow> UomCodes, IReadOnlyList<CodeVariantRow> VariantCodes, IReadOnlyList<CodeVariantRow> Barcodes, IReadOnlyList<OtherSupplierNameRow> OtherNames,
    int? DefaultItemVariantId, IReadOnlyList<CatalogUnitRow> CatalogUnits);

/// <summary>
/// Potrivirea unei linii primite cu varianta noastra (A1 4.3), in ordinea pasilor, oprita la prima potrivire sigura. Logica e pura (fara baza de date),
/// ca sa poata fi verificata cu un tabel de cazuri (A1-A7). Pasul 7 (linia comenzii deschise) vine cu comenzile, in A3.
/// </summary>
public static class SupplierMatcher
{
    /// <summary>Lungimea minima a textului comun la potrivirea partiala pe denumire (pasul 6b).</summary>
    public const int PartialNameMinLength = 12;

    /// <summary>Lungimea denumirii tinute minte in catalog (SupplierNameSearch); linia primita poate avea una mai lunga.</summary>
    public const int CatalogNameLength = 300;

    /// <summary>Source al randului de catalog invatat dintr-o potrivire confirmata.</summary>
    public const byte LearnedSource = 3;

    public static MatchResult Match(IncomingLine line, SupplierMatchData data)
    {
        var sellerKey = LearnedLine.Code(line) is { } code ? CodeKey(code) : null;
        var name = Normalize(line.Name);
        var catalogName = CatalogName(name);
        var unit = LearnedLine.Unit(line);
        // Randul pe care s-a tinut minte chiar linia aceasta: codul ei (fara cod: denumirea) si unitatea furnizorului. Cel numai al firmei trece inaintea celui general.
        var remembered = data.CatalogUnits.Where(u => u.SupplierUomCode == unit).Select(u => u.SupplierItemId).ToHashSet();
        bool HasKey(CatalogRow c) => sellerKey is null ? c.SupplierCode is null && c.SupplierNameSearch == catalogName : CodeKey(c.SupplierCode) == sellerKey;
        var own = data.Catalog.Where(c => remembered.Contains(c.Id) && HasKey(c)).ToList();
        own = own.Exists(c => c.CompanyId is not null) ? own.FindAll(c => c.CompanyId is not null) : own;
        bool IsOwn(CatalogRow c) => own.Contains(c);
        bool IsInUom(CatalogRow c) => c.PurchaseUomId == ResolveUom(line, data, c.ItemVariantId);
        bool IsInUnit(CatalogRow c) => IsOwn(c) || IsInUom(c);

        // Dintre randurile cu acelasi cod sau cu aceeasi denumire hotarasc cele scrise de om sau importate in unitatea liniei, daca duc la un articol; altfel randul liniei;
        // altfel toate.
        IReadOnlyList<CatalogRow> Deciding(IEnumerable<CatalogRow> found)
        {
            List<CatalogRow> all = [.. found];
            var written = all.FindAll(c => c.Source != LearnedSource && IsInUom(c));
            return IsOneItem(written) ? written : all.Exists(IsOwn) ? all.FindAll(IsOwn) : all;
        }

        // Regulile pe denumire, in ordinea prioritatii; prima potrivita castiga. La prioritati egale, intai tiparul cu mai mult text fix.
        var rule = name.Length == 0 ? null : data.Rules.OrderBy(r => r.Priority).ThenByDescending(r => r.PatternSearch.Count(c => c != '*')).ThenBy(r => r.Id)
            .FirstOrDefault(r => WildcardMatch(r.PatternSearch, name));
        // Randul invatat general e al tuturor firmelor, regula e a firmei: unde regula prinde linia, randul cedeaza numai aici, iar in celelalte firme ramane (R312).
        // Linia cu randul ei nu se ia dupa ce s-a invatat din altele: din alta unitate a aceluiasi cod, din alt cod cu aceeasi denumire sau cu acelasi cod de bare.
        IReadOnlyList<CatalogRow> rows = [.. data.Catalog.Where(c => c.Source != LearnedSource || (rule is null && (own.Count == 0 || IsOwn(c)))).OrderBy(c => c.Id)];
        // Linia care duce la mai multe articole nu e necunoscuta: ramane pentru om, nu ia articolul implicit (pasul 9).
        var ambiguous = false;

        // 1. Furnizorul ne cunoaste codul: codul cumparatorului = SKU-ul unei variante active.
        if (!string.IsNullOrWhiteSpace(line.BuyerCode))
        {
            var variants = data.VariantCodes.Where(v => string.Equals(v.Code, line.BuyerCode.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(v => v.ItemVariantId).Distinct().ToList();
            if (variants.Count == 1)
            {
                return Certain(variants[0], ResolveUom(line, data, variants[0]), MatchStep.BuyerCode, null);
            }
        }

        // 2. GTIN: cel din catalogul furnizorului, apoi un cod de bare din Nucleu care duce la o singura varianta.
        if (!string.IsNullOrWhiteSpace(line.Gtin))
        {
            var gtin = line.Gtin.Trim();
            // Codul de bare invatat (furnizorul il trimite si la bucata, si la cutie) nu ia linia cu un rand scris de om sau importat pe codul (denumirea) ei, in unitatea ei:
            // hotarasc pasii 3 si 6.
            var isWritten = IsOneItem(data.Catalog.Where(c => c.Source != LearnedSource && HasKey(c) && IsInUom(c)));
            var catalog = rows.Where(c => string.Equals(c.Gtin, gtin, StringComparison.Ordinal) && !(isWritten && c.Source == LearnedSource)).ToList();
            // Codul de bare spune articolul oricare ar fi unitatea: cel scris de om sau importat trece inaintea celui invatat.
            var written = catalog.Where(c => c.Source != LearnedSource).ToList();
            var sameItem = IsOneItem(written) ? catalog.Where(c => c.ItemVariantId == written[0].ItemVariantId).ToList() : catalog;
            if (IsOneItem(sameItem))
            {
                var row = written.FirstOrDefault(IsInUom) ?? sameItem.FirstOrDefault(IsOwn) ?? sameItem.FirstOrDefault(IsInUom) ?? sameItem[0];
                return Certain(row.ItemVariantId, IsOwn(row) ? row.PurchaseUomId : ResolveUom(line, data, row.ItemVariantId) ?? row.PurchaseUomId, MatchStep.Gtin, row.Id);
            }

            var barcodes = data.Barcodes.Where(b => string.Equals(b.Code, gtin, StringComparison.Ordinal)).Select(b => b.ItemVariantId).Distinct().ToList();
            if (barcodes.Count == 1)
            {
                return Certain(barcodes[0], ResolveUom(line, data, barcodes[0]), MatchStep.Gtin, null);
            }

            ambiguous = catalog.Count > 0 || barcodes.Count > 0;
        }

        // 3 si 4. Codul vanzatorului.
        if (sellerKey is not null)
        {
            var byCode = Deciding(rows.Where(c => CodeKey(c.SupplierCode) == sellerKey));
            if (byCode.Count > 0)
            {
                var inUnit = byCode.Where(IsInUnit).ToList();
                if (inUnit.Select(c => (c.ItemVariantId, c.PurchaseUomId)).Distinct().Count() == 1)
                {
                    return Certain(inUnit[0].ItemVariantId, inUnit[0].PurchaseUomId, MatchStep.SupplierCodeAndUom, inUnit[0].Id);
                }

                if (inUnit.Count == 0 && byCode.Count == 1)
                {
                    return Certain(byCode[0].ItemVariantId, byCode[0].PurchaseUomId, MatchStep.SupplierCode, byCode[0].Id);
                }

                ambiguous = true;
            }
        }

        // 5. Regula pe denumire, cu centrul de cost si proiectul ei.
        if (rule is not null)
        {
            return new MatchResult(rule.ItemVariantId, ResolveUom(line, data, rule.ItemVariantId), MatchConfidence.Certain, MatchStep.NameRule, null, rule.CostCenterId,
                rule.ProjectId);
        }

        if (name.Length > 0)
        {
            // 6. Denumirea identica cu cea dintr-un rand de catalog (scris sau confirmat de un om); in mai multe UM-uri, numai cea din unitatea liniei.
            name = catalogName;
            var sameName = Deciding(rows.Where(c => c.SupplierNameSearch is not null && c.SupplierNameSearch == name));
            var units = sameName.Any(IsInUnit) ? [.. sameName.Where(IsInUnit)] : sameName;
            if (IsOneItem(sameName) && units.Select(c => c.PurchaseUomId).Distinct().Count() == 1)
            {
                return Certain(units[0].ItemVariantId, units[0].PurchaseUomId, MatchStep.CatalogName, units[0].Id);
            }

            // 6b. Denumirea contine sau e continuta de una din catalog: doar se propune, nu se aplica.
            var partial = rows.Where(c => c.SupplierNameSearch is { Length: >= PartialNameMinLength } other
                && (name.Contains(other, StringComparison.Ordinal) || (name.Length >= PartialNameMinLength && other.Contains(name, StringComparison.Ordinal)))).ToList();
            if (IsOneItem(partial))
            {
                return new MatchResult(partial[0].ItemVariantId, partial[0].PurchaseUomId, MatchConfidence.Probable, MatchStep.CatalogNamePartial,
                    partial[0].Id, null, null);
            }

            // 8. Denumirea identica in catalogul altor furnizori, la un singur articol: doar se propune.
            var others = data.OtherNames.Where(o => o.SupplierNameSearch == name).ToList();
            if (others.Select(o => o.ItemVariantId).Distinct().Count() == 1)
            {
                return new MatchResult(others[0].ItemVariantId, ResolveUom(line, data, others[0].ItemVariantId) ?? others[0].PurchaseUomId, MatchConfidence.Probable,
                    MatchStep.OtherSupplierName, null, null, null);
            }

            ambiguous |= sameName.Count > 0 || partial.Count > 0;
        }

        // 9. Articolul implicit al furnizorului (nestocabil), pe linia necunoscuta.
        return data.DefaultItemVariantId is { } usual && !ambiguous
            ? Certain(usual, ResolveUom(line, data, usual), MatchStep.SupplierDefaultItem, null)
            : new MatchResult(null, null, MatchConfidence.None, null, null, null, null);
    }

    /// <summary>Normalizarea denumirilor (SQL-25): fara majuscule, diacritice si spatii multiple.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var lastSpace = true;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!lastSpace)
                {
                    builder.Append(' ');
                }

                lastSpace = true;
                continue;
            }

            builder.Append(char.ToLowerInvariant(c));
            lastSpace = false;
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>Denumirea normalizata, cat incape in catalog: cu ea se cauta si se tine minte o linie.</summary>
    public static string CatalogName(string? text)
    {
        var name = Normalize(text);
        return name.Length > CatalogNameLength ? name[..CatalogNameLength].TrimEnd() : name;
    }

    /// <summary>Codul furnizorului fara spatii si fara diferenta de majuscule (SupplierCodeKey, SQL-24); gol daca lipseste.</summary>
    public static string? CodeKey(string? code)
    {
        var key = code is null ? string.Empty : string.Concat(code.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        return key.Length == 0 ? null : key;
    }

    /// <summary>Tipar simplu: * inlocuieste orice text (si text gol); fara expresii regulate. Ambele texte sunt deja normalizate.</summary>
    public static bool WildcardMatch(string pattern, string text)
    {
        var parts = pattern.Split('*');
        if (parts.Length == 1)
        {
            return pattern == text;
        }

        var position = 0;
        if (!text.StartsWith(parts[0], StringComparison.Ordinal))
        {
            return false;
        }

        position = parts[0].Length;
        for (var i = 1; i < parts.Length - 1; i++)
        {
            if (parts[i].Length == 0)
            {
                continue;
            }

            var found = text.IndexOf(parts[i], position, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            position = found + parts[i].Length;
        }

        var last = parts[^1];
        return text.Length - position >= last.Length && text.EndsWith(last, StringComparison.Ordinal);
    }

    private static bool IsOneItem(IEnumerable<CatalogRow> rows) => rows.Select(c => c.ItemVariantId).Distinct().Count() == 1;

    private static MatchResult Certain(int variantId, int? uomId, MatchStep step, int? supplierItemId) =>
        new(variantId, uomId, MatchConfidence.Certain, step, supplierItemId, null, null);

    /// <summary>UM-ul liniei: maparea furnizorului pe varianta, apoi maparea generala a furnizorului, apoi codul UN/ECE din Nucleu.</summary>
    private static int? ResolveUom(IncomingLine line, SupplierMatchData data, int? variantId)
    {
        var code = line.UomCode?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        var maps = data.UomMaps.Where(m => string.Equals(m.SupplierUomCode.Trim(), code, StringComparison.OrdinalIgnoreCase)).ToList();
        var map = (variantId is null ? null : maps.FirstOrDefault(m => m.ItemVariantId == variantId)) ?? maps.FirstOrDefault(m => m.ItemVariantId is null);
        if (map is not null)
        {
            return map.UomId;
        }

        return data.UomCodes.FirstOrDefault(u => string.Equals(u.UneceCode, code, StringComparison.OrdinalIgnoreCase))?.UomId;
    }
}
