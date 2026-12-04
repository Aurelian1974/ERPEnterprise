CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Sterge ciorna planului (02.03, V5 3.6); planul activat se incheie. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.BillingPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Planul de facturare nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Planul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52020, N'Se șterge doar ciorna planului.', 1;
    DELETE FROM sales.BillingPlanIndexation WHERE PlanId = @Id;
    DELETE FROM sales.BillingPlanLine WHERE PlanId = @Id;
    DELETE FROM sales.BillingPlan WHERE Id = @Id;
    COMMIT;
END;
