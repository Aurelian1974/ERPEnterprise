CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_List
    @CompanyId       int,
    @RequesterUserId int = NULL,
    @Status          tinyint = NULL
AS
BEGIN
    -- Lista referatelor (02.04 A2 11): ale solicitantului sau toate (cu Purch.Request.ViewAll), pe stare; SP-11: cel mult 500.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) r.Id, r.Number, r.DocDate, r.RequesterUserId, u.DisplayName AS RequesterName, r.CostCenterId, r.NeededBy, r.[Priority], r.[Status],
           r.EstimatedValueRon, r.RequiredLevel, r.CurrentLevel
    FROM purch.PurchaseRequest AS r JOIN core.[User] AS u ON u.Id = r.RequesterUserId
    WHERE r.CompanyId = @CompanyId AND (@RequesterUserId IS NULL OR r.RequesterUserId = @RequesterUserId OR r.CreatedBy = @RequesterUserId)
      AND (@Status IS NULL OR r.[Status] = @Status)
    ORDER BY r.Id DESC;
END;
