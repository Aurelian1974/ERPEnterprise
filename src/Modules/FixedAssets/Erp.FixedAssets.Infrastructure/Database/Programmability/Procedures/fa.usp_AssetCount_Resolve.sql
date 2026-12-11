CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Resolve
    @CompanyId    int,
    @UserId       int,
    @Id           bigint,
    @Resolutions  fa.AssetCountResolutionList READONLY
AS
BEGIN
    -- Rezolvarile diferentelor (02.15 M7 2 regula 4, 3.3; pasul M7.3), salvate cat inventarul e in desfasurare (65850). Fiecare rand trebuie sa
    -- fie al unei diferente existente si sa aiba o rezolvare permisa pentru felul ei si al bunului (65854): lipsa MF imputata, neimputabila, eroare
    -- de scanare, iesit ulterior; lipsa OB imputata, neimputabila, eroare; lipsa unui bun al tertilor fara actiune (notificarea proprietarului) sau
    -- eroare; plusul OB si extra ca plus (extra: grupa si valoarea justa) sau eroare / fara actiune; alt loc mutare sau fara actiune; starea
    -- depreciere, casare, conservare (MF), casare (OB) sau fara actiune; verificarea documentara confirmata sau lipsa. Imputarea cere persoana si
    -- suma; „fara actiune” si „eroare de scanare” cer motivul. Randul existent se inlocuieste.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 2
        THROW 65850, N'Rezolvările se stabilesc cât inventarul este în desfășurare.', 1;

    DECLARE @Rows TABLE (LineId bigint NULL, ScanId bigint NULL, DifferenceKind tinyint NOT NULL, LineKind tinyint NULL, ResolutionKind tinyint NOT NULL,
        ChargeEmployeeId int NULL, ChargeAmount decimal(19,2) NULL, FairValue decimal(19,2) NULL, AssetGroupId int NULL, Reason nvarchar(500) NULL,
        Matched bit NOT NULL);
    INSERT INTO @Rows (LineId, ScanId, DifferenceKind, LineKind, ResolutionKind, ChargeEmployeeId, ChargeAmount, FairValue, AssetGroupId, Reason, Matched)
    SELECT r.AssetCountLineId, r.AssetCountScanId, r.DifferenceKind, d.LineKind, r.ResolutionKind, r.ChargeEmployeeId, r.ChargeAmount, r.FairValue,
           r.AssetGroupId, NULLIF(LTRIM(RTRIM(r.Reason)), N''), CASE WHEN d.DifferenceKind IS NULL THEN 0 ELSE 1 END
    FROM @Resolutions AS r
    LEFT JOIN fa.tvf_AssetCountDifferences(@Id) AS d
        ON (r.AssetCountLineId IS NOT NULL AND d.AssetCountLineId = r.AssetCountLineId AND d.DifferenceKind = r.DifferenceKind)
        OR (r.AssetCountScanId IS NOT NULL AND d.AssetCountScanId = r.AssetCountScanId AND r.AssetCountLineId IS NULL);

    IF EXISTS (SELECT 1 FROM @Rows WHERE Matched = 0)
        THROW 65854, N'O rezolvare nu corespunde unei diferențe a inventarului; reîncărcați diferențele.', 1;

    IF EXISTS (
        SELECT 1 FROM @Rows AS r
        WHERE NOT (
               (r.DifferenceKind = 1 AND r.LineKind = 1 AND r.ResolutionKind IN (1, 2, 9, 10))
            OR (r.DifferenceKind = 1 AND r.LineKind = 2 AND r.ResolutionKind IN (1, 2, 9))
            OR (r.DifferenceKind = 1 AND r.LineKind = 3 AND r.ResolutionKind IN (8, 9))
            OR (r.DifferenceKind = 2 AND r.ResolutionKind IN (3, 9))
            OR (r.DifferenceKind = 3 AND r.LineKind IN (1, 2) AND r.ResolutionKind IN (4, 8))
            OR (r.DifferenceKind = 3 AND r.LineKind = 3 AND r.ResolutionKind = 8)
            OR (r.DifferenceKind = 4 AND r.LineKind = 1 AND r.ResolutionKind IN (5, 6, 7, 8))
            OR (r.DifferenceKind = 4 AND r.LineKind = 2 AND r.ResolutionKind IN (6, 8))
            OR (r.DifferenceKind = 4 AND r.LineKind = 3 AND r.ResolutionKind = 8)
            OR (r.DifferenceKind = 5 AND r.ResolutionKind IN (3, 8, 9))
            OR (r.DifferenceKind = 6 AND r.ResolutionKind IN (1, 2, 10, 11))))
        THROW 65854, N'Rezolvarea aleasă nu se aplică acestui fel de diferență.', 1;

    IF EXISTS (SELECT 1 FROM @Rows AS r WHERE r.ResolutionKind = 1
               AND (r.ChargeAmount IS NULL OR NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = r.ChargeEmployeeId AND e.CompanyId = @CompanyId)))
        THROW 65854, N'Lipsa imputată are nevoie de persoana căreia i se impută și de sumă.', 1;
    IF EXISTS (SELECT 1 FROM @Rows WHERE ResolutionKind IN (8, 9) AND Reason IS NULL)
        THROW 65854, N'„Fără acțiune” și „eroare de scanare” au nevoie de motiv.', 1;
    IF EXISTS (SELECT 1 FROM @Rows AS r WHERE r.DifferenceKind = 5 AND r.ResolutionKind = 3
               AND (r.FairValue IS NULL OR NOT EXISTS (SELECT 1 FROM fa.AssetGroup AS g WHERE g.Id = r.AssetGroupId AND g.CompanyId = @CompanyId AND g.IsActive = 1)))
        THROW 65854, N'Plusul are nevoie de grupă (mijloc fix sau obiect de inventar) și de valoarea justă.', 1;

    IF EXISTS (SELECT 1 FROM @Rows WHERE ResolutionKind = 5 AND (FairValue IS NULL OR FairValue < 0))
        THROW 65854, N'Deprecierea are nevoie de valoarea de inventar (recuperabilă) stabilită de comisie.', 1;

    MERGE fa.AssetCountResolution AS t
    USING @Rows AS s
    ON t.AssetCountId = @Id AND ((s.LineId IS NOT NULL AND t.AssetCountLineId = s.LineId AND t.DifferenceKind = s.DifferenceKind)
                              OR (s.ScanId IS NOT NULL AND t.AssetCountScanId = s.ScanId))
    WHEN MATCHED THEN
        UPDATE SET ResolutionKind = s.ResolutionKind, ChargeEmployeeId = s.ChargeEmployeeId, ChargeAmount = s.ChargeAmount, FairValue = s.FairValue,
                   AssetGroupId = s.AssetGroupId, Reason = s.Reason, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (AssetCountId, AssetCountLineId, AssetCountScanId, DifferenceKind, ResolutionKind, ChargeEmployeeId, ChargeAmount, FairValue, AssetGroupId,
                Reason, CreatedBy)
        VALUES (@Id, s.LineId, s.ScanId, s.DifferenceKind, s.ResolutionKind, s.ChargeEmployeeId, s.ChargeAmount, s.FairValue, s.AssetGroupId, s.Reason,
                @UserId);

    UPDATE fa.AssetCount SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT RowVersion FROM fa.AssetCount WHERE Id = @Id;
END;
