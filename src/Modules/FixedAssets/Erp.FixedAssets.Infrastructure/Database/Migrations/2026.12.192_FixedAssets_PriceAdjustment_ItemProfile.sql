-- 02.15 M2.4b: ajustarea de pret NIR -> factura (M2 3.4, MFI-ADJ) si profilul de imobilizare al articolului (propunerea NonStockAssetKind si generarea automata
-- din IntakeFromInvoiceMode 2 si 3, M1 3.11).

-- Ajustarea valorii de intrare (M2 3.4): antetul e un document MFI cu tranzactia de sistem MFI-ADJ (fa.AssetIntake, validat la creare); un rand pe fisa ajustata,
-- cu suma in lei (cu semn), luna din jurnal si sursa (linia facturii sau a stornarii ei). IsProspective = fisa era deja amortizata: diferenta intra in valoarea
-- ramasa de amortizat de la luna urmatoare ultimei amortizari (M3 recalculeaza cota pe durata ramasa). Unic pe linia sursa si fisa: evenimentul nu se aplica de doua ori.
CREATE TABLE fa.AssetIntakeAdjustment (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetIntakeAdjustment PRIMARY KEY,
    AssetIntakeId       bigint            NOT NULL CONSTRAINT FK_AssetIntakeAdjustment_Intake REFERENCES fa.AssetIntake(Id),
    AssetId             bigint            NOT NULL CONSTRAINT FK_AssetIntakeAdjustment_Asset REFERENCES fa.Asset(Id),
    Amount              decimal(19,4)     NOT NULL,
    IsProspective       bit               NOT NULL,
    PeriodDate          date              NOT NULL,
    SourceDocumentType  varchar(40)       NOT NULL,
    SourceDocumentId    bigint            NOT NULL,
    SourceLineId        bigint            NOT NULL,
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_AssetIntakeAdjustment_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL,
    CONSTRAINT CK_AssetIntakeAdjustment_Amount CHECK (Amount <> 0),
    CONSTRAINT CK_AssetIntakeAdjustment_Period CHECK (DAY(PeriodDate) = 1)
);
CREATE UNIQUE INDEX UX_AssetIntakeAdjustment_Source_Asset ON fa.AssetIntakeAdjustment (SourceDocumentType, SourceLineId, AssetId);
CREATE INDEX IX_AssetIntakeAdjustment_Intake ON fa.AssetIntakeAdjustment (AssetIntakeId);
CREATE INDEX IX_AssetIntakeAdjustment_Asset ON fa.AssetIntakeAdjustment (AssetId);
GO

-- Profilul de imobilizare al articolului, pe firma (M1 3.11, 6): grupa si, optional, clasa propuse liniilor de achizitie ale articolului. Fara profil, articolul nu e
-- propus ca mijloc fix (linia ramane serviciu) si nu se genereaza automat fise din el.
CREATE TABLE fa.ItemAssetProfile (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemAssetProfile PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_ItemAssetProfile_Company REFERENCES core.Company(Id),
    ItemId            int               NOT NULL CONSTRAINT FK_ItemAssetProfile_Item REFERENCES core.Item(Id),
    AssetGroupId      int               NOT NULL CONSTRAINT FK_ItemAssetProfile_Group REFERENCES fa.AssetGroup(Id),
    ClassificationId  int               NULL CONSTRAINT FK_ItemAssetProfile_Classification REFERENCES fa.AssetClassification(Id),
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_ItemAssetProfile_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_ItemAssetProfile_Company_Item ON fa.ItemAssetProfile (CompanyId, ItemId);
CREATE INDEX IX_ItemAssetProfile_Item ON fa.ItemAssetProfile (ItemId);
CREATE INDEX IX_ItemAssetProfile_Group ON fa.ItemAssetProfile (AssetGroupId);
CREATE INDEX IX_ItemAssetProfile_Classification ON fa.ItemAssetProfile (ClassificationId) WHERE ClassificationId IS NOT NULL;
GO
