CREATE OR ALTER PROCEDURE sales.usp_OrderImport_Lookup
    @CompanyId   int,
    @Mode        tinyint,
    @FiscalCode  nvarchar(30) = NULL,
    @BuyerGln    nvarchar(20) = NULL,
    @DeliveryGln nvarchar(20) = NULL,
    @PartnerId   int = NULL,
    @Date        date = NULL,
    @VariantIds  nvarchar(max) = NULL
AS
BEGIN
    -- Cautarile importului (02.03, V3 3.10): 1 clientul si punctul de livrare dupa GLN-ul punctului (adresa clientului cu punct de livrare in firma), apoi
    -- dupa CUI (cu sau fara prefixul RO) si dupa GLN-ul cumparatorului (o adresa a lui); partenerul trebuie sa fie client activ · 2 variantele din
    -- @VariantIds (JSON) nelistate la client la @Date: randul de catalog listat, dar in afara perioadei, sau inactiv.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
    BEGIN
        DECLARE @Partner int, @Point int;
        IF @DeliveryGln IS NOT NULL
            SELECT TOP (1) @Partner = dp.PartnerId, @Point = dp.Id
            FROM sales.CustomerDeliveryPoint AS dp JOIN core.PartnerAddress AS a ON a.Id = dp.PartnerAddressId
            WHERE dp.CompanyId = @CompanyId AND a.Gln = @DeliveryGln AND dp.IsActive = 1;

        IF @Partner IS NULL AND @FiscalCode IS NOT NULL
        BEGIN
            DECLARE @Code nvarchar(30) = UPPER(REPLACE(@FiscalCode, N' ', N''));
            IF LEFT(@Code, 2) = N'RO' SET @Code = SUBSTRING(@Code, 3, 30);
            SELECT TOP (1) @Partner = p.Id FROM core.Partner AS p
            WHERE p.IsActive = 1 AND p.IsCustomer = 1
              AND CASE WHEN LEFT(UPPER(p.FiscalCode), 2) = N'RO' THEN SUBSTRING(UPPER(p.FiscalCode), 3, 30) ELSE UPPER(p.FiscalCode) END = @Code;
        END;

        IF @Partner IS NULL AND @BuyerGln IS NOT NULL
            SELECT TOP (1) @Partner = a.PartnerId FROM core.PartnerAddress AS a JOIN core.Partner AS p ON p.Id = a.PartnerId
            WHERE a.Gln = @BuyerGln AND p.IsActive = 1 AND p.IsCustomer = 1;

        SELECT @Partner AS PartnerId, @Point AS DeliveryPointId;
    END
    ELSE IF @Mode = 2
        SELECT DISTINCT ci.ItemVariantId
        FROM sales.CustomerItem AS ci
        JOIN OPENJSON(@VariantIds) WITH (Id int '$') AS v ON v.Id = ci.ItemVariantId
        WHERE ci.PartnerId = @PartnerId AND (ci.CompanyId IS NULL OR ci.CompanyId = @CompanyId) AND ci.IsListed = 1
          AND (ci.IsActive = 0 OR (ci.ListedFrom IS NOT NULL AND ci.ListedFrom > @Date) OR (ci.ListedTo IS NOT NULL AND ci.ListedTo < @Date))
          AND NOT EXISTS (SELECT 1 FROM sales.CustomerItem AS ok
                          WHERE ok.PartnerId = @PartnerId AND ok.ItemVariantId = ci.ItemVariantId AND (ok.CompanyId IS NULL OR ok.CompanyId = @CompanyId)
                            AND ok.IsActive = 1 AND ok.IsListed = 1 AND (ok.ListedFrom IS NULL OR ok.ListedFrom <= @Date) AND (ok.ListedTo IS NULL OR ok.ListedTo >= @Date));
END;
