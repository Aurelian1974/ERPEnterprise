CREATE OR ALTER PROCEDURE core.usp_PublicHoliday_Delete
    @HolidayDate date
AS
BEGIN
    -- Scoate o zi din calendarul sarbatorilor; termenele deja calculate (de exemplu termenul e-Factura al facturilor validate) raman.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DELETE FROM core.PublicHoliday WHERE HolidayDate = @HolidayDate;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Ziua nu este în calendarul sărbătorilor.', 1;
END;
