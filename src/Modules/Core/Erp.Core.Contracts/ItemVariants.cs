namespace Erp.Core.Contracts;

/// <summary>Varianta gasita sau creata pentru o combinatie de valori de axa (02.01, 3.3.1).</summary>
/// <param name="Created">Adevarat daca varianta a fost creata acum (modul „la prima utilizare”).</param>
public sealed record EnsuredVariant(int VariantId, bool IsActive, bool Created);

/// <summary>
/// Variantele articolelor pentru celelalte module (02.01, 3.3.1): un document alege valorile axelor, iar Nucleul intoarce varianta (o creeaza la nevoie, cu SKU si
/// denumire din sabloanele familiei). La validarea documentului, modulul marcheaza varianta ca folosita: de atunci modelul articolului si axele familiei nu se mai schimba.
/// Ambele operatii ruleaza in tranzactia curenta a apelantului.
/// </summary>
public interface IItemVariantService
{
    /// <summary>Valorile trebuie sa fie permise pe model (CORE_VARIANT_VALUE_NOT_ALLOWED); un articol fara axe primeste varianta implicita.</summary>
    Task<EnsuredVariant> EnsureAsync(int itemId, int? value1, int? value2, int? value3, CancellationToken ct);

    /// <summary>Prima utilizare a variantei intr-un document validat; idempotent.</summary>
    Task MarkUsedAsync(int variantId, CancellationToken ct);
}
