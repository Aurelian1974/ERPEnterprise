CREATE OR ALTER PROCEDURE sales.usp_CommissionStatement_List
    @CompanyId   int,
    @Year        smallint,
    @Month       tinyint = NULL,
    @AgentUserId int = NULL,
    @Id          bigint = NULL
AS
BEGIN
    -- Extrasele de comision (02.03, V7 3.4): ale unei luni sau ale anului; @AgentUserId restrange la extrasele agentului legat de utilizator (agentul isi
    -- vede doar extrasul lui); @Id intoarce un extras cu liniile lui (factura, incasarea din luna, baza si comisionul).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.Number, s.AgentId, a.Name AS AgentName, a.EmployeeId, a.PartnerId AS AgentPartnerId, a.AgentKind, s.[Year], s.[Month], s.SchemeId, c.Code AS SchemeCode,
           c.Name AS SchemeName, c.Basis, s.RatePct, s.AchievementPct, s.BaseAmountRon, s.CommissionRon, s.BonusRon, s.AdjustmentRon, s.TotalRon, s.[Status],
           s.CalculatedAt, s.ApprovedAt, u.DisplayName AS ApprovedByName, s.ExportedAt, s.RowVersion
    FROM sales.CommissionStatement AS s
    JOIN sales.SalesAgent AS a ON a.Id = s.AgentId
    JOIN sales.CommissionScheme AS c ON c.Id = s.SchemeId
    LEFT JOIN core.[User] AS u ON u.Id = s.ApprovedBy
    WHERE s.CompanyId = @CompanyId AND s.[Status] <> 9 AND (@Id IS NULL OR s.Id = @Id) AND (@Id IS NOT NULL OR (s.[Year] = @Year AND (@Month IS NULL OR s.[Month] = @Month)))
      AND (@AgentUserId IS NULL OR a.UserId = @AgentUserId)
    ORDER BY s.[Year], s.[Month], s.Number;

    SELECT l.Id, l.InvoiceId, i.Number AS InvoiceNumber, i.DocDate, p.Name AS PartnerName, l.NetAmountRon, l.MarginAmountRon, l.CollectedRon, l.BaseAmountRon, l.CommissionRon
    FROM sales.CommissionStatementLine AS l
    JOIN sales.CommissionStatement AS s ON s.Id = l.StatementId
    JOIN sales.SalesAgent AS a ON a.Id = s.AgentId
    JOIN sales.SalesInvoice AS i ON i.Id = l.InvoiceId
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE @Id IS NOT NULL AND l.StatementId = @Id AND s.CompanyId = @CompanyId AND (@AgentUserId IS NULL OR a.UserId = @AgentUserId)
    ORDER BY i.DocDate, i.Id;
END;
GO
