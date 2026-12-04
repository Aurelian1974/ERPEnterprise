CREATE OR ALTER PROCEDURE sales.usp_ConsignmentReport_Validate
    @CompanyId  int,
    @Id         bigint,
    @Number     nvarchar(30),
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Validarea raportului de consum (02.03, V4 3.10): numarul din seria RCS si starea Validat; devine sursa facturii FV-CSG (V5). Stocul din consignatie
    -- (52362) il verifica aplicatia inainte, prin Stocuri. Doar ciorna (52359). Lipsa (52020); versiune (52017). Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.ConsignmentReport WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Raportul de consum nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Raportul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52359, N'Raportul a fost deja validat.', 1;
    UPDATE sales.ConsignmentReport SET Number = @Number, [Status] = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(),
        ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.ConsignmentReport WHERE Id = @Id;
END;
