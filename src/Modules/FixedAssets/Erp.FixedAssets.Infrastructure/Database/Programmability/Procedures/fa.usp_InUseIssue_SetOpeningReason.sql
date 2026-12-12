CREATE OR ALTER PROCEDURE fa.usp_InUseIssue_SetOpeningReason
    @CompanyId  int,
    @Id         bigint,
    @Reason     nvarchar(500)
AS
BEGIN
    -- Motivul confirmat al diferentei dintre preluarea initiala si soldul 8035 (02.15 M6 7, 65790; pasul M6.4), pe darea OBF-INI tocmai validata, in
    -- aceeasi tranzactie. Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fa.InUseIssue SET OpeningMismatchReason = @Reason
    WHERE Id = @Id AND CompanyId = @CompanyId AND Status = 3;
    IF @@ROWCOUNT = 0
        THROW 65750, N'Motivul diferenței se trece numai pe preluarea inițială validată.', 1;

    SELECT RowVersion FROM fa.InUseIssue WHERE Id = @Id;
END;
