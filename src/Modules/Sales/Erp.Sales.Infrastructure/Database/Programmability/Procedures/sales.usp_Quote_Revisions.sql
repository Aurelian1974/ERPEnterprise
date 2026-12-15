CREATE OR ALTER PROCEDURE sales.usp_Quote_Revisions
    @CompanyId int,
    @Id        bigint,
    @Revision  smallint = NULL
AS
BEGIN
    -- Reviziile ofertei (V3 3.7, macheta v3-09); cu @Revision, doar instantaneul versiunii inlocuite de revizia data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Revision IS NOT NULL
    BEGIN
        SELECT SnapshotJson FROM sales.SalesDocumentRevision
        WHERE CompanyId = @CompanyId AND DocumentType = 1 AND DocumentId = @Id AND Revision = @Revision;
        RETURN;
    END;

    SELECT r.Id, r.Revision, r.ChangedAt, u.DisplayName AS ChangedByName, r.Reason, r.NetAmountRonBefore, r.NetAmountRonAfter, r.RequiredReapproval
    FROM sales.SalesDocumentRevision AS r JOIN core.[User] AS u ON u.Id = r.ChangedBy
    WHERE r.CompanyId = @CompanyId AND r.DocumentType = 1 AND r.DocumentId = @Id
    ORDER BY r.Revision DESC;
END;
