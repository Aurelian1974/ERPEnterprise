-- Contul contabil ales pe linia documentului de casa (F1 3.3, C2 3.3 GlAccountOverride; adaugat pe 30.11.2026): obligatoriu la validare cand
-- tipul de operatiune nu are cont corespondent (INC-DIVERSE, PLATA-DIVERSE). Tipul tabel se reface; procedura care il foloseste se recreeaza
-- din Programmability dupa migrari.
ALTER TABLE fin.CashDocumentLine ADD GlAccountCode nvarchar(20) NULL;
GO

DROP PROCEDURE IF EXISTS fin.usp_CashDocument_Save;
DROP TYPE fin.CashDocumentLineList;
GO

CREATE TYPE fin.CashDocumentLineList AS TABLE (
    LineNumber               smallint      NOT NULL PRIMARY KEY,
    TreasuryOperationTypeId  int           NOT NULL,
    Amount                   decimal(19,2) NOT NULL,
    AmountRon                decimal(19,2) NOT NULL,
    CounterTreasuryAccountId int           NULL,
    SettlementRef            nvarchar(100) NULL,
    CostCenterId             int           NULL,
    ProjectId                int           NULL,
    Note                     nvarchar(500) NULL,
    GlAccountCode            nvarchar(20)  NULL
);
GO
