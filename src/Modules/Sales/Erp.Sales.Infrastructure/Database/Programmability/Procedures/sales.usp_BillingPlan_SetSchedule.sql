CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_SetSchedule
    @CompanyId           int,
    @Id                  bigint,
    @Status              tinyint,
    @NextPeriodStart     date = NULL,
    @NextBillingDate     date = NULL,
    @LastBilledPeriodEnd date = NULL,
    @NextIndexationDate  date = NULL,
    @SuspendReason       nvarchar(300) = NULL,
    @Number              nvarchar(30) = NULL,
    @Prefix              nvarchar(20) = NULL,
    @Year                smallint = NULL,
    @IndexationBaseRate  decimal(19,6) = NULL,
    @RowVersion          binary(8) = NULL,
    @UserId              int
AS
BEGIN
    -- Starea si programarea planului (02.03, V5 3.6): activarea (cu numarul din seria PR), suspendarea cu motiv, reluarea, incheierea, trecerea la perioada
    -- urmatoare dupa o factura; @IndexationBaseRate (cursul de referinta al indexarii dupa curs) se schimba doar cand e dat. Fara @RowVersion (rularea planului, in tranzactia ei) nu se verifica versiunea. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Current binary(8);
    SELECT @Current = RowVersion FROM sales.BillingPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Planul de facturare nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Planul a fost schimbat de alt utilizator; reîncărcați datele.', 1;

    DECLARE @SeriesId int = NULL;
    IF @Number IS NOT NULL
    BEGIN
        SET @SeriesId = (SELECT TOP (1) s.Id FROM core.NumberSeries AS s JOIN core.DocumentType AS dt ON dt.Id = s.DocumentTypeId
                         WHERE s.CompanyId = @CompanyId AND dt.Code = N'Sales.BillingPlan' AND s.PrefixKey = UPPER(@Prefix) AND s.[Year] = @Year
                         ORDER BY s.IsDefault DESC, s.Id);
        IF @SeriesId IS NULL
            THROW 52020, N'Seria numărului planului nu există în firmă.', 1;
    END;

    UPDATE sales.BillingPlan
    SET [Status] = @Status, NextPeriodStart = @NextPeriodStart, NextBillingDate = @NextBillingDate, LastBilledPeriodEnd = @LastBilledPeriodEnd,
        NextIndexationDate = @NextIndexationDate, SuspendReason = @SuspendReason, Number = ISNULL(@Number, Number),
        NumberSeriesId = ISNULL(@SeriesId, NumberSeriesId), IndexationBaseRate = ISNULL(@IndexationBaseRate, IndexationBaseRate), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.BillingPlan WHERE Id = @Id;
END;
