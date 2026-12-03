CREATE OR ALTER PROCEDURE purch.usp_Rfq_ExpireResponses
    @CompanyId int,
    @Today     date
AS
BEGIN
    -- La termen (02.04 A2 4.4 pasul 5): furnizorii trimisi fara raspuns ai cererilor trimise cu termenul depasit trec in „Fara raspuns”.
    SET NOCOUNT ON;

    UPDATE s SET [Status] = 5
    FROM purch.RfqSupplier AS s JOIN purch.Rfq AS r ON r.Id = s.RfqId
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.ResponseDueAt < @Today AND s.[Status] = 2;
    SELECT @@ROWCOUNT;
END;
GO
