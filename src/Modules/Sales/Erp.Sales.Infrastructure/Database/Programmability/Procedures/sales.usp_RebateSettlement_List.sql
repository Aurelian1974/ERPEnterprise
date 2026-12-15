CREATE OR ALTER PROCEDURE sales.usp_RebateSettlement_List
    @CompanyId   int,
    @Status      tinyint = NULL,
    @AgreementId int = NULL
AS
BEGIN
    -- Deconturile de rabat ale firmei (V6 3.5, macheta v6-06), cele mai noi intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.Id, s.AgreementId, a.Code AS AgreementCode, a.Name AS AgreementName, a.PartnerId, p.Name AS PartnerName, a.Basis, s.PeriodFrom, s.PeriodTo,
           s.TurnoverNet, s.TierPct, s.RebateAmount, s.AlreadyGranted, s.ToGrant, s.[Status], s.ApprovedAt, u.DisplayName AS ApprovedByName, s.CreditNoteId,
           i.Number AS CreditNoteNumber, s.RowVersion
    FROM sales.RebateSettlement AS s
    JOIN sales.RebateAgreement AS a ON a.Id = s.AgreementId
    JOIN core.Partner AS p ON p.Id = a.PartnerId
    LEFT JOIN core.[User] AS u ON u.Id = s.ApprovedBy
    LEFT JOIN sales.SalesInvoice AS i ON i.Id = s.CreditNoteId
    WHERE s.CompanyId = @CompanyId AND (@Status IS NULL OR s.[Status] = @Status) AND (@AgreementId IS NULL OR s.AgreementId = @AgreementId)
    ORDER BY s.PeriodFrom DESC, s.Id DESC;
END;
