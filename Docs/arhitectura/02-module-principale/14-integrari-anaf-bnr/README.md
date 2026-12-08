# 02.14 · Integrări ANAF și BNR

Stare: specificație propusă (08.12.2026), scrisă pe sursele ANAF verificate la aceeași dată.

- [Specificația modulului](INTEGRARI-ANAF-BNR.md): I1 conexiunea ANAF (OAuth), I2 e-Factura emisă, I3 e-Factura primită, I4 validatoare și DUKIntegrator, I5 RO e-TVA (P300), I6 e-Transport, I7 cursul BNR.
- [Planul de implementare](PLAN-INTEGRARI.md).

Vezi documentul principal: [MODULE_PRINCIPALE.md](../MODULE_PRINCIPALE.md).

Notă (21.11.2026): până la acest modul, preluarea zilnică a cursurilor BNR rulează în `Erp.Worker` (jobul `core-bnr-rates`) și la cerere din Configurare › Cursuri valutare; detaliile sunt în [Nucleu, 3.5 și 4.3](../01-nucleu/NUCLEU.md). Modulul poate prelua jobul folosind `IExchangeRateWriter`.
