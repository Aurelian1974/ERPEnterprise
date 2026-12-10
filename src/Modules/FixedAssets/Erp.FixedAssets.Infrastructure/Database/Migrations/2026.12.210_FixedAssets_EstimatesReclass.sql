-- 02.15 M4 3.2, pasul M4.6: schimbarea estimarilor (MVM-DNU) si reclasificarea in alta grupa (MVM-RCL) pe documentul de modificare a valorii.
-- * NewClassificationId: clasa noua din catalog (optionala) la reclasificare;
-- * OldAssetGroupId, OldClassificationId: grupa si clasa fisei de dinaintea validarii, pentru stornare.
-- Tipul fa.AssetValueChangeLineList se reface cu NewClassificationId (procedura de salvare se recreeaza din Programmability).

ALTER TABLE fa.AssetValueChangeLine ADD
    NewClassificationId  int  NULL CONSTRAINT FK_AssetValueChangeLine_NewClassification REFERENCES fa.AssetClassification (Id),
    OldAssetGroupId      int  NULL CONSTRAINT FK_AssetValueChangeLine_OldGroup REFERENCES fa.AssetGroup (Id),
    OldClassificationId  int  NULL CONSTRAINT FK_AssetValueChangeLine_OldClassification REFERENCES fa.AssetClassification (Id);
GO

CREATE INDEX IX_AssetValueChangeLine_NewClassification ON fa.AssetValueChangeLine (NewClassificationId) WHERE NewClassificationId IS NOT NULL;
CREATE INDEX IX_AssetValueChangeLine_OldGroup ON fa.AssetValueChangeLine (OldAssetGroupId) WHERE OldAssetGroupId IS NOT NULL;
CREATE INDEX IX_AssetValueChangeLine_OldClassification ON fa.AssetValueChangeLine (OldClassificationId) WHERE OldClassificationId IS NOT NULL;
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
    NewClassificationId       int            NULL
);
GO
