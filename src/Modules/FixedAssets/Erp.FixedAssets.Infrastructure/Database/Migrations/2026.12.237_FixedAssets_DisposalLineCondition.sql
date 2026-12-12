-- Starea bunului pe fiecare fisa a iesirii (02.15 M5.1, plan 5.1): fa.AssetDisposalLine.ConditionNote, constatarea comisiei pentru fisa, tiparita in
-- procesul-verbal de scoatere din functiune. Tipul liniilor primeste coloana; procedura de salvare se recreeaza din Programmability.
ALTER TABLE fa.AssetDisposalLine ADD ConditionNote nvarchar(500) NULL;
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetDisposal_Save;
DROP TYPE fa.AssetDisposalLineList;
GO

CREATE TYPE fa.AssetDisposalLineList AS TABLE (
    AssetId        bigint         NOT NULL PRIMARY KEY,
    SourceLineId   bigint         NULL,
    IncomeAmount   decimal(19,2)  NULL,
    ConditionNote  nvarchar(500)  NULL
);
GO
