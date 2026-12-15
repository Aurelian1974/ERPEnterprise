# Bune practici · Documente validate și ștergerea datelor (`SQL-, UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: ștergeri, dezactivări, corecții ale documentelor validate, în SQL, C# și interfață.
- Reguli legate: principiul P3 (document validat = imuabil, corecție prin storno); auditul imuabil (`SP-21`).

Fișier în lucru: are deocamdată numai regula mutată din SQL la pasul T3; regulile din backend și interfață vin la T5–T6, iar trimiterile la specificații și regulile candidate la T7 ([plan](../PLAN-STANDARDE.md)). Specificațiile rămân sursa pentru domeniu (decizia DS3).

## SQL-20 — Datele de business nu se șterg fizic după ce au fost folosite
- Nivel: O
- Detalii: Datele de business nu se șterg fizic după ce au fost folosite: nomenclatoarele se dezactivează, documentele validate se stornează (P3). Ștergerea fizică e permisă doar pentru ciorne și date tehnice (outbox procesat după retenție).
- Motiv: Un document sau un nomenclator șters lasă fără explicație tot ce a fost calculat pe baza lui.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
