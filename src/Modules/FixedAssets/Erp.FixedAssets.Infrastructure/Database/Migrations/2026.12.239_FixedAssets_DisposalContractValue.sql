-- Valoarea din contract pe donatie (02.15 M5.5; raspunsul 4 al expertului contabil, 12.12.2026): fa.AssetDisposalLine.ContractValue, valoarea
-- bunului din contractul de donatie sau de sponsorizare, informativa (cheltuiala si baza creditului fiscal raman valoarea neta contabila); ecranul
-- avertizeaza cand difera de valoarea neta. Tipul liniilor primeste coloana; procedura de salvare se recreeaza din Programmability.
ALTER TABLE fa.AssetDisposalLine ADD ContractValue decimal(19,2) NULL
    CONSTRAINT CK_AssetDisposalLine_ContractValue CHECK (ContractValue >= 0);
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetDisposal_Save;
DROP TYPE fa.AssetDisposalLineList;
GO

CREATE TYPE fa.AssetDisposalLineList AS TABLE (
    AssetId        bigint         NOT NULL PRIMARY KEY,
    SourceLineId   bigint         NULL,
    IncomeAmount   decimal(19,2)  NULL,
    ConditionNote  nvarchar(500)  NULL,
    ContractValue  decimal(19,2)  NULL
);
GO
