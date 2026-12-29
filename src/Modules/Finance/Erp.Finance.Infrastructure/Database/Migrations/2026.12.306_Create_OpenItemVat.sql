-- 02.02 (F3 3.7, C4 3.1; R207): TVA la incasare pe cote. O plata face exigibila aceeasi parte din baza si din TVA-ul fiecarei cote, iar nota de credit scade cota
-- liniei ei, deci partida tine randurile amanate ale documentului, cu cheia randurilor din fin.VatEntry (tipul de operatiune si cota).
-- Sumele sunt in sensul documentului (negative pe nota de credit), oricare ar fi rolul; VatOnCollectionRon = TVA-ul trecut pe 4428 (la furnizor, numai partea
-- dedusa). Randurile exigibile la data facturii (scutit, taxare inversa) nu sunt aici. Fara migrare de date: partidele de dinainte nu au randuri si raman
-- proportionale pana la inchidere, cu notele si desfacerile lor.
-- SQL-19, exceptie: fara coloanele de audit si RowVersion, ca fin.OpenItemSchedule: randurile se scriu o singura data, in aceeasi tranzactie cu partida lor
-- (fin.usp_OpenItem_Create), care are CreatedAt si CreatedBy, si nu se modifica niciodata.
CREATE TABLE fin.OpenItemVat (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_OpenItemVat PRIMARY KEY,
    OpenItemId          bigint            NOT NULL CONSTRAINT FK_OpenItemVat_OpenItem REFERENCES fin.OpenItem (Id),
    OperationTypeCode   nvarchar(20)      NOT NULL,
    VatRateCode         nvarchar(10)      NOT NULL,
    VatRatePercent      decimal(5,2)      NOT NULL,
    BaseRon             decimal(19,2)     NOT NULL,
    VatRon              decimal(19,2)     NOT NULL,
    VatOnCollectionRon  decimal(19,2)     NOT NULL,
    CONSTRAINT UQ_OpenItemVat_OpenItemId_OperationTypeCode_VatRateCode UNIQUE (OpenItemId, OperationTypeCode, VatRateCode)
);
GO
-- Cheia randului exigibil, aceeasi; InvoiceVatRon = tot TVA-ul partii exigibile, VatAmountRon ramane TVA-ul mutat de pe 4428. Lipsesc la partidele de dinainte.
ALTER TABLE fin.VatCashEntry ADD
    OperationTypeCode  nvarchar(20)   NULL,
    VatRateCode        nvarchar(10)   NULL,
    VatRatePercent     decimal(5,2)   NULL,
    InvoiceVatRon      decimal(19,2)  NULL;
GO
ALTER TABLE fin.VatCashEntry ADD CONSTRAINT CK_VatCashEntry_Rate CHECK (
    (OperationTypeCode IS NULL AND VatRateCode IS NULL AND VatRatePercent IS NULL AND InvoiceVatRon IS NULL)
    OR (OperationTypeCode IS NOT NULL AND VatRateCode IS NOT NULL AND VatRatePercent IS NOT NULL AND InvoiceVatRon IS NOT NULL));
GO
-- Randurile de TVA pe cote ale unei partide sau ale unei parti exigibile (SP-07): fin.usp_OpenItem_Create, fin.usp_VatEntry_WriteExigible si _WriteExigibleBase.
CREATE TYPE fin.VatRateAmountList AS TABLE (
    OperationTypeCode   nvarchar(20)   NOT NULL,
    VatRateCode         nvarchar(10)   NOT NULL,
    VatRatePercent      decimal(5,2)   NOT NULL,
    BaseRon             decimal(19,2)  NOT NULL,
    VatRon              decimal(19,2)  NOT NULL,
    VatOnCollectionRon  decimal(19,2)  NOT NULL,
    PRIMARY KEY (OperationTypeCode, VatRateCode)
);
GO
-- Partile devenite exigibile, pe document si cota: fin.usp_VatCashEntry_Write. AllocationId lipseste la nota de credit.
CREATE TYPE fin.VatCashEntryList AS TABLE (
    RowNo               int            NOT NULL PRIMARY KEY,
    OpenItemId          bigint         NOT NULL,
    AllocationId        bigint         NULL,
    ExigibilityDate     date           NOT NULL,
    IsReversal          bit            NOT NULL,
    OperationTypeCode   nvarchar(20)   NOT NULL,
    VatRateCode         nvarchar(10)   NOT NULL,
    VatRatePercent      decimal(5,2)   NOT NULL,
    BaseRon             decimal(19,2)  NOT NULL,
    VatRon              decimal(19,2)  NOT NULL,
    VatOnCollectionRon  decimal(19,2)  NOT NULL
);
