CREATE OR ALTER PROCEDURE core.usp_ItemVariant_SetCnCode
    @VariantId int,
    @CnCode    varchar(8) = NULL,
    @UserId    int
AS
BEGIN
    -- Codul NC8 propriu al variantei (02.04 A6 3.6); gol = codul articolului. Doar coduri NC8 in vigoare (50051). Intoarce articolul
    -- variantei: comanda verifica proprietarul lui in aceeasi tranzactie (o varianta a unui articol nevazut se anuleaza).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @CnCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.CnCode WHERE Code = @CnCode AND Kind = 5 AND ValidTo IS NULL)
        THROW 50051, N'Codul NC8 nu există în nomenclatorul în vigoare.', 1;

    UPDATE core.ItemVariant SET CnCode = @CnCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @VariantId;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Varianta nu există.', 1;

    SELECT ItemId FROM core.ItemVariant WHERE Id = @VariantId;
END;
