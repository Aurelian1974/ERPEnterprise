CREATE OR ALTER PROCEDURE sales.usp_Quote_ExpireScan
    @CompanyId int,
    @Today     date
AS
BEGIN
    -- Jobul zilnic (V3 3.2): ofertele trimise cu valabilitatea depasita devin Expirate, cele acceptate ajunse la valabilitate se inchid. Intoarce ofertele
    -- schimbate, cu starea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Changed TABLE (Id bigint NOT NULL, Number nvarchar(30) NULL, NewStatus tinyint NOT NULL, NetAmountRon decimal(19,4) NOT NULL,
                            MaxNetAmountRon decimal(19,4) NOT NULL, OpportunityId bigint NULL);
    UPDATE sales.SalesQuote
    SET [Status] = CASE [Status] WHEN 6 THEN 11 ELSE 4 END,
        ExpiredAt = CASE [Status] WHEN 6 THEN SYSUTCDATETIME() ELSE ExpiredAt END,
        ClosedAt = CASE [Status] WHEN 7 THEN SYSUTCDATETIME() ELSE ClosedAt END
    OUTPUT inserted.Id, inserted.Number, inserted.[Status], inserted.NetAmountRon, inserted.MaxNetAmountRon, inserted.OpportunityId INTO @Changed
    WHERE CompanyId = @CompanyId AND [Status] IN (6, 7) AND ValidUntil < @Today;

    SELECT Id, Number, NewStatus, NetAmountRon, MaxNetAmountRon, OpportunityId FROM @Changed ORDER BY Id;
END;
