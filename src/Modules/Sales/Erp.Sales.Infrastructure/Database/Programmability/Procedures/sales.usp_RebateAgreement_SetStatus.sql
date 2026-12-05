CREATE OR ALTER PROCEDURE sales.usp_RebateAgreement_SetStatus
    @CompanyId  int,
    @Id         int,
    @Status     tinyint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Activarea (2) sau incheierea (3) unui acord de rabat (V2 3.11), in tranzactia apelantului. Lipsa (52020); versiune diferita (52017); alta stare
    -- ceruta sau acord deja incheiat (52117).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8), @Old tinyint;
    SELECT @Current = RowVersion, @Old = [Status] FROM sales.RebateAgreement WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Acordul de rabat nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Acordul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (2, 3) OR @Old = 3 OR @Old = @Status
        THROW 52117, N'Acordul se activează din ciornă și se încheie o singură dată.', 1;

    UPDATE sales.RebateAgreement SET [Status] = @Status, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT Id, RowVersion FROM sales.RebateAgreement WHERE Id = @Id;
END;
