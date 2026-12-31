-- Achizitii R312 (02.04, A1 3.4, 3.5, 4.3; A5 3.1, 4.1): potrivirea liniilor e-Facturii din ecran.
-- Articolul implicit al furnizorului (numai nestocabil, verificat la salvare), aplicat ultimul pe liniile ramase fara potrivire.
ALTER TABLE purch.SupplierTerms ADD
    DefaultItemVariantId int NULL CONSTRAINT FK_SupplierTerms_DefaultItemVariant REFERENCES core.ItemVariant (Id);
GO
-- Articolul are variante care se pot sterge, deci cheia are index (SQL-16a).
CREATE INDEX IX_SupplierTerms_CompanyId_DefaultItemVariantId ON purch.SupplierTerms (CompanyId, DefaultItemVariantId) WHERE DefaultItemVariantId IS NOT NULL;
GO
-- Centrul de cost si proiectul regulii pe denumire care a potrivit linia; trec pe linia facturii.
ALTER TABLE purch.EInvoiceInboxLine ADD
    CostCenterId int NULL CONSTRAINT FK_EInvoiceInboxLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId    int NULL CONSTRAINT FK_EInvoiceInboxLine_Project REFERENCES core.DimensionValue (Id);
GO
-- Unitatile furnizorului (cod UN/ECE sau text, cu majuscule; gol = linia fara unitate) tinute minte pe un rand de catalog: linia cu codul (fara cod: denumirea) randului
-- si una din ele e a lui. Acelasi cod poate veni in mai multe unitati, fiecare cu articolul si UM-ul ei. Randul invatat inainte de R312 nu are niciuna.
-- SQL-13 si SQL-19, exceptie: tabel de legatura cu cheie compusa, randurile numai se scriu si se sterg, deci fara Id, coloanele de modificare si RowVersion.
CREATE TABLE purch.SupplierItemUnit (
    SupplierItemId  int          NOT NULL CONSTRAINT FK_SupplierItemUnit_SupplierItem REFERENCES purch.SupplierItem (Id),
    SupplierUomCode nvarchar(20) NOT NULL,
    CreatedAt       datetime2(3) NOT NULL CONSTRAINT DF_SupplierItemUnit_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy       int          NOT NULL,
    CONSTRAINT PK_SupplierItemUnit PRIMARY KEY (SupplierItemId, SupplierUomCode)
);
GO
-- Liniile tinute minte dintr-o potrivire (purch.usp_SupplierItem_Learn), cu denumirea si cea normalizata; unitatea furnizorului cu majuscule.
CREATE TYPE purch.SupplierItemLearnList AS TABLE (
    LineNumber         int           NOT NULL PRIMARY KEY,
    SellerCode         nvarchar(60)  NULL,
    SupplierName       nvarchar(300) NULL,
    SupplierNameSearch nvarchar(300) NULL,
    Gtin               varchar(14)   NULL,
    SupplierUomCode    nvarchar(20)  NOT NULL);
GO
-- Un tipar e activ o singura data la furnizor, in firma (53018; SQL-17). Dintre dublurile vechi ramane activa cea care se aplica azi: cu varianta si articolul active
-- (celelalte nu se incarca la potrivire), apoi prioritatea, apoi prima scrisa.
UPDATE d SET IsActive = 0, ModifiedAt = SYSUTCDATETIME()
FROM (SELECT r.IsActive, r.ModifiedAt,
             ROW_NUMBER() OVER (PARTITION BY r.CompanyId, r.PartnerId, r.PatternSearch
                                ORDER BY CASE WHEN v.IsActive = 1 AND i.IsActive = 1 THEN 0 ELSE 1 END, r.Priority, r.Id) AS Turn
      FROM purch.SupplierItemMatchRule AS r
      JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
      JOIN core.Item AS i ON i.Id = v.ItemId
      WHERE r.IsActive = 1) AS d
WHERE d.Turn > 1;
GO
CREATE UNIQUE INDEX UX_SupplierItemMatchRule_Pattern ON purch.SupplierItemMatchRule (CompanyId, PartnerId, PatternSearch) WHERE IsActive = 1;
GO
-- Denumirea identica din catalogul altui furnizor se cauta dupa denumirea normalizata.
CREATE INDEX IX_SupplierItem_NameSearch ON purch.SupplierItem (SupplierNameSearch) INCLUDE (PartnerId, CompanyId, ItemVariantId, PurchaseUomId) WHERE IsActive = 1;
GO
