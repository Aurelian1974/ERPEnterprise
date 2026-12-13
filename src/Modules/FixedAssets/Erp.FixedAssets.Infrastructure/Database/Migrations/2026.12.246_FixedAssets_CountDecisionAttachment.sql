-- 02.15 M7 3.1 (pasul 5.1): decizia de inventariere semnata, intr-un camp propriu al inventarului (fa.AssetCount.DecisionAttachmentId), langa
-- referinta text a deciziei; fisierul e in core.Attachment (EntityType FixedAssets.AssetCount), ca fotografiile scanarilor. Coloana noua, fara date.
ALTER TABLE fa.AssetCount ADD DecisionAttachmentId int NULL
    CONSTRAINT FK_AssetCount_DecisionAttachment REFERENCES core.Attachment(Id);
GO
CREATE INDEX IX_AssetCount_DecisionAttachment ON fa.AssetCount (DecisionAttachmentId) WHERE DecisionAttachmentId IS NOT NULL;
