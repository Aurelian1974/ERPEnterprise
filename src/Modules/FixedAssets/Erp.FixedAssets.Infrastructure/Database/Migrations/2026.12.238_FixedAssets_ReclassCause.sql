-- 02.15 M4 3.2, raspunsul 9 al expertului contabil (12.12.2026): cauza reclasificarii pe linie.
-- * ReclassCause: 1 = reclasificare (durata fiscala ramane, HG 2139/2004), 2 = corectarea incadrarii (durata fiscala in intervalul clasei corecte);
-- * TaxPriorYearsDifference: la corectarea incadrarii, diferenta de amortizare fiscala a anilor anteriori (amortizarea recalculata cu durata noua
--   minus cea realizata pana la 1 ianuarie al anului efectului), numai pe metoda liniara; informativa.
-- Tipul fa.AssetValueChangeLineList se reface cu ReclassCause (procedura de salvare se recreeaza din Programmability).

ALTER TABLE fa.AssetValueChangeLine ADD
    ReclassCause             tinyint        NULL CONSTRAINT CK_AssetValueChangeLine_ReclassCause CHECK (ReclassCause IN (1, 2)),
    TaxPriorYearsDifference  decimal(19,4)  NULL;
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
    ReclassCause              tinyint        NULL
);
GO
