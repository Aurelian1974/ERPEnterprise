CREATE OR ALTER PROCEDURE purch.usp_ExceptionLog_ByApprover
    @CompanyId int,
    @FromUtc   datetime2(3),
    @ToUtc     datetime2(3)
AS
BEGIN
    -- Raportul „Exceptii pe aprobator” (02.04 A7 3.5): pe aprobator si tip de exceptie, cate exceptii si ce valoare a aprobat, cate pe cererea proprie
    -- (RequestedBy = ApprovedBy, controlul separarii atributiilor) si la cati furnizori. Perioada ca interval UTC [@FromUtc, @ToUtc), ca la jurnal.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT e.ApprovedBy, MAX(u.DisplayName) AS ApprovedByName, e.ExceptionCode, COUNT(*) AS Exceptions, SUM(e.AmountRon) AS AmountRon,
           SUM(CASE WHEN e.RequestedBy = e.ApprovedBy THEN 1 ELSE 0 END) AS SelfApproved, COUNT(DISTINCT e.PartnerId) AS Suppliers
    FROM purch.ExceptionLog AS e
    JOIN core.[User] AS u ON u.Id = e.ApprovedBy
    WHERE e.CompanyId = @CompanyId AND e.OccurredAt >= @FromUtc AND e.OccurredAt < @ToUtc
    GROUP BY e.ApprovedBy, e.ExceptionCode
    ORDER BY MAX(u.DisplayName), e.ApprovedBy, e.ExceptionCode;
END;
GO
