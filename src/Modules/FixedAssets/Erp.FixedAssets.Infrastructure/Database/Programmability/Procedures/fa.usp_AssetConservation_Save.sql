CREATE OR ALTER PROCEDURE fa.usp_AssetConservation_Save
    @Id                    bigint = NULL,
    @CompanyId             int,
    @UserId                int,
    @TransactionTypeId     int,
    @ConservationKind      varchar(5),
    @DocumentDate          date,
    @EffectiveMonth        date,
    @ReasonId              int = NULL,
    @ExpectedEndDate       date = NULL,
    @SourceConservationId  bigint = NULL,
    @Notes                 nvarchar(1000) = NULL,
    @RowVersion            binary(8) = NULL,
    @Assets                fa.AssetIdList READONLY
AS
BEGIN
    -- Ciorna conservarii (02.15 M4 3.3), in tranzactia aplicatiei (SP-03): antetul si fisele, inlocuite la fiecare salvare. Punerea (START): fisele
    -- firmei in functiune sau amortizate complet, fara conservare deschisa (65460). Repunerea (END): fisele inca in conservare ale punerii validate
    -- din care pleaca. 65015 inexistenta, 65016 versiunea, 65401 starea fisei, 65405 nu e ciorna, 65406 date invalide. Intoarce Id si RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; fisa (Asset.Status) 2 in functiune, 4 amortizata complet; motivul (AssetReason.Kind) 2 conservare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Assets)
        THROW 65406, N'Conservarea are cel puțin o fișă.', 1;
    IF @ConservationKind NOT IN ('START', 'END')
        OR NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND DocumentType = 'FixedAssets.AssetConservation'
                       AND Behavior = CASE @ConservationKind WHEN 'START' THEN 'Conservation.Start' ELSE 'Conservation.End' END
                       AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 65406, N'Tranzacția aleasă nu creează o conservare de acest fel.', 1;
    IF DAY(@EffectiveMonth) <> 1 OR @EffectiveMonth <= @DocumentDate
        THROW 65406, N'Luna efectului este prima zi a unei luni de după data documentului.', 1;
    IF @ReasonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetReason WHERE Id = @ReasonId AND Kind = 2)
        THROW 65406, N'Motivul ales nu este un motiv de conservare.', 1;
    IF @ExpectedEndDate IS NOT NULL AND (@ConservationKind <> 'START' OR @ExpectedEndDate <= @DocumentDate)
        THROW 65406, N'Data estimată a repunerii este după data punerii în conservare.', 1;
    IF EXISTS (SELECT 1 FROM @Assets AS s WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = s.Id AND a.CompanyId = @CompanyId))
        THROW 65015, N'O fișă aleasă nu există în firma curentă.', 1;

    IF @ConservationKind = 'START'
    BEGIN
        IF @SourceConservationId IS NOT NULL
            THROW 65406, N'Punerea în conservare nu are document sursă.', 1;
        DECLARE @Open nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM @Assets AS s
            JOIN fa.Asset AS a ON a.Id = s.Id
            WHERE EXISTS (SELECT 1 FROM fa.AssetConservationLine AS l WHERE l.AssetId = s.Id AND l.IsOpen = 1)
            ORDER BY a.InventoryNumber);
        IF @Open IS NOT NULL
        BEGIN
            DECLARE @OpenMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Open, N' are deja o conservare deschisă.'));
            THROW 65460, @OpenMessage, 1;
        END;
        IF EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status NOT IN (2, 4))
            THROW 65401, N'Se pun în conservare numai fișele în funcțiune sau amortizate complet.', 1;
    END
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM fa.AssetConservation WHERE Id = @SourceConservationId AND CompanyId = @CompanyId AND ConservationKind = 'START'
                       AND Status = 3)
            THROW 65406, N'Repunerea pleacă dintr-o punere în conservare validată.', 1;
        IF EXISTS (SELECT 1 FROM @Assets AS s
                   WHERE NOT EXISTS (SELECT 1 FROM fa.AssetConservationLine AS l
                                     WHERE l.AssetConservationId = @SourceConservationId AND l.AssetId = s.Id AND l.IsOpen = 1))
            THROW 65406, N'Se repun în funcțiune numai fișele aflate încă în conservare prin documentul sursă.', 1;
        IF @EffectiveMonth <= (SELECT EffectiveMonth FROM fa.AssetConservation WHERE Id = @SourceConservationId)
            THROW 65406, N'Repunerea are efect după luna punerii în conservare.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetConservation (CompanyId, TransactionTypeId, ConservationKind, DocumentDate, EffectiveMonth, ReasonId, ExpectedEndDate,
            SourceConservationId, Status, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @ConservationKind, @DocumentDate, @EffectiveMonth, @ReasonId, @ExpectedEndDate, @SourceConservationId, 1,
            @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8), @Kind varchar(5), @Source bigint;
        SELECT @Status = Status, @Current = RowVersion, @Kind = ConservationKind, @Source = SourceConservationId
        FROM fa.AssetConservation WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Conservarea nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65405, N'Conservarea nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Conservarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
        IF @Kind <> @ConservationKind OR ISNULL(@Source, 0) <> ISNULL(@SourceConservationId, 0)
            THROW 65406, N'Felul și documentul sursă ale conservării nu se schimbă.', 1;

        UPDATE fa.AssetConservation
        SET DocumentDate = @DocumentDate, EffectiveMonth = @EffectiveMonth, ReasonId = @ReasonId, ExpectedEndDate = @ExpectedEndDate, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM fa.AssetConservationLine WHERE AssetConservationId = @Id;
    END;

    INSERT INTO fa.AssetConservationLine (AssetConservationId, LineNumber, AssetId)
    SELECT @Id, CAST(ROW_NUMBER() OVER (ORDER BY a.InventoryNumber, a.Id) AS smallint), a.Id
    FROM @Assets AS s
    JOIN fa.Asset AS a ON a.Id = s.Id;

    SELECT Id, RowVersion FROM fa.AssetConservation WHERE Id = @Id;
END;
