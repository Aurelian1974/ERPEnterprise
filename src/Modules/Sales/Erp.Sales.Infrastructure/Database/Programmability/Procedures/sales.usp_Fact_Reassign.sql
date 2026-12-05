CREATE OR ALTER PROCEDURE sales.usp_Fact_Reassign
    @CompanyId   int,
    @FromAgentId int,
    @ToAgentId   int,
    @From        date,
    @To          date,
    @PartnerId   int = NULL,
    @Reason      nvarchar(500),
    @UserId      int
AS
BEGIN
    -- Reatribuirea vanzarilor (02.03, V7 regula 4): randurile agentului @FromAgentId din lunile dintre @From si @To (optional doar ale unui client) trec
    -- la @ToAgentId, cu motiv si cu inregistrare in jurnalul de exceptii. Fara motiv (52802); agent inexistent in firma (52020). Intoarce cate randuri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF LEN(LTRIM(ISNULL(@Reason, N''))) = 0
        THROW 52802, N'Reatribuirea vânzărilor cere un motiv.', 1;
    IF @FromAgentId = @ToAgentId
       OR (SELECT COUNT(*) FROM sales.SalesAgent WHERE CompanyId = @CompanyId AND Id IN (@FromAgentId, @ToAgentId)) <> 2
        THROW 52020, N'Agentul nu există în firmă.', 1;

    DECLARE @FromMonth date = DATEFROMPARTS(YEAR(@From), MONTH(@From), 1), @ToMonth date = DATEFROMPARTS(YEAR(@To), MONTH(@To), 1), @Net decimal(19,4), @Rows int;

    BEGIN TRANSACTION;

    SELECT @Net = ISNULL(SUM(NetAmountRon), 0) FROM sales.SalesFactLine WITH (UPDLOCK)
    WHERE CompanyId = @CompanyId AND AgentId = @FromAgentId AND PeriodMonth BETWEEN @FromMonth AND @ToMonth AND (@PartnerId IS NULL OR PartnerId = @PartnerId);

    UPDATE sales.SalesFactLine SET AgentId = @ToAgentId
    WHERE CompanyId = @CompanyId AND AgentId = @FromAgentId AND PeriodMonth BETWEEN @FromMonth AND @ToMonth AND (@PartnerId IS NULL OR PartnerId = @PartnerId);
    SET @Rows = @@ROWCOUNT;

    IF @Rows > 0
    BEGIN
        DECLARE @Details nvarchar(2000) = (SELECT @FromAgentId AS FromAgentId, @ToAgentId AS ToAgentId, @FromMonth AS FromMonth, @ToMonth AS ToMonth, @Rows AS [Rows]
                                           FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        EXEC sales.usp_ExceptionLog_Write @CompanyId = @CompanyId, @ExceptionCode = 'SALES_REASSIGN', @DocType = 'Sales.Agent', @DocId = @FromAgentId,
            @PartnerId = @PartnerId, @AgentId = @ToAgentId, @AmountRon = @Net, @Details = @Details, @RequestedBy = @UserId, @ApprovedBy = @UserId, @Reason = @Reason;
    END;

    COMMIT;
    SELECT @Rows AS Reassigned;
END;
GO
