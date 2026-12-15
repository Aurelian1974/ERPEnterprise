CREATE OR ALTER PROCEDURE core.usp_PublicHoliday_List
    @From date,
    @To   date
AS
BEGIN
    -- Sarbatorile legale dintr-un interval (02.03 V5 3.7, calendarul zilelor lucratoare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT HolidayDate, Name FROM core.PublicHoliday WHERE HolidayDate BETWEEN @From AND @To ORDER BY HolidayDate;
END;
