-- 02.15 M6 3.5, M6 3.6, pasul M7.7b: bunurile tertilor in predarea la plecare (mutat din M6.7). Pozitia predarii poate fi un bun al tertilor
-- (ThirdPartyAssetId), pe langa mijlocul fix si obiectul de inventar; exact una dintre cele trei. Bunul tertilor se rezolva fara document propriu:
-- predat succesorului sau ramas pe locatie (persoana bunului se schimba la inchidere) ori restituit proprietarului (din ecranul bunurilor tertilor).

ALTER TABLE fa.EmployeeHandoverItem ADD ThirdPartyAssetId bigint NULL
    CONSTRAINT FK_EmployeeHandoverItem_ThirdParty REFERENCES fa.ThirdPartyAsset(Id);
GO

ALTER TABLE fa.EmployeeHandoverItem DROP CONSTRAINT CK_EmployeeHandoverItem_Target;
ALTER TABLE fa.EmployeeHandoverItem ADD CONSTRAINT CK_EmployeeHandoverItem_Target CHECK (
    (AssetId IS NOT NULL AND InUseRecordId IS NULL AND ThirdPartyAssetId IS NULL)
    OR (AssetId IS NULL AND InUseRecordId IS NOT NULL AND ThirdPartyAssetId IS NULL)
    OR (AssetId IS NULL AND InUseRecordId IS NULL AND ThirdPartyAssetId IS NOT NULL));
CREATE INDEX IX_EmployeeHandoverItem_ThirdParty ON fa.EmployeeHandoverItem (ThirdPartyAssetId) WHERE ThirdPartyAssetId IS NOT NULL;
GO
