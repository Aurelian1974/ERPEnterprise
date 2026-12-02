CREATE OR ALTER PROCEDURE purch.usp_ReceiptCommittee_Save
    @CompanyId   int,
    @WarehouseId int,
    @Members     nvarchar(max),
    @ActorId     int
AS
BEGIN
    -- Inlocuieste comisia de recepție a gestiunii (02.04, A4 3.4). @Members = tablou JSON {UserId, Role}; cel mult un presedinte, fara dubluri: 53016. Membrii care lipsesc
    -- din cerere se dezactiveaza (istoricul PV-urilor ramane). Gestiunea o verifica handlerul prin Stocuri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Given int = (SELECT COUNT(*) FROM OPENJSON(ISNULL(@Members, N'[]')));
    DECLARE @New TABLE (UserId int NOT NULL PRIMARY KEY, [Role] tinyint NOT NULL);
    INSERT INTO @New
    SELECT UserId, [Role] FROM OPENJSON(ISNULL(@Members, N'[]')) WITH (UserId int '$.UserId', [Role] tinyint '$.Role') WHERE UserId IS NOT NULL;
    IF @Given <> (SELECT COUNT(*) FROM @New) OR EXISTS (SELECT 1 FROM @New WHERE [Role] NOT IN (1, 2)) OR (SELECT COUNT(*) FROM @New WHERE [Role] = 1) > 1
        THROW 53016, N'Comisia are cel mult un președinte, roluri valide și membri fără dubluri.', 1;

    -- Upsert pe (CompanyId, WarehouseId, UserId): sub RCSI, NOT EXISTS de mai jos citeste versiunea veche; blocarea membrilor gestiunii (si a
    -- intervalului cheii, UQ_ReceiptCommitteeMember) serializeaza doua salvari simultane ale aceleiasi comisii, fara cheie dubla (2627).
    DECLARE @Current int = (SELECT COUNT(*) FROM purch.ReceiptCommitteeMember WITH (UPDLOCK, HOLDLOCK)
                            WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId);

    UPDATE m SET IsActive = 0 FROM purch.ReceiptCommitteeMember AS m
    WHERE m.CompanyId = @CompanyId AND m.WarehouseId = @WarehouseId AND NOT EXISTS (SELECT 1 FROM @New AS n WHERE n.UserId = m.UserId);
    UPDATE m SET [Role] = n.[Role], IsActive = 1 FROM purch.ReceiptCommitteeMember AS m JOIN @New AS n ON n.UserId = m.UserId
    WHERE m.CompanyId = @CompanyId AND m.WarehouseId = @WarehouseId;
    INSERT INTO purch.ReceiptCommitteeMember (CompanyId, WarehouseId, UserId, [Role], CreatedBy)
    SELECT @CompanyId, @WarehouseId, n.UserId, n.[Role], @ActorId FROM @New AS n
    WHERE NOT EXISTS (SELECT 1 FROM purch.ReceiptCommitteeMember AS m WHERE m.CompanyId = @CompanyId AND m.WarehouseId = @WarehouseId AND m.UserId = n.UserId);
END;
