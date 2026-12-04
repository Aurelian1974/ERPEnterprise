CREATE OR ALTER PROCEDURE sales.usp_Proforma_SetStatus
    @CompanyId  int,
    @Id         bigint,
    @Action     tinyint,
    @Number     nvarchar(30) = NULL,
    @Note       nvarchar(500) = NULL,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Emiterea (@Action 1: ciorna → Emisa, cu numarul din seria PF alocat de aplicatie) si anularea (@Action 2: ciorna sau emisa → Anulata; cu incasari
    -- legate active 52221) proformei (V3 3.11). Alte stari: 52201. Lipsa (52020); versiune diferita (52017; @RowVersion NULL la anularea din comanda).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Proforma nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Proforma a fost schimbată de alt utilizator; reîncărcați datele.', 1;

    IF @Action = 1
    BEGIN
        IF @Status <> 1
            THROW 52201, N'Se emite doar o proformă în ciornă.', 1;
        IF NOT EXISTS (SELECT 1 FROM sales.SalesProformaLine WHERE ProformaId = @Id)
            THROW 52019, N'Proforma nu are linii.', 1;
        UPDATE sales.SalesProforma SET [Status] = 3, Number = @Number, IssuedAt = SYSUTCDATETIME(), IssuedBy = @UserId, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;
    END
    ELSE
    BEGIN
        IF @Status NOT IN (1, 3)
            THROW 52201, N'Se anulează doar o proformă în ciornă sau emisă.', 1;
        IF EXISTS (SELECT 1 FROM sales.SalesProformaPayment WHERE ProformaId = @Id AND UnlinkedAt IS NULL)
            THROW 52221, N'Proforma are încasări legate; dezlegați-le întâi.', 1;
        UPDATE sales.SalesProforma SET [Status] = 9, CancelledAt = SYSUTCDATETIME(), CancelledBy = @UserId, CancelNote = NULLIF(LTRIM(RTRIM(@Note)), N''),
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;
    COMMIT;
    SELECT Id, Number, [Status], CAST(0 AS smallint) AS Revision, RowVersion FROM sales.SalesProforma WHERE Id = @Id;
END;
