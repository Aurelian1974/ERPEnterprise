CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Save
    @CompanyId           int,
    @UserId              int,
    @Id                  bigint = NULL,
    @Number              nvarchar(30) = NULL,
    @TransactionTypeId   int,
    @CountDate           date,
    @DueDate             date = NULL,
    @IncludeAssets       bit,
    @IncludeInUse        bit,
    @IncludeThirdParty   bit,
    @DecisionReference   nvarchar(100) = NULL,
    @Notes               nvarchar(1000) = NULL,
    @Locations           fa.IntIdList READONLY,
    @Groups              fa.IntIdList READONLY,
    @Committees          fa.AssetCountCommitteeList READONLY,
    @Members             fa.AssetCountMemberList READONLY,
    @CommitteeLocations  fa.AssetCountCommitteeLocationList READONLY,
    @RowVersion          binary(8) = NULL
AS
BEGIN
    -- Ciorna inventarului INV (02.15 M7 3.1; pasul M7.1): antetul, perimetrul (locatiile si grupele; fara randuri = toate) si comisiile cu membrii si
    -- locatiile lor, inlocuite la fiecare salvare. 65854 date invalide, 65850 inventarul nu mai e ciorna, 65016 versiunea. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND (CompanyId IS NULL OR CompanyId = @CompanyId)
                   AND DocumentType = 'FixedAssets.AssetCount')
        THROW 65854, N'Tranzacția aleasă nu este o inventariere de mijloace fixe.', 1;
    IF @IncludeAssets = 0 AND @IncludeInUse = 0 AND @IncludeThirdParty = 0
        THROW 65854, N'Alegeți ce se inventariază: mijloace fixe, obiecte în folosință sau bunuri ale terților.', 1;
    IF @DueDate IS NOT NULL AND @DueDate < @CountDate
        THROW 65854, N'Termenul este înaintea datei inventarului.', 1;
    IF EXISTS (SELECT 1 FROM @Locations AS l WHERE NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = l.Id AND x.CompanyId = @CompanyId))
       OR EXISTS (SELECT 1 FROM @CommitteeLocations AS l WHERE NOT EXISTS (SELECT 1 FROM core.Location AS x WHERE x.Id = l.LocationId AND x.CompanyId = @CompanyId))
        THROW 65854, N'O locație nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Groups AS g WHERE NOT EXISTS (SELECT 1 FROM fa.AssetGroup AS x WHERE x.Id = g.Id AND x.CompanyId = @CompanyId))
        THROW 65854, N'O grupă nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Members AS m WHERE NOT EXISTS (SELECT 1 FROM core.Employee AS x WHERE x.Id = m.EmployeeId AND x.CompanyId = @CompanyId))
        THROW 65854, N'Un membru al comisiei nu este angajat al firmei curente.', 1;
    IF EXISTS (SELECT 1 FROM @Members AS m WHERE NOT EXISTS (SELECT 1 FROM @Committees AS c WHERE c.CommitteeNo = m.CommitteeNo))
       OR EXISTS (SELECT 1 FROM @CommitteeLocations AS m WHERE NOT EXISTS (SELECT 1 FROM @Committees AS c WHERE c.CommitteeNo = m.CommitteeNo))
        THROW 65854, N'Un membru sau o locație aparține unei comisii inexistente.', 1;
    IF (SELECT COUNT(*) FROM @Committees WHERE IsCentral = 1) > 1
        THROW 65854, N'Inventarul are o singură comisie centrală.', 1;
    IF EXISTS (SELECT 1 FROM @Committees AS c WHERE NOT EXISTS (SELECT 1 FROM @Members AS m WHERE m.CommitteeNo = c.CommitteeNo))
       OR EXISTS (SELECT 1 FROM @Members GROUP BY CommitteeNo HAVING SUM(CAST(IsChair AS int)) <> 1)
        THROW 65854, N'Fiecare comisie are membri și exact un președinte.', 1;
    IF EXISTS (SELECT 1 FROM @Locations)
       AND EXISTS (SELECT 1 FROM @CommitteeLocations AS l WHERE NOT EXISTS (SELECT 1 FROM @Locations AS p WHERE p.Id = l.LocationId))
        THROW 65854, N'Locația unei comisii nu este în perimetrul inventarului.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetCount (CompanyId, TransactionTypeId, Number, CountDate, DueDate, IncludeAssets, IncludeInUse, IncludeThirdParty,
                                   DecisionReference, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @Number, @CountDate, @DueDate, @IncludeAssets, @IncludeInUse, @IncludeThirdParty,
                NULLIF(LTRIM(RTRIM(@DecisionReference)), N''), NULLIF(LTRIM(RTRIM(@Notes)), N''), @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Inventarul nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65850, N'Inventarul nu mai este ciornă.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Inventarul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

        UPDATE fa.AssetCount
        SET TransactionTypeId = @TransactionTypeId, CountDate = @CountDate, DueDate = @DueDate, IncludeAssets = @IncludeAssets,
            IncludeInUse = @IncludeInUse, IncludeThirdParty = @IncludeThirdParty, DecisionReference = NULLIF(LTRIM(RTRIM(@DecisionReference)), N''),
            Notes = NULLIF(LTRIM(RTRIM(@Notes)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE l FROM fa.AssetCountCommitteeLocation AS l JOIN fa.AssetCountCommittee AS c ON c.Id = l.CommitteeId WHERE c.AssetCountId = @Id;
        DELETE m FROM fa.AssetCountCommitteeMember AS m JOIN fa.AssetCountCommittee AS c ON c.Id = m.CommitteeId WHERE c.AssetCountId = @Id;
        DELETE FROM fa.AssetCountCommittee WHERE AssetCountId = @Id;
        DELETE FROM fa.AssetCountLocation WHERE AssetCountId = @Id;
        DELETE FROM fa.AssetCountGroup WHERE AssetCountId = @Id;
    END;

    INSERT INTO fa.AssetCountLocation (AssetCountId, LocationId) SELECT @Id, Id FROM @Locations;
    INSERT INTO fa.AssetCountGroup (AssetCountId, AssetGroupId) SELECT @Id, Id FROM @Groups;
    INSERT INTO fa.AssetCountCommittee (AssetCountId, CommitteeNo, Name, IsCentral)
    SELECT @Id, CommitteeNo, LTRIM(RTRIM(Name)), IsCentral FROM @Committees;
    INSERT INTO fa.AssetCountCommitteeMember (CommitteeId, EmployeeId, IsChair)
    SELECT c.Id, m.EmployeeId, m.IsChair FROM @Members AS m JOIN fa.AssetCountCommittee AS c ON c.AssetCountId = @Id AND c.CommitteeNo = m.CommitteeNo;
    INSERT INTO fa.AssetCountCommitteeLocation (CommitteeId, LocationId)
    SELECT c.Id, l.LocationId FROM @CommitteeLocations AS l JOIN fa.AssetCountCommittee AS c ON c.AssetCountId = @Id AND c.CommitteeNo = l.CommitteeNo;

    SELECT Id, RowVersion FROM fa.AssetCount WHERE Id = @Id;
END;
