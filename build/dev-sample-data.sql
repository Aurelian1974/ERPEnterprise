-- Datele demonstrative ale bazei de DEZVOLTARE (build/dev-database.ps1 -SampleData): structura juridica „Carpatica” din
-- Docs/structura-firma-handoff_v1.md (02.01, 3.1.1) - 6 firme in 2 grupuri, 2 sucursale, 11 puncte de lucru cu salariati
-- (toate statusurile fiscale ale sediilor secundare, inclusiv „de clarificat” si sediul desemnat), participatii si filiale,
-- o societate din afara grupului, adrese comune, locatii, conturi bancare si seriile firmei Carpatica Distributie.
-- Sterge intai TOATA structura organizatorica existenta (firme, grupuri, serii, conturi, rolurile pe firme si intrarile de
-- audit/outbox ale firmelor). Numai pentru ERP_DEV: nu se livreaza in kit si nu se ruleaza pe o baza de client.
-- Datele noi trec prin procedurile de salvare ale aplicatiei (aceleasi reguli); CUI-urile si IBAN-urile sunt valide.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() NOT LIKE N'ERP[_]DEV%'
    THROW 59999, N'Datele demonstrative se încarcă doar într-o bază de dezvoltare ERP_DEV*.', 1;

BEGIN TRANSACTION;

-- ---------- Curatenie ----------
-- Auditul e imutabil (SP-21); in baza de dezvoltare se sterg doar intrarile structurii, cu triggerul oprit in tranzactie.
DISABLE TRIGGER core.tr_AuditEntry_Immutable ON core.AuditEntry;
DELETE FROM core.AuditEntry
WHERE CompanyId IS NOT NULL
   OR EntityType IN (N'Core.CompanyGroup', N'Core.Company', N'Core.Branch', N'Core.Location', N'Core.CompanyBankAccount', N'Core.NumberSeries',
                     N'Core.CompanyShareholding');
ENABLE TRIGGER core.tr_AuditEntry_Immutable ON core.AuditEntry;

DELETE FROM core.Outbox WHERE CompanyId IS NOT NULL;
UPDATE core.[User] SET LastCompanyId = NULL WHERE LastCompanyId IS NOT NULL;
DELETE FROM core.UserRoleAssignment WHERE CompanyId IS NOT NULL;
-- Datele legate de firme (3.6 si celelalte etape ale Nucleului), ca reincarcarea sa mearga si pe o baza folosita.
DELETE FROM core.DefaultDimension;
DELETE FROM core.DimensionCombination;
UPDATE core.DimensionValue SET ParentId = NULL WHERE ParentId IS NOT NULL;
DELETE FROM core.DimensionValue;
DELETE FROM core.PartnerCredit;
DELETE FROM core.NumberSeriesRule;
DELETE FROM core.CompanyVersion;
DELETE FROM core.CompanyContact;
DELETE FROM core.CompanyAddress;
UPDATE core.Partner SET OwnerCompanyId = NULL, OwnerBranchId = NULL, OwnerLocationId = NULL WHERE OwnerCompanyId IS NOT NULL;
UPDATE core.Item SET OwnerCompanyId = NULL, OwnerBranchId = NULL, OwnerLocationId = NULL WHERE OwnerCompanyId IS NOT NULL;
DELETE FROM core.NumberSeries;
DELETE FROM core.CompanyShareholding;
DELETE FROM core.CompanyBankAccount;
DELETE FROM core.Location;
DELETE FROM core.Branch;
UPDATE core.CompanyGroup SET ParentCompanyId = NULL, ParentGroupId = NULL;
DELETE FROM core.Company;
DELETE FROM core.CompanyGroup;
DBCC CHECKIDENT ('core.CompanyGroup', RESEED, 0) WITH NO_INFOMSGS;
DBCC CHECKIDENT ('core.Company', RESEED, 0) WITH NO_INFOMSGS;
DBCC CHECKIDENT ('core.Branch', RESEED, 0) WITH NO_INFOMSGS;
DBCC CHECKIDENT ('core.Location', RESEED, 0) WITH NO_INFOMSGS;
DBCC CHECKIDENT ('core.CompanyBankAccount', RESEED, 0) WITH NO_INFOMSGS;
DBCC CHECKIDENT ('core.NumberSeries', RESEED, 0) WITH NO_INFOMSGS;
DBCC CHECKIDENT ('core.CompanyShareholding', RESEED, 0) WITH NO_INFOMSGS;

