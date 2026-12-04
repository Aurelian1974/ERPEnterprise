CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Sterge ciorna avizului (02.03, V4 3.2): avizul validat se storneaza (52359). Lipsa (52020); versiune diferita (52017). Legaturile in ciorna le
    -- dezactiveaza aplicatia, in aceeasi tranzactie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Avizul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Avizul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52359, N'Avizul validat nu se șterge; stornați-l.', 1;
    DELETE lot FROM sales.SalesDeliveryNoteLot AS lot JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = lot.LineId WHERE l.DeliveryNoteId = @Id;
    DELETE FROM sales.SalesDeliveryNoteLine WHERE DeliveryNoteId = @Id;
    DELETE FROM sales.SalesDeliveryNote WHERE Id = @Id;
    COMMIT;
END;
