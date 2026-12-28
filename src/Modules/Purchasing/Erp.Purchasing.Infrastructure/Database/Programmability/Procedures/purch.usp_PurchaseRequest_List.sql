CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_List
    @CompanyId       int,
    @RequesterUserId int = NULL,
    @Status          tinyint = NULL,
    @AfterId         bigint = NULL,
    @Take            int = 500
AS
BEGIN
    -- Lista referatelor (02.04 A2 11): ale solicitantului sau toate (cu Purch.Request.ViewAll), pe stare, cele mai noi intai.
    -- Pe pagini (SP-10): @Take referate de dupa ultimul citit (@AfterId; NULL = prima pagina, cat arata ecranul). RECOMPILE: filtre optionale (SP-11).
    -- Starea referatului (PurchaseRequest.Status): 1 ciorna, 2 in aprobare, 3 aprobat, 4 inchis, 7 respins, 9 anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) r.Id, r.Number, r.DocDate, r.RequesterUserId, u.DisplayName AS RequesterName, r.CostCenterId, r.NeededBy, r.[Priority], r.[Status],
           r.EstimatedValueRon, r.RequiredLevel, r.CurrentLevel
    FROM purch.PurchaseRequest AS r JOIN core.[User] AS u ON u.Id = r.RequesterUserId
    WHERE r.CompanyId = @CompanyId AND (@RequesterUserId IS NULL OR r.RequesterUserId = @RequesterUserId OR r.CreatedBy = @RequesterUserId)
      AND (@Status IS NULL OR r.[Status] = @Status) AND (@AfterId IS NULL OR r.Id < @AfterId)
    ORDER BY r.Id DESC
    OPTION (RECOMPILE);
END;
