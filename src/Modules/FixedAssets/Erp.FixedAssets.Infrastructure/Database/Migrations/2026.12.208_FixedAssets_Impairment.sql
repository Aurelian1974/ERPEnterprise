-- 02.15 M4 3.2, pasul M4.3: deprecierea (MVM-DEP) si reluarea ei (MVM-DEPR) pe documentul de modificare a valorii. Linia primeste valoarea
-- recuperabila din raportul de evaluare (RecoverableValue); suma deprecierii sau a reluarii se calculeaza la validare din valoarea neta a fisei si se
-- pastreaza in Amount. Tipul fa.AssetValueChangeLineList se reface cu RecoverableValue (procedura de salvare se recreeaza din Programmability).

ALTER TABLE fa.AssetValueChangeLine ADD RecoverableValue decimal(19,4) NULL
    CONSTRAINT CK_AssetValueChangeLine_Recoverable CHECK (RecoverableValue >= 0);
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
    RecoverableValue          decimal(19,4)  NULL
);
GO
