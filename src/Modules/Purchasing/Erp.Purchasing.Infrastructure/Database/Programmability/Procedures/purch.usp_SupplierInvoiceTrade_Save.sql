CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceTrade_Save
    @CompanyId             int,
    @InvoiceId             bigint,
    @Incoterm              char(3)       = NULL,
    @IncotermPlace         nvarchar(100) = NULL,
    @TransportModeCode     char(1)       = NULL,
    @TransactionNatureCode varchar(3)    = NULL,
    @ContainerOrVehicleNo  nvarchar(40)  = NULL,
    @DispatchCountryCode   char(2)       = NULL,
    @SupplyDate            date          = NULL,
    @Lines                 purch.InvoiceLineTradeList READONLY,
    @UserId                int
AS
BEGIN
    -- Datele de comert exterior corectate pe ciorna facturii (02.04 A6 4.1.1): nomenclatoarele INS active si tarile din Nucleu (50021); liniile date
    -- se rescriu, celelalte raman.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice WHERE Id = @InvoiceId AND CompanyId = @CompanyId)
        THROW 50027, N'Factura nu există.', 1;

    IF (@Incoterm IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DeliveryTerm WHERE Code = @Incoterm AND IsActive = 1))
       OR (@TransportModeCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransportMode WHERE Code = @TransportModeCode AND IsActive = 1))
       OR (@TransactionNatureCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransactionNature WHERE Code = @TransactionNatureCode AND IsActive = 1))
       OR (@DispatchCountryCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = @DispatchCountryCode))
       OR EXISTS (SELECT 1 FROM @Lines AS x WHERE x.OriginCountryCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = x.OriginCountryCode))
       OR EXISTS (SELECT 1 FROM @Lines AS x WHERE NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS l WHERE l.Id = x.LineId AND l.InvoiceId = @InvoiceId))
        THROW 50021, N'Termenul de livrare, transportul, natura tranzacției, o țară sau o linie nu există.', 1;

    MERGE purch.SupplierInvoiceTrade AS target
    USING (SELECT @InvoiceId AS InvoiceId) AS source ON target.InvoiceId = source.InvoiceId
    WHEN MATCHED THEN UPDATE SET Incoterm = @Incoterm, IncotermPlace = @IncotermPlace, TransportModeCode = @TransportModeCode,
        TransactionNatureCode = @TransactionNatureCode, ContainerOrVehicleNo = @ContainerOrVehicleNo, DispatchCountryCode = @DispatchCountryCode,
        SupplyDate = @SupplyDate, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED THEN INSERT (InvoiceId, Incoterm, IncotermPlace, TransportModeCode, TransactionNatureCode, ContainerOrVehicleNo, DispatchCountryCode,
        SupplyDate, ModifiedAt, ModifiedBy)
        VALUES (@InvoiceId, @Incoterm, @IncotermPlace, @TransportModeCode, @TransactionNatureCode, @ContainerOrVehicleNo, @DispatchCountryCode, @SupplyDate,
        SYSUTCDATETIME(), @UserId);

    MERGE purch.SupplierInvoiceLineTrade AS target
    USING (SELECT l.InvoiceId, l.LineNumber, l.ItemVariantId, x.OriginCountryCode, x.CnCode, x.NetMassKg, x.SupplementaryQty
           FROM @Lines AS x JOIN purch.SupplierInvoiceLine AS l ON l.Id = x.LineId) AS source
    ON target.InvoiceId = source.InvoiceId AND target.LineNumber = source.LineNumber
    WHEN MATCHED THEN UPDATE SET ItemVariantId = source.ItemVariantId, OriginCountryCode = source.OriginCountryCode, CnCode = source.CnCode,
        NetMassKg = source.NetMassKg, SupplementaryQty = source.SupplementaryQty
    WHEN NOT MATCHED THEN INSERT (InvoiceId, LineNumber, ItemVariantId, OriginCountryCode, CnCode, NetMassKg, SupplementaryQty)
        VALUES (source.InvoiceId, source.LineNumber, source.ItemVariantId, source.OriginCountryCode, source.CnCode, source.NetMassKg, source.SupplementaryQty);
END;
