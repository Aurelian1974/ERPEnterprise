CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_RestoreRevision
    @CompanyId int,
    @Id        bigint,
    @ActorId   int
AS
BEGIN
    -- Refuza o revizie in asteptarea aprobarii (02.04, A3 4.6): pune la loc versiunea din instantaneul ei, cu valorile confirmate de atunci. Starea o
    -- stabileste apelantul (usp_PurchaseApproval_Decide, usp_PurchaseOrder_Cancel). Revizia refuzata ramane in jurnal (RequiredReapproval = 1, SentAt gol), iar
    -- numarul ei ramane consumat. Fara revizie in asteptare: 53201.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.PurchaseOrder WHERE Id = @Id AND CompanyId = @CompanyId AND PendingRevisionStatus IS NOT NULL)
        THROW 53201, N'Comanda nu are o revizie în așteptarea aprobării.', 1;

    DECLARE @Snapshot nvarchar(max) = (SELECT TOP (1) SnapshotJson FROM purch.PurchaseOrderRevision WHERE OrderId = @Id AND RequiredReapproval = 1 AND SentAt IS NULL ORDER BY Revision DESC);
    DECLARE @Header nvarchar(max) = JSON_QUERY(@Snapshot, '$.Header[0]'), @Lines nvarchar(max) = JSON_QUERY(@Snapshot, '$.Lines');
    EXEC purch.usp_PurchaseOrder_ApplyVersion @OrderId = @Id, @Header = @Header, @Lines = @Lines, @Explicit = 1, @ActorId = @ActorId;
    UPDATE purch.PurchaseOrder SET PendingRevisionStatus = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
    EXEC purch.usp_PurchaseOrder_RefreshState @CompanyId = @CompanyId, @Id = @Id, @ActorId = @ActorId, @Return = 0;
END;
