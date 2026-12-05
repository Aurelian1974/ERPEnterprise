CREATE OR ALTER PROCEDURE sales.usp_Return_Disposition
    @CompanyId  int,
    @Id         bigint,
    @Lines      nvarchar(max),
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Deciziile de calitate pe liniile returului receptionat (02.03, V6 3.2): @Lines = JSON (LineId, Disposition 1 repune in stoc · 2 casare · 3 retur la
    -- furnizor · 4 reparatie, Qty, Note). Cantitatea deciziei e cantitatea primita a liniei (52712); o linie decisa nu se mai schimba, iar returul trebuie
    -- sa fie receptionat (52710). Cand toate liniile primite au decizie, returul trece in Verificat. Miscarile de stoc le face aplicatia. Lipsa (52020);
    -- versiune diferita (52017). Intoarce versiunea si starea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.CustomerReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Returul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Returul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 3
        THROW 52710, N'Deciziile se iau pe un retur recepționat și neverificat.', 1;

    DECLARE @Req TABLE (LineId bigint PRIMARY KEY, Disposition tinyint, Qty decimal(19,6), Note nvarchar(300));
    INSERT INTO @Req (LineId, Disposition, Qty, Note)
    SELECT LineId, Disposition, Qty, Note FROM OPENJSON(@Lines) WITH (LineId bigint, Disposition tinyint, Qty decimal(19,6), Note nvarchar(300));

    IF EXISTS (SELECT 1 FROM @Req AS q LEFT JOIN sales.CustomerReturnLine AS l ON l.Id = q.LineId AND l.ReturnId = @Id
               WHERE l.Id IS NULL OR q.Disposition NOT BETWEEN 1 AND 4)
        THROW 52018, N'O decizie nu este pe o linie a returului sau nu este una dintre cele patru decizii.', 1;
    IF EXISTS (SELECT 1 FROM @Req AS q JOIN sales.CustomerReturnLine AS l ON l.Id = q.LineId WHERE l.Disposition <> 5)
        THROW 52710, N'Linia are deja o decizie; mișcarea ei de stoc s-a făcut.', 1;
    IF EXISTS (SELECT 1 FROM @Req AS q JOIN sales.CustomerReturnLine AS l ON l.Id = q.LineId WHERE q.Qty IS NULL OR q.Qty <> l.QtyReceived OR l.QtyReceived = 0)
        THROW 52712, N'Cantitatea deciziei este cantitatea primită a liniei.', 1;

    UPDATE l SET Disposition = q.Disposition, DispositionQty = q.Qty, DispositionBy = @UserId, DispositionAt = SYSUTCDATETIME(), DispositionNote = q.Note
    FROM sales.CustomerReturnLine AS l JOIN @Req AS q ON q.LineId = l.Id;

    IF NOT EXISTS (SELECT 1 FROM sales.CustomerReturnLine WHERE ReturnId = @Id AND QtyReceived > 0 AND Disposition = 5)
        UPDATE sales.CustomerReturn SET [Status] = 5, VerifiedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE
        UPDATE sales.CustomerReturn SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    COMMIT;
    SELECT RowVersion, [Status] FROM sales.CustomerReturn WHERE Id = @Id;
END;
