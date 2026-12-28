CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_Close
    @CompanyId  int,
    @EventId    uniqueidentifier,
    @Details    nvarchar(2000)
AS
BEGIN
    -- Inchide randul din „De contat” al unui eveniment care nu mai are ce conta (C2 4.2): stornarea unui document a carui nota nu s-a scris, fiindca randul
    -- originalului a fost ignorat. Fara nota rezolvata; motivul ramane in Details. Starea randului (PostingQueue.Status): 1 in asteptare, 2 rezolvat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.PostingQueue SET [Status] = 2, Details = @Details, ModifiedAt = SYSUTCDATETIME()
    WHERE CompanyId = @CompanyId AND EventId = @EventId AND [Status] = 1;
END;
