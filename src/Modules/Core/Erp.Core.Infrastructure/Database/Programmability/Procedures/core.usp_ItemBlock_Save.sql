CREATE OR ALTER PROCEDURE core.usp_ItemBlock_Save
    @ItemId  int,
    @BlockedFor tinyint,
    @Reason     nvarchar(300) = NULL,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Blocarea partiala a articolului (masca: 1 vanzare, 2 achizitie). Motivul e obligatoriu la blocare (validat in
    -- handler); deblocarea (0) sterge motivul. Concurenta optimista pe RowVersion-ul blocarii (50006).
    -- Pe un articol unit cu altul (MergedIntoId completat) salvarea e refuzata (50021, R204): blocarea n-ar avea efect, fiindca
    -- citirile urmeaza articolul pastrat. Randul din core.Item se citeste cu UPDLOCK: o unire in curs il tine blocat de la inceput,
    -- deci salvarea o asteapta si ii vede rezultatul comis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Found bit = 0, @MergedIntoId int;
    SELECT @Found = 1, @MergedIntoId = MergedIntoId FROM core.Item WITH (UPDLOCK) WHERE Id = @ItemId;
    IF @Found = 0
        THROW 50027, N'Articolul nu există.', 1;
    IF @MergedIntoId IS NOT NULL
        THROW 50021, N'Articolul a fost unit cu altul; blocarea se pune pe articolul păstrat.', 1;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    IF @BlockedFor = 0
        SET @Reason = NULL;

    IF EXISTS (SELECT 1 FROM core.ItemBlock WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @ItemId)
    BEGIN
        UPDATE core.ItemBlock
        SET BlockedFor = @BlockedFor, Reason = @Reason,
            BlockedAt = CASE WHEN @BlockedFor = 0 THEN NULL WHEN BlockedFor = 0 OR BlockedAt IS NULL THEN @Now ELSE BlockedAt END,
            ModifiedAt = @Now, ModifiedBy = @UserId
        WHERE ItemId = @ItemId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 50006, N'Blocarea a fost modificată de alt utilizator. Reîncărcați fișa.', 1;
    END
    ELSE
        INSERT INTO core.ItemBlock (ItemId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
        VALUES (@ItemId, @BlockedFor, @Reason, CASE WHEN @BlockedFor = 0 THEN NULL ELSE @Now END, @Now, @UserId);

    SELECT @ItemId AS Id, RowVersion FROM core.ItemBlock WHERE ItemId = @ItemId;
END;
