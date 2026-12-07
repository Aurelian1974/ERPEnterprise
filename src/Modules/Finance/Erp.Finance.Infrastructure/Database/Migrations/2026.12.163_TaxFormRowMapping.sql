-- 02.02 Contabilitate, C4.3b (RAMAS 1.31): versiunile formularelor si maparea randurilor (C4 3.2, 7), livrate cu produsul in locul maparii din cod.
-- O versiune e in vigoare intre ValidFrom si ValidTo; maparea leaga un rand calculat al declaratiei (tipul de operatiune sau TOTAL, REG, PRORATA,
-- CARRIED) si coloana lui (BASE, VAT, COLLECTED...) de randul formularului si de campul lui (1 baza, 2 taxa: atributele R{rand}_1 si R{rand}_2).
-- Declaratia retine versiunea dupa care s-a calculat si, la D300, optiunea de rambursare a soldului negativ; registrul de TVA marcheaza randurile
-- cu deducere dupa pro-rata (art. 300 Cod fiscal).
CREATE TABLE fin.TaxFormVersion (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TaxFormVersion PRIMARY KEY,
    FormCode      varchar(10)       NOT NULL CONSTRAINT FK_TaxFormVersion_Form REFERENCES fin.TaxForm (Code),
    Version       varchar(20)       NOT NULL,
    ValidFrom     date              NOT NULL,
    ValidTo       date              NULL,
    XmlNamespace  nvarchar(200)     NULL,
    CONSTRAINT UQ_TaxFormVersion_Form_Version UNIQUE (FormCode, Version),
    CONSTRAINT CK_TaxFormVersion_Validity CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);

CREATE TABLE fin.TaxFormRowMapping (
    Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TaxFormRowMapping PRIMARY KEY,
    FormVersionId      int               NOT NULL CONSTRAINT FK_TaxFormRowMapping_Version REFERENCES fin.TaxFormVersion (Id),
    OperationTypeCode  varchar(30)       NOT NULL,
    RowCode            varchar(10)       NOT NULL,
    [Column]           varchar(20)       NOT NULL,
    FormField          tinyint           NOT NULL,
    CONSTRAINT UQ_TaxFormRowMapping_Version_Operation_Row_Column UNIQUE (FormVersionId, OperationTypeCode, RowCode, [Column]),
    CONSTRAINT CK_TaxFormRowMapping_FormField CHECK (FormField IN (1, 2))
);

ALTER TABLE fin.TaxReturn ADD
    FormVersionId    int NULL CONSTRAINT FK_TaxReturn_FormVersion REFERENCES fin.TaxFormVersion (Id),
    RefundRequested  bit NOT NULL CONSTRAINT DF_TaxReturn_RefundRequested DEFAULT (0);
GO
CREATE INDEX IX_TaxReturn_FormVersionId ON fin.TaxReturn (FormVersionId) WHERE FormVersionId IS NOT NULL;

ALTER TABLE fin.VatEntry ADD IsProrata bit NOT NULL CONSTRAINT DF_VatEntry_IsProrata DEFAULT (0);
