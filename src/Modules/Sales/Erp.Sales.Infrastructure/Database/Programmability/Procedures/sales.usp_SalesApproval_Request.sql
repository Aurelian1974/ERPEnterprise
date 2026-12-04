CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_Request
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint,
    @Level        tinyint,
    @ExtraDays    smallint,
    @UserId       int
AS
BEGIN
    -- Cererea de aprobare (V3 3.8): oferta in ciorna trece in De aprobat (2); comanda in ciorna trece in De aprobat (2), iar cea confirmata revizuita peste
    -- valoarea aprobata ramane confirmata cu ApprovalHold. Valoarea din jurnal: maxima a ofertei, neta a comenzii (in lei). Nivelul cerut se scrie pe document si in jurnal. Lipsa (52020).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Revision smallint, @Net decimal(19,4);
    IF @DocumentType = 1
    BEGIN
        SELECT @Revision = Revision, @Net = MaxNetAmountRon FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Revision IS NULL THROW 52020, N'Oferta nu există în firmă.', 1;
        UPDATE sales.SalesQuote SET [Status] = 2, RequiredApprovalLevel = @Level, ApprovedAt = NULL, ApprovedBy = NULL, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint;
        SELECT @Revision = Revision, @Status = [Status], @Net = NetAmountRon FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Revision IS NULL THROW 52020, N'Comanda nu există în firmă.', 1;
        UPDATE sales.SalesOrder SET [Status] = CASE WHEN @Status = 1 THEN 2 ELSE [Status] END, ApprovalHold = CASE WHEN @Status = 3 THEN 1 ELSE 0 END,
            RequiredApprovalLevel = @Level, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    INSERT INTO sales.SalesApproval (CompanyId, DocumentType, DocumentId, Revision, RequiredLevel, [Action], NetAmountRon, ExtraDays, ActorId)
    VALUES (@CompanyId, @DocumentType, @Id, @Revision, @Level, 1, @Net, @ExtraDays, @UserId);
    COMMIT;
END;