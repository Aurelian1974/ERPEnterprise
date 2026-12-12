-- Motivul trecerii mijlocului fix in obiecte de inventar (02.15 M5 3.7, raspunsul 2 al expertului contabil, plan 5.1): 1 corectia unei erori din
-- exercitiul curent, 2 corectia unei erori din exercitiile anterioare (nota pe 1174), 3 bunul nu mai indeplineste conditiile de mijloc fix.
-- Numai la IMF-OB (TO_OB); ciornele existente il primesc la urmatoarea salvare.
ALTER TABLE fa.AssetDisposal ADD ToInUseCause tinyint NULL
    CONSTRAINT CK_AssetDisposal_ToInUseCause CHECK (ToInUseCause IN (1, 2, 3));
GO
