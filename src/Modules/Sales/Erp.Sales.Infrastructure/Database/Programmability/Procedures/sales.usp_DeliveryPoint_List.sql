CREATE OR ALTER PROCEDURE sales.usp_DeliveryPoint_List
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Adresele de livrare ale clientului (Nucleu, tipul DELIVERY) cu datele de vanzare in firma (02.03, V1 3.5). Adresa fara punct de livrare
    -- are Id NULL: devine punct la prima salvare. GLN-ul sta pe adresa (doar afisat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, a.PartnerId, a.Id AS PartnerAddressId, a.Name AS AddressName, a.Address, a.City, a.CountyCode, a.CountryCode, a.Gln, a.IsActive AS AddressIsActive,
           d.Code, d.SalesZoneId, d.DeliveryWindow, d.DefaultWarehouseId, d.ShippingMethodId, d.ContactId, d.Instructions,
           COALESCE(d.IsDefault, CAST(0 AS bit)) AS IsDefault, COALESCE(d.IsActive, CAST(0 AS bit)) AS IsActive, d.RowVersion
    FROM core.PartnerAddress AS a
    JOIN core.AddressType AS t ON t.Id = a.AddressType AND t.Code = N'DELIVERY'
    LEFT JOIN sales.CustomerDeliveryPoint AS d ON d.PartnerAddressId = a.Id AND d.CompanyId = @CompanyId
    WHERE a.PartnerId = @PartnerId AND (a.IsActive = 1 OR d.Id IS NOT NULL)
    ORDER BY CASE WHEN d.IsDefault = 1 THEN 0 ELSE 1 END, d.Code, a.City, a.Address;
END;
