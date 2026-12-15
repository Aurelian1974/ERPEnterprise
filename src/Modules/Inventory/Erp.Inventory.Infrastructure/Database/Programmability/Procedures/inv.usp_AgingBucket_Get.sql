CREATE OR ALTER PROCEDURE inv.usp_AgingBucket_Get
    @CompanyId int
AS
BEGIN
    -- Intervalele de vechime ale firmei (02.05, S7 3.4), cu sfarsitul fiecaruia (FromDays-ul urmator − 1; ultimul deschis). Fara intervale
    -- salvate: implicit 0–90, 91–180, 181–365, peste 365 de zile, cu 0%, 0%, 20%, 50%.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @b TABLE (FromDays smallint PRIMARY KEY, DepreciationPct decimal(5,2));
    INSERT INTO @b SELECT FromDays, DepreciationPct FROM inv.AgingBucket WHERE CompanyId = @CompanyId;
    IF NOT EXISTS (SELECT 1 FROM @b)
        INSERT INTO @b VALUES (0, 0), (91, 0), (181, 20), (366, 50);

    SELECT FromDays, CAST(LEAD(FromDays) OVER (ORDER BY FromDays) - 1 AS smallint) AS ToDays, DepreciationPct
    FROM @b
    ORDER BY FromDays;
END;
