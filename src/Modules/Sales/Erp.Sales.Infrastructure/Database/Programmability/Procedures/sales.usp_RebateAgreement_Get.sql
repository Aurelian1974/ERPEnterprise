CREATE OR ALTER PROCEDURE sales.usp_RebateAgreement_Get
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Fisa acordului de rabat (V2 3.11): antetul, conditiile cu numele tintei, pragurile, ultima estimare si deconturile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT a.Id, a.Code, a.Name, a.PartnerId, p.Name AS PartnerName, a.PeriodKind, a.Basis, a.IsRetroactive, a.ValidFrom, a.ValidTo, a.[Status], a.Notes,
           a.RowVersion
    FROM sales.RebateAgreement AS a JOIN core.Partner AS p ON p.Id = a.PartnerId
    WHERE a.Id = @Id AND a.CompanyId = @CompanyId;

    SELECT t.TargetKind, t.TargetId, t.IsExcluded,
           CASE t.TargetKind WHEN 9 THEN (SELECT x.Code FROM core.ItemVariant AS x WHERE x.Id = t.TargetId)
                             WHEN 10 THEN (SELECT x.Name FROM core.Item AS x WHERE x.Id = t.TargetId)
                             WHEN 13 THEN (SELECT x.Name FROM core.ItemGroup AS x WHERE x.Id = t.TargetId) END AS TargetName
    FROM sales.RebateAgreementTarget AS t JOIN sales.RebateAgreement AS a ON a.Id = t.AgreementId
    WHERE t.AgreementId = @Id AND a.CompanyId = @CompanyId
    ORDER BY t.TargetKind, t.TargetId;

    SELECT t.Threshold, t.Pct AS [Value] FROM sales.RebateTier AS t JOIN sales.RebateAgreement AS a ON a.Id = t.AgreementId
    WHERE t.AgreementId = @Id AND a.CompanyId = @CompanyId ORDER BY t.Threshold;

    SELECT TOP (1) c.PeriodStart, c.PeriodEnd, c.AccrualDate, c.Turnover, c.TierPct, c.RebateAmount, c.NextThreshold
    FROM sales.RebateAccrual AS c JOIN sales.RebateAgreement AS a ON a.Id = c.AgreementId
    WHERE c.AgreementId = @Id AND a.CompanyId = @CompanyId ORDER BY c.AccrualDate DESC, c.Id DESC;
END;
