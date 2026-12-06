CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_SetActive
    @UserId    int,
    @CompanyId int,
    @Id        int,
    @IsActive  bit,
    @NextRunAt datetime2(3) = NULL
AS
BEGIN
    -- Bifa de activare a unei programari proprii (02.01, 3.5; A4.3). La activare, NextRunAt e urmatoarea rulare calculata de aplicatie (altfel ar rula
    -- imediat tot ce s-a ratat cat a fost oprita); la dezactivare setarile raman. 50065 daca programarea nu e a utilizatorului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE core.ReportSchedule
    SET IsActive = @IsActive, NextRunAt = IIF(@IsActive = 1, @NextRunAt, NextRunAt), ModifiedAt = SYSUTCDATETIME()
    WHERE Id = @Id AND CompanyId = @CompanyId AND OwnerUserId = @UserId;
    IF @@ROWCOUNT = 0
        THROW 50065, N'Programarea nu există sau nu vă aparține.', 1;
END;
