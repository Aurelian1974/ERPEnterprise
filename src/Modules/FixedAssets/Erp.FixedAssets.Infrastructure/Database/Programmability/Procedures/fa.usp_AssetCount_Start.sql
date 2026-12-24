CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Start
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Pornirea inventarului (02.15 M7 2, regulile 1 si 2; pasul M7.1, M7-A1, M7-A4): instantaneul evidentei la data inventarului devine liniile
    -- (fa.tvf_AssetCountSnapshot), iar inventarul trece „In desfasurare”. Un alt inventar in desfasurare cu perimetru comun (o categorie comuna si
    -- locatii comune; perimetrul complet se suprapune cu orice) il refuza (65851). 65850 nu e ciorna, 65016 versiunea. Pasul 5.1 (sesiunea 6, E5):
    -- mijloacele fixe se suprapun numai daca si grupele au ceva comun (fara grupe = toate).
    -- Intoarce RowVersion si numarul liniilor pe fel.
    -- Cifrele (SP-29): inventarul (Status) 1 ciorna, 2 in desfasurare; linia (LineKind) 1 mijloc fix, 2 pozitie in folosinta, 3 bun al tertilor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65850, N'Inventarul nu mai este ciornă.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Inventarul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    -- Pornirile concurente ale firmei se serializeaza pe inventarele ei in desfasurare.
    DECLARE @Overlap nvarchar(30) = (
        SELECT TOP (1) o.Number
        FROM fa.AssetCount AS o WITH (UPDLOCK, HOLDLOCK)
        JOIN fa.AssetCount AS c ON c.Id = @Id
        WHERE o.CompanyId = @CompanyId AND o.Status = 2 AND o.Id <> @Id
          AND ((o.IncludeAssets = 1 AND c.IncludeAssets = 1
                AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountGroup WHERE AssetCountId = o.Id)
                     OR NOT EXISTS (SELECT 1 FROM fa.AssetCountGroup WHERE AssetCountId = c.Id)
                     OR EXISTS (SELECT 1 FROM fa.AssetCountGroup AS ga JOIN fa.AssetCountGroup AS gb ON gb.AssetGroupId = ga.AssetGroupId
                                WHERE ga.AssetCountId = o.Id AND gb.AssetCountId = c.Id)))
               OR (o.IncludeInUse = 1 AND c.IncludeInUse = 1)
               OR (o.IncludeThirdParty = 1 AND c.IncludeThirdParty = 1))
          AND (NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation WHERE AssetCountId = o.Id)
               OR NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation WHERE AssetCountId = c.Id)
               OR EXISTS (SELECT 1 FROM fa.AssetCountLocation AS a JOIN fa.AssetCountLocation AS b ON b.LocationId = a.LocationId
                          WHERE a.AssetCountId = o.Id AND b.AssetCountId = c.Id))
        ORDER BY o.Id);
    IF @Overlap IS NOT NULL
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Inventarul ', @Overlap, N' este în desfășurare cu un perimetru comun; închideți-l sau restrângeți perimetrul.'));
        THROW 65851, @Message, 1;
    END;

    INSERT INTO fa.AssetCountLine (AssetCountId, LineKind, AssetId, InUseRecordId, ThirdPartyAssetId, LabelCode, Name, ExpectedLocationId,
                                   ExpectedEmployeeId, ExpectedQuantity, BookValue, CheckMode, IsConserved)
    SELECT @Id, s.LineKind, s.AssetId, s.InUseRecordId, s.ThirdPartyAssetId, s.LabelCode, s.Name, s.ExpectedLocationId, s.ExpectedEmployeeId,
           s.ExpectedQuantity, s.BookValue, s.CheckMode, s.IsConserved
    FROM fa.tvf_AssetCountSnapshot(@Id) AS s;

    UPDATE fa.AssetCount SET Status = 2, StartedAt = SYSUTCDATETIME(), StartedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT c.RowVersion,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = @Id AND LineKind = 1) AS Assets,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = @Id AND LineKind = 2) AS InUseRecords,
           (SELECT COUNT(*) FROM fa.AssetCountLine WHERE AssetCountId = @Id AND LineKind = 3) AS ThirdParty
    FROM fa.AssetCount AS c WHERE c.Id = @Id;
END;
