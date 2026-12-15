CREATE OR ALTER PROCEDURE core.usp_CnCode_IsValid
    @Code varchar(8),
    @Date date
AS
BEGIN
    -- Un cod NC8 valabil la data data (02.04 A6 3.6; DVI-ul, 53663), dupa istoric (N1.5): si un cod scos ramane valabil in perioada lui.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN EXISTS (
        SELECT 1 FROM core.CnCodeHistory
        WHERE Code = @Code AND Kind = 5 AND ValidFrom <= @Date AND (ValidTo IS NULL OR ValidTo >= @Date)) THEN 1 ELSE 0 END AS bit);
END;
