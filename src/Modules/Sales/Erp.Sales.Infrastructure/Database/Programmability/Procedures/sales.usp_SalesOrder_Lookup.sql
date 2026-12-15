CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Lookup
    @CompanyId int,
    @Mode      tinyint,
    @Id        bigint = NULL,
    @PartnerId int = NULL,
    @Ref       nvarchar(50) = NULL,
    @Until     date = NULL,
    @Revision  smallint = NULL,
    @ReasonId  int = NULL
AS
BEGIN
    -- Citirile mici ale comenzilor (V3 3.5, 3.7, 3.9, 5.2):
    -- 1 numarul comenzilor neanulate ale clientului cu aceeasi referinta, comparata exact cu majusculele (V3-A15), fara comanda @Id;
    -- 2 comenzile confirmate cu livrari deschise intrate in orizont (RequestedDate <= @Until) nemarcate inca;
    -- 3 comenzile confirmate ale clientului cu CreditHold; 4 reviziile comenzii; 5 instantaneul reviziei @Revision; 6 codul motivului;
    -- 7 comenzile confirmate cu livrari deschise (recalcularea zilnica a datei de risc, V3.5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT COUNT(*) FROM sales.SalesOrder
        WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND [Status] <> 9 AND Id <> ISNULL(@Id, 0)
          AND CustomerOrderRef COLLATE Latin1_General_100_CS_AS = LTRIM(RTRIM(@Ref)) COLLATE Latin1_General_100_CS_AS;
    ELSE IF @Mode = 2
        SELECT DISTINCT x.SalesOrderId FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
        WHERE x.IsInReservationHorizon = 0 AND x.OpenQtyBase > 0 AND x.RequestedDate <= @Until;
    ELSE IF @Mode = 3
        SELECT Id FROM sales.SalesOrder WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND [Status] = 3 AND CreditHold = 1 ORDER BY Id;
    ELSE IF @Mode = 4
        SELECT r.Id, r.Revision, r.ChangedAt, u.DisplayName AS ChangedByName, r.Reason, r.NetAmountRonBefore, r.NetAmountRonAfter, r.RequiredReapproval
        FROM sales.SalesDocumentRevision AS r JOIN core.[User] AS u ON u.Id = r.ChangedBy
        WHERE r.CompanyId = @CompanyId AND r.DocumentType = 2 AND r.DocumentId = @Id
        ORDER BY r.Revision DESC;
    ELSE IF @Mode = 5
        SELECT SnapshotJson FROM sales.SalesDocumentRevision
        WHERE CompanyId = @CompanyId AND DocumentType = 2 AND DocumentId = @Id AND Revision = @Revision;
    ELSE IF @Mode = 6
        SELECT Code FROM sales.ReasonCode WHERE Id = @ReasonId;
    ELSE IF @Mode = 7
        SELECT DISTINCT x.SalesOrderId FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x WHERE x.OpenQtyBase > 0 ORDER BY x.SalesOrderId;
END;
