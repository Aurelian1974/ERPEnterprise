CREATE OR ALTER PROCEDURE fa.usp_Asset_SaveDescriptive
    @CompanyId        int,
    @UserId           int,
    @Id               bigint,
    @Name             nvarchar(200),
    @SerialNumber     nvarchar(100) = NULL,
    @ManufactureYear  smallint = NULL,
    @WarrantyUntil    date = NULL,
    @Notes            nvarchar(1000) = NULL,
    @RowVersion       binary(8)
AS
BEGIN
    -- Campurile descriptive ale fisei (02.15 M2 3.1, ecranul m2-02): denumirea, seria, anul de fabricatie, garantia si observatiile se salveaza direct, cu
    -- audit; grupa, clasa, locul si valorile se schimba doar prin documente (M4). Fisa-ciorna (starea 0) se editeaza in intrarea ei, fisa anulata (9)
    -- nu se mai modifica (65122). Seria ceruta de grupa e verificata de aplicatie (65103).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.Asset WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Fișa nu există în firma curentă.', 1;
    IF @Status IN (0, 9)
        THROW 65122, N'Fișa-ciornă se modifică în intrarea ei, iar fișa anulată nu se mai modifică.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Fișa a fost modificată între timp de alt utilizator; reîncărcați fișa.', 1;
    IF LTRIM(RTRIM(ISNULL(@Name, N''))) = N''
        THROW 65116, N'Denumirea bunului este obligatorie.', 1;

    UPDATE fa.Asset
    SET Name = LTRIM(RTRIM(@Name)), SerialNumber = NULLIF(LTRIM(RTRIM(@SerialNumber)), N''), ManufactureYear = @ManufactureYear,
        WarrantyUntil = @WarrantyUntil, Notes = NULLIF(LTRIM(RTRIM(@Notes)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.Asset WHERE Id = @Id;
END;
