-- Pasul 5.1 (sesiunea 5, T4): componentele (fise cu parinte) in inventariere, afisare informativa sub bunul principal, fara scanare proprie.
-- Scanarea etichetei unei componente se recunoaste ca „componenta a MF ...” (ResultKind 5), nu ca bun extra, si nu marcheaza principalul
-- gasit; ComponentOfLineId = linia bunului principal, ComponentAssetId = fisa componentei.
ALTER TABLE fa.AssetCountScan DROP CONSTRAINT CK_AssetCountScan_Result;
ALTER TABLE fa.AssetCountScan ADD CONSTRAINT CK_AssetCountScan_Result CHECK (ResultKind IN (1, 2, 3, 4, 5));
ALTER TABLE fa.AssetCountScan DROP CONSTRAINT CK_AssetCountScan_Line;
ALTER TABLE fa.AssetCountScan ADD CONSTRAINT CK_AssetCountScan_Line
    CHECK ((ResultKind IN (1, 2) AND AssetCountLineId IS NOT NULL) OR (ResultKind IN (3, 4, 5) AND AssetCountLineId IS NULL));
ALTER TABLE fa.AssetCountScan ADD
    ComponentOfLineId bigint NULL CONSTRAINT FK_AssetCountScan_ComponentOfLine REFERENCES fa.AssetCountLine (Id),
    ComponentAssetId  bigint NULL CONSTRAINT FK_AssetCountScan_ComponentAsset REFERENCES fa.Asset (Id);
GO
ALTER TABLE fa.AssetCountScan ADD CONSTRAINT CK_AssetCountScan_Component
    CHECK ((ResultKind = 5 AND ComponentOfLineId IS NOT NULL AND ComponentAssetId IS NOT NULL AND AssetCountLineId IS NULL)
           OR (ResultKind <> 5 AND ComponentOfLineId IS NULL AND ComponentAssetId IS NULL));
CREATE INDEX IX_AssetCountScan_ComponentOfLine ON fa.AssetCountScan (ComponentOfLineId) WHERE ComponentOfLineId IS NOT NULL;
CREATE INDEX IX_AssetCountScan_ComponentAsset ON fa.AssetCountScan (ComponentAssetId) WHERE ComponentAssetId IS NOT NULL;
