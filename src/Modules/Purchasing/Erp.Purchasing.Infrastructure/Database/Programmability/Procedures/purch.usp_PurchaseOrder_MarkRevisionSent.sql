CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_MarkRevisionSent
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Completeaza data trimiterii pe revizia aprobata dupa reaprobare (02.04, A3 4.6); singura modificare permisa de trigger pe jurnalul reviziilor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE r SET SentAt = SYSUTCDATETIME()
    FROM purch.PurchaseOrderRevision AS r JOIN purch.PurchaseOrder AS o ON o.Id = r.OrderId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId AND r.Revision = o.Revision - 1 AND r.SentAt IS NULL;
END;
