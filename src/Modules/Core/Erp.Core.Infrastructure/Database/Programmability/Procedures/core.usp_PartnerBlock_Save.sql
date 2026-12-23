CREATE OR ALTER PROCEDURE core.usp_PartnerBlock_Save
    @PartnerId  int,
    @BlockedFor tinyint,
    @Reason     nvarchar(300) = NULL,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Blocarea partiala a partenerului (masca: 1 vanzare, 2 achizitie, 4 plati). Motivul e obligatoriu la blocare (validat in
    -- handler); deblocarea (0) sterge motivul. Concurenta optimista pe RowVersion-ul blocarii (50006).
    -- Pe un partener unit cu altul (MergedIntoId completat) salvarea e refuzata (50021, R204): blocarea n-ar avea efect, fiindca
    -- citirile urmeaza partenerul pastrat. Randul din core.Partner se citeste cu UPDLOCK: o unire in curs il tine blocat de la inceput,
    -- deci salvarea o asteapta si ii vede rezultatul comis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Found bit = 0, @MergedIntoId int;
    SELECT @Found = 1, @MergedIntoId = MergedIntoId FROM core.Partner WITH (UPDLOCK) WHERE Id = @PartnerId;
    IF @Found = 0
        THROW 50027, N'Partenerul nu există.', 1;
    IF @MergedIntoId IS NOT NULL
        THROW 50021, N'Partenerul a fost unit cu altul; blocarea se pune pe partenerul păstrat.', 1;

    DECLARE @Now datetime2(3) = SYSUTCDATETIME();
    IF @BlockedFor = 0
        SET @Reason = NULL;

    IF EXISTS (SELECT 1 FROM core.PartnerBlock WITH (UPDLOCK, HOLDLOCK) WHERE PartnerId = @PartnerId)
    BEGIN
        UPDATE core.PartnerBlock
        SET BlockedFor = @BlockedFor, Reason = @Reason,
            BlockedAt = CASE WHEN @BlockedFor = 0 THEN NULL WHEN BlockedFor = 0 OR BlockedAt IS NULL THEN @Now ELSE BlockedAt END,
            ModifiedAt = @Now, ModifiedBy = @UserId
        WHERE PartnerId = @PartnerId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 50006, N'Blocarea a fost modificată de alt utilizator. Reîncărcați fișa.', 1;
    END
    ELSE
        INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
        VALUES (@PartnerId, @BlockedFor, @Reason, CASE WHEN @BlockedFor = 0 THEN NULL ELSE @Now END, @Now, @UserId);

    SELECT @PartnerId AS Id, RowVersion FROM core.PartnerBlock WHERE PartnerId = @PartnerId;
END;
