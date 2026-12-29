CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_Save
    @Id                  bigint = NULL,
    @CompanyId           int,
    @TransactionTypeId   int,
    @PartnerId           int,
    @Mrn                 varchar(18),
    @DeclarationDate     date,
    @CustomsOfficeCode   varchar(10) = NULL,
    @BrokerPartnerId     int = NULL,
    @DispatchCountryCode char(2) = NULL,
    @OriginCountryCode   char(2) = NULL,
    @PreferenceCode      varchar(3),
    @ProofOfOriginType   nvarchar(20) = NULL,
    @ProofOfOriginNo     nvarchar(40) = NULL,
    @CustomsCurrencyCode char(3),
    @CustomsExchangeRate decimal(19,8),
    @CustomsRegime       varchar(4),
    @VatPaymentMode      tinyint,
    @Notes               nvarchar(500) = NULL,
    @Lines               nvarchar(max),
    @RowVersion          binary(8) = NULL,
    @UserId              int
AS
BEGIN
    -- Ciorna DVI-ului (02.04 A6 3.1, 4.2): antetul cu totalurile din linii, liniile rescrise si sursele lor (liniile facturii de import). MRN unic pe firma
    -- intre DVI-urile active (53651): cel stornat il elibereaza, pentru rectificativa (4.7, R211); o linie de factura e acoperita de cel mult un DVI activ (53653);
    -- versiune diferita: 53014 (ca la celelalte documente). Status: 1 = ciorna, 3 = validat (active), 4 = stornat, 9 = anulat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @L TABLE (ItemNo smallint PRIMARY KEY, NcCode varchar(10), OriginCountryCode char(2), PreferenceCode varchar(3), ProofOfOriginType nvarchar(20),
        ProofOfOriginNo nvarchar(40), NetMassKg decimal(19,6), SupplementaryQty decimal(19,6), InvoiceValueCurrency decimal(19,4), CustomsValueRon decimal(19,4),
        ProposedDutyRatePct decimal(9,4), ProposedDutyRon decimal(19,4), ProposedAdditionalRon decimal(19,4), ProposedVatRon decimal(19,4), DutyRatePct decimal(9,4),
        DutyRon decimal(19,4), AdditionalDutyRatePct decimal(9,4), AdditionalDutyRon decimal(19,4), ExciseRon decimal(19,4), OtherTaxesRon decimal(19,4),
        VatBaseRon decimal(19,4), VatRatePct decimal(9,4), VatRon decimal(19,4), InvoiceLineIds nvarchar(max));
    INSERT INTO @L
    SELECT * FROM OPENJSON(@Lines) WITH (ItemNo smallint, NcCode varchar(10), OriginCountryCode char(2), PreferenceCode varchar(3), ProofOfOriginType nvarchar(20),
        ProofOfOriginNo nvarchar(40), NetMassKg decimal(19,6), SupplementaryQty decimal(19,6), InvoiceValueCurrency decimal(19,4), CustomsValueRon decimal(19,4),
        ProposedDutyRatePct decimal(9,4), ProposedDutyRon decimal(19,4), ProposedAdditionalRon decimal(19,4), ProposedVatRon decimal(19,4), DutyRatePct decimal(9,4),
        DutyRon decimal(19,4), AdditionalDutyRatePct decimal(9,4), AdditionalDutyRon decimal(19,4), ExciseRon decimal(19,4), OtherTaxesRon decimal(19,4),
        VatBaseRon decimal(19,4), VatRatePct decimal(9,4), VatRon decimal(19,4), InvoiceLineIds nvarchar(max) AS JSON);

    DECLARE @S TABLE (ItemNo smallint, InvoiceLineId bigint, PRIMARY KEY (ItemNo, InvoiceLineId));
    INSERT INTO @S SELECT DISTINCT l.ItemNo, CAST(j.[value] AS bigint) FROM @L AS l CROSS APPLY OPENJSON(l.InvoiceLineIds) AS j;

    IF EXISTS (SELECT 1 FROM @S AS s
               LEFT JOIN purch.SupplierInvoiceLine AS il ON il.Id = s.InvoiceLineId
               LEFT JOIN purch.SupplierInvoice AS i ON i.Id = il.InvoiceId AND i.CompanyId = @CompanyId AND i.PartnerId = @PartnerId
               WHERE i.Id IS NULL)
        THROW 50021, N'O linie de factură a DVI-ului nu există sau e a altui furnizor.', 1;

    IF EXISTS (SELECT 1 FROM purch.ImportCustomsDeclaration WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND Mrn = @Mrn AND [Status] IN (1, 3) AND ReversalOfId IS NULL AND (@Id IS NULL OR Id <> @Id))
        THROW 53651, N'MRN-ul este deja înregistrat pe alt DVI.', 1;

    IF EXISTS (SELECT 1 FROM @S AS s
               JOIN purch.ImportCustomsDeclarationSource AS x WITH (UPDLOCK, HOLDLOCK) ON x.InvoiceLineId = s.InvoiceLineId
               JOIN purch.ImportCustomsDeclaration AS d ON d.Id = x.DeclarationId AND d.[Status] IN (1, 3)
               WHERE @Id IS NULL OR d.Id <> @Id)
        THROW 53653, N'O linie a facturii este deja acoperită de alt DVI activ.', 1;

    BEGIN TRANSACTION;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.ImportCustomsDeclaration (CompanyId, TransactionTypeId, PartnerId, Mrn, DeclarationDate, CustomsOfficeCode, BrokerPartnerId, DispatchCountryCode,
            OriginCountryCode, PreferenceCode, ProofOfOriginType, ProofOfOriginNo, CustomsCurrencyCode, CustomsExchangeRate, CustomsRegime, VatPaymentMode, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @PartnerId, @Mrn, @DeclarationDate, @CustomsOfficeCode, @BrokerPartnerId, @DispatchCountryCode, @OriginCountryCode,
            @PreferenceCode, @ProofOfOriginType, @ProofOfOriginNo, @CustomsCurrencyCode, @CustomsExchangeRate, @CustomsRegime, @VatPaymentMode, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE purch.ImportCustomsDeclaration
        SET Mrn = @Mrn, DeclarationDate = @DeclarationDate, CustomsOfficeCode = @CustomsOfficeCode, BrokerPartnerId = @BrokerPartnerId,
            DispatchCountryCode = @DispatchCountryCode, OriginCountryCode = @OriginCountryCode, PreferenceCode = @PreferenceCode, ProofOfOriginType = @ProofOfOriginType,
            ProofOfOriginNo = @ProofOfOriginNo, CustomsExchangeRate = @CustomsExchangeRate, CustomsRegime = @CustomsRegime, VatPaymentMode = @VatPaymentMode,
            Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] = 1 AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 53014, N'DVI-ul a fost modificat de alt utilizator sau nu mai e în ciornă; reîncărcați datele.', 1;

        DELETE FROM purch.ImportCustomsDeclarationSource WHERE DeclarationId = @Id;
        DELETE FROM purch.ImportCustomsDeclarationLine WHERE DeclarationId = @Id;
    END;

    INSERT INTO purch.ImportCustomsDeclarationLine (DeclarationId, ItemNo, NcCode, OriginCountryCode, PreferenceCode, ProofOfOriginType, ProofOfOriginNo, NetMassKg,
        SupplementaryQty, InvoiceValueCurrency, CustomsValueRon, ProposedDutyRatePct, ProposedDutyRon, ProposedAdditionalRon, ProposedVatRon, DutyRatePct, DutyRon,
        AdditionalDutyRatePct, AdditionalDutyRon, ExciseRon, OtherTaxesRon, VatBaseRon, VatRatePct, VatRon)
    SELECT @Id, ItemNo, NcCode, OriginCountryCode, ISNULL(PreferenceCode, '100'), ProofOfOriginType, ProofOfOriginNo, ISNULL(NetMassKg, 0), SupplementaryQty,
           InvoiceValueCurrency, CustomsValueRon, ProposedDutyRatePct, ProposedDutyRon, ProposedAdditionalRon, ProposedVatRon, DutyRatePct, DutyRon,
           AdditionalDutyRatePct, AdditionalDutyRon, ExciseRon, OtherTaxesRon, VatBaseRon, VatRatePct, VatRon
    FROM @L;

    INSERT INTO purch.ImportCustomsDeclarationSource (DeclarationId, LineId, InvoiceId, InvoiceLineId)
    SELECT @Id, dl.Id, il.InvoiceId, s.InvoiceLineId
    FROM @S AS s
    JOIN purch.ImportCustomsDeclarationLine AS dl ON dl.DeclarationId = @Id AND dl.ItemNo = s.ItemNo
    JOIN purch.SupplierInvoiceLine AS il ON il.Id = s.InvoiceLineId;

    UPDATE d SET CustomsValueRon = t.CustomsValueRon, DutyRon = t.DutyRon, ExciseRon = t.ExciseRon, OtherTaxesRon = t.OtherTaxesRon, VatBaseRon = t.VatBaseRon,
                 VatRon = t.VatRon
    FROM purch.ImportCustomsDeclaration AS d
    CROSS APPLY (SELECT SUM(CustomsValueRon) AS CustomsValueRon, SUM(DutyRon + AdditionalDutyRon) AS DutyRon, SUM(ExciseRon) AS ExciseRon,
                        SUM(OtherTaxesRon) AS OtherTaxesRon, SUM(VatBaseRon) AS VatBaseRon, SUM(VatRon) AS VatRon
                 FROM purch.ImportCustomsDeclarationLine WHERE DeclarationId = d.Id) AS t
    WHERE d.Id = @Id;

    COMMIT;

    SELECT Id, RowVersion FROM purch.ImportCustomsDeclaration WHERE Id = @Id;
END;
