CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_History
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint
AS
BEGIN
    -- Jurnalul aprobarilor unui document (V3 3.8), cel mai recent primul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT a.Id, a.Revision, a.RequiredLevel, a.[Action], a.NetAmountRon, a.ExtraDays, a.Comment, a.ActorId, u.DisplayName AS ActorName, a.At
    FROM sales.SalesApproval AS a JOIN core.[User] AS u ON u.Id = a.ActorId
    WHERE a.CompanyId = @CompanyId AND a.DocumentType = @DocumentType AND a.DocumentId = @Id
    ORDER BY a.Id DESC;
END;