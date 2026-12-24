-- R151: indecsii care incepeau cu partenerul sau articolul incep cu CompanyId (SQL-16c), iar procedurile de unificare ii cauta cu filtrul pe firme.
-- Cei stersi fara inlocuitor sunt acoperiti de indexul unic care incepe cu (CompanyId, aceeasi coloana): UX_ItemAssetProfile_Company_Item.
DROP INDEX IX_ItemAssetProfile_Item ON fa.ItemAssetProfile;
CREATE INDEX IX_Asset_Item ON fa.Asset (CompanyId, ItemId) WHERE ItemId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Asset_ItemVariant ON fa.Asset (CompanyId, ItemVariantId) WHERE ItemVariantId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_Asset_Supplier ON fa.Asset (CompanyId, SupplierPartnerId) WHERE SupplierPartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_AssetDisposal_Partner ON fa.AssetDisposal (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_AssetIntake_Partner ON fa.AssetIntake (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_InUseRecord_ItemVariant ON fa.InUseRecord (CompanyId, ItemVariantId) WHERE ItemVariantId IS NOT NULL WITH (DROP_EXISTING = ON);
CREATE INDEX IX_ThirdPartyAsset_Owner ON fa.ThirdPartyAsset (CompanyId, OwnerPartnerId) WITH (DROP_EXISTING = ON);
GO
