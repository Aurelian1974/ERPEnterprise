CREATE OR ALTER PROCEDURE sales.usp_RebateAgreement_Active
    @CompanyId int
AS
BEGIN
    -- Acordurile active ale firmei pentru joburile de rabat (V2 3.11, V6 3.5): ziua decontului si estimarea din setari,
    -- antetul, pragurile si perioadele care au deja decont.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT ISNULL((SELECT RebateSettlementDay FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 3) AS RebateSettlementDay,
           ISNULL((SELECT RebateAccrualEnabled FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 1) AS RebateAccrualEnabled;

    SELECT a.Id, a.Code, a.PartnerId, a.PeriodKind, a.Basis, a.IsRetroactive, a.ValidFrom, a.ValidTo
    FROM sales.RebateAgreement AS a WHERE a.CompanyId = @CompanyId AND a.[Status] = 2 ORDER BY a.Id;

    SELECT t.AgreementId, t.Threshold, t.Pct
    FROM sales.RebateTier AS t JOIN sales.RebateAgreement AS a ON a.Id = t.AgreementId
    WHERE a.CompanyId = @CompanyId AND a.[Status] = 2 ORDER BY t.AgreementId, t.Threshold;

    SELECT s.AgreementId, s.PeriodFrom
    FROM sales.RebateSettlement AS s JOIN sales.RebateAgreement AS a ON a.Id = s.AgreementId
    WHERE a.CompanyId = @CompanyId AND a.[Status] = 2;
END;
