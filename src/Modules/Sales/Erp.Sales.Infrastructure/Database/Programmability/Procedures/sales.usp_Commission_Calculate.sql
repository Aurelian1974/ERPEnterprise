CREATE OR ALTER PROCEDURE sales.usp_Commission_Calculate
    @CompanyId      int,
    @AgentId        int,
    @Year           smallint,
    @Month          tinyint,
    @SchemeId       int,
    @RatePct        decimal(9,4),
    @AchievementPct decimal(9,4) = NULL,
    @BaseAmountRon  decimal(19,4),
    @CommissionRon  decimal(19,2),
    @BonusRon       decimal(19,2),
    @Lines          nvarchar(max),
    @Today          date,
    @UserId         int
AS
BEGIN
    -- Scrie extrasul de comision al agentului pe o luna incheiata (02.03, V7 3.4), cu valorile calculate in aplicatie: primul calcul aloca numarul CMS;
    -- recalcularea inlocuieste extrasul inca neaprobat; cel aprobat sau exportat nu se recalculeaza (52820). Luna neincheiata (52822).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    IF @Today <= EOMONTH(DATEFROMPARTS(@Year, @Month, 1))
        THROW 52822, N'Luna nu s-a încheiat; extrasul de comision se calculează după sfârșitul ei.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @AgentId AND CompanyId = @CompanyId)
       OR NOT EXISTS (SELECT 1 FROM sales.CommissionScheme WHERE Id = @SchemeId AND CompanyId = @CompanyId)
        THROW 52020, N'Agentul sau schema de comision nu există în firmă.', 1;

    DECLARE @Id bigint, @Status tinyint;
    SELECT @Id = Id, @Status = [Status] FROM sales.CommissionStatement WITH (UPDLOCK, HOLDLOCK)
    WHERE AgentId = @AgentId AND [Year] = @Year AND [Month] = @Month AND [Status] <> 9;
    IF @Status IN (2, 3)
        THROW 52820, N'Extrasul de comision este aprobat și nu se mai recalculează.', 1;

    IF @Id IS NULL
    BEGIN
        DECLARE @Next int = ISNULL((SELECT MAX(TRY_CONVERT(int, SUBSTRING(Number, 5, 20))) FROM sales.CommissionStatement WITH (UPDLOCK, HOLDLOCK)
                                    WHERE CompanyId = @CompanyId), 0) + 1;
        INSERT INTO sales.CommissionStatement (CompanyId, Number, AgentId, [Year], [Month], SchemeId, RatePct, AchievementPct, BaseAmountRon, CommissionRon, BonusRon,
            CalculatedBy)
        VALUES (@CompanyId, CONCAT(N'CMS ', RIGHT(CONCAT(N'0000', @Next), CASE WHEN @Next > 9999 THEN LEN(@Next) ELSE 4 END)), @AgentId, @Year, @Month, @SchemeId,
                @RatePct, @AchievementPct, @BaseAmountRon, @CommissionRon, @BonusRon, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.CommissionStatement
        SET SchemeId = @SchemeId, RatePct = @RatePct, AchievementPct = @AchievementPct, BaseAmountRon = @BaseAmountRon, CommissionRon = @CommissionRon,
            BonusRon = @BonusRon, CalculatedAt = SYSUTCDATETIME(), CalculatedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM sales.CommissionStatementLine WHERE StatementId = @Id;
    END;

    INSERT INTO sales.CommissionStatementLine (StatementId, InvoiceId, NetAmountRon, MarginAmountRon, CollectedRon, BaseAmountRon, CommissionRon)
    SELECT @Id, InvoiceId, NetAmountRon, MarginAmountRon, CollectedRon, BaseAmountRon, CommissionRon
    FROM OPENJSON(@Lines) WITH (InvoiceId bigint, NetAmountRon decimal(19,4), MarginAmountRon decimal(19,4), CollectedRon decimal(19,4), BaseAmountRon decimal(19,4),
        CommissionRon decimal(19,4));

    COMMIT;
    SELECT Id, RowVersion FROM sales.CommissionStatement WHERE Id = @Id;
END;
GO
