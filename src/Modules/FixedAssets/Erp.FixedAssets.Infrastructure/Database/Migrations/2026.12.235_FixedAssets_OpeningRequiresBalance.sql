-- Setarea care face blocanta verificarea OPENING_ASSETS (02.15 M2 3.8, 7; plan 5.1): cu OpeningRequiresBalance = 1, ciorna MFI-INI se valideaza numai
-- cand totalurile preluarii pe contul grupei egaleaza balanta de deschidere (altfel 65105 FA_OPENING_BALANCE_MISMATCH). Implicit 0: verificarea doar informeaza.
ALTER TABLE fa.FixedAssetSettings ADD OpeningRequiresBalance bit NOT NULL CONSTRAINT DF_FixedAssetSettings_OpeningBalance DEFAULT (0);
