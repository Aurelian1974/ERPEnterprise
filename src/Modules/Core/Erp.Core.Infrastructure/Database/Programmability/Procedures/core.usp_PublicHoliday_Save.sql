CREATE OR ALTER PROCEDURE core.usp_PublicHoliday_Save
    @HolidayDate date,
    @Name        nvarchar(150),
    @UserId      int
AS
BEGIN
    -- O sarbatoare legala noua sau redenumita (Configurare › Sărbători legale); zilele de weekend sunt acceptate (o zi libera declarata
    -- prin hotarare poate cadea oricand), dar nu schimba numarul zilelor lucratoare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE core.PublicHoliday SET Name = @Name WHERE HolidayDate = @HolidayDate;
    IF @@ROWCOUNT = 0
        INSERT INTO core.PublicHoliday (HolidayDate, Name, CreatedBy) VALUES (@HolidayDate, @Name, @UserId);
END;
