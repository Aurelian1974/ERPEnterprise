CREATE OR ALTER PROCEDURE sales.usp_SalesSettings_Ensure
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Activarea modulului pe o firma (02.03, V1 5.2 si 3.1; MIG-06): setarile implicite (modalitatea de plata implicita OP) si seriile implicite ale
    -- documentelor pe anul curent. Avizul si factura au serii fiscale (numerotare continua, Nucleu 4.2); ofertele, comenzile, proformele, dispozitiile,
    -- retururile, planurile de facturare si modificarile de pret (MPV, V2 3.3) au serii interne; lista de preturi BAZA implicita (V2 5.2). Nota de credit foloseste seria facturilor (V1 3.1, decizia 11; V6), deci n-are serie proprie.
    -- Idempotent: ce exista nu se schimba. Firma inactiva nu se initializeaza, fara eroare (FirmaModificata vine si la dezactivare).
    -- Tranzactia (SP-03): apelata din comenzi si din consumator, foloseste tranzactia apelantului; apelata din citirea setarilor isi deschide una proprie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @CompanyActive bit = (SELECT IsActive FROM core.Company WHERE Id = @CompanyId);
    IF @CompanyActive IS NULL
        THROW 52018, N'Firma nu există.', 1;
    IF @CompanyActive = 0
        RETURN;

    DECLARE @OwnTransaction bit = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;

    BEGIN TRY
        IF @OwnTransaction = 1 BEGIN TRANSACTION;

        IF NOT EXISTS (SELECT 1 FROM sales.SalesSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId)
            INSERT INTO sales.SalesSettings (CompanyId, DefaultPaymentMethodId, CreatedBy)
            VALUES (@CompanyId, (SELECT Id FROM core.PaymentMethod WHERE CodeKey = N'OP' AND IsActive = 1), @UserId);

        DECLARE @Year smallint = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date));
        DECLARE @Series TABLE (Code nvarchar(50) NOT NULL, Prefix nvarchar(20) NOT NULL, IsFiscal bit NOT NULL);
        INSERT INTO @Series (Code, Prefix, IsFiscal) VALUES
            (N'Sales.Quote', N'OV', 0), (N'Sales.Order', N'CV', 0), (N'Sales.Proforma', N'PF', 0), (N'Sales.DeliveryOrder', N'DL', 0),
            (N'Sales.DeliveryNote', N'AV', 1), (N'Sales.Invoice', N'FV', 1), (N'Sales.CustomerReturn', N'RC', 0), (N'Sales.BillingPlan', N'PR', 0),
            (N'Sales.PriceChange', N'MPV', 0), (N'Sales.DeliveryPlan', N'DP', 0), (N'Sales.ConsignmentReport', N'RCS', 0);

        DECLARE @Code nvarchar(50), @Prefix nvarchar(20), @IsFiscal bit;
        DECLARE @Saved TABLE (Id int, RowVersion binary(8));
        DECLARE series_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT s.Code, s.Prefix, s.IsFiscal
            FROM @Series AS s
            JOIN core.DocumentType AS t ON t.Code = s.Code
            WHERE NOT EXISTS (SELECT 1 FROM core.NumberSeries AS n WHERE n.CompanyId = @CompanyId AND n.DocumentTypeId = t.Id AND n.[Year] = @Year);
        OPEN series_cursor;
        FETCH NEXT FROM series_cursor INTO @Code, @Prefix, @IsFiscal;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            INSERT INTO @Saved EXEC core.usp_NumberSeries_Save @CompanyId = @CompanyId, @DocumentTypeCode = @Code, @Prefix = @Prefix, @Year = @Year,
                @NextNumber = 1, @Padding = 6, @IsFiscal = @IsFiscal, @IsDefault = 1, @AutoRollover = 1, @UserId = @UserId;
            FETCH NEXT FROM series_cursor INTO @Code, @Prefix, @IsFiscal;
        END;
        CLOSE series_cursor;
        DEALLOCATE series_cursor;

        -- Lista de baza a firmei (V2 5.2): goala, implicita, in lei, fara TVA, cu modificari aprobate. Doar daca firma n-are nicio lista implicita in lei.
        IF NOT EXISTS (SELECT 1 FROM sales.PriceList WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND (CodeKey = N'BAZA' OR (IsDefault = 1 AND CurrencyCode = 'RON')))
            INSERT INTO sales.PriceList (CompanyId, Code, Name, Kind, CurrencyCode, PricesIncludeVat, RequiresApproval, ValidFrom, IsDefault, CreatedBy)
            VALUES (@CompanyId, N'BAZA', N'Prețuri de bază', 1, 'RON', 0, 1, DATEFROMPARTS(@Year, 1, 1), 1, @UserId);

        -- Regulile implicite de aprobare pe valoare (V3 3.8), o singura data pe firma.
        EXEC sales.usp_SalesApproval_DefaultRules @CompanyId = @CompanyId, @UserId = @UserId;
        -- Regulile implicite de aprobare a exceptiilor de pret (V2 3.9), o singura data pe firma.
        EXEC sales.usp_PriceApproval_DefaultRules @CompanyId = @CompanyId, @UserId = @UserId;

        -- Politica de retur implicita si regulile de aprobare a notelor de credit (V6 3.6, 3.8), o singura data pe firma.
        EXEC sales.usp_ReturnPolicy_EnsureDefault @CompanyId = @CompanyId, @UserId = @UserId;
        EXEC sales.usp_Credit_DefaultRules @CompanyId = @CompanyId, @UserId = @UserId;

        IF @OwnTransaction = 1 COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @OwnTransaction = 1 AND @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
