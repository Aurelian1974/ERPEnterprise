CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_Cancel
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8),
    @FromSource bit = 0
AS
BEGIN
    -- Renuntarea la ciorna darii in folosinta (02.15 M6 3.1): documentul ramane, anulat, cu liniile lui. Ciorna din bonul de consum (OBF-BC) se
    -- anuleaza numai prin stornarea bonului (@FromSource = 1, apelul portului din Stocuri, pasul M6.2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Source bigint;
    SELECT @Status = Status, @Current = RowVersion, @Source = SourceStockIssueId FROM fa.InUseIssue WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Darea în folosință nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65750, N'Se anulează numai ciorna; o dare validată se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Darea în folosință a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @Source IS NOT NULL AND @FromSource = 0
        THROW 65756, N'Darea din bonul de consum se anulează prin stornarea bonului.', 1;

    UPDATE fa.InUseIssue SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.InUseIssue WHERE Id = @Id;
END;
