CREATE OR ALTER PROCEDURE core.usp_Item_SetFamily
    @ItemId       int,
    @FamilyId     int = NULL,
    @ResetCnCode  bit = 0,
    @RowVersion   binary(8),
    @UserId       int
AS
BEGIN
    -- Familia articolului si codul NC8 mostenit (02.01, 3.3.1; Achizitii A6 3.6). Articolul intra in familie: fara cod propriu preia codul familiei
    -- (CnCodeOverridden = 0); cu un cod diferit il pastreaza ca cod propriu (CnCodeOverridden = 1). Cu @ResetCnCode = 1 („Revino la codul familiei”) preia
    -- codul familiei si urmeaza din nou familia. Fara familie, codul ramane al articolului si nu mai e „mostenit”.
    -- 50006: articolul a fost modificat intre timp (versiunea primita nu mai e cea curenta). Intoarce versiunea noua si coloanele schimbate, cu numele din
    -- usp_Item_Get.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Item WHERE Id = @ItemId)
        THROW 50027, N'Articolul nu există.', 1;
    IF @FamilyId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemFamily WHERE Id = @FamilyId AND (IsActive = 1 OR EXISTS (SELECT 1 FROM core.Item WHERE Id = @ItemId AND ItemFamilyId = @FamilyId)))
        THROW 50072, N'Familia nu există sau este inactivă.', 1;

    -- Schimbarea familiei nu e posibila daca articolul are variante pe axe, valori permise sau atribute de identitate si axele noii familii difera de ale celei actuale (50082).
    IF EXISTS (SELECT 1 FROM core.Item AS i
               WHERE i.Id = @ItemId AND ISNULL(i.ItemFamilyId, 0) <> ISNULL(@FamilyId, 0)
                 AND (EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.ItemId = i.Id AND (v.Axis1ValueId IS NOT NULL OR v.Axis2ValueId IS NOT NULL OR v.Axis3ValueId IS NOT NULL))
                      OR EXISTS (SELECT 1 FROM core.ItemAllowedValue WHERE ItemId = i.Id) OR EXISTS (SELECT 1 FROM core.ItemAttribute WHERE ItemId = i.Id))
                 AND NOT EXISTS (SELECT 1 FROM core.ItemFamily AS o JOIN core.ItemFamily AS n ON n.Id = @FamilyId
                                 WHERE o.Id = i.ItemFamilyId AND ISNULL(o.Axis1AttributeId, 0) = ISNULL(n.Axis1AttributeId, 0)
                                   AND ISNULL(o.Axis2AttributeId, 0) = ISNULL(n.Axis2AttributeId, 0) AND ISNULL(o.Axis3AttributeId, 0) = ISNULL(n.Axis3AttributeId, 0)))
        THROW 50082, N'Articolul are model sau variante pe axele familiei actuale; familia nu se mai schimbă.', 1;

    DECLARE @FamilyCn varchar(8) = (SELECT CnCode FROM core.ItemFamily WHERE Id = @FamilyId);

    UPDATE i
    SET ItemFamilyId = @FamilyId,
        CnCode = CASE WHEN @FamilyId IS NULL THEN i.CnCode
                      WHEN @ResetCnCode = 1 THEN @FamilyCn
                      WHEN i.CnCode IS NULL THEN @FamilyCn
                      ELSE i.CnCode END,
        CnCodeOverridden = CASE WHEN @FamilyId IS NULL THEN 0
                                WHEN @ResetCnCode = 1 THEN 0
                                WHEN i.CnCode IS NULL OR i.CnCode = @FamilyCn THEN 0
                                ELSE 1 END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.Item AS i
    WHERE i.Id = @ItemId AND i.RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 50006, N'Articolul a fost modificat de alt utilizator; reîncărcați datele.', 1;

    SELECT i.Id, i.RowVersion, i.ItemFamilyId, f.Name AS ItemFamilyName, f.CnCode AS ItemFamilyCnCode, i.CnCode, i.CnCodeOverridden
    FROM core.Item AS i LEFT JOIN core.ItemFamily AS f ON f.Id = i.ItemFamilyId
    WHERE i.Id = @ItemId;
END;
