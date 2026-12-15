CREATE OR ALTER PROCEDURE fin.usp_AltMappingRequest_Fail
    @RequestId     int,
    @ErrorMessage  nvarchar(400),
    @UserId        int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Esecul vizibil al jobului de recalculare (C1 4.4): cererea deschisa devine esuata, cu mesajul; lunile deja recalculate raman.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.AltMappingRequest
    SET Status = 4, ErrorMessage = LEFT(@ErrorMessage, 400), FinishedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @RequestId AND Status IN (1, 2);
END;
