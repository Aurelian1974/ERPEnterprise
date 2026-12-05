CREATE OR ALTER PROCEDURE sales.usp_ReportSettings_Save
    @CompanyId                   int,
    @ServiceCompleteTolerancePct decimal(9,4),
    @ServiceOnTimeLateDays       tinyint,
    @CommissionCalcDay           tinyint,
    @InactiveCustomerDays        smallint,
    @DecliningCustomerPct        decimal(9,4),
    @ClassAPct                   decimal(9,4),
    @ClassBPct                   decimal(9,4),
    @RowVersion                  binary(8),
    @UserId                      int
AS
BEGIN
    -- Salvarea setarilor V7 (02.03, V7 3.8), in tranzactia apelantului. Valori in afara intervalelor (52011); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ServiceCompleteTolerancePct IS NULL OR @ServiceCompleteTolerancePct NOT BETWEEN 0 AND 100 OR @ServiceOnTimeLateDays IS NULL
       OR ISNULL(@CommissionCalcDay, 0) NOT BETWEEN 1 AND 28 OR ISNULL(@InactiveCustomerDays, 0) <= 0
       OR @DecliningCustomerPct IS NULL OR @DecliningCustomerPct NOT BETWEEN 0 AND 100
       OR @ClassAPct IS NULL OR @ClassBPct IS NULL OR @ClassAPct <= 0 OR @ClassAPct >= @ClassBPct OR @ClassBPct > 100
        THROW 52011, N'Setările rapoartelor și comisioanelor nu sunt valide.', 1;

    DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.SalesSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId);
    IF @Current IS NULL OR @Current <> @RowVersion
        THROW 52017, N'Setările au fost schimbate de alt utilizator; reîncărcați datele.', 1;

    UPDATE sales.SalesSettings
    SET ServiceCompleteTolerancePct = @ServiceCompleteTolerancePct, ServiceOnTimeLateDays = @ServiceOnTimeLateDays, CommissionCalcDay = @CommissionCalcDay,
        InactiveCustomerDays = @InactiveCustomerDays, DecliningCustomerPct = @DecliningCustomerPct, ClassAPct = @ClassAPct, ClassBPct = @ClassBPct,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId;

    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
GO
