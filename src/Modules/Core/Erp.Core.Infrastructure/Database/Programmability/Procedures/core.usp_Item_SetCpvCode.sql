CREATE OR ALTER PROCEDURE core.usp_Item_SetCpvCode
    @ItemId  int,
    @CpvCode varchar(10) = NULL,
    @UserId  int
AS
BEGIN
    -- Codul CPV al articolului (02.03 V5 3.8; in UBL BT-158 cu schema STI, la facturile catre autoritati). Doar coduri active (50060).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @CpvCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.CpvCode WHERE Code = @CpvCode AND IsActive = 1)
        THROW 50060, N'Codul CPV nu există în nomenclator.', 1;

    UPDATE core.Item SET CpvCode = @CpvCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @ItemId;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Articolul nu există.', 1;
END;
