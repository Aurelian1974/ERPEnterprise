CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_Waiting
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Documentele care asteapta in „De contat” redeschiderea lunii (macheta c4-03, C4.7b): randurile in asteptare respinse pe perioada inchisa,
    -- cu data contabila in interval; ele nu sunt inca in registrul de TVA (registrul se scrie odata cu nota).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id, EventType, SourceDocumentType, SourceDocumentId, SourceDocumentNumber, AccountingDate
    FROM fin.PostingQueue
    WHERE CompanyId = @CompanyId AND Status = 1 AND Reason = 4 AND AccountingDate BETWEEN @From AND @To
    ORDER BY AccountingDate, Id;
END;
