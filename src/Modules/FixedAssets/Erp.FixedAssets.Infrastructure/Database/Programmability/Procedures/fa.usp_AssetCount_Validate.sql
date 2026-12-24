CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Validate
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @UnfinishedReason nvarchar(500) = NULL
AS
BEGIN
    -- Validarea inventarului (02.15 M7 2 regulile 4, 5; pasul M7.3): inventarul in desfasurare (65850), versiunea (65016), fiecare diferenta cu
    -- rezolvare (65860, cu numarul celor nerezolvate; rezolvarile ramase fara diferenta, de exemplu dupa o scanare tarzie, se sterg). Trece in
    -- starea 3 si intoarce rezolvarile care genereaza documente, cu datele bunului (locul curent al fisei pentru bonul de miscare), apoi versiunea.
    -- Locatiile cu bunuri asteptate trebuie incheiate pe telefon (plan 5.3, punctul 6; o scanare noua redeschide locatia): altfel 65862, cu numarul lor;
    -- cu @UnfinishedReason (dreptul de fortare il verifica aplicatia) validarea trece si motivul ramane pe inventar.
    -- Cifrele (SP-29): inventarul (Status) 2 in desfasurare, 3 validat; linia (LineKind) 1 mijloc fix, 2 pozitie in folosinta; diferenta (DifferenceKind) 5 extra;
    -- rezolvarea (ResolutionKind) 1 lipsa imputata, 2 lipsa neimputabila, 3 plus, 4 mutare, 5 depreciere, 6 casare, 7 conservare; grupa (Nature) 5 obiect de inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 2
        THROW 65850, N'Se validează numai inventarul în desfășurare.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Inventarul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    DELETE r
    FROM fa.AssetCountResolution AS r
    WHERE r.AssetCountId = @Id AND NOT EXISTS (
        SELECT 1 FROM fa.tvf_AssetCountDifferences(@Id) AS d
        WHERE (r.AssetCountLineId IS NOT NULL AND d.AssetCountLineId = r.AssetCountLineId AND d.DifferenceKind = r.DifferenceKind)
           OR (r.AssetCountScanId IS NOT NULL AND d.AssetCountScanId = r.AssetCountScanId));

    DECLARE @Open int = (
        SELECT COUNT(*) FROM fa.tvf_AssetCountDifferences(@Id) AS d
        WHERE NOT EXISTS (SELECT 1 FROM fa.AssetCountResolution AS r WHERE r.AssetCountId = @Id
            AND ((d.AssetCountLineId IS NOT NULL AND r.AssetCountLineId = d.AssetCountLineId AND r.DifferenceKind = d.DifferenceKind)
              OR (d.AssetCountScanId IS NOT NULL AND r.AssetCountScanId = d.AssetCountScanId))));
    IF @Open > 0
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Inventarul are ', @Open, N' diferențe fără rezolvare; stabiliți rezolvarea fiecăreia înainte de validare.'));
        THROW 65860, @Message, 1;
    END;

    DECLARE @Unfinished int = (
        SELECT COUNT(DISTINCT l.ExpectedLocationId) FROM fa.AssetCountLine AS l
        WHERE l.AssetCountId = @Id AND l.ExpectedLocationId IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM fa.AssetCountLocationFinish AS f WHERE f.AssetCountId = @Id AND f.LocationId = l.ExpectedLocationId));
    IF @Unfinished > 0 AND NULLIF(TRIM(@UnfinishedReason), N'') IS NULL
    BEGIN
        DECLARE @UnfinishedMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Inventarul are ', @Unfinished,
            N' locații neîncheiate; comisia le încheie pe telefon înainte de validare (sau validați cu motivul, dacă aveți dreptul).'));
        THROW 65862, @UnfinishedMessage, 1;
    END;

    UPDATE fa.AssetCount SET Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId,
        UnfinishedLocations = NULLIF(@Unfinished, 0),
        UnfinishedLocationsReason = CASE WHEN @Unfinished > 0 THEN TRIM(@UnfinishedReason) END
    WHERE Id = @Id;

    -- Rezolvarile cu document: lipsa (IMF-LIP, OBC-LIP), mutarea (BMF, OBT), deprecierea (MVM-DEP), casarea (IMF-CAS, OBC-MAN), conservarea (CNS-PUN),
    -- plusul de mijloc fix (MFI-PLS, grupa care nu e de obiecte de inventar).
    SELECT r.Id AS ResolutionId, r.DifferenceKind, r.ResolutionKind, d.LineKind, d.AssetId, d.InUseRecordId, d.Quantity, d.FoundLocationId,
           r.ChargeEmployeeId, r.ChargeAmount, r.FairValue, r.AssetGroupId, d.Name, d.LabelCode, r.Reason,
           p.ResponsibleEmployeeId, p.CostCenterId, p.DepartmentId, p.CustodyId
    FROM fa.AssetCountResolution AS r
    JOIN fa.tvf_AssetCountDifferences(@Id) AS d
        ON (r.AssetCountLineId IS NOT NULL AND d.AssetCountLineId = r.AssetCountLineId AND d.DifferenceKind = r.DifferenceKind)
        OR (r.AssetCountScanId IS NOT NULL AND d.AssetCountScanId = r.AssetCountScanId)
    LEFT JOIN fa.AssetGroup AS g ON g.Id = r.AssetGroupId
    OUTER APPLY (
        SELECT TOP (1) pl.ResponsibleEmployeeId, pl.CostCenterId, pl.DepartmentId, pl.CustodyId
        FROM fa.AssetPlacement AS pl WHERE pl.AssetId = d.AssetId ORDER BY pl.ValidFrom DESC, pl.Id DESC
    ) AS p
    WHERE r.AssetCountId = @Id
      AND (   (r.ResolutionKind IN (1, 2) AND d.LineKind IN (1, 2))
           OR (r.ResolutionKind = 4 AND d.LineKind IN (1, 2))
           OR (r.ResolutionKind IN (5, 7) AND d.LineKind = 1)
           OR (r.ResolutionKind = 6 AND d.LineKind IN (1, 2))
           OR (r.ResolutionKind = 3 AND r.DifferenceKind = 5 AND g.Nature <> 5))
    ORDER BY r.Id;

    SELECT RowVersion FROM fa.AssetCount WHERE Id = @Id;
END;
