CREATE OR ALTER PROCEDURE sales.usp_CustomerItem_Save
    @Id                 int = NULL,
    @CompanyId          int,
    @AllCompanies       bit,
    @PartnerId          int,
    @ItemVariantId      int,
    @CustomerCode       nvarchar(60) = NULL,
    @CustomerName       nvarchar(300) = NULL,
    @CustomerNameSearch nvarchar(300) = NULL,
    @OrderUomId         int,
    @OrderMultiple      decimal(19,6) = NULL,
    @IsListed           bit,
    @ListedFrom         date = NULL,
    @ListedTo           date = NULL,
    @Source             tinyint,
    @IsActive           bit,
    @RowVersion         binary(8) = NULL,
    @ActorId            int
AS
BEGIN
    -- Un rand din catalogul clientului (02.03, V1 3.6). Client sau varianta inexistente: 52018; partener fara rol de client: 52001; UM in afara
    -- setului articolului: 52003; acelasi cod activ in acelasi UM la alt rand (si intre „toate firmele” si o firma): 52002; nimic de identificat
    -- (fara cod, denumire si fara listare) sau perioada inversata: 52019; randul lipseste sau e al altei firme: 52020; versiune diferita: 52017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @CustomerCode = NULLIF(LTRIM(RTRIM(@CustomerCode)), N'');
    SET @CustomerName = NULLIF(LTRIM(RTRIM(@CustomerName)), N'');
    SET @CustomerNameSearch = NULLIF(@CustomerNameSearch, N'');

    IF (@CustomerCode IS NULL AND @CustomerName IS NULL AND @IsListed = 0) OR (@ListedTo < @ListedFrom) OR (@OrderMultiple <= 0)
        THROW 52019, N'Completați codul sau denumirea de la client (sau listați articolul); perioada și multiplul trebuie să fie valide.', 1;

    DECLARE @IsCustomer bit = (SELECT IsCustomer FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsCustomer IS NULL
        THROW 52018, N'Clientul nu există sau este inactiv.', 1;
    IF @IsCustomer = 0
        THROW 52001, N'Partenerul nu are rolul de client.', 1;

    DECLARE @ItemId int = (SELECT ItemId FROM core.ItemVariant WHERE Id = @ItemVariantId AND (IsActive = 1 OR @IsActive = 0));
    IF @ItemId IS NULL
        THROW 52018, N'Varianta articolului nu există sau este inactivă.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.v_ItemUom WHERE ItemId = @ItemId AND UomId = @OrderUomId)
        THROW 52003, N'Unitatea de măsură nu face parte din setul articolului.', 1;

    DECLARE @RowCompanyId int = CASE WHEN @AllCompanies = 1 THEN NULL ELSE @CompanyId END;
    DECLARE @Key nvarchar(60) = UPPER(REPLACE(@CustomerCode, N' ', N''));

    BEGIN TRANSACTION;

    IF @IsActive = 1 AND @CustomerCode IS NOT NULL AND EXISTS (
        SELECT 1 FROM sales.CustomerItem WITH (UPDLOCK, HOLDLOCK)
        WHERE PartnerId = @PartnerId AND IsActive = 1 AND CustomerCodeKey = @Key AND OrderUomId = @OrderUomId AND (@Id IS NULL OR Id <> @Id)
          AND (CompanyId IS NULL OR @RowCompanyId IS NULL OR CompanyId = @RowCompanyId))
        THROW 52002, N'Acest cod al clientului este deja activ, în aceeași unitate de măsură; dezactivați întâi rândul vechi.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.CustomerItem (CompanyId, PartnerId, ItemVariantId, CustomerCode, CustomerName, CustomerNameSearch, OrderUomId, OrderMultiple, IsListed,
            ListedFrom, ListedTo, Source, IsActive, CreatedBy)
        VALUES (@RowCompanyId, @PartnerId, @ItemVariantId, @CustomerCode, @CustomerName, @CustomerNameSearch, @OrderUomId, @OrderMultiple, @IsListed,
            @ListedFrom, @ListedTo, @Source, @IsActive, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        -- Un rand al tuturor firmelor se poate modifica din orice firma; unul al altei firme nu.
        IF NOT EXISTS (SELECT 1 FROM sales.CustomerItem WHERE Id = @Id AND (CompanyId IS NULL OR CompanyId = @CompanyId))
            THROW 52020, N'Rândul din catalog nu există.', 1;

        UPDATE sales.CustomerItem
        SET CompanyId = @RowCompanyId, PartnerId = @PartnerId, ItemVariantId = @ItemVariantId, CustomerCode = @CustomerCode, CustomerName = @CustomerName,
            CustomerNameSearch = @CustomerNameSearch, OrderUomId = @OrderUomId, OrderMultiple = @OrderMultiple, IsListed = @IsListed, ListedFrom = @ListedFrom,
            ListedTo = @ListedTo, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Rândul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.CustomerItem WHERE Id = @Id;
END;
