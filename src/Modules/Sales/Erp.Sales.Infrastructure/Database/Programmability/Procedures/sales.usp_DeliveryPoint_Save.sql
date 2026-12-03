CREATE OR ALTER PROCEDURE sales.usp_DeliveryPoint_Save
    @CompanyId          int,
    @Id                 int = NULL,
    @PartnerId          int,
    @PartnerAddressId   int,
    @Code               nvarchar(30) = NULL,
    @SalesZoneId        int = NULL,
    @DeliveryWindow     nvarchar(100) = NULL,
    @DefaultWarehouseId int = NULL,
    @ShippingMethodId   int = NULL,
    @ContactId          int = NULL,
    @Instructions       nvarchar(500) = NULL,
    @IsDefault          bit,
    @IsActive           bit,
    @RowVersion         binary(8) = NULL,
    @ActorId            int
AS
BEGIN
    -- Un punct de livrare al clientului in firma (02.03, V1 3.5). Partenerul e client (52001); adresa e a lui, activa, de tip livrare (52009);
    -- zona e a firmei, contactul al clientului, modul de livrare activ (52018); adresa are deja punct in firma (52021); un singur punct implicit
    -- (cel nou il inlocuieste pe cel vechi); punct lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @IsCustomer bit = (SELECT IsCustomer FROM core.Partner WHERE Id = @PartnerId);
    IF @IsCustomer IS NULL
        THROW 52018, N'Clientul nu există.', 1;
    IF @IsCustomer = 0
        THROW 52001, N'Partenerul nu are rolul de client.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.PartnerAddress AS a JOIN core.AddressType AS t ON t.Id = a.AddressType AND t.Code = N'DELIVERY'
                   WHERE a.Id = @PartnerAddressId AND a.PartnerId = @PartnerId AND (a.IsActive = 1 OR @IsActive = 0))
        THROW 52009, N'Adresa nu este a clientului, nu este activă sau nu este de tip livrare.', 1;

    IF (@SalesZoneId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesZone WHERE Id = @SalesZoneId AND CompanyId = @CompanyId))
       OR (@ContactId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PartnerContact WHERE Id = @ContactId AND PartnerId = @PartnerId))
       OR (@ShippingMethodId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.ShippingMethod WHERE Id = @ShippingMethodId AND IsActive = 1))
        THROW 52018, N'Zona, persoana de contact sau modul de livrare nu sunt valide.', 1;

    IF @IsActive = 0
        SET @IsDefault = 0;

    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND PartnerAddressId = @PartnerAddressId
               AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Adresa are deja un punct de livrare în firmă.', 1;

    IF @Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE Id = @Id AND CompanyId = @CompanyId AND PartnerId = @PartnerId)
        THROW 52020, N'Punctul de livrare nu există în firmă.', 1;

    IF @IsDefault = 1
        UPDATE sales.CustomerDeliveryPoint SET IsDefault = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsDefault = 1 AND (@Id IS NULL OR Id <> @Id);

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.CustomerDeliveryPoint (CompanyId, PartnerId, PartnerAddressId, Code, SalesZoneId, DeliveryWindow, DefaultWarehouseId, ShippingMethodId,
            ContactId, Instructions, IsDefault, IsActive, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @PartnerAddressId, @Code, @SalesZoneId, @DeliveryWindow, @DefaultWarehouseId, @ShippingMethodId,
            @ContactId, @Instructions, @IsDefault, @IsActive, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.CustomerDeliveryPoint
        SET PartnerAddressId = @PartnerAddressId, Code = @Code, SalesZoneId = @SalesZoneId, DeliveryWindow = @DeliveryWindow,
            DefaultWarehouseId = @DefaultWarehouseId, ShippingMethodId = @ShippingMethodId, ContactId = @ContactId, Instructions = @Instructions,
            IsDefault = @IsDefault, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Punctul de livrare a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.CustomerDeliveryPoint WHERE Id = @Id;
END;
