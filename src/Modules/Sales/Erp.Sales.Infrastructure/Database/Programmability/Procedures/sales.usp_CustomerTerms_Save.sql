CREATE OR ALTER PROCEDURE sales.usp_CustomerTerms_Save
    @CompanyId                        int,
    @PartnerId                        int,
    @CustomerGroupId                  int,
    @SalesChannelId                   int = NULL,
    @CurrencyCode                     char(3),
    @PaymentTermDays                  smallint = NULL,
    @PaymentMethodId                  int = NULL,
    @CreditLimitAmount                decimal(19,4) = NULL,
    @CreditCheckMode                  tinyint = NULL,
    @OverdueBlockDays                 smallint = NULL,
    @CashOnly                         bit,
    @PayerPartnerId                   int = NULL,
    @SalesAgentId                     int = NULL,
    @SalesZoneId                      int = NULL,
    @ShippingMethodId                 int = NULL,
    @DefaultWarehouseId               int = NULL,
    @InvoiceGrouping                  tinyint,
    @RequiresCustomerOrderRef         bit,
    @RequiresCustomerItemCodes        bit,
    @PrintCustomerNames               bit,
    @PrintValuesOnDeliveryNote        bit,
    @AllowPartialDelivery             bit,
    @ReservationPriority              tinyint,
    @RequiredAdvancePct               decimal(9,4) = NULL,
    @ConsignmentReportFrequency       tinyint = NULL,
    @Incoterm                         char(3) = NULL,
    @IncotermPlace                    nvarchar(100) = NULL,
    @TransportModeCode                char(1) = NULL,
    @TransactionNatureCode            varchar(3) = NULL,
    @DefaultQuoteTransactionTypeId    int = NULL,
    @DefaultOrderTransactionTypeId    int = NULL,
    @DefaultDeliveryTransactionTypeId int = NULL,
    @DefaultInvoiceTransactionTypeId  int = NULL,
    @EmailOnValidation                bit = NULL,
    @InvoiceEmail                     nvarchar(200) = NULL,
    @IsBlocked                        bit,
    @BlockReason                      nvarchar(300) = NULL,
    @Notes                            nvarchar(1000) = NULL,
    @InvoiceSplitDays                 varchar(20) = NULL,
    @PaymentScheduleTemplateId        int = NULL,
    @RowVersion                       binary(8) = NULL,
    @Today                            date,
    @ActorId                          int
