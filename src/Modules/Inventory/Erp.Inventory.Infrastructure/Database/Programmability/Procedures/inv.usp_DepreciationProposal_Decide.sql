CREATE OR ALTER PROCEDURE inv.usp_DepreciationProposal_Decide
    @CompanyId  int,
    @Id         int,
    @Approve    bit,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Aprobarea sau anularea unei propuneri de depreciere in ciorna (02.05, S7 3.4). Doar o data: o propunere decisa nu se mai schimba (54811).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Version binary(8), @Status tinyint;
    SELECT @Version = RowVersion, @Status = Status
    FROM inv.DepreciationProposal WITH (UPDLOCK, ROWLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Version IS NULL
        THROW 54018, N'Propunerea de depreciere nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 54811, N'Propunerea de depreciere a fost deja aprobată sau anulată.', 1;
    IF @Version <> @RowVersion
        THROW 54014, N'Propunerea de depreciere a fost modificată între timp; reîncărcați datele.', 1;

    UPDATE inv.DepreciationProposal
    SET Status = CASE WHEN @Approve = 1 THEN 2 ELSE 3 END, DecidedAt = SYSUTCDATETIME(), DecidedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
END;
