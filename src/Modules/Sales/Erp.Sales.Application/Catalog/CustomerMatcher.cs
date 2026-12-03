using System.Globalization;
using System.Text;
using Erp.Sales.Contracts;

namespace Erp.Sales.Application.Catalog;

/// <summary>Un rand activ din catalogul clientului, pentru potrivire (variantele inactive nu se incarca).</summary>
public sealed record CustomerCatalogRow(int Id, int ItemVariantId, string? CustomerCode, string? CustomerNameSearch, int OrderUomId);

/// <summary>Codul UN/ECE al unui UM din Nucleu.</summary>
public sealed record UomCodeRow(int UomId, string UneceCode);

/// <summary>Un cod cautat in Nucleu (SKU sau cod de bare), varianta lui si UM-ul legat de codul de bare (daca exista).</summary>
public sealed record CodeVariantRow(string Code, int ItemVariantId, int? UomId);

/// <summary>Datele clientului incarcate o singura data pentru toate liniile unei comenzi primite.</summary>
public sealed record CustomerMatchData(IReadOnlyList<CustomerCatalogRow> Catalog, IReadOnlyList<UomCodeRow> UomCodes, IReadOnlyList<CodeVariantRow> VariantCodes,
    IReadOnlyList<CodeVariantRow> Barcodes);

/// <summary>
/// Potrivirea unei linii primite de la client cu varianta noastra (V1 4.4), in ordinea pasilor, oprita la prima potrivire sigura. Logica e pura
/// (fara baza de date), ca sa fie verificata cu un tabel de cazuri. Normalizarea denumirilor e cea din Achizitii (SQL-25).
/// </summary>
public static class CustomerMatcher
{
    /// <summary>Lungimea minima a textului comun la potrivirea partiala pe denumire (pasul 6).</summary>
    public const int PartialNameMinLength = 12;

    public static CustomerMatchResult Match(CustomerIncomingLine line, CustomerMatchData data)
    {
        var lineUom = ResolveUom(line.UomCode, data);

        // 1. Codul nostru (SKU-ul variantei) trimis de client.
        if (!string.IsNullOrWhiteSpace(line.OurCode))
        {
            var variants = data.VariantCodes.Where(v => string.Equals(v.Code, line.OurCode.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(v => v.ItemVariantId).Distinct().ToList();
            if (variants.Count == 1)
            {
                return new CustomerMatchResult(variants[0], lineUom, CustomerMatchConfidence.Certain, CustomerMatchStep.OurCode, null);
            }
        }

        // 2. GTIN = un cod de bare din Nucleu care duce la o singura varianta (da si UM-ul, daca e legat de unul).
        if (!string.IsNullOrWhiteSpace(line.Gtin))
        {
            var gtin = line.Gtin.Trim();
            var barcodes = data.Barcodes.Where(b => string.Equals(b.Code, gtin, StringComparison.Ordinal)).ToList();
            if (barcodes.Select(b => b.ItemVariantId).Distinct().Count() == 1)
            {
                return new CustomerMatchResult(barcodes[0].ItemVariantId, barcodes[0].UomId ?? lineUom, CustomerMatchConfidence.Certain, CustomerMatchStep.Gtin, null);
            }
        }

        // 3 si 4. Codul clientului: cu acelasi UM, apoi un singur rand in alt UM (UM de confirmat cand linia are alt UM decat randul).
        var codeKey = CodeKey(line.CustomerCode);
        if (codeKey is not null)
        {
            var byCode = data.Catalog.Where(c => CodeKey(c.CustomerCode) == codeKey).ToList();
            var sameUom = byCode.Where(c => lineUom is not null && c.OrderUomId == lineUom).ToList();
            if (sameUom.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                return new CustomerMatchResult(sameUom[0].ItemVariantId, sameUom[0].OrderUomId, CustomerMatchConfidence.Certain,
                    CustomerMatchStep.CustomerCodeAndUom, sameUom[0].Id);
            }

            if (sameUom.Count == 0 && byCode.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                var row = byCode[0];
                return new CustomerMatchResult(row.ItemVariantId, row.OrderUomId, CustomerMatchConfidence.Certain, CustomerMatchStep.CustomerCode, row.Id,
                    UomToConfirm: lineUom is not null && lineUom != row.OrderUomId);
            }
        }

        var name = Normalize(line.Name);
        if (name.Length > 0)
        {
            // 5. Denumirea identica cu cea dintr-un rand de catalog al clientului, dupa normalizare.
            var sameName = data.Catalog.Where(c => c.CustomerNameSearch is not null && c.CustomerNameSearch == name).ToList();
            if (sameName.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                return new CustomerMatchResult(sameName[0].ItemVariantId, sameName[0].OrderUomId, CustomerMatchConfidence.Certain, CustomerMatchStep.CatalogName,
                    sameName[0].Id);
            }

            // 6. Denumirea contine sau e continuta de una din catalog (minim 12 caractere comune): doar se propune.
            var partial = data.Catalog.Where(c => c.CustomerNameSearch is { Length: >= PartialNameMinLength } other
                && (name.Contains(other, StringComparison.Ordinal) || (name.Length >= PartialNameMinLength && other.Contains(name, StringComparison.Ordinal)))).ToList();
            if (partial.Select(c => c.ItemVariantId).Distinct().Count() == 1)
            {
                return new CustomerMatchResult(partial[0].ItemVariantId, partial[0].OrderUomId, CustomerMatchConfidence.Probable,
                    CustomerMatchStep.CatalogNamePartial, partial[0].Id);
            }
        }

        return new CustomerMatchResult(null, lineUom, CustomerMatchConfidence.None, null, null);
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

    /// <summary>Codul clientului fara spatii si fara diferenta de majuscule (CustomerCodeKey, SQL-24); gol daca lipseste.</summary>
    public static string? CodeKey(string? code)
    {
        var key = code is null ? string.Empty : string.Concat(code.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        return key.Length == 0 ? null : key;
    }

    private static int? ResolveUom(string? uomCode, CustomerMatchData data)
    {
        var code = uomCode?.Trim();
        return string.IsNullOrEmpty(code) ? null : data.UomCodes.FirstOrDefault(u => string.Equals(u.UneceCode, code, StringComparison.OrdinalIgnoreCase))?.UomId;
    }
}
