-- 02.02 Contabilitate, C4.4b (RAMAS 1.32): sectiunile D394 si corectiile D390. Randul registrului de TVA retine regimul special (art. 311-312
-- Cod fiscal, documentele marcate SpecialRegime); linia pe partener retine tipul partenerului (1 cu cod fiscal, 2 persoane fizice sau fara cod
-- fiscal, cumulate; 3 bonuri fiscale, fara partener) si perioada corectata (D390, stornari ale perioadelor anterioare). Seriile facturilor
-- emise in perioada: plaja, numerele lipsa si facturile anulate.
ALTER TABLE fin.VatEntry ADD IsSpecialRegime bit NOT NULL CONSTRAINT DF_VatEntry_IsSpecialRegime DEFAULT (0);

ALTER TABLE fin.TaxReturnPartnerLine ADD
    PartnerKind       tinyint  NOT NULL CONSTRAINT DF_TaxReturnPartnerLine_PartnerKind DEFAULT (1),
    CorrectionPeriod  char(7)  NULL;
GO
ALTER TABLE fin.TaxReturnPartnerLine ADD CONSTRAINT CK_TaxReturnPartnerLine_PartnerKind CHECK (PartnerKind BETWEEN 1 AND 3);

CREATE TABLE fin.TaxReturnInvoiceSeries (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TaxReturnInvoiceSeries PRIMARY KEY,
    ReturnId          int               NOT NULL CONSTRAINT FK_TaxReturnInvoiceSeries_Return REFERENCES fin.TaxReturn (Id) ON DELETE CASCADE,
    Series            nvarchar(30)      NOT NULL,
    FirstNumber       bigint            NOT NULL,
    LastNumber        bigint            NOT NULL,
    Issued            int               NOT NULL,
    Cancelled         int               NOT NULL,
    CancelledNumbers  nvarchar(1000)    NULL,
    Missing           int               NOT NULL,
    MissingNumbers    nvarchar(1000)    NULL,
    CONSTRAINT UQ_TaxReturnInvoiceSeries_Return_Series UNIQUE (ReturnId, Series)
);
