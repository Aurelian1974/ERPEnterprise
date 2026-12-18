# 02.10 · Vânzări retail (POS)

Stare: de făcut. Aici va sta documentul detaliat al modulului, cu diagramele lui.

Vezi documentul principal: [MODULE_PRINCIPALE.md](../MODULE_PRINCIPALE.md).

## Cerințe preluate pentru implementare

- **Seria pe bon** (din R116, revizuirea G35; mutată aici la 18.12.2026). Bonul se postează în stoc ca fapt extern (`IsExternalFact`), deci `inv.usp_Serial_ResolveForMovements` nu verifică acum la ieșire dacă seria e a firmei, e în stoc și e în gestiunea sursă. Numărul seriei e unic pe model în toată baza, nu pe firmă, iar `inv.usp_StockMovement_Post` ar schimba starea, gestiunea și clientul seriei găsite, inclusiv al uneia a altei firme. La modelele citite doar la ieșire, o serie existentă refuză bonul (54463), contrar regulii că faptul extern se acceptă mereu. Azi fără efect: `PostPosReceipts` nu trimite serii. Înainte ca bonul să poarte seria: verificarea seriei pe firmă și pe stoc și la faptul extern, plus hotărârea pentru bonul cu o serie străină sau care nu e în stoc (refuz sau mișcare fără serie, semnalată).
