CREATE OR ALTER PROCEDURE core.usp_ItemVariant_MarkUsed
    @VariantId int
AS
BEGIN
    -- Prima utilizare a variantei intr-un document validat (02.01, 3.3.1): blocheaza varianta, modelul (valorile atributelor de identitate, UM) si familia (axele).
    -- Idempotent; chemat de modulele care valideaza documente, in tranzactia documentului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME(), @ItemId int;
    UPDATE core.ItemVariant SET FirstUsedAt = @Now, @ItemId = ItemId WHERE Id = @VariantId AND FirstUsedAt IS NULL;
    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM core.ItemVariant WHERE Id = @VariantId)
            THROW 50027, N'Varianta nu există.', 1;
        RETURN;
    END;
    UPDATE core.Item SET FirstUsedAt = @Now WHERE Id = @ItemId AND FirstUsedAt IS NULL;
    UPDATE f SET LockedAt = @Now FROM core.ItemFamily AS f JOIN core.Item AS i ON i.ItemFamilyId = f.Id WHERE i.Id = @ItemId AND f.LockedAt IS NULL;
END;
