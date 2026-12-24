CREATE OR ALTER PROCEDURE fa.usp_ThirdPartyAsset_Save
    @CompanyId        int,
    @UserId           int,
    @Id               bigint = NULL,
    @Kind             tinyint,
    @InventoryNumber  nvarchar(30) = NULL,
    @Name             nvarchar(200),
    @OwnerPartnerId   int,
    @ContractNumber   nvarchar(60) = NULL,
    @ContractStart    date = NULL,
    @ContractEnd      date = NULL,
    @DeclaredValue    decimal(19,2),
    @LocationId       int,
    @EmployeeId       int = NULL,
    @ReceivedOn       date,
    @Notes            nvarchar(500) = NULL,
    @RowVersion       binary(8) = NULL,
    @AllocateNumber   bit = 0
AS
BEGIN
    -- Inregistrarea sau modificarea unui bun al tertilor (02.15 M6 3.6; pasul M6.7). La modificare (numai in evidenta) felul, valoarea si data intrarii
    -- raman (sunt pe nota); se schimba numarul, denumirea, contractul, locul, persoana si observatiile. 65764 bunul nu e in evidenta, 65756 date invalide
    -- (locul, persoana sau perioada contractului; numarul folosit deja), 65016 versiunea. Intoarce Id, RowVersion si IsNew.
    -- Numarul de inventar (plan 5.1, 13.12.2026): fara numar si cu @AllocateNumber = 1 se ia urmatorul din seria implicita a obiectelor de inventar
    -- (fa.InventoryNumberSeries Kind 2, 65112 fara serie); un numar scris care are forma unei serii OB o avanseaza (ca fa.usp_InventoryNumber_Reserve),
    -- ca sa nu fie dat din nou unui obiect de inventar. Numarul e unic intre bunurile tertilor si numerele individuale ale obiectelor de inventar.
    -- Cifrele (SP-29): bunul (Status) 1 in evidenta; seria (InventoryNumberSeries.Kind) 2 obiecte de inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Location WHERE Id = @LocationId AND CompanyId = @CompanyId)
       OR (@EmployeeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Employee WHERE Id = @EmployeeId AND CompanyId = @CompanyId))
       OR (@ContractStart IS NOT NULL AND @ContractEnd IS NOT NULL AND @ContractEnd < @ContractStart)
       OR NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @OwnerPartnerId)
        THROW 65756, N'Locul, persoana, proprietarul sau perioada contractului nu sunt valide.', 1;

    DECLARE @Number nvarchar(30) = NULLIF(LTRIM(RTRIM(@InventoryNumber)), N''), @Status tinyint, @Current binary(8), @OldNumber nvarchar(30);
    IF @Id IS NOT NULL
    BEGIN
        SELECT @Status = Status, @Current = RowVersion, @OldNumber = InventoryNumber
        FROM fa.ThirdPartyAsset WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Bunul terțului nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65764, N'Bunul terțului nu mai este în evidență.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Bunul terțului a fost modificat între timp de alt utilizator; reîncărcați fișa.', 1;
    END;

    IF @Number IS NULL AND @AllocateNumber = 1
    BEGIN
        DECLARE @SeriesId int = (SELECT Id FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 2 AND IsDefault = 1 AND IsActive = 1);
        IF @SeriesId IS NULL
            THROW 65112, N'Firma nu are o serie activă de numere pentru obiectele de inventar.', 1;
        DECLARE @Reserved TABLE (FirstNumber bigint NOT NULL);
        UPDATE fa.InventoryNumberSeries
        SET NextNumber = NextNumber + 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        OUTPUT deleted.NextNumber INTO @Reserved (FirstNumber)
        WHERE Id = @SeriesId;
        SELECT @Number = CONCAT(s.Prefix, N' ', CASE WHEN LEN(CAST(r.FirstNumber AS varchar(20))) >= s.Padding THEN CAST(r.FirstNumber AS varchar(20))
                                                    ELSE RIGHT(REPLICATE('0', s.Padding) + CAST(r.FirstNumber AS varchar(20)), s.Padding) END)
        FROM fa.InventoryNumberSeries AS s CROSS JOIN @Reserved AS r
        WHERE s.Id = @SeriesId;
    END
    ELSE IF @Number IS NOT NULL AND (@OldNumber IS NULL OR UPPER(@OldNumber) <> UPPER(@Number))
    BEGIN
        DECLARE @MatchId int, @Value bigint;
        SELECT TOP (1) @MatchId = s.Id, @Value = TRY_CAST(LTRIM(SUBSTRING(@Number, LEN(s.Prefix) + 1, 30)) AS bigint)
        FROM fa.InventoryNumberSeries AS s
        WHERE s.CompanyId = @CompanyId AND s.Kind = 2
          AND UPPER(LEFT(@Number, LEN(s.Prefix))) = s.PrefixKey
          AND LEN(LTRIM(SUBSTRING(@Number, LEN(s.Prefix) + 1, 30))) BETWEEN 1 AND 18
          AND LTRIM(SUBSTRING(@Number, LEN(s.Prefix) + 1, 30)) NOT LIKE N'%[^0-9]%'
        ORDER BY LEN(s.Prefix) DESC, s.Id;
        IF @MatchId IS NOT NULL AND @Value IS NOT NULL
            UPDATE fa.InventoryNumberSeries
            SET NextNumber = @Value + 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @MatchId AND NextNumber <= @Value;
    END;

    IF @Number IS NOT NULL
       AND (EXISTS (SELECT 1 FROM fa.ThirdPartyAsset WITH (UPDLOCK, HOLDLOCK)
                    WHERE CompanyId = @CompanyId AND InventoryNumberKey = UPPER(@Number) AND (@Id IS NULL OR Id <> @Id))
            OR EXISTS (SELECT 1 FROM fa.InUseRecord WHERE CompanyId = @CompanyId AND IndividualNumberKey = UPPER(@Number)))
    BEGIN
        DECLARE @Duplicate nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Numărul de inventar ', @Number, N' este folosit deja.'));
        THROW 65756, @Duplicate, 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.ThirdPartyAsset (CompanyId, Kind, InventoryNumber, Name, OwnerPartnerId, ContractNumber, ContractStart, ContractEnd, DeclaredValue,
                                        LocationId, EmployeeId, ReceivedOn, Notes, CreatedBy)
        VALUES (@CompanyId, @Kind, @Number, LTRIM(RTRIM(@Name)), @OwnerPartnerId, NULLIF(LTRIM(RTRIM(@ContractNumber)), N''),
                @ContractStart, @ContractEnd, @DeclaredValue, @LocationId, @EmployeeId, @ReceivedOn, NULLIF(LTRIM(RTRIM(@Notes)), N''), @UserId);
        SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id, RowVersion, CAST(1 AS bit) AS IsNew FROM fa.ThirdPartyAsset WHERE Id = SCOPE_IDENTITY();
        RETURN;
    END;

    UPDATE fa.ThirdPartyAsset
    SET InventoryNumber = @Number, Name = LTRIM(RTRIM(@Name)), OwnerPartnerId = @OwnerPartnerId,
        ContractNumber = NULLIF(LTRIM(RTRIM(@ContractNumber)), N''), ContractStart = @ContractStart, ContractEnd = @ContractEnd, LocationId = @LocationId,
        EmployeeId = @EmployeeId, Notes = NULLIF(LTRIM(RTRIM(@Notes)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT Id, RowVersion, CAST(0 AS bit) AS IsNew FROM fa.ThirdPartyAsset WHERE Id = @Id;
END;