AS
BEGIN
    -- Conditiile clientului in firma (02.03, V1 3.4). RowVersion NULL = prima salvare (daca randul exista deja: 52017); altfel versiunea curenta (52017).
    -- Partenerul are rolul de client (52001); grupa, canalul, modul de livrare, moneda, modalitatea de plata, zona, agentul, nomenclatoarele INS si
    -- tranzactiile exista si sunt active (52018); platitorul e alt client, fara platitor propriu, iar clientul nu e platitor pentru altii (52008);
    -- blocarea cere motiv (52013). Agentul principal e scurtatura pentru randul principal din portofoliu: schimbarea lui inchide randul vechi in ziua
    -- dinainte si deschide unul nou de azi (V1 3.7).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @IsCustomer bit = (SELECT IsCustomer FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsCustomer IS NULL
        THROW 52018, N'Clientul nu există sau este inactiv.', 1;
    IF @IsCustomer = 0
        THROW 52001, N'Partenerul nu are rolul de client.', 1;

    DECLARE @OldGroupId int = (SELECT CustomerGroupId FROM sales.CustomerTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId);
    IF NOT EXISTS (SELECT 1 FROM sales.CustomerGroup WHERE Id = @CustomerGroupId AND (IsActive = 1 OR Id = @OldGroupId))
        THROW 52018, N'Grupa comercială nu există sau este inactivă.', 1;

    IF (@SalesChannelId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesChannel WHERE Id = @SalesChannelId AND IsActive = 1))
       OR (@ShippingMethodId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.ShippingMethod WHERE Id = @ShippingMethodId AND IsActive = 1))
       OR (@PaymentMethodId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PaymentMethod WHERE Id = @PaymentMethodId AND IsActive = 1))
       OR NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 52018, N'Canalul, modul de livrare, modalitatea de plată sau moneda nu există sau sunt inactive.', 1;

    IF (@SalesZoneId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesZone WHERE Id = @SalesZoneId AND CompanyId = @CompanyId AND IsActive = 1))
        THROW 52018, N'Zona nu există în firmă sau este inactivă.', 1;

    IF (@Incoterm IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DeliveryTerm WHERE Code = @Incoterm AND IsActive = 1))
       OR (@TransportModeCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransportMode WHERE Code = @TransportModeCode AND IsActive = 1))
       OR (@TransactionNatureCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransactionNature WHERE Code = @TransactionNatureCode AND IsActive = 1))
        THROW 52018, N'Termenul de livrare, natura tranzacției sau modul de transport nu există în nomenclatoarele INS active.', 1;

    IF EXISTS (SELECT 1 FROM (VALUES (@DefaultQuoteTransactionTypeId, 'Sales.Quote'), (@DefaultOrderTransactionTypeId, 'Sales.Order'),
                                     (@DefaultDeliveryTransactionTypeId, 'Sales.DeliveryNote'), (@DefaultInvoiceTransactionTypeId, 'Sales.Invoice')) AS v (Id, DocumentType)
               WHERE v.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransactionType AS t WHERE t.Id = v.Id AND t.IsActive = 1
                                                        AND t.DocumentType = v.DocumentType AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)))
        THROW 52018, N'O tranzacție aleasă nu există, este inactivă, aparține altei firme sau nu este pentru tipul ei de document.', 1;

    IF @PayerPartnerId IS NOT NULL
       AND (@PayerPartnerId = @PartnerId
            OR NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PayerPartnerId AND IsActive = 1 AND IsCustomer = 1)
            OR EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE CompanyId = @CompanyId AND PartnerId = @PayerPartnerId AND PayerPartnerId IS NOT NULL)
            OR EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE CompanyId = @CompanyId AND PayerPartnerId = @PartnerId))
        THROW 52008, N'Plătitorul trebuie să fie alt client, fără plătitor desemnat; un client plătitor pentru alții nu primește el însuși plătitor.', 1;

    -- Sablonul de scadente (V5 3.8, V5.5): unul livrat sau al firmei, activ (cel deja ales ramane valabil si dezactivat) (52571).
    IF @PaymentScheduleTemplateId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM sales.PaymentScheduleTemplate AS t WHERE t.Id = @PaymentScheduleTemplateId AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)
                         AND (t.IsActive = 1 OR EXISTS (SELECT 1 FROM sales.CustomerTerms AS c WHERE c.CompanyId = @CompanyId AND c.PartnerId = @PartnerId
                                                           AND c.PaymentScheduleTemplateId = t.Id)))
        THROW 52571, N'Șablonul de scadențe nu există în firmă sau este inactiv.', 1;

    IF @IsBlocked = 1 AND NULLIF(LTRIM(RTRIM(@BlockReason)), N'') IS NULL
        THROW 52013, N'Motivul blocării este obligatoriu.', 1;
    IF @IsBlocked = 0
        SET @BlockReason = NULL;

    BEGIN TRANSACTION;

    DECLARE @Id int = (SELECT Id FROM sales.CustomerTerms WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId);

    IF @Id IS NULL
    BEGIN
        IF @RowVersion IS NOT NULL
            THROW 52017, N'Condițiile clientului au fost șterse sau mutate; reîncărcați datele.', 1;

        INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, SalesChannelId, CurrencyCode, PaymentTermDays, PaymentMethodId, CreditLimitAmount,
            CreditCheckMode, OverdueBlockDays, CashOnly, PayerPartnerId, SalesZoneId, ShippingMethodId, DefaultWarehouseId, InvoiceGrouping,
            RequiresCustomerOrderRef, RequiresCustomerItemCodes, PrintCustomerNames, PrintValuesOnDeliveryNote, AllowPartialDelivery, ReservationPriority,
            RequiredAdvancePct, ConsignmentReportFrequency, Incoterm, IncotermPlace, TransportModeCode, TransactionNatureCode, DefaultQuoteTransactionTypeId,
            DefaultOrderTransactionTypeId, DefaultDeliveryTransactionTypeId, DefaultInvoiceTransactionTypeId, EmailOnValidation, InvoiceEmail, IsBlocked,
            BlockReason, Notes, InvoiceSplitDays, PaymentScheduleTemplateId, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @CustomerGroupId, @SalesChannelId, @CurrencyCode, @PaymentTermDays, @PaymentMethodId, @CreditLimitAmount,
            @CreditCheckMode, @OverdueBlockDays, @CashOnly, @PayerPartnerId, @SalesZoneId, @ShippingMethodId, @DefaultWarehouseId, @InvoiceGrouping,
            @RequiresCustomerOrderRef, @RequiresCustomerItemCodes, @PrintCustomerNames, @PrintValuesOnDeliveryNote, @AllowPartialDelivery, @ReservationPriority,
            @RequiredAdvancePct, @ConsignmentReportFrequency, @Incoterm, @IncotermPlace, @TransportModeCode, @TransactionNatureCode, @DefaultQuoteTransactionTypeId,
            @DefaultOrderTransactionTypeId, @DefaultDeliveryTransactionTypeId, @DefaultInvoiceTransactionTypeId, @EmailOnValidation, @InvoiceEmail, @IsBlocked,
            @BlockReason, @Notes, NULLIF(LTRIM(RTRIM(@InvoiceSplitDays)), ''), @PaymentScheduleTemplateId, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.CustomerTerms
        SET CustomerGroupId = @CustomerGroupId, SalesChannelId = @SalesChannelId, CurrencyCode = @CurrencyCode, PaymentTermDays = @PaymentTermDays,
            PaymentMethodId = @PaymentMethodId, CreditLimitAmount = @CreditLimitAmount, CreditCheckMode = @CreditCheckMode, OverdueBlockDays = @OverdueBlockDays,
            CashOnly = @CashOnly, PayerPartnerId = @PayerPartnerId, SalesZoneId = @SalesZoneId, ShippingMethodId = @ShippingMethodId,
            DefaultWarehouseId = @DefaultWarehouseId, InvoiceGrouping = @InvoiceGrouping, RequiresCustomerOrderRef = @RequiresCustomerOrderRef,
            RequiresCustomerItemCodes = @RequiresCustomerItemCodes, PrintCustomerNames = @PrintCustomerNames, PrintValuesOnDeliveryNote = @PrintValuesOnDeliveryNote,
            AllowPartialDelivery = @AllowPartialDelivery, ReservationPriority = @ReservationPriority, RequiredAdvancePct = @RequiredAdvancePct,
            ConsignmentReportFrequency = @ConsignmentReportFrequency, Incoterm = @Incoterm, IncotermPlace = @IncotermPlace, TransportModeCode = @TransportModeCode,
            TransactionNatureCode = @TransactionNatureCode, DefaultQuoteTransactionTypeId = @DefaultQuoteTransactionTypeId,
            DefaultOrderTransactionTypeId = @DefaultOrderTransactionTypeId, DefaultDeliveryTransactionTypeId = @DefaultDeliveryTransactionTypeId,
            DefaultInvoiceTransactionTypeId = @DefaultInvoiceTransactionTypeId, EmailOnValidation = @EmailOnValidation, InvoiceEmail = @InvoiceEmail,
            IsBlocked = @IsBlocked, BlockReason = @BlockReason, Notes = @Notes,
            InvoiceSplitDays = NULLIF(LTRIM(RTRIM(@InvoiceSplitDays)), ''), PaymentScheduleTemplateId = @PaymentScheduleTemplateId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Condițiile au fost modificate de alt utilizator; reîncărcați datele.', 1;
    END;

    -- Agentul principal: randul principal al clientului valabil azi.
    DECLARE @PortfolioId int, @PortfolioAgentId int, @PortfolioFrom date;
    SELECT TOP (1) @PortfolioId = Id, @PortfolioAgentId = AgentId, @PortfolioFrom = ValidFrom
    FROM sales.AgentPortfolio WITH (UPDLOCK, HOLDLOCK)
    WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsPrimary = 1 AND ValidFrom <= @Today AND (ValidTo IS NULL OR ValidTo >= @Today)
    ORDER BY ValidFrom DESC;

    IF (@PortfolioAgentId IS NULL AND @SalesAgentId IS NOT NULL) OR (@PortfolioAgentId IS NOT NULL AND (@SalesAgentId IS NULL OR @SalesAgentId <> @PortfolioAgentId))
    BEGIN
        IF @SalesAgentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @SalesAgentId AND CompanyId = @CompanyId AND IsActive = 1)
            THROW 52018, N'Agentul nu există în firmă sau este inactiv.', 1;

        -- Un principal care incepe dupa azi ar ramane suprapus cu randul nou.
        IF @SalesAgentId IS NOT NULL AND EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsPrimary = 1
                                                   AND ValidFrom > @Today)
            THROW 52010, N'Clientul are deja un agent principal programat; schimbați-l din portofoliu.', 1;

        IF @PortfolioId IS NOT NULL AND @PortfolioFrom = @Today
        BEGIN
            IF @SalesAgentId IS NULL
                UPDATE sales.AgentPortfolio SET IsPrimary = 0, ValidTo = @Today, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @PortfolioId;
            ELSE
                UPDATE sales.AgentPortfolio SET AgentId = @SalesAgentId, SubstituteAgentId = NULL, SubstituteFrom = NULL, SubstituteTo = NULL,
                    ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @PortfolioId;
        END
        ELSE
        BEGIN
            IF @PortfolioId IS NOT NULL
                UPDATE sales.AgentPortfolio SET ValidTo = DATEADD(day, -1, @Today), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @PortfolioId;
            IF @SalesAgentId IS NOT NULL
                INSERT INTO sales.AgentPortfolio (CompanyId, AgentId, PartnerId, IsPrimary, ValidFrom, CreatedBy)
                VALUES (@CompanyId, @SalesAgentId, @PartnerId, 1, @Today, @ActorId);
        END;
    END;

    EXEC sales.usp_AgentPortfolio_SyncTerms @CompanyId = @CompanyId, @PartnerId = @PartnerId, @Today = @Today, @ActorId = @ActorId;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.CustomerTerms WHERE Id = @Id;
END;
