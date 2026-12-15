CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_SetUit
    @Id  bigint,
    @Uit varchar(16)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- UIT-ul intors la incarcarea notificarii e-Transport (02.14, 4.7 pasul 3): valid doar dupa stareMesaj ok. Nu schimba UIT-ul deja scris. 55102 inexistenta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM intg.AnafRequest WHERE Id = @Id)
        THROW 55102, N'Cererea către ANAF nu există.', 1;

    UPDATE intg.AnafRequest SET Uit = @Uit, ModifiedAt = sysutcdatetime() WHERE Id = @Id AND Uit IS NULL;
END;
