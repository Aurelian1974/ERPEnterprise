CREATE OR ALTER PROCEDURE sales.usp_RebateAgreement_List
    @CompanyId int,
    @PartnerId int = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- Acordurile de rabat ale firmei (V2 3.11, macheta v2-07), cu ultima estimare a jobului zilnic (rulaj, prag atins, rabat estimat, urmatorul prag).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT a.Id, a.Code, a.Name, a.PartnerId, p.Name AS PartnerName, a.PeriodKind, a.Basis, a.IsRetroactive, a.ValidFrom, a.ValidTo, a.[Status],
           x.PeriodStart, x.PeriodEnd, x.AccrualDate, x.Turnover, x.TierPct, x.RebateAmount, x.NextThreshold
    FROM sales.RebateAgreement AS a
    JOIN core.Partner AS p ON p.Id = a.PartnerId
    OUTER APPLY (SELECT TOP (1) c.PeriodStart, c.PeriodEnd, c.AccrualDate, c.Turnover, c.TierPct, c.RebateAmount, c.NextThreshold
                 FROM sales.RebateAccrual AS c WHERE c.AgreementId = a.Id ORDER BY c.AccrualDate DESC, c.Id DESC) AS x
    WHERE a.CompanyId = @CompanyId AND (@PartnerId IS NULL OR a.PartnerId = @PartnerId) AND (@Status IS NULL OR a.[Status] = @Status)
    ORDER BY a.[Status], a.CodeKey;
END;
