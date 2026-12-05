CREATE OR ALTER PROCEDURE sales.usp_ConsumerPriceIndex_Save
    @Year   smallint,
    @Pct    decimal(9,4),
    @UserId int
AS
BEGIN
    -- Indicele preturilor de consum al unui an (02.03, V5 3.6): se adauga sau se corecteaza. Indexarile deja aplicate planurilor raman cum sunt (istoricul
    -- lor tine procentul folosit); corectia conteaza doar pentru aniversarile inca neindexate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    UPDATE sales.ConsumerPriceIndex WITH (UPDLOCK, HOLDLOCK) SET Pct = @Pct, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE [Year] = @Year;
    IF @@ROWCOUNT = 0
        INSERT INTO sales.ConsumerPriceIndex ([Year], Pct, CreatedBy) VALUES (@Year, @Pct, @UserId);
    COMMIT;
    SELECT [Year], Pct, ISNULL(ModifiedAt, CreatedAt) AS ChangedAt FROM sales.ConsumerPriceIndex WHERE [Year] = @Year;
END;
