CREATE OR ALTER PROCEDURE sales.usp_SalesTarget_MarkReached
    @CompanyId int,
    @Id        int,
    @Today     date
AS
BEGIN
    -- Retine prima zi in care realizatul a trecut de tinta (02.03, V7 5.1, TintaDepasita): intoarce 1 doar la prima marcare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE sales.SalesTarget SET ReachedOn = @Today WHERE Id = @Id AND CompanyId = @CompanyId AND ReachedOn IS NULL;
    SELECT @@ROWCOUNT AS Marked;
END;
GO
