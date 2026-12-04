CREATE OR ALTER PROCEDURE sales.usp_ConsignmentReport_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Stergerea raportului de consum in ciorna (02.03, V4 3.10); cel validat nu se sterge (52359). Lipsa (52020); versiune (52017).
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
        THROW 52359, N'Raportul validat nu se șterge.', 1;
    DELETE FROM sales.ConsignmentReportLine WHERE ReportId = @Id;
    DELETE FROM sales.ConsignmentReport WHERE Id = @Id;
    COMMIT;
END;
