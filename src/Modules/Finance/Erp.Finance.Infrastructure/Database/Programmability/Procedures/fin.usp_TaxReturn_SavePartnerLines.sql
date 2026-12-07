CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_SavePartnerLines
    @CompanyId  int,
    @Id         int,
    @Lines      nvarchar(max),
    @Series     nvarchar(max) = NULL
AS
BEGIN
    -- Liniile pe partener ale unei declaratii informative (C4 4.2), rescrise la fiecare calcul, si seriile facturilor emise (D394, C4.4b).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM fin.TaxReturn WHERE Id = @Id AND CompanyId = @CompanyId AND Status < 4)
        THROW 51947, N'Declarația e depusă; o corecție se face prin rectificativă.', 1;
    BEGIN TRANSACTION;
    DELETE FROM fin.TaxReturnPartnerLine WHERE ReturnId = @Id;
    DELETE FROM fin.TaxReturnInvoiceSeries WHERE ReturnId = @Id;
    INSERT INTO fin.TaxReturnInvoiceSeries (ReturnId, Series, FirstNumber, LastNumber, Issued, Cancelled, CancelledNumbers, Missing, MissingNumbers)
    SELECT @Id, Series, FirstNumber, LastNumber, Issued, Cancelled, CancelledNumbers, Missing, MissingNumbers
    FROM OPENJSON(ISNULL(@Series, N'[]')) WITH (Series nvarchar(30) '$.series', FirstNumber bigint '$.firstNumber', LastNumber bigint '$.lastNumber',
        Issued int '$.issued', Cancelled int '$.cancelled', CancelledNumbers nvarchar(1000) '$.cancelledNumbers', Missing int '$.missing',
        MissingNumbers nvarchar(1000) '$.missingNumbers');
    INSERT INTO fin.TaxReturnPartnerLine (ReturnId, Section, PartnerId, PartnerFiscalCode, PartnerCountryCode, PartnerName, VatRatePercent, Documents, BaseRon,
        VatRon, Issue, PartnerKind, CorrectionPeriod)
    SELECT @Id, Section, PartnerId, PartnerFiscalCode, PartnerCountryCode, PartnerName, VatRatePercent, Documents, BaseRon, VatRon, Issue, ISNULL(PartnerKind, 1),
        CorrectionPeriod
    FROM OPENJSON(@Lines) WITH (Section varchar(5) '$.section', PartnerId int '$.partnerId', PartnerFiscalCode nvarchar(30) '$.partnerFiscalCode',
        PartnerCountryCode char(2) '$.partnerCountryCode', PartnerName nvarchar(200) '$.partnerName', VatRatePercent decimal(5,2) '$.vatRatePercent',
        Documents int '$.documents', BaseRon decimal(19,2) '$.baseRon', VatRon decimal(19,2) '$.vatRon', Issue nvarchar(200) '$.issue',
        PartnerKind tinyint '$.partnerKind', CorrectionPeriod char(7) '$.correctionPeriod');
    COMMIT;
END;
