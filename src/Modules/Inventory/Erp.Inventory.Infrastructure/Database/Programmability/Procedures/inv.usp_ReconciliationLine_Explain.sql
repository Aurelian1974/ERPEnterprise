CREATE OR ALTER PROCEDURE inv.usp_ReconciliationLine_Explain
    @CompanyId  int,
    @Id         bigint,
    @Reason     nvarchar(400),
    @Document   nvarchar(100) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Explicarea unei diferente de concordanta (02.05, S7 3.3): motivul si documentul. Pasul de inchidere a lunii (C3) nu mai blocheaza gestiunea
    -- cat timp diferenta ramane exact cea explicata. Linia fara diferenta nu se explica.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Version binary(8), @Difference decimal(19,2), @WarehouseId int;
    SELECT @Version = l.RowVersion, @Difference = l.Difference, @WarehouseId = l.WarehouseId
    FROM inv.ReconciliationLine AS l WITH (UPDLOCK, ROWLOCK)
    JOIN inv.ReconciliationRun AS r ON r.Id = l.ReconciliationRunId
    WHERE l.Id = @Id AND r.CompanyId = @CompanyId;
    IF @Version IS NULL
        THROW 54018, N'Linia de concordanță nu există în firma curentă.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Concordanța a fost rulată din nou sau modificată; reîncărcați datele.', 1;
    IF @Difference = 0
        THROW 54018, N'Gestiunea nu are diferență de explicat.', 1;

    UPDATE inv.ReconciliationLine
    SET IsExplained = 1, ExplanationReason = @Reason, ExplanationDocument = @Document, ExplainedAt = SYSUTCDATETIME(), ExplainedBy = @UserId
    WHERE Id = @Id;

    SELECT ReconciliationRunId FROM inv.ReconciliationLine WHERE Id = @Id;
END;
