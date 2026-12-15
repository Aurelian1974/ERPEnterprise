CREATE OR ALTER PROCEDURE purch.usp_PurchaseSettings_Ensure
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Activarea modulului pe o firma (02.04, A1 5.2 si 3.1; MIG-06): setarile implicite si seriile implicite ale documentelor pe anul curent.
    -- Idempotent: ce exista nu se schimba. Documentele cu numarul furnizorului (proforma, DVI) nu au serie proprie.
    -- Firma inactiva nu se initializeaza, fara eroare: FirmaModificata vine si la dezactivare, iar consumatorul nu trebuie sa esueze.
    -- Tranzactia (SP-03): apelata din comenzi si din consumator, foloseste tranzactia apelantului; apelata din citirea setarilor (interogarile nu au
    -- tranzactie, Nucleu 4.1), isi deschide una proprie, ca initializarea sa fie atomica. Doar tranzactia proprie se anuleaza aici; pe a apelantului
    -- o anuleaza XACT_ABORT si pipeline-ul. Blocarea randului de setari serializeaza doua initializari simultane ale aceleiasi firme.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @CompanyActive bit = (SELECT IsActive FROM core.Company WHERE Id = @CompanyId);
    IF @CompanyActive IS NULL
        THROW 53015, N'Firma nu există.', 1;
    IF @CompanyActive = 0
        RETURN;

    DECLARE @OwnTransaction bit = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;

    BEGIN TRY
        IF @OwnTransaction = 1 BEGIN TRANSACTION;

        IF NOT EXISTS (SELECT 1 FROM purch.PurchaseSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId)
            INSERT INTO purch.PurchaseSettings (CompanyId, CreatedBy) VALUES (@CompanyId, @UserId);

        DECLARE @Year smallint = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date));
        DECLARE @Series TABLE (Code nvarchar(50) NOT NULL, Prefix nvarchar(20) NOT NULL);
        INSERT INTO @Series (Code, Prefix) VALUES
            (N'Purchasing.PurchaseRequest', N'RF'), (N'Purchasing.PurchaseNeed', N'NC'), (N'Purchasing.RequestForQuotation', N'CO'),
            (N'Purchasing.SupplierQuotation', N'OF'), (N'Purchasing.PurchaseOrder', N'CF'), (N'Purchasing.SupplierDeliveryNote', N'AV'),
            (N'Purchasing.GoodsReceipt', N'NIR'), (N'Purchasing.SupplierReturn', N'RT'), (N'Purchasing.SupplierInvoice', N'FF'),
            (N'Purchasing.SupplierCreditNote', N'FS'), (N'Purchasing.LandedCostAllocation', N'CA'), (N'Purchasing.ReceiptReport', N'PVR'),
            (N'Purchasing.ImportCustomsDeclaration', N'DVI'), (N'Purchasing.SupplierEvaluation', N'EVF');

        DECLARE @Code nvarchar(50), @Prefix nvarchar(20);
        DECLARE @Saved TABLE (Id int, RowVersion binary(8));
        DECLARE series_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT s.Code, s.Prefix
            FROM @Series AS s
            JOIN core.DocumentType AS t ON t.Code = s.Code
            WHERE NOT EXISTS (SELECT 1 FROM core.NumberSeries AS n WHERE n.CompanyId = @CompanyId AND n.DocumentTypeId = t.Id AND n.[Year] = @Year);
        OPEN series_cursor;
        FETCH NEXT FROM series_cursor INTO @Code, @Prefix;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            INSERT INTO @Saved EXEC core.usp_NumberSeries_Save @CompanyId = @CompanyId, @DocumentTypeCode = @Code, @Prefix = @Prefix, @Year = @Year,
                @NextNumber = 1, @Padding = 6, @IsFiscal = 0, @IsDefault = 1, @AutoRollover = 1, @UserId = @UserId;
            FETCH NEXT FROM series_cursor INTO @Code, @Prefix;
        END;
        CLOSE series_cursor;
        DEALLOCATE series_cursor;

        -- Regulile de aprobare ale comenzilor (A3 4.2), daca firma nu are inca nicio regula.
        EXEC purch.usp_PurchaseApprovalRule_EnsureDefaults @CompanyId = @CompanyId, @UserId = @UserId;

        IF @OwnTransaction = 1 COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @OwnTransaction = 1 AND @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
