-- Rezerva din reevaluare la aportul simplu (plan 5.4, 13.12.2026; Codul fiscal art. 26 alin. (6)): textul nu spune clar cand se impoziteaza partea
-- aferenta valorii neamortizate, fiindca aportul nu are cheltuiala. ContributionReserveTaxable = 1 (implicit, citirea A): rezerva TAX ramasa la aport
-- devine impozabila in perioada aportului (RevaluationReserveTaxable); 0 (citirea B): ramane latenta. Pozitia se noteaza in politica fiscala a firmei.
ALTER TABLE fa.FixedAssetSettings ADD ContributionReserveTaxable bit NOT NULL CONSTRAINT DF_FixedAssetSettings_ContributionReserve DEFAULT (1);
