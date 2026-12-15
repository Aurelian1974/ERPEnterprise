CREATE OR ALTER PROCEDURE intg.usp_AnafCallLog_Purge
    @Before datetime2(3)
AS
BEGIN
    -- Jurnalul apelurilor se pastreaza 90 de zile (02.14, 7): sterge in loturi de 5.000 randurile mai vechi; intoarce cate s-au sters.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Deleted int = 0, @Batch int = 1;
    WHILE @Batch > 0
    BEGIN
        DELETE TOP (5000) FROM intg.AnafCallLog WHERE At < @Before;
        SET @Batch = @@ROWCOUNT;
        SET @Deleted += @Batch;
    END;
    SELECT @Deleted AS Deleted;
END;
