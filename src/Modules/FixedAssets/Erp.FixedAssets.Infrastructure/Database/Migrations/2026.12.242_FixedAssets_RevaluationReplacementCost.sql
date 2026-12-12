-- 02.15 M4 3.2, raspunsul 6 al expertului contabil (12.12.2026): costul de inlocuire brut din raportul evaluatorului pe linia reevaluarii. La fisa
-- cu valoarea neta zero, cand exista, da valoarea bruta noua (amortizarea = costul de inlocuire - valoarea justa); fara el ramane metoda neta.
-- Tipul fa.AssetValueChangeLineList se reface cu ReplacementCost (procedura de salvare se recreeaza din Programmability).

ALTER TABLE fa.AssetValueChangeLine ADD ReplacementCost decimal(19,4) NULL;
GO

ALTER TABLE fa.AssetValueChangeLine ADD CONSTRAINT CK_AssetValueChangeLine_ReplacementCost
    CHECK (ReplacementCost IS NULL OR (ReplacementCost > 0 AND RecoverableValue IS NOT NULL AND ReplacementCost >= RecoverableValue));
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetValueChange_Save;
DROP TYPE fa.AssetValueChangeLineList;
GO

CREATE TYPE fa.AssetValueChangeLineList AS TABLE (
    LineNumber                smallint       NOT NULL PRIMARY KEY,
    AssetId                   bigint         NOT NULL,
    BookCode                  varchar(4)     NULL,
    Amount                    decimal(19,4)  NULL,
    RemainingLifeMonths       smallint       NULL,
    AsComponent               bit            NOT NULL,
    ComponentName             nvarchar(200)  NULL,
    SourceDocumentType        varchar(40)    NULL,
    SourceDocumentId          bigint         NULL,
    SourceLineId              bigint         NULL,
    NewAssetGroupId           int            NULL,
    NewDepreciationProfileId  int            NULL,
    NewSalvageValue           decimal(19,4)  NULL,
    NewUnitsTotal             decimal(19,4)  NULL,
    Notes                     nvarchar(400)  NULL,
    RecoverableValue          decimal(19,4)  NULL,
    NewClassificationId       int            NULL,
    ReclassCause              tinyint        NULL,
    ReplacementCost           decimal(19,4)  NULL
);
GO
