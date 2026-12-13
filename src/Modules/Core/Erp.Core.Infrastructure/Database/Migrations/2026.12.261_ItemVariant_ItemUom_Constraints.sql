-- Variantele si exceptiile de UM in baza (02.01, A24; PLAN-NUCLEU N1.3): sloturile de axa ocupate in ordine, un index nefiltrat care
-- incepe cu ItemId (cele existente sunt filtrate sau pe CodeKey) si cel mult o UM implicita pe circuit in exceptiile articolului, ca pe
-- liniile setului (UX_UomSetLine_Sales/Purchase/Pos). Unicitatea variantei implicite vine in N14.7, dupa ce testele modulelor nu mai
-- insereaza variante suplimentare fara axe.
IF EXISTS (SELECT 1 FROM core.ItemVariant
           WHERE (Axis2ValueId IS NOT NULL AND Axis1ValueId IS NULL) OR (Axis3ValueId IS NOT NULL AND Axis2ValueId IS NULL))
    THROW 50021, N'Există variante cu sloturi de axă sărite; migrarea nu poate continua.', 1;
GO

-- Exceptiile de UM cu mai multe implicite pe acelasi circuit (usp_Item_Save le refuza, dar datele vechi pot avea): ramane prima.
UPDATE u SET IsDefaultSales = 0
FROM core.ItemUom AS u
WHERE u.IsDefaultSales = 1 AND EXISTS (SELECT 1 FROM core.ItemUom AS o WHERE o.ItemId = u.ItemId AND o.IsDefaultSales = 1 AND o.Id < u.Id);
UPDATE u SET IsDefaultPurchase = 0
FROM core.ItemUom AS u
WHERE u.IsDefaultPurchase = 1 AND EXISTS (SELECT 1 FROM core.ItemUom AS o WHERE o.ItemId = u.ItemId AND o.IsDefaultPurchase = 1 AND o.Id < u.Id);
UPDATE u SET IsDefaultPos = 0
FROM core.ItemUom AS u
WHERE u.IsDefaultPos = 1 AND EXISTS (SELECT 1 FROM core.ItemUom AS o WHERE o.ItemId = u.ItemId AND o.IsDefaultPos = 1 AND o.Id < u.Id);
GO

CREATE INDEX IX_ItemVariant_ItemId ON core.ItemVariant (ItemId) INCLUDE (Axis1ValueId, Axis2ValueId, Axis3ValueId, IsActive);
ALTER TABLE core.ItemVariant ADD CONSTRAINT CK_ItemVariant_Slots
    CHECK ((Axis2ValueId IS NULL OR Axis1ValueId IS NOT NULL) AND (Axis3ValueId IS NULL OR Axis2ValueId IS NOT NULL));

CREATE UNIQUE INDEX UX_ItemUom_Sales ON core.ItemUom (ItemId) WHERE IsDefaultSales = 1;
CREATE UNIQUE INDEX UX_ItemUom_Purchase ON core.ItemUom (ItemId) WHERE IsDefaultPurchase = 1;
CREATE UNIQUE INDEX UX_ItemUom_Pos ON core.ItemUom (ItemId) WHERE IsDefaultPos = 1;
GO
