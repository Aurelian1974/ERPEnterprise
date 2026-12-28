CREATE OR ALTER PROCEDURE core.usp_Item_Merge
    @KeepId   int,
    @RemoveId int,
    @UserId   int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Unirea a doua articole (02.01, 3.6 punctul 7): codurile de bare, exceptiile de UM (fara cele pe care pastratul le are), codurile
    -- la parteneri, traducerile si proprietatile lipsa trec pe articolul pastrat; garantiile SGR care trimiteau la cel unit trimit la
    -- pastrat. Dimensiunile implicite raman ale pastratului. Blocarea (core.ItemBlock) trece pe pastrat ca la parteneri (R149, R204):
    -- masca pastratului devine reuniunea celor doua, pastratul neblocat ia motivul si data blocarii celui unit, iar motivele diferite se
    -- alatura (core.fn_BlockReasonJoin); fara scop nou, randul pastratului ramane neatins. BlockedFor e o masca de biti: 1 vanzare,
    -- 2 achizitie (3 = amandoua); 0 = deblocat. Articolul unit se dezactiveaza cu MergedIntoId; modulele
    -- (stocuri, documente) isi muta datele la evenimentul ArticolUnificat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @KeepId = @RemoveId
        THROW 50021, N'Alegeți două articole diferite.', 1;
    -- Cele doua randuri se blocheaza in doua citiri, intai cel cu Id-ul mai mic, ca ordinea sa nu depinda de planul de executie:
    -- doua uniri simultane in sens invers nu se asteapta una pe alta (R204).
    DECLARE @FirstId int = IIF(@KeepId < @RemoveId, @KeepId, @RemoveId), @SecondId int = IIF(@KeepId < @RemoveId, @RemoveId, @KeepId),
            @Locked int;
    SELECT @Locked = Id FROM core.Item WITH (UPDLOCK, HOLDLOCK) WHERE Id = @FirstId;
    SELECT @Locked = Id FROM core.Item WITH (UPDLOCK, HOLDLOCK) WHERE Id = @SecondId;
    IF NOT EXISTS (SELECT 1 FROM core.Item WITH (UPDLOCK, HOLDLOCK) WHERE Id = @KeepId AND IsActive = 1 AND MergedIntoId IS NULL)
       OR NOT EXISTS (SELECT 1 FROM core.Item WITH (UPDLOCK, HOLDLOCK) WHERE Id = @RemoveId AND MergedIntoId IS NULL)
        THROW 50021, N'Unul dintre articole nu există, e inactiv sau a fost deja unit cu altul.', 1;

    -- Codurile de bare trec pe varianta implicita a pastratului (N1.2); daca pastratul are variante cu axe, raman pe articolul unit.
    UPDATE b SET ItemId = @KeepId, VariantId = d.Id, UomId = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.ItemBarcode AS b
    CROSS JOIN (SELECT Id FROM core.ItemVariant
                WHERE ItemId = @KeepId AND Axis1ValueId IS NULL AND Axis2ValueId IS NULL AND Axis3ValueId IS NULL) AS d
    WHERE b.ItemId = @RemoveId;

    UPDATE u SET ItemId = @KeepId
    FROM core.ItemUom AS u
    WHERE u.ItemId = @RemoveId AND NOT EXISTS (SELECT 1 FROM core.ItemUom AS k WHERE k.ItemId = @KeepId AND k.UomId = u.UomId);
    DELETE FROM core.ItemUom WHERE ItemId = @RemoveId;

    UPDATE core.ItemPartnerReference SET ItemId = @KeepId, UomId = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE ItemId = @RemoveId;

    UPDATE t SET ItemId = @KeepId
    FROM core.ItemTranslation AS t
    WHERE t.ItemId = @RemoveId AND NOT EXISTS (SELECT 1 FROM core.ItemTranslation AS k WHERE k.ItemId = @KeepId AND k.LanguageCode = t.LanguageCode);
    DELETE FROM core.ItemTranslation WHERE ItemId = @RemoveId;

    UPDATE v SET EntityId = @KeepId
    FROM core.PropertyValue AS v
    JOIN core.PropertyDefinition AS d ON d.Id = v.PropertyDefinitionId AND d.EntityType = 'Item'
    WHERE v.EntityId = @RemoveId
      AND NOT EXISTS (SELECT 1 FROM core.PropertyValue AS k WHERE k.EntityId = @KeepId AND k.PropertyDefinitionId = v.PropertyDefinitionId);

    UPDATE core.Item SET DepositItemId = @KeepId WHERE DepositItemId = @RemoveId AND Id <> @KeepId;

    -- @NewFor si @NewReason raman NULL cand unirea nu schimba blocarea pastratului; altfel ajung in rezultat, pentru audit.
    DECLARE @Now datetime2(3) = SYSUTCDATETIME(), @MergedFor tinyint = 0, @MergedReason nvarchar(300), @MergedAt datetime2(3),
            @KeptFor tinyint, @KeptReason nvarchar(300), @NewFor tinyint, @NewReason nvarchar(300);
    SELECT @MergedFor = BlockedFor, @MergedReason = Reason, @MergedAt = BlockedAt
    FROM core.ItemBlock WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @RemoveId;
    SELECT @KeptFor = BlockedFor, @KeptReason = Reason FROM core.ItemBlock WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @KeepId;
    IF @MergedFor > 0 AND (@KeptFor IS NULL OR (@KeptFor | @MergedFor) <> @KeptFor)
    BEGIN
        SET @NewFor = ISNULL(@KeptFor, 0) | @MergedFor;
        SET @NewReason = CASE WHEN ISNULL(@KeptFor, 0) = 0 THEN @MergedReason ELSE core.fn_BlockReasonJoin(@KeptReason, @MergedReason, 300) END;
        IF @KeptFor IS NULL
            INSERT INTO core.ItemBlock (ItemId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
            VALUES (@KeepId, @NewFor, @NewReason, @MergedAt, @Now, @UserId);
        ELSE
            UPDATE core.ItemBlock
            SET BlockedFor = @NewFor, Reason = @NewReason, BlockedAt = CASE WHEN @KeptFor = 0 THEN @MergedAt ELSE BlockedAt END,
                ModifiedAt = @Now, ModifiedBy = @UserId
            WHERE ItemId = @KeepId;
    END;

    UPDATE core.Item SET IsActive = 0, MergedIntoId = @KeepId, DepositItemId = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @RemoveId;
    UPDATE core.Item SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @KeepId;

    SELECT Id, RowVersion, @NewFor AS BlockedFor, @NewReason AS BlockReason FROM core.Item WHERE Id = @KeepId;
END;
