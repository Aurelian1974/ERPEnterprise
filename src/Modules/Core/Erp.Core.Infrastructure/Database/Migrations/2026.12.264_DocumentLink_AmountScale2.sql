-- Precizia legaturilor intre documente (02.01, 3.6.2; NUCLEU, decizia D2; PLAN-NUCLEU N1.6): valorile preluate (Amount in moneda
-- documentului, AmountRon in lei) sunt valori de linie, deci decimal(19,2) (SQL-07), iar cantitatea ramane decimal(19,6). Regula restului
-- (preluarea care inchide sursa ia diferenta exacta) e in core.usp_DocumentLink_Consume. Migrarea se opreste daca o legatura are zecimale
-- nenule dupa a doua: rotunjirea lor ar schimba valori deja preluate.
IF EXISTS (SELECT 1 FROM core.DocumentLink WHERE Amount <> ROUND(Amount, 2) OR AmountRon <> ROUND(AmountRon, 2))
BEGIN
    DECLARE @Ids nvarchar(1000) = (SELECT STRING_AGG(CAST(Id AS nvarchar(20)), N', ')
                                   FROM (SELECT TOP (20) Id FROM core.DocumentLink
                                         WHERE Amount <> ROUND(Amount, 2) OR AmountRon <> ROUND(AmountRon, 2) ORDER BY Id) AS d);
    DECLARE @Message nvarchar(2048) = CONCAT(N'Legături cu valori cu mai mult de două zecimale (Id, primele 20): ', @Ids,
        N'. Corectați-le înainte de actualizare.');
    THROW 50021, @Message, 1;
END;
GO

DROP INDEX IX_DocumentLink_SourceLine ON core.DocumentLink;
DROP INDEX IX_DocumentLink_SourceDocument ON core.DocumentLink;
ALTER TABLE core.DocumentLink ALTER COLUMN Amount decimal(19,2) NULL;
ALTER TABLE core.DocumentLink ALTER COLUMN AmountRon decimal(19,2) NULL;
CREATE INDEX IX_DocumentLink_SourceLine ON core.DocumentLink (SourceDocumentType, SourceLineId, ConsumptionGroup) INCLUDE (Qty, Amount, AmountRon, State);
CREATE INDEX IX_DocumentLink_SourceDocument ON core.DocumentLink (SourceDocumentType, SourceDocumentId) INCLUDE (ConsumptionGroup, Qty, Amount, AmountRon, State);
GO

-- Tipul tabelar nu se modifica: procedurile care il folosesc se sterg aici si le recreeaza Programmability (CREATE OR ALTER, la fiecare rulare).
DROP PROCEDURE IF EXISTS core.usp_DocumentLink_Consume;
DROP PROCEDURE IF EXISTS core.usp_DocumentLink_Available;
DROP TYPE core.DocumentLinkLineList;
GO

CREATE TYPE core.DocumentLinkLineList AS TABLE (
    SourceModule       varchar(10)   NOT NULL,
    SourceDocumentType varchar(40)   NOT NULL,
    SourceDocumentId   bigint        NOT NULL,
    SourceLineId       bigint        NULL,
    ConsumptionGroup   varchar(20)   NULL,
    SourceStatus       tinyint       NULL,
    SourceQty          decimal(19,6) NULL,
    SourceAmount       decimal(19,2) NULL,
    SourceAmountRon    decimal(19,2) NULL,
    DestLineId         bigint        NULL,
    Qty                decimal(19,6) NULL,
    Amount             decimal(19,2) NULL,
    AmountRon          decimal(19,2) NULL
);
GO
