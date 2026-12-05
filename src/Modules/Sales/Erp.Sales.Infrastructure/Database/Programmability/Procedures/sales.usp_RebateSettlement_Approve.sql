CREATE OR ALTER PROCEDURE sales.usp_RebateSettlement_Approve
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Aprobarea decontului de rabat de catre seful de vanzari (V6 3.5), in tranzactia apelantului. Lipsa (52020); versiune diferita (52017); decont deja
    -- aprobat sau cu nota emisa (52731).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8), @Status tinyint;
    SELECT @Current = RowVersion, @Status = [Status] FROM sales.RebateSettlement WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Decontul de rabat nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Decontul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52731, N'Decontul este deja aprobat.', 1;

    UPDATE sales.RebateSettlement SET [Status] = 2, ApprovedAt = SYSUTCDATETIME(), ApprovedBy = @UserId WHERE Id = @Id;
    SELECT Id, RowVersion FROM sales.RebateSettlement WHERE Id = @Id;
END;
