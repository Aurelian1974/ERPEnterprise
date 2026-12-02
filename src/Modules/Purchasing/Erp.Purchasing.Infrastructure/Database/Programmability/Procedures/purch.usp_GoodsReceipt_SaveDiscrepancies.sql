CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_SaveDiscrepancies
    @CompanyId int,
    @Id        bigint,
    @Rows      nvarchar(max),
    @ActorId   int
AS
BEGIN
    -- Inlocuieste diferentele unui NIR in ciorna (02.04, A4 3.4). @Rows = tablou JSON {LineId, Kind, Qty, Decision, ReasonId, Notes, IsAuto}; regulile (ce decizii are
    -- fiecare tip, cantitatile calculate) sunt ale handlerului, iar CHECK-urile tabelului apara valorile. NIR care nu e in ciorna: 53301; linie straina: 53016; NIR lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status <> 1
        THROW 53301, N'Diferențele se stabilesc doar pe un NIR în ciornă.', 1;

    CREATE TABLE #Rows (LineId bigint NOT NULL, Kind tinyint NOT NULL, Qty decimal(19,6) NOT NULL, Decision tinyint NOT NULL, ReasonId int NULL, Notes nvarchar(500) NULL, IsAuto bit NOT NULL);
    INSERT INTO #Rows
    SELECT LineId, Kind, Qty, Decision, ReasonId, NULLIF(LTRIM(RTRIM(Notes)), N''), ISNULL(IsAuto, 0)
    FROM OPENJSON(ISNULL(@Rows, N'[]')) WITH (LineId bigint '$.LineId', Kind tinyint '$.Kind', Qty decimal(19,6) '$.Qty', Decision tinyint '$.Decision',
        ReasonId int '$.ReasonId', Notes nvarchar(500) '$.Notes', IsAuto bit '$.IsAuto');
    IF EXISTS (SELECT 1 FROM #Rows AS r WHERE NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l WHERE l.Id = r.LineId AND l.ReceiptId = @Id))
        THROW 53016, N'O diferență aparține unei linii care nu e a acestui NIR.', 1;

    DELETE d FROM purch.GoodsReceiptDiscrepancy AS d JOIN purch.GoodsReceiptLine AS l ON l.Id = d.LineId WHERE l.ReceiptId = @Id;
    INSERT INTO purch.GoodsReceiptDiscrepancy (LineId, Kind, Qty, Decision, ReasonId, Notes, IsAuto, CreatedBy)
    SELECT LineId, Kind, Qty, Decision, ReasonId, Notes, IsAuto, @ActorId FROM #Rows;
END;
