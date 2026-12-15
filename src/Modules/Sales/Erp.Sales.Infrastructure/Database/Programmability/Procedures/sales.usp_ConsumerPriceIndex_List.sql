CREATE OR ALTER PROCEDURE sales.usp_ConsumerPriceIndex_List
AS
BEGIN
    -- Indicii preturilor de consum introdusi (02.03, V5 3.6), cel mai nou an primul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT [Year], Pct, ISNULL(ModifiedAt, CreatedAt) AS ChangedAt FROM sales.ConsumerPriceIndex ORDER BY [Year] DESC;
END;
