CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Refresh
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- „Reimprospateaza liniile nescanate” (02.15 M7 2, regula 1; pasul M7.1): operatiile cu data cel mult a inventarului validate dupa pornire
    -- intra in liniile fara constatare: cele disparute din evidenta la data se sterg, cele schimbate (loc, persoana, cantitate, valoare) se actualizeaza,
    -- cele noi se adauga. Liniile scanate raman neschimbate. 65850 inventarul nu e in desfasurare, 65016 versiunea.
    -- Intoarce RowVersion si numarul liniilor adaugate, actualizate si sterse.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 2
        THROW 65850, N'Inventarul nu este în desfășurare.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Inventarul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    SELECT * INTO #Snapshot FROM fa.tvf_AssetCountSnapshot(@Id);

    DECLARE @Removed int, @Updated int, @Added int;
    DELETE l
    FROM fa.AssetCountLine AS l
    WHERE l.AssetCountId = @Id AND l.ScannedAt IS NULL AND l.FoundQuantity IS NULL
      AND NOT EXISTS (SELECT 1 FROM #Snapshot AS s WHERE s.AssetId = l.AssetId OR s.InUseRecordId = l.InUseRecordId OR s.ThirdPartyAssetId = l.ThirdPartyAssetId);
    SET @Removed = @@ROWCOUNT;

    UPDATE l
    SET LabelCode = s.LabelCode, Name = s.Name, ExpectedLocationId = s.ExpectedLocationId, ExpectedEmployeeId = s.ExpectedEmployeeId,
        ExpectedQuantity = s.ExpectedQuantity, BookValue = s.BookValue, CheckMode = s.CheckMode, IsConserved = s.IsConserved
    FROM fa.AssetCountLine AS l
    JOIN #Snapshot AS s ON s.AssetId = l.AssetId OR s.InUseRecordId = l.InUseRecordId OR s.ThirdPartyAssetId = l.ThirdPartyAssetId
    WHERE l.AssetCountId = @Id AND l.ScannedAt IS NULL AND l.FoundQuantity IS NULL
      AND (l.LabelCode <> s.LabelCode OR l.Name <> s.Name OR ISNULL(l.ExpectedLocationId, 0) <> ISNULL(s.ExpectedLocationId, 0)
           OR ISNULL(l.ExpectedEmployeeId, 0) <> ISNULL(s.ExpectedEmployeeId, 0) OR l.ExpectedQuantity <> s.ExpectedQuantity
           OR l.BookValue <> s.BookValue OR l.CheckMode <> s.CheckMode OR l.IsConserved <> s.IsConserved);
    SET @Updated = @@ROWCOUNT;

    INSERT INTO fa.AssetCountLine (AssetCountId, LineKind, AssetId, InUseRecordId, ThirdPartyAssetId, LabelCode, Name, ExpectedLocationId,
                                   ExpectedEmployeeId, ExpectedQuantity, BookValue, CheckMode, IsConserved)
    SELECT @Id, s.LineKind, s.AssetId, s.InUseRecordId, s.ThirdPartyAssetId, s.LabelCode, s.Name, s.ExpectedLocationId, s.ExpectedEmployeeId,
           s.ExpectedQuantity, s.BookValue, s.CheckMode, s.IsConserved
    FROM #Snapshot AS s
    WHERE NOT EXISTS (SELECT 1 FROM fa.AssetCountLine AS l
                      WHERE l.AssetCountId = @Id AND (l.AssetId = s.AssetId OR l.InUseRecordId = s.InUseRecordId OR l.ThirdPartyAssetId = s.ThirdPartyAssetId));
    SET @Added = @@ROWCOUNT;

    UPDATE fa.AssetCount SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT RowVersion, @Added AS Added, @Updated AS Updated, @Removed AS Removed FROM fa.AssetCount WHERE Id = @Id;
END;
