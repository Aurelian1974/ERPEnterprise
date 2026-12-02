using System.Globalization;
using System.Text;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Catalog;

/// <summary>Un rand activ din catalogul furnizorului, pentru potrivire (variantele inactive nu se incarca, A1 4.5).</summary>
public sealed record CatalogRow(int Id, int ItemVariantId, string? SupplierCode, string? SupplierNameSearch, string? Gtin, int PurchaseUomId);

/// <summary>Regula de potrivire pe denumire; tiparul e deja normalizat (PatternSearch).</summary>
public sealed record MatchRuleRow(int Id, string PatternSearch, int ItemVariantId, int Priority, int? CostCenterId, int? ProjectId);

/// <summary>Maparea UM-ului furnizorului; ItemVariantId gol = valabila pentru toate variantele furnizorului.</summary>
public sealed record UomMapRow(string SupplierUomCode, int? ItemVariantId, int UomId);

/// <summary>Codul UN/ECE al unui UM din Nucleu.</summary>
public sealed record UomCodeRow(int UomId, string UneceCode);

/// <summary>Un cod cautat in Nucleu (codul variantei sau cod de bare) si varianta lui; un cod de bare cu mai multe variante apare de mai multe ori.</summary>
public sealed record CodeVariantRow(string Code, int ItemVariantId);

/// <summary>Datele furnizorului incarcate o singura data pentru toate liniile unui document (o cursa spre baza de date).</summary>
public sealed record SupplierMatchData(IReadOnlyList<CatalogRow> Catalog, IReadOnlyList<MatchRuleRow> Rules, IReadOnlyList<UomMapRow> UomMaps,
    IReadOnlyList<UomCodeRow> UomCodes, IReadOnlyList<CodeVariantRow> VariantCodes, IReadOnlyList<CodeVariantRow> Barcodes);

/// <summary>
/// Potrivirea unei linii primite cu varianta noastra (A1 4.3), in ordinea pasilor, oprita la prima potrivire sigura. Logica e pura (fara baza de date),
/// ca sa poata fi verificata cu un tabel de cazuri (A1-A7). Pasul 7 (linia comenzii deschise) vine cu comenzile, in A3.
/// </summary>
public static class SupplierMatcher
{
    /// <summary>Lungimea minima a textului comun la potrivirea partiala pe denumire (pasul 6b).</summary>
    public const int PartialNameMinLength = 12;

    public static MatchResult Match(IncomingLine line, SupplierMatchData data)
    {
        var lineUom = ResolveUom(line, data, variantId: null);
        var sellerKey = CodeKey(line.SellerCode);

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
            var catalog = data.Catalog.Where(c => c.Gtin is not null && string.Equals(c.Gtin, gtin, StringComparison.Ordinal)).ToList();
            if (catalog.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                var row = catalog.FirstOrDefault(c => c.PurchaseUomId == lineUom) ?? catalog[0];
                return Certain(row.ItemVariantId, lineUom ?? row.PurchaseUomId, MatchStep.Gtin, row.Id);
            }

            var barcodes = data.Barcodes.Where(b => string.Equals(b.Code, gtin, StringComparison.Ordinal)).Select(b => b.ItemVariantId).Distinct().ToList();
            if (barcodes.Count == 1)
            {
                return Certain(barcodes[0], ResolveUom(line, data, barcodes[0]), MatchStep.Gtin, null);
            }
        }

        // 3 si 4. Codul vanzatorului.
        if (sellerKey is not null)
        {
            var byCode = data.Catalog.Where(c => CodeKey(c.SupplierCode) == sellerKey).ToList();
            if (byCode.Count > 0)
            {
                var sameUom = byCode.Where(c => lineUom is not null && c.PurchaseUomId == ResolveUom(line, data, c.ItemVariantId)).ToList();
                if (sameUom.Count == 1 || (sameUom.Count > 1 && sameUom.Select(c => c.ItemVariantId).Distinct().Count() == 1))
                {
                    return Certain(sameUom[0].ItemVariantId, sameUom[0].PurchaseUomId, MatchStep.SupplierCodeAndUom, sameUom[0].Id);
                }

                if (sameUom.Count == 0 && byCode.Count == 1)
                {
                    return Certain(byCode[0].ItemVariantId, byCode[0].PurchaseUomId, MatchStep.SupplierCode, byCode[0].Id);
                }
            }
        }

        var name = Normalize(line.Name);
        if (name.Length > 0)
        {
            // 5. Regulile pe denumire, in ordinea prioritatii; prima potrivita castiga.
            foreach (var rule in data.Rules.OrderBy(r => r.Priority).ThenBy(r => r.Id))
            {
                if (WildcardMatch(rule.PatternSearch, name))
                {
                    return new MatchResult(rule.ItemVariantId, ResolveUom(line, data, rule.ItemVariantId), MatchConfidence.Certain, MatchStep.NameRule, null,
                        rule.CostCenterId, rule.ProjectId);
                }
            }

            // 6. Denumirea identica cu cea dintr-un rand de catalog (scris sau confirmat de un om).
            var sameName = data.Catalog.Where(c => c.SupplierNameSearch is not null && c.SupplierNameSearch == name).ToList();
            if (sameName.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                return Certain(sameName[0].ItemVariantId, sameName[0].PurchaseUomId, MatchStep.CatalogName, sameName[0].Id);
            }

            // 6b. Denumirea contine sau e continuta de una din catalog: doar se propune, nu se aplica.
            var partial = data.Catalog.Where(c => c.SupplierNameSearch is { Length: >= PartialNameMinLength } other
                && (name.Contains(other, StringComparison.Ordinal) || (name.Length >= PartialNameMinLength && other.Contains(name, StringComparison.Ordinal)))).ToList();
            if (partial.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                return new MatchResult(partial[0].ItemVariantId, partial[0].PurchaseUomId, MatchConfidence.Probable, MatchStep.CatalogNamePartial,
                    partial[0].Id, null, null);
            }
        }

        return new MatchResult(null, null, MatchConfidence.None, null, null, null, null);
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
