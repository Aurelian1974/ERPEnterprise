CREATE OR ALTER PROCEDURE fa.usp_FixedAssetCompany_Ensure
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Activarea modulului pe o firma (02.15 M1 4.1; MIG-06): setarile implicite (3.11), pragul de 5.000 lei de la data activarii (3.7, decizia 6),
    -- seriile numerelor de inventar MF si OB (3.8), grupele livrate cu regimurile BOOK si TAX (3.5) si seriile documentelor pe anul curent (3.1).
    -- Idempotent: ce exista nu se schimba (grupele ajustate de contabil raman). Firma inactiva nu se initializeaza, fara eroare.
    -- Tranzactia (SP-03): foloseste tranzactia apelantului; fara ea (seed, citirea setarilor) isi deschide una proprie, ca initializarea sa fie atomica.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @CompanyActive bit = (SELECT IsActive FROM core.Company WHERE Id = @CompanyId);
    IF @CompanyActive IS NULL
        THROW 65014, N'Firma nu există.', 1;
    IF @CompanyActive = 0
        RETURN;

    DECLARE @OwnTransaction bit = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);

    BEGIN TRY
        IF @OwnTransaction = 1 BEGIN TRANSACTION;

        -- Randul de setari serializeaza doua initializari simultane ale aceleiasi firme.
        IF NOT EXISTS (SELECT 1 FROM fa.FixedAssetSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId)
            INSERT INTO fa.FixedAssetSettings (CompanyId, CreatedBy) VALUES (@CompanyId, @UserId);

        IF NOT EXISTS (SELECT 1 FROM fa.AssetThreshold WHERE CompanyId = @CompanyId)
            INSERT INTO fa.AssetThreshold (CompanyId, ValidFrom, Amount, LegalReference, CreatedBy)
            VALUES (@CompanyId, @Today, 5000, N'Valoarea limită a mijloacelor fixe la activarea modulului', @UserId);

        IF NOT EXISTS (SELECT 1 FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 1)
            INSERT INTO fa.InventoryNumberSeries (CompanyId, Kind, Prefix, NextNumber, Padding, IsDefault, CreatedBy)
            VALUES (@CompanyId, 1, N'MF', 1, 6, 1, @UserId);
        IF NOT EXISTS (SELECT 1 FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 2)
            INSERT INTO fa.InventoryNumberSeries (CompanyId, Kind, Prefix, NextNumber, Padding, IsDefault, CreatedBy)
            VALUES (@CompanyId, 2, N'OB', 1, 6, 1, @UserId);

        -- Grupele livrate (3.5), cu conturile planului romanesc (OMFP 1802) si clasa implicita din catalog.
        DECLARE @Groups TABLE (Code varchar(20) NOT NULL, Name nvarchar(100) NOT NULL, Nature tinyint NOT NULL, ClassCode varchar(20) NULL,
            AssetAccount varchar(20) NOT NULL, DepreciationAccount varchar(20) NULL, ImpairmentAccount varchar(20) NULL,
            BookProfile varchar(20) NULL, TaxProfile varchar(20) NULL, LifeMonths smallint NULL, RevaluationAffectsTax bit NOT NULL);
        INSERT INTO @Groups (Code, Name, Nature, ClassCode, AssetAccount, DepreciationAccount, ImpairmentAccount, BookProfile, TaxProfile, LifeMonths,
            RevaluationAffectsTax) VALUES
            ('TEREN', N'Terenuri',                            3, NULL,        '2111', NULL,   '2911', 'NONE',    'NONE',    NULL, 1),
            ('CLAD',  N'Clădiri și construcții',              1, '1.6.4',     '212',  '2812', '2912', 'LIN',     'LIN',     NULL, 1),
            ('ECHIP', N'Echipamente tehnologice',             1, '2.1.28',    '2131', '2813', '2913', 'LIN',     'DEGR-RO', NULL, 0),
            ('MASUR', N'Aparate de măsură și control',        1, '2.2.10',    '2132', '2813', '2913', 'LIN',     'LIN',     NULL, 0),
            ('AUTO',  N'Mijloace de transport',               1, '2.3.2.1.1', '2133', '2813', '2913', 'LIN',     'LIN',     NULL, 0),
            ('IT',    N'Calculatoare și echipamente IT',      1, '2.2.9',     '214',  '2814', '2914', 'LIN',     'ACC-RO',  NULL, 0),
            ('MOB',   N'Mobilier și aparatură birotică',      1, '3.1.1',     '214',  '2814', '2914', 'LIN',     'LIN',     NULL, 0),
            ('SOFT',  N'Programe informatice și licențe',     2, NULL,        '208',  '2808', '2908', 'LIN',     'LIN',     36,   0),
            ('CONC',  N'Concesiuni, brevete, mărci',          2, NULL,        '205',  '2805', '2905', 'LIN',     'LIN',     NULL, 0),
            ('INC',   N'Investiții în curs',                  4, NULL,        '231.INV', NULL,   NULL,   NULL,      NULL,      NULL, 0),
            ('OB',    N'Obiecte de inventar în folosință',    5, NULL,        '303',  NULL,   NULL,   NULL,      NULL,      NULL, 0);

        DECLARE @Component tinyint = (SELECT ComponentDefault FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId);
        DECLARE @LabelFormatId int = (SELECT Id FROM fa.LabelFormat WHERE CodeKey = 'ET-50X25');

        INSERT INTO fa.AssetGroup (CompanyId, Code, Name, Nature, DefaultClassificationId, AssetAccountCode, DepreciationAccountCode,
            DepreciationExpenseAccountCode, ImpairmentAccountCode, RevaluationReserveAccountCode, RevaluationAffectsTax, ComponentPolicy,
            RequireResponsible, RequireLocation, LabelFormatId, CreatedBy)
        SELECT @CompanyId, g.Code, g.Name, g.Nature, c.Id, g.AssetAccount, g.DepreciationAccount,
            CASE WHEN g.DepreciationAccount IS NULL THEN NULL ELSE '6811' END, g.ImpairmentAccount,
            CASE WHEN g.Nature IN (1, 3) THEN '105' END, g.RevaluationAffectsTax, ISNULL(@Component, 0),
            CASE WHEN g.Nature = 4 THEN 0 ELSE 1 END, CASE WHEN g.Nature = 4 THEN 0 ELSE 1 END,
            CASE WHEN g.Nature IN (1, 2, 5) THEN @LabelFormatId END, @UserId
        FROM @Groups AS g
        LEFT JOIN fa.AssetClassification AS c ON c.CodeKey = UPPER(g.ClassCode)
        WHERE NOT EXISTS (SELECT 1 FROM fa.AssetGroup AS a WHERE a.CompanyId = @CompanyId AND a.CodeKey = UPPER(g.Code));

        -- Regimurile pe grupa: BOOK si TAX pentru grupele cu profil (IFRS se adauga la activarea regimului, M1 4.5).
        INSERT INTO fa.AssetGroupBook (AssetGroupId, BookCode, DepreciationProfileId, DefaultLifeMonths)
        SELECT a.Id, b.BookCode, p.Id, g.LifeMonths
        FROM @Groups AS g
        JOIN fa.AssetGroup AS a ON a.CompanyId = @CompanyId AND a.CodeKey = UPPER(g.Code)
        CROSS APPLY (VALUES ('BOOK', g.BookProfile), ('TAX', g.TaxProfile)) AS b (BookCode, ProfileCode)
        JOIN fa.DepreciationProfile AS p ON p.CodeKey = UPPER(b.ProfileCode)
        WHERE NOT EXISTS (SELECT 1 FROM fa.AssetGroupBook AS x WHERE x.AssetGroupId = a.Id AND x.BookCode = b.BookCode);

        -- Seriile documentelor (3.1), interne, pe anul curent.
        DECLARE @Year smallint = YEAR(@Today);
        DECLARE @Series TABLE (Code nvarchar(50) NOT NULL, Prefix nvarchar(20) NOT NULL);
        INSERT INTO @Series (Code, Prefix) VALUES
            (N'FixedAssets.AssetIntake', N'MFI'), (N'FixedAssets.ConstructionInProgress', N'INC'), (N'FixedAssets.AssetCommissioning', N'PIF'),
            (N'FixedAssets.DepreciationRun', N'AML'), (N'FixedAssets.AssetTransfer', N'BMF'), (N'FixedAssets.AssetValueChange', N'MVM'),
            (N'FixedAssets.AssetConservation', N'CNS'), (N'FixedAssets.AssetRestructure', N'CDM'), (N'FixedAssets.AssetDisposal', N'IMF'),
            (N'FixedAssets.InUseIssue', N'OBF'), (N'FixedAssets.InUseTransfer', N'OBT'), (N'FixedAssets.InUseReturn', N'OBR'),
            (N'FixedAssets.InUseWriteOff', N'OBC'), (N'FixedAssets.AssetCount', N'INV'), (N'FixedAssets.EmployeeHandover', N'PLP');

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

        IF @OwnTransaction = 1 COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @OwnTransaction = 1 AND @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
