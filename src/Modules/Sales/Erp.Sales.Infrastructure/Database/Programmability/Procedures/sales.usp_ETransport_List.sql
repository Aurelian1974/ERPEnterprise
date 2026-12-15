CREATE OR ALTER PROCEDURE sales.usp_ETransport_List
    @CompanyId      int,
    @DeliveryNoteId bigint
AS
BEGIN
    -- Declaratiile e-Transport ale avizului (02.03, V4 3.7, ecranul v4-05), cea mai noua prima, cu regula aplicata si denumirile tipului si scopului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT d.Id, d.Seq, d.RuleId, r.Code AS RuleCode, d.OperationTypeCode, ot.Name AS OperationTypeName, d.PurposeCode, pp.Name AS PurposeName, d.[Status],
           d.RequestId, d.Uit, d.UitValidUntil, d.Errors, d.VehicleNo, d.TrailerNo, d.TransportDate, d.GrossWeightKg, d.ValueRon, d.SubmittedAt, d.RespondedAt
    FROM sales.ETransportDeclaration AS d
    LEFT JOIN sales.ETransportRule AS r ON r.Id = d.RuleId
    JOIN core.ETransportOperationType AS ot ON ot.Code = d.OperationTypeCode
    JOIN core.ETransportPurpose AS pp ON pp.OperationTypeCode = d.OperationTypeCode AND pp.Code = d.PurposeCode
    WHERE d.CompanyId = @CompanyId AND d.DeliveryNoteId = @DeliveryNoteId
    ORDER BY d.Seq DESC;
END;
