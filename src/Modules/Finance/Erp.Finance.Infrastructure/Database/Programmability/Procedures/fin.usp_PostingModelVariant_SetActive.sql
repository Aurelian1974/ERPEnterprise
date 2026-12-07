CREATE OR ALTER PROCEDURE fin.usp_PostingModelVariant_SetActive
    @Id          int,
    @IsActive    bit,
    @RowVersion  binary(8),
    @UserId      int
AS
BEGIN
    -- Oprirea sau repornirea unei variante (C2 3.2, macheta c2-03): varianta oprita nu mai e incercata la contare, notele scrise raman.
    -- Ultima varianta activa a unui model activ nu se opreste (51860), altfel toate evenimentele modelului ar intra in coada. RowVersion (51842).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    DECLARE @ModelId int = (SELECT ModelId FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND RowVersion = @RowVersion);
    IF @ModelId IS NULL
        THROW 51842, N'Varianta a fost modificată între timp sau nu există.', 1;

    IF @IsActive = 0 AND EXISTS (SELECT 1 FROM fin.PostingModel WHERE Id = @ModelId AND IsActive = 1)
        AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK) WHERE ModelId = @ModelId AND IsActive = 1 AND Id <> @Id)
        THROW 51860, N'Este ultima variantă activă a modelului; adăugați sau porniți altă variantă înainte să o opriți.', 1;

    UPDATE fin.PostingModelVariant SET IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    COMMIT TRANSACTION;

    SELECT RowVersion FROM fin.PostingModelVariant WHERE Id = @Id;
END;
