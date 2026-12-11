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
    @RowVersion       binary(8) = NULL
AS
BEGIN
    -- Inregistrarea sau modificarea unui bun al tertilor (02.15 M6 3.6; pasul M6.7). La modificare (numai in evidenta) felul, valoarea si data intrarii
    -- raman (sunt pe nota); se schimba numarul, denumirea, contractul, locul, persoana si observatiile. 65764 bunul nu e in evidenta, 65756 date invalide
    -- (locul, persoana sau perioada contractului), 65016 versiunea. Intoarce Id, RowVersion si IsNew.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Location WHERE Id = @LocationId AND CompanyId = @CompanyId)
       OR (@EmployeeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Employee WHERE Id = @EmployeeId AND CompanyId = @CompanyId))
       OR (@ContractStart IS NOT NULL AND @ContractEnd IS NOT NULL AND @ContractEnd < @ContractStart)
       OR NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @OwnerPartnerId)
        THROW 65756, N'Locul, persoana, proprietarul sau perioada contractului nu sunt valide.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.ThirdPartyAsset (CompanyId, Kind, InventoryNumber, Name, OwnerPartnerId, ContractNumber, ContractStart, ContractEnd, DeclaredValue,
                                        LocationId, EmployeeId, ReceivedOn, Notes, CreatedBy)
        VALUES (@CompanyId, @Kind, NULLIF(LTRIM(RTRIM(@InventoryNumber)), N''), LTRIM(RTRIM(@Name)), @OwnerPartnerId, NULLIF(LTRIM(RTRIM(@ContractNumber)), N''),
                @ContractStart, @ContractEnd, @DeclaredValue, @LocationId, @EmployeeId, @ReceivedOn, NULLIF(LTRIM(RTRIM(@Notes)), N''), @UserId);
        SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id, RowVersion, CAST(1 AS bit) AS IsNew FROM fa.ThirdPartyAsset WHERE Id = SCOPE_IDENTITY();
        RETURN;
    END;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.ThirdPartyAsset WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Bunul terțului nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65764, N'Bunul terțului nu mai este în evidență.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Bunul terțului a fost modificat între timp de alt utilizator; reîncărcați fișa.', 1;

    UPDATE fa.ThirdPartyAsset
    SET InventoryNumber = NULLIF(LTRIM(RTRIM(@InventoryNumber)), N''), Name = LTRIM(RTRIM(@Name)), OwnerPartnerId = @OwnerPartnerId,
        ContractNumber = NULLIF(LTRIM(RTRIM(@ContractNumber)), N''), ContractStart = @ContractStart, ContractEnd = @ContractEnd, LocationId = @LocationId,
        EmployeeId = @EmployeeId, Notes = NULLIF(LTRIM(RTRIM(@Notes)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT Id, RowVersion, CAST(0 AS bit) AS IsNew FROM fa.ThirdPartyAsset WHERE Id = @Id;
END;
