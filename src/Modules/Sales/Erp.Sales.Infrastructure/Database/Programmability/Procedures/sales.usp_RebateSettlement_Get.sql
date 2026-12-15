CREATE OR ALTER PROCEDURE sales.usp_RebateSettlement_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Decontul de rabat (V6 3.5): antetul si defalcarea pe cotele de TVA, cu datele cotei pentru liniile notei de reducere.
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
    WHERE s.Id = @Id AND s.CompanyId = @CompanyId;

    SELECT v.VatRateId, v.VatPercent, v.VatCategoryCode, v.VatExemptionReasonId, v.BaseAmount, v.RebateAmount
    FROM sales.RebateSettlementVat AS v JOIN sales.RebateSettlement AS s ON s.Id = v.SettlementId
    WHERE v.SettlementId = @Id AND s.CompanyId = @CompanyId
    ORDER BY v.VatPercent, v.VatCategoryCode;
END;
