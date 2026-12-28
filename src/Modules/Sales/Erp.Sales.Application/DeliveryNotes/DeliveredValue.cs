using Erp.Core.Contracts;

namespace Erp.Sales.Application.DeliveryNotes;

/// <summary>
/// Partea dintr-o valoare a liniei de aviz (418 si TVA-ul neexigibil) luata de o stornare, un retur sau o factura. Fiecare ia diferenta dintre valorile
/// rotunjite ale cantitatii iesite pana la ea si cu ea, deci partile luate pe rand se aduna exact la valoarea liniei, in orice ordine si oricat de mici sunt.
/// Cat a iesit se citeste cu avizul blocat (IDeliveryNoteStore.LockAsync), altfel doua parti luate deodata ar pleca de la aceeasi cantitate. O parte care revine
/// (factura stornata integral, refuzul sters din ciorna) dupa ce alta a fost luata peste ea poate lasa un ban: limita scrisa la V4 3.9.
/// </summary>
public static class DeliveredValue
{
    /// <param name="total">Valoarea liniei de aviz.</param>
    /// <param name="qtyBase">Cantitatea liniei.</param>
    /// <param name="settled">Cat a iesit deja din ea: stornat (si in ciorna), returnat nefacturat, facturat.</param>
    /// <param name="part">Cat iese acum.</param>
    public static decimal Part(decimal total, decimal qtyBase, decimal settled, decimal part, PrecisionInfo amounts) => qtyBase == 0m
        ? 0m
        : PrecisionRounding.Amount(total * (settled + part) / qtyBase, amounts) - PrecisionRounding.Amount(total * settled / qtyBase, amounts);
}
