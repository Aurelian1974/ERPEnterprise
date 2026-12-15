CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Revisions
    @CompanyId int,
    @Id        bigint,
    @Revision  smallint = NULL
AS
BEGIN
    -- Reviziile unei comenzi (02.04, A3 3.5), cele mai noi primele; Revision = numarul versiunii inlocuite. Cu @Revision, un singur rand cu instantaneul
    -- (JSON) acelei versiuni, pentru comparatia din ecranul a3-05.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Revision, r.ChangedAt, r.ChangedBy, r.Reason, r.NetAmountRonBefore, r.NetAmountRonAfter, r.RequiredReapproval, r.SentAt,
           CASE WHEN @Revision IS NULL THEN CAST(NULL AS nvarchar(max)) ELSE r.SnapshotJson END AS SnapshotJson
    FROM purch.PurchaseOrderRevision AS r
    JOIN purch.PurchaseOrder AS o ON o.Id = r.OrderId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId AND (@Revision IS NULL OR r.Revision = @Revision)
    ORDER BY r.Revision DESC;
END;