-- ---------- Structura Carpatica (structura-firma-handoff_v1 §3) ----------
DECLARE @U int = COALESCE((SELECT Id FROM core.[User] WHERE UserName = N'administrator'), 1);
DECLARE @Policy int = (SELECT Id FROM core.PrecisionPolicy WHERE Code = N'STANDARD');
DECLARE @R TABLE (Id int, RowVersion binary(8));
DECLARE @Grup int, @Subgrup int, @Holding int, @Distributie int, @Logistic int, @Soft int, @Retail int, @Energie int;
DECLARE @SucSibiu int, @SucBrasov int, @PlBirou int, @PlDepGhimbav int, @PlDepSibiu int, @PlCisnadie int, @PlCodlea int, @PlGhimbav int,
        @MagCentru int, @MagFloresti int, @MagS1A int, @MagS1B int, @MagS3 int;

-- Grupurile de consolidare: Grupul Carpatica (firma-mama Holding) si subgrupul Distributie (firma-mama Distributie, cu filialele ei).
-- Energie Verde (participatie de 50%, nu filiala) ramane in afara grupurilor.
INSERT INTO @R EXEC core.usp_CompanyGroup_Save @Code = N'CARPATICA', @Name = N'Grupul Carpatica', @IsActive = 1, @UserId = @U;
SELECT @Grup = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_CompanyGroup_Save @Code = N'CARP-DIST', @Name = N'Subgrup Carpatica Distribuție', @ParentGroupId = @Grup, @IsActive = 1, @UserId = @U;
SELECT @Subgrup = Id FROM @R; DELETE FROM @R;

-- Firmele (sediul social = adresa firmei). Holding si Soft au acelasi sediu (comodat); sediul Retail e in cladirea Magazinului Centru.
INSERT INTO @R EXEC core.usp_Company_Save @GroupId = @Grup, @Code = N'CHO', @Name = N'Carpatica Holding SA', @FiscalCode = N'18020019',
    @VatPayer = 1, @VatOnCollection = 0, @TradeRegisterNo = N'J08/1001/2010', @ShareCapital = 5000000.00, @Address = N'Str. Mureșenilor nr. 1',
    @City = N'Brașov', @CitySirutaCode = 40205, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'500030', @DefaultPrecisionPolicyId = @Policy,
    @IncludeInConsolidation = 1, @IsActive = 1, @UserId = @U;
SELECT @Holding = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Company_Save @GroupId = @Subgrup, @Code = N'CDS', @Name = N'Carpatica Distribuție SRL', @FiscalCode = N'18020027',
    @VatPayer = 1, @VatOnCollection = 0, @TradeRegisterNo = N'J32/2002/2012', @ShareCapital = 200000.00, @Address = N'Str. Ocnei nr. 4',
    @City = N'Sibiu', @CitySirutaCode = 143469, @CountyCode = N'SB', @CountryCode = 'RO', @PostalCode = N'550189', @DefaultPrecisionPolicyId = @Policy,
    @IncludeInConsolidation = 1, @IsActive = 1, @UserId = @U;
SELECT @Distributie = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Company_Save @GroupId = @Subgrup, @Code = N'CLG', @Name = N'Carpatica Logistic SRL', @FiscalCode = N'18020035',
    @VatPayer = 1, @VatOnCollection = 0, @TradeRegisterNo = N'J08/3003/2015', @ShareCapital = 50000.00, @Address = N'Str. Zizinului nr. 110',
    @City = N'Brașov', @CitySirutaCode = 40205, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'500407', @DefaultPrecisionPolicyId = @Policy,
    @IncludeInConsolidation = 1, @IsActive = 1, @UserId = @U;
SELECT @Logistic = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Company_Save @GroupId = @Subgrup, @Code = N'CSF', @Name = N'Carpatica Soft SRL', @FiscalCode = N'18020043',
    @VatPayer = 1, @VatOnCollection = 1, @TradeRegisterNo = N'J08/4004/2019', @ShareCapital = 1000.00, @Address = N'Str. Mureșenilor nr. 1',
    @City = N'Brașov', @CitySirutaCode = 40205, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'500030', @DefaultPrecisionPolicyId = @Policy,
    @IncludeInConsolidation = 1, @IsActive = 1, @UserId = @U;
SELECT @Soft = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Company_Save @GroupId = @Grup, @Code = N'CRT', @Name = N'Carpatica Retail SA', @FiscalCode = N'18020051',
    @VatPayer = 1, @VatOnCollection = 0, @TradeRegisterNo = N'J12/5005/2014', @ShareCapital = 1000000.00, @Address = N'Str. Memorandumului nr. 20',
    @City = N'Cluj-Napoca', @CitySirutaCode = 54984, @CountyCode = N'CJ', @CountryCode = 'RO', @PostalCode = N'400114', @DefaultPrecisionPolicyId = @Policy,
    @IncludeInConsolidation = 1, @IsActive = 1, @UserId = @U;
SELECT @Retail = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Company_Save @Code = N'EVR', @Name = N'Energie Verde SRL', @FiscalCode = N'18020060',
    @VatPayer = 1, @VatOnCollection = 0, @TradeRegisterNo = N'J08/6006/2021', @ShareCapital = 10000.00, @Address = N'Parc fotovoltaic, DJ103',
    @City = N'Ghimbav', @CitySirutaCode = 40223, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'507075', @DefaultPrecisionPolicyId = @Policy,
    @IncludeInConsolidation = 0, @IsActive = 1, @UserId = @U;
SELECT @Energie = Id FROM @R; DELETE FROM @R;

DECLARE @GrupVersion binary(8) = (SELECT RowVersion FROM core.CompanyGroup WHERE Id = @Grup);
INSERT INTO @R EXEC core.usp_CompanyGroup_Save @Id = @Grup, @Code = N'CARPATICA', @Name = N'Grupul Carpatica', @ParentCompanyId = @Holding,
    @IsActive = 1, @RowVersion = @GrupVersion, @UserId = @U;
DELETE FROM @R;
DECLARE @SubgrupVersion binary(8) = (SELECT RowVersion FROM core.CompanyGroup WHERE Id = @Subgrup);
INSERT INTO @R EXEC core.usp_CompanyGroup_Save @Id = @Subgrup, @Code = N'CARP-DIST', @Name = N'Subgrup Carpatica Distribuție', @ParentGroupId = @Grup,
    @ParentCompanyId = @Distributie, @IsActive = 1, @RowVersion = @SubgrupVersion, @UserId = @U;
DELETE FROM @R;

-- Participatiile (§3.2): peste 50% = filiala. Alpen Invest GmbH (Austria) e societate din afara grupului.
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Distributie, @HolderCompanyId = @Holding, @CapitalPercent = 100, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Retail, @HolderCompanyId = @Holding, @CapitalPercent = 70, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Retail, @ExternalHolderName = N'Alpen Invest GmbH', @ExternalHolderCountryCode = 'AT',
    @ExternalHolderFiscalCode = N'ATU12345678', @CapitalPercent = 30, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Energie, @HolderCompanyId = @Holding, @CapitalPercent = 50, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Logistic, @HolderCompanyId = @Distributie, @CapitalPercent = 60, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Logistic, @HolderCompanyId = @Retail, @CapitalPercent = 40, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyShareholding_Save @HeldCompanyId = @Soft, @HolderCompanyId = @Distributie, @CapitalPercent = 100, @UserId = @U;
DELETE FROM @R;

-- Sucursalele (CUI si ORC proprii) si punctele de lucru (§3.3), cu numarul de salariati din care rezulta statutul fiscal.
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Holding, @Code = N'PL-BIROU', @Name = N'PL Birou', @Address = N'Bd. Eroilor nr. 8',
    @City = N'Brașov', @CitySirutaCode = 40205, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'500007', @EmployeeCount = 8, @IsActive = 1, @UserId = @U;
SELECT @PlBirou = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Holding, @Code = N'PL-DEP-GH', @Name = N'PL Depozit Ghimbav', @Address = N'Str. Fabricii nr. 5',
    @City = N'Ghimbav', @CitySirutaCode = 40223, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'507075', @EmployeeCount = 0, @IsActive = 1, @UserId = @U;
SELECT @PlDepGhimbav = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Holding, @Code = N'SUC-SB', @Name = N'Sucursala Sibiu', @Address = N'Str. Nicolae Bălcescu nr. 12',
    @City = N'Sibiu', @CitySirutaCode = 143469, @CountyCode = N'SB', @CountryCode = 'RO', @PostalCode = N'550159', @BranchKind = 1,
    @FiscalCode = N'18020078', @TradeRegisterNo = N'J32/7007/2016', @IsActive = 1, @UserId = @U;
SELECT @SucSibiu = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Holding, @Code = N'PL-DEP-SB', @Name = N'PL Depozit Sibiu', @Address = N'Șoseaua Alba Iulia nr. 70',
    @City = N'Sibiu', @CitySirutaCode = 143469, @CountyCode = N'SB', @CountryCode = 'RO', @PostalCode = N'550052', @ParentBranchId = @SucSibiu,
    @EmployeeCount = 12, @IsActive = 1, @UserId = @U;
SELECT @PlDepSibiu = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Holding, @Code = N'PL-CIS', @Name = N'PL Cisnădie', @Address = N'Str. Cetății nr. 3',
    @City = N'Cisnădie', @CitySirutaCode = 143744, @CountyCode = N'SB', @CountryCode = 'RO', @PostalCode = N'555300', @ParentBranchId = @SucSibiu,
    @EmployeeCount = 2, @IsActive = 1, @UserId = @U;
SELECT @PlCisnadie = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Distributie, @Code = N'SUC-BV', @Name = N'Sucursala Brașov', @Address = N'Str. Lungă nr. 40',
    @City = N'Brașov', @CitySirutaCode = 40205, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'500058', @BranchKind = 1,
    @FiscalCode = N'18020086', @TradeRegisterNo = N'J08/8008/2017', @IsActive = 1, @UserId = @U;
SELECT @SucBrasov = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Distributie, @Code = N'PL-CODLEA', @Name = N'PL Codlea', @Address = N'Str. Lungă nr. 2',
    @City = N'Codlea', @CitySirutaCode = 40250, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'505100', @ParentBranchId = @SucBrasov,
    @EmployeeCount = 1, @IsActive = 1, @UserId = @U;
SELECT @PlCodlea = Id FROM @R; DELETE FROM @R;

-- Acelasi depozit din Ghimbav: punctul de lucru al Holding (fara salariati) si cel al Logistic (15 salariati).
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Logistic, @Code = N'PL-GH', @Name = N'PL Ghimbav', @Address = N'Str. Fabricii nr. 5',
    @City = N'Ghimbav', @CitySirutaCode = 40223, @CountyCode = N'BV', @CountryCode = 'RO', @PostalCode = N'507075', @EmployeeCount = 15, @IsActive = 1, @UserId = @U;
SELECT @PlGhimbav = Id FROM @R; DELETE FROM @R;

INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Retail, @Code = N'MAG-CENTRU', @Name = N'Magazin Centru', @Address = N'Str. Memorandumului nr. 20',
    @City = N'Cluj-Napoca', @CitySirutaCode = 54984, @CountyCode = N'CJ', @CountryCode = 'RO', @PostalCode = N'400114', @EmployeeCount = 6, @IsActive = 1, @UserId = @U;
SELECT @MagCentru = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Retail, @Code = N'MAG-FLOR', @Name = N'Magazin Florești', @Address = N'Str. Avram Iancu nr. 21',
    @City = N'Florești', @CitySirutaCode = 57715, @CountyCode = N'CJ', @CountryCode = 'RO', @PostalCode = N'407280', @EmployeeCount = 4, @IsActive = 1, @UserId = @U;
SELECT @MagFloresti = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Retail, @Code = N'MAG-S1A', @Name = N'Magazin Sector 1 A', @Address = N'Calea Victoriei nr. 100',
    @City = N'Sectorul 1', @CitySirutaCode = 179141, @CountyCode = N'B', @CountryCode = 'RO', @PostalCode = N'010071', @EmployeeCount = 9,
    @IsDesignatedSeat = 1, @IsActive = 1, @UserId = @U;
SELECT @MagS1A = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Retail, @Code = N'MAG-S1B', @Name = N'Magazin Sector 1 B', @Address = N'Bd. Aviatorilor nr. 30',
    @City = N'Sectorul 1', @CitySirutaCode = 179141, @CountyCode = N'B', @CountryCode = 'RO', @PostalCode = N'011853', @EmployeeCount = 3, @IsActive = 1, @UserId = @U;
SELECT @MagS1B = Id FROM @R; DELETE FROM @R;
INSERT INTO @R EXEC core.usp_Branch_Save @CompanyId = @Retail, @Code = N'MAG-S3', @Name = N'Magazin Sector 3', @Address = N'Bd. Unirii nr. 50',
    @City = N'Sectorul 3', @CitySirutaCode = 179169, @CountyCode = N'B', @CountryCode = 'RO', @PostalCode = N'030167', @EmployeeCount = 7, @IsActive = 1, @UserId = @U;
SELECT @MagS3 = Id FROM @R; DELETE FROM @R;

-- Locatii (1 birou, 2 depozit, 3 magazin, 4 fabrica, 5 santier, 6 punct de livrare): spatiile fizice folosite de Stocuri, POS si WMS.
-- Nu dubleaza punctele de lucru (care sunt entitatea juridica si fiscala): un punct de lucru poate avea mai multe locatii (Magazin
-- Centru, PL Ghimbav) sau niciuna (magazinele din Bucuresti si Floresti), iar o locatie poate sta direct sub firma (sediile, depozitul central).
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Holding, @Code = N'BIR-SED', @Name = N'Birouri sediu social', @LocationType = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Holding, @BranchId = @PlDepGhimbav, @Code = N'DEP-GH-B', @Name = N'Hala B (spațiu închiriat Logistic)', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Holding, @BranchId = @PlDepSibiu, @Code = N'DEP-SB-MP', @Name = N'Depozit materii prime', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Holding, @BranchId = @PlDepSibiu, @Code = N'DEP-SB-PF', @Name = N'Depozit produse finite', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Distributie, @Code = N'DEP-CENTRAL', @Name = N'Depozit central (la sediul social)', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Distributie, @BranchId = @SucBrasov, @Code = N'DEP-BV-TR', @Name = N'Depozit de tranzit', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Distributie, @BranchId = @PlCodlea, @Code = N'LIV-CODLEA', @Name = N'Rampă de livrare', @LocationType = 6, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Logistic, @BranchId = @PlGhimbav, @Code = N'DEP-GH-A', @Name = N'Hala A', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Logistic, @BranchId = @PlGhimbav, @Code = N'DEP-GH-RAMPA', @Name = N'Rampă de încărcare', @LocationType = 6, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Retail, @BranchId = @MagCentru, @Code = N'CTR-SALA', @Name = N'Sala de vânzare', @LocationType = 3, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Retail, @BranchId = @MagCentru, @Code = N'CTR-DEP', @Name = N'Depozitul magazinului', @LocationType = 2, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_Location_Save @CompanyId = @Energie, @Code = N'PARC-PV', @Name = N'Parc fotovoltaic', @LocationType = 4, @IsActive = 1, @UserId = @U;
DELETE FROM @R;

-- Conturi bancare (IBAN-uri valide mod 97, banci reale, conturi fictive)
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Distributie, @Iban = 'RO16BTRLRONCRT0123456701', @BankName = N'Banca Transilvania', @Currency = 'RON', @IsDefault = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Distributie, @Iban = 'RO09BTRLEURCRT0123456703', @BankName = N'Banca Transilvania', @Currency = 'EUR', @IsDefault = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Holding, @Iban = 'RO12INGBRONCRT0123456704', @BankName = N'ING Bank', @Currency = 'RON', @IsDefault = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Retail, @Iban = 'RO28BRDERONCRT0123456705', @BankName = N'BRD - Groupe Société Générale', @Currency = 'RON', @IsDefault = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Logistic, @Iban = 'RO17CECERONCRT0123456706', @BankName = N'CEC Bank', @Currency = 'RON', @IsDefault = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Soft, @Iban = 'RO79RNCBRONCRT0123456707', @BankName = N'Banca Comercială Română', @Currency = 'RON', @IsDefault = 1, @IsActive = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_CompanyBankAccount_Save @CompanyId = @Energie, @Iban = 'RO78BACXRONCRT0123456708', @BankName = N'UniCredit Bank', @Currency = 'RON', @IsDefault = 1, @IsActive = 1, @UserId = @U;
DELETE FROM @R;

-- Seriile 2026: setul complet pentru Carpatica Distributie (si pe Sucursala Brasov), plus seria de facturi a celorlalte firme.
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'CDS', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @BranchId = @SucBrasov, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'CDSBV', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @DocumentTypeCode = N'Sales.CreditNote', @Prefix = N'CDSST', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @DocumentTypeCode = N'Inventory.DeliveryNote', @Prefix = N'AV', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 0, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @DocumentTypeCode = N'Finance.Receipt', @Prefix = N'CH', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @DocumentTypeCode = N'Sales.Order', @Prefix = N'CC', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 0, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Distributie, @BranchId = @SucBrasov, @DocumentTypeCode = N'Inventory.GoodsReceipt', @Prefix = N'NIR', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 0, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Holding, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'CHO', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Logistic, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'CLG', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Soft, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'CSF', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Retail, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'CRT', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
INSERT INTO @R EXEC core.usp_NumberSeries_Save @CompanyId = @Energie, @DocumentTypeCode = N'Sales.Invoice', @Prefix = N'EVR', @Year = 2026, @NextNumber = 1, @Padding = 6, @IsFiscal = 1, @IsDefault = 1, @AutoRollover = 1, @UserId = @U;
DELETE FROM @R;

-- Un client cu limita de credit completata pe fisa partenerului inainte ca limita sa ramana numai in Vanzari (lista limitelor vechi, Vanzari > Clienti).
IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Code = N'LIMITA-VECHE')
    INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
    VALUES (N'LIMITA-VECHE', N'Cafe Unirii Limită Veche SRL', 1, N'18547290', 1, 0, 1, N'Piața Unirii 5', N'Cluj-Napoca', N'CJ', 'RO', 1, @U);
INSERT INTO core.PartnerCredit (PartnerId, CompanyId, CreditLimit, OverLimitAction, ModifiedAt, ModifiedBy)
SELECT Id, @Holding, 10000, 2, SYSUTCDATETIME(), @U FROM core.Partner WHERE Code = N'LIMITA-VECHE';

-- Administratorul lucreaza implicit pe firma-mama, unde tab-ul „Structura juridica” arata tot arborele.
UPDATE core.[User] SET LastCompanyId = @Holding WHERE UserName = N'administrator';

COMMIT;

SELECT (SELECT COUNT(*) FROM core.CompanyGroup) AS Grupuri, (SELECT COUNT(*) FROM core.Company) AS Firme,
       (SELECT COUNT(*) FROM core.Branch) AS SediiSecundare, (SELECT COUNT(*) FROM core.CompanyShareholding) AS Participatii,
       (SELECT COUNT(*) FROM core.Location) AS Locatii,
       (SELECT COUNT(*) FROM core.CompanyBankAccount) AS ConturiBancare, (SELECT COUNT(*) FROM core.NumberSeries) AS Serii;
