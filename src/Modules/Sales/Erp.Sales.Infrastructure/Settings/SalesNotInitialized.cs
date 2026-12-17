using Erp.Core.Contracts;

namespace Erp.Sales.Infrastructure.Settings;

/// <summary>
/// Firma fara rand in sales.SalesSettings: il creeaza Worker-ul din evenimentul de firma, la cateva secunde dupa crearea ei (V1 3.9).
/// Mesajul spune ce e de facut, fiindca asteptarea nu ajuta cand Worker-ul e oprit.
/// </summary>
internal static class SalesNotInitialized
{
    public static ErpException Error() => new(ErpErrorKind.Conflict, "SALES_SETTINGS_INVALID",
        "Vânzările nu sunt inițializate pentru firmă. Pentru o firmă nouă, inițializarea se face automat în câteva secunde: reîncărcați pagina. "
        + "Dacă mesajul rămâne, administratorul verifică serviciul ErpWorker de pe server.");
}
