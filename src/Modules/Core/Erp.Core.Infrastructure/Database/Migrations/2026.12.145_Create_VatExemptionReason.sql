-- Motivele de scutire si de neimpozitare (02.03 Vanzari V5 3.4, 3.8, decizia 11; Nucleu 3.5): codurile VATEX din lista EN 16931 / CIUS-RO folosite in
-- Romania, cu categoria de TVA, textul mentiunii in romana (pe factura si in UBL, BT-120) si articolul din Codul fiscal. Doar din kit (seed-ul
-- 47_VatExemptionReasons.sql, MERGE pe cod); textele se verifica la fiecare versiune a listei si cu consultantul fiscal la punerea in functiune.
-- Articolul primeste codul taxarii inverse interne (Codul fiscal art. 331: cereale, deseuri, energie...); Vanzarile aleg categoria AE dupa el.

CREATE TABLE core.VatExemptionReason (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_VatExemptionReason PRIMARY KEY,
    Code            varchar(30)       NOT NULL,
    VatCategoryCode varchar(2)        NOT NULL,
    Name            nvarchar(200)     NOT NULL,
    MentionText     nvarchar(300)     NOT NULL,
    LegalReference  nvarchar(100)     NULL,
    IsDefault       bit               NOT NULL CONSTRAINT DF_VatExemptionReason_IsDefault DEFAULT (0),
    IsActive        bit               NOT NULL CONSTRAINT DF_VatExemptionReason_IsActive DEFAULT (1),
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_VatExemptionReason_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy       int               NOT NULL,
    ModifiedAt      datetime2(3)      NULL,
    ModifiedBy      int               NULL,
    CONSTRAINT CK_VatExemptionReason_Category CHECK (VatCategoryCode IN ('E', 'AE', 'K', 'G', 'O', 'Z'))
);
CREATE UNIQUE INDEX UX_VatExemptionReason_Code ON core.VatExemptionReason (Code);
-- Un singur motiv implicit pe categorie: cel propus automat de Vanzari (K, G, AE, O).
CREATE UNIQUE INDEX UX_VatExemptionReason_Default ON core.VatExemptionReason (VatCategoryCode) WHERE IsDefault = 1;
GO

ALTER TABLE core.Item ADD DomesticReverseChargeCode nvarchar(20) NULL;
GO
