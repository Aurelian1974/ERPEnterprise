CREATE OR ALTER PROCEDURE sales.usp_SalesDeliverySettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile livrarii (02.03, V4 3.11, macheta v4-10): pregatirea, lipsurile, plecarea si confirmarea, e-Transport. Acelasi rand ca setarile generale.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT PickingDocument, ShortPickAction, TrackDispatchAndPod, PodRequiredForInvoice, ETransportCheck, ETransportRequestAt, UnderDeliveryAutoClosePct,
           UninvoicedDeliveryAlertDays, RowVersion
    FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
