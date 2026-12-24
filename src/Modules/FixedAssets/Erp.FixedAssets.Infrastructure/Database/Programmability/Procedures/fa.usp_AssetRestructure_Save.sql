CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Save
    @Id                 bigint = NULL,
    @CompanyId          int,
    @UserId             int,
    @TransactionTypeId  int,
    @RestructureKind    varchar(5),
    @DocumentDate       date,
    @EffectiveMonth     date,
    @Notes              nvarchar(1000) = NULL,
    @RowVersion         binary(8) = NULL,
    @Sources            fa.AssetIdList READONLY,
    @Targets            fa.AssetRestructureTargetList READONLY,
    @TargetAssetId      bigint = NULL
AS
BEGIN
    -- Ciorna compunerii sau descompunerii (02.15 M4 3.4), in tranzactia aplicatiei (SP-03): antetul, sursele si tintele, inlocuite la fiecare
    -- salvare. Compunerea: cel putin doua surse (65470) si o singura tinta noua. Descompunerea: o sursa si cel putin doua fise rezultate (65481), cu
    -- procente care fac 100 % sau valori brute explicite (65480). Sursele: fise in functiune sau amortizate complet, fara componente active (65472).
    -- 65015 inexistenta, 65016 versiunea, 65405 nu e ciorna, 65406 date invalide. Intoarce Id si RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata, 4 amortizata complet.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RestructureKind NOT IN ('MERGE', 'SPLIT')
        OR NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND DocumentType = 'FixedAssets.AssetRestructure'
                       AND Behavior = CASE @RestructureKind WHEN 'MERGE' THEN 'Restructure.Merge' ELSE 'Restructure.Split' END
                       AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 65406, N'Tranzacția aleasă nu creează o compunere sau o descompunere de acest fel.', 1;
    IF DAY(@EffectiveMonth) <> 1 OR @EffectiveMonth <= @DocumentDate
        THROW 65406, N'Luna efectului este prima zi a unei luni de după data documentului.', 1;
    IF EXISTS (SELECT 1 FROM @Sources AS s WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = s.Id AND a.CompanyId = @CompanyId))
        THROW 65015, N'O fișă aleasă nu există în firma curentă.', 1;

    IF @RestructureKind = 'MERGE'
    BEGIN
        IF (SELECT COUNT(*) FROM @Sources) < 2
            THROW 65470, N'Compunerea are cel puțin două fișe sursă.', 1;
        IF (SELECT COUNT(*) FROM @Targets) <> 1 OR EXISTS (SELECT 1 FROM @Targets WHERE KeepsSource = 1 OR SharePercent IS NOT NULL OR GrossAmount IS NOT NULL)
            THROW 65406, N'Compunerea are o singură fișă rezultată, nouă, care preia toate valorile surselor.', 1;
        IF @TargetAssetId IS NULL AND EXISTS (SELECT 1 FROM @Targets WHERE NULLIF(LTRIM(RTRIM(Name)), N'') IS NULL)
            THROW 65406, N'Fișa rezultată din compunere cere denumirea.', 1;
        IF (SELECT COUNT(DISTINCT a.AssetGroupId) FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id) > 1
            THROW 65406, N'Sursele compunerii sunt din aceeași grupă; reclasificați întâi fișele din alte grupe.', 1;
    END
    ELSE
    BEGIN
        IF (SELECT COUNT(*) FROM @Sources) <> 1
            THROW 65406, N'Descompunerea are o singură fișă sursă.', 1;
        IF (SELECT COUNT(*) FROM @Targets) < 2
            THROW 65481, N'Descompunerea dă cel puțin două fișe rezultate.', 1;
        IF (SELECT COUNT(*) FROM @Targets WHERE KeepsSource = 1) > 1
            THROW 65406, N'O singură fișă rezultată este chiar sursa.', 1;
        IF EXISTS (SELECT 1 FROM @Targets WHERE (SharePercent IS NULL AND GrossAmount IS NULL) OR (SharePercent IS NOT NULL AND GrossAmount IS NOT NULL))
            OR (EXISTS (SELECT 1 FROM @Targets WHERE SharePercent IS NOT NULL) AND EXISTS (SELECT 1 FROM @Targets WHERE GrossAmount IS NOT NULL))
            OR EXISTS (SELECT 1 FROM @Targets WHERE SharePercent <= 0 OR GrossAmount <= 0)
            OR (EXISTS (SELECT 1 FROM @Targets WHERE SharePercent IS NOT NULL) AND (SELECT SUM(SharePercent) FROM @Targets) <> 100)
            THROW 65480, N'Repartizarea folosește pe toate fișele rezultate fie procente pozitive care fac 100 %%, fie valori brute pozitive.', 1;
    END;

    -- Compunerea fiselor nepuse in functiune (raspunsul 10, plan 5.1): toate sursele in starea 1; tinta ramane in curs, iar PIF-ul se face pe ea.
    IF EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status NOT IN (1, 2, 4))
        OR (EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status = 1)
            AND (@RestructureKind <> 'MERGE' OR EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status IN (2, 4))))
        OR EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS c ON c.ParentAssetId = s.Id WHERE c.Status IN (1, 2, 3, 4))
        THROW 65472, N'Sursele sunt fișe în funcțiune sau amortizate complet sau, numai la compunere, toate în curs de punere în funcțiune; fără componente active (nu în conservare, ieșite sau compuse).', 1;
    IF EXISTS (SELECT 1 FROM @Targets AS t
               WHERE (t.LocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = t.LocationId AND x.CompanyId = @CompanyId))
                  OR (t.ResponsibleEmployeeId IS NOT NULL
                      AND NOT EXISTS (SELECT 1 FROM core.Employee AS x WHERE x.Id = t.ResponsibleEmployeeId AND x.CompanyId = @CompanyId))
                  OR (t.CostCenterId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS x WHERE x.Id = t.CostCenterId
                      AND x.CompanyId = @CompanyId AND x.DimensionType = 'COST_CENTER')))
        THROW 65406, N'Locul unei fișe rezultate are o locație, un responsabil sau un centru de cost care nu sunt ale firmei.', 1;

    -- Fisa tinta existenta (raspunsul 10): numai la compunere, din grupa surselor, alta decat sursele, in aceeasi stare ca ele (toate in curs sau
    -- in functiune ori amortizata complet), fara sa fie in conservare, iesita sau compusa (65406).
    IF @TargetAssetId IS NOT NULL
    BEGIN
        DECLARE @TargetStatus tinyint, @TargetGroup int;
        SELECT @TargetStatus = Status, @TargetGroup = AssetGroupId FROM fa.Asset WHERE Id = @TargetAssetId AND CompanyId = @CompanyId;
        IF @RestructureKind <> 'MERGE' OR @TargetStatus IS NULL OR EXISTS (SELECT 1 FROM @Sources WHERE Id = @TargetAssetId)
            OR EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.AssetGroupId <> @TargetGroup)
            OR @TargetStatus NOT IN (1, 2, 4)
            OR (@TargetStatus = 1 AND EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status <> 1))
            OR (@TargetStatus <> 1 AND EXISTS (SELECT 1 FROM @Sources AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status = 1))
            THROW 65406, N'Fișa țintă existentă se alege numai la compunere: din grupa surselor, alta decât sursele și în aceeași stare ca ele (toate în curs sau toate în funcțiune).', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetRestructure (CompanyId, TransactionTypeId, RestructureKind, DocumentDate, EffectiveMonth, Status, Notes, TargetAssetId, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @RestructureKind, @DocumentDate, @EffectiveMonth, 1, @Notes, @TargetAssetId, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8), @Kind varchar(5);
        SELECT @Status = Status, @Current = RowVersion, @Kind = RestructureKind
        FROM fa.AssetRestructure WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Documentul de compunere sau descompunere nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65405, N'Documentul nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;
        IF @Kind <> @RestructureKind
            THROW 65406, N'Felul documentului nu se schimbă.', 1;

        UPDATE fa.AssetRestructure
        SET DocumentDate = @DocumentDate, EffectiveMonth = @EffectiveMonth, Notes = @Notes, TargetAssetId = @TargetAssetId, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM fa.AssetRestructureSource WHERE AssetRestructureId = @Id;
        DELETE FROM fa.AssetRestructureTarget WHERE AssetRestructureId = @Id;
    END;

    INSERT INTO fa.AssetRestructureSource (AssetRestructureId, LineNumber, AssetId)
    SELECT @Id, CAST(ROW_NUMBER() OVER (ORDER BY a.InventoryNumber, a.Id) AS smallint), a.Id
    FROM @Sources AS s
    JOIN fa.Asset AS a ON a.Id = s.Id;

    INSERT INTO fa.AssetRestructureTarget (AssetRestructureId, LineNumber, KeepsSource, AssetId, Name, SharePercent, GrossAmount, LocationId,
        ResponsibleEmployeeId, CostCenterId, RemainingLifeMonths)
    SELECT @Id, t.LineNumber, t.KeepsSource, CASE WHEN t.KeepsSource = 1 THEN (SELECT TOP (1) Id FROM @Sources) ELSE @TargetAssetId END,
           NULLIF(LTRIM(RTRIM(t.Name)), N''), t.SharePercent, t.GrossAmount, t.LocationId, t.ResponsibleEmployeeId, t.CostCenterId, t.RemainingLifeMonths
    FROM @Targets AS t;

    SELECT Id, RowVersion FROM fa.AssetRestructure WHERE Id = @Id;
END;
