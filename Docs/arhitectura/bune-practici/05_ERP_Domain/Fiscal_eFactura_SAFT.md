# Bune practici · Fiscal: e-Factura, SAF-T, declarații (`TST-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: generarea și validarea fișierelor fiscale (e-Factura, SAF-T, declarații).
- Reguli legate: specificațiile modulelor 02.14 Integrări și 02.02 Finanțe (declarații); sursele oficiale din [SURSE.md](../SURSE.md), de reverificat la fiecare modificare legislativă.

Fișier în lucru: are deocamdată numai regula mutată din teste (T5); cele din interfață vin la T6, iar trimiterile la specificații și regulile candidate la T7 ([plan](../PLAN-STANDARDE.md)). Specificațiile rămân sursa pentru domeniu (decizia DS3).

## TST-06 — Teste de conformitate fiscală pe fișiere de referință, cu schemele și validatoarele oficiale ANAF, în versiunea actuală
- Nivel: O
- Detalii: Teste de conformitate fiscală pe fișiere de referință: XML-urile generate (e-Factura, SAF-T, declarații) se validează cu schemele și validatoarele oficiale ANAF, în versiunea actuală.
- Motiv: Un XML respins de ANAF înseamnă o factură netransmisă sau o declarație nedepusă.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire
