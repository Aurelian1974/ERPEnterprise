CREATE OR ALTER PROCEDURE fin.usp_OpenItem_Create
    @CompanyId          int,
    @PartnerId          int,
    @Role               tinyint,
    @Kind               tinyint,
    @SourceModule       varchar(20),
    @SourceDocumentType varchar(50),
    @SourceDocumentId   bigint,
    @SourceLineKey      nvarchar(50),
    @DocumentNo         nvarchar(50),
    @DocumentDate       date,
    @AccountingDate     date,
    @DueDate            date,
    @CurrencyCode       char(3),
    @ExchangeRate       decimal(19,6),
    @Amount             decimal(19,2),
    @AmountRon          decimal(19,2),
    @VatAmount          decimal(19,2),
    @VatAmountRon       decimal(19,2),
    @IsVatOnCollection  bit,
    @GlAccountCode      nvarchar(20) = NULL,
    @EInvoiceStatus     tinyint,
    @EInvoiceIndexNo    varchar(30) = NULL,
    @CostCenterId       int = NULL,
    @ProjectId          int = NULL,
    @ReversalOfId       bigint = NULL,
    @VatOnCollectionAmountRon decimal(19,2) = NULL,
    @SupplierDocNo      nvarchar(40) = NULL,
    @VatRates           fin.VatRateAmountList READONLY,
    @Schedules          fin.OpenItemScheduleList READONLY,
    @UserId             int
AS
BEGIN
    -- Partida deschisa a unui document (02.02, F3 3.1, 4.1, 4.2), idempotenta pe documentul sursa: a doua livrare intoarce partida existenta
    -- (Created = 0). Creeaza profilul financiar al partenerului la prima partida (3.2). Partenerul si moneda exista (51021); scadentele, daca
    -- exista, dau exact valoarea (51021). Intoarce partida si modul de alocare automata al partenerului. @SupplierDocNo: numarul scris de furnizor pe
    -- factura (R245), numai la facturile de furnizor. @VatRates: randurile de TVA amanate la incasare, pe tip de operatiune si cota, in sensul documentului
    -- (fin.OpenItemVat, F3 3.7; R207); gol la celelalte partide.
    -- Cifrele (SP-29): @Kind 3 = factura de avans, partida nemonetara (IsMonetary 0); alocarea automata lipsa = 2, facturile indicate, apoi FIFO.
    -- Partida e pe partenerul documentului; profilul (alocarea, blocarea la plata) e al celui efectiv (N5.6, SP-24). Intre unire si consumatorul
    -- Finantelor profilul poate fi inca pe un partener unit (R129): nu se creeaza alt profil daca grupul are unul, alocarea se ia de la profilul
    -- efectivului sau, daca nu il are, de la al celui unit, iar blocarea la plata a oricarui membru se aplica (ca dupa mutarea profilului).
    -- Cu mai multi uniti cu profil si efectivul fara profil, alocarea se ia de la cel cu Id-ul cel mai mic, nu neaparat de la profilul pe care
    -- consumatorul il va muta (primul procesat); nu exista momentul unirii dupa care sa se departajeze (revizuirea G70, acceptat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint, @Created bit = 0;
    DECLARE @EffectivePartnerId int = COALESCE((SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m
                                            JOIN core.Partner AS p ON p.Id = m.PartnerId AND p.MergedIntoId IS NULL), @PartnerId);
    SELECT @Id = Id FROM fin.OpenItem WITH (UPDLOCK, HOLDLOCK)
    WHERE SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND SourceLineKey = @SourceLineKey AND Role = @Role;

    IF @Id IS NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
            THROW 51021, N'Partenerul nu există.', 1;
        IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode)
            THROW 51021, N'Moneda nu există.', 1;
        IF EXISTS (SELECT 1 FROM @Schedules) AND (SELECT SUM(Amount) FROM @Schedules) <> @Amount
            THROW 51021, N'Scadențele nu dau valoarea documentului.', 1;

        INSERT INTO fin.OpenItem (CompanyId, PartnerId, Role, Kind, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineKey, DocumentNo,
            DocumentDate, AccountingDate, DueDate, CurrencyCode, ExchangeRate, Amount, AmountRon, OpenAmount, OpenAmountRon, CarryingRate, IsMonetary, VatAmount, VatAmountRon, IsVatOnCollection,
            VatOnCollectionAmountRon, GlAccountCode, EInvoiceStatus, EInvoiceIndexNo, CostCenterId, ProjectId, ReversalOfId, SupplierDocNo, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @Role, @Kind, @SourceModule, @SourceDocumentType, @SourceDocumentId, @SourceLineKey, @DocumentNo,
            @DocumentDate, @AccountingDate, @DueDate, @CurrencyCode, @ExchangeRate, @Amount, @AmountRon, @Amount, @AmountRon, @ExchangeRate, CASE WHEN @Kind = 3 THEN 0 ELSE 1 END, @VatAmount, @VatAmountRon, @IsVatOnCollection,
            @VatOnCollectionAmountRon, @GlAccountCode, @EInvoiceStatus, @EInvoiceIndexNo, @CostCenterId, @ProjectId, @ReversalOfId, @SupplierDocNo, @UserId);
        SET @Id = SCOPE_IDENTITY();
        SET @Created = 1;

        INSERT INTO fin.OpenItemSchedule (OpenItemId, DueDate, Amount, OpenAmount)
        SELECT @Id, s.DueDate, s.Amount, s.Amount FROM @Schedules AS s
        WHERE (SELECT COUNT(*) FROM @Schedules) > 1;

        INSERT INTO fin.OpenItemVat (OpenItemId, OperationTypeCode, VatRateCode, VatRatePercent, BaseRon, VatRon, VatOnCollectionRon)
        SELECT @Id, v.OperationTypeCode, v.VatRateCode, v.VatRatePercent, v.BaseRon, v.VatRon, v.VatOnCollectionRon FROM @VatRates AS v;

        INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, CreatedBy)
        SELECT @CompanyId, @EffectivePartnerId, @Role, @UserId
        WHERE NOT EXISTS (SELECT 1 FROM fin.PartnerFinanceProfile WITH (UPDLOCK, HOLDLOCK)
                          WHERE CompanyId = @CompanyId AND Role = @Role
                            AND PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@EffectivePartnerId) AS m));
    END

    SELECT o.Id, @Created AS Created, ISNULL(p.AutoAllocationMode, 2) AS AutoAllocationMode, CAST(ISNULL(b.IsPaymentBlocked, 0) AS bit) AS IsPartnerPaymentBlocked
    FROM fin.OpenItem AS o
    OUTER APPLY (SELECT TOP (1) f.AutoAllocationMode
                 FROM fin.PartnerFinanceProfile AS f
                 JOIN core.fn_PartnerMembers(@EffectivePartnerId) AS m ON m.PartnerId = f.PartnerId
                 WHERE f.CompanyId = o.CompanyId AND f.Role = o.Role
                 ORDER BY CASE WHEN f.PartnerId = @EffectivePartnerId THEN 0 ELSE 1 END, f.PartnerId) AS p
    OUTER APPLY (SELECT MAX(CAST(f.IsPaymentBlocked AS tinyint)) AS IsPaymentBlocked
                 FROM fin.PartnerFinanceProfile AS f
                 JOIN core.fn_PartnerMembers(@EffectivePartnerId) AS m ON m.PartnerId = f.PartnerId
                 WHERE f.CompanyId = o.CompanyId AND f.Role = o.Role) AS b
    WHERE o.Id = @Id;
END;
