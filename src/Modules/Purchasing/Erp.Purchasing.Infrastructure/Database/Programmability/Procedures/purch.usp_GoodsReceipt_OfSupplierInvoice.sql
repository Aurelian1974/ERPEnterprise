CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_OfSupplierInvoice
    @CompanyId     int,
    @PartnerId     int,
    @SupplierDocNo nvarchar(40),
    @DocumentDate  date
AS
BEGIN
    -- NIR-ul care are ca document factura data a furnizorului (02.04, A5 4.3, R313): marfa ei e deja receptionata sau in receptie, deci factura nu o mai receptioneaza inca
    -- o data. Numarul se compara normalizat, ca la dublura facturii (53401), in anul documentului. NIR-ul fara data documentului opreste factura oricand a fost receptionat:
    -- anul documentului lui nu se stie, iar ziua receptiei poate fi in alt an decat factura.
    -- Cifrele: SupplierDocKind 2 = factura, 3 = fara document (dar cu numarul scris); 1 = aviz nu se ia, numarul lui poate fi acelasi, fara sa fie acelasi document; [Status] 1 = ciorna, 2 = in numarare, 3 = validat
    -- (4 = stornat si 9 = anulat nu mai tin marfa); IsReversal 1 = NIR de stornare. Intoarce cel mult un rand: Id, Number (NULL la ciorna), intai NIR-ul validat.
    -- NIR-ul validat ramane pe furnizorul unit cu altul (purch.usp_Partner_Merge), deci se cauta la tot grupul furnizorului (core.fn_PartnerMembers, NUCLEU §7).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Key nvarchar(40) = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(@SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N''));
    DECLARE @From date = DATEFROMPARTS(YEAR(@DocumentDate), 1, 1);
    DECLARE @To date = DATEADD(YEAR, 1, @From);
    DECLARE @Members TABLE (PartnerId int PRIMARY KEY);
    INSERT INTO @Members (PartnerId) SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId);

    SELECT TOP (1) r.Id, r.Number
    FROM @Members AS m
    JOIN purch.GoodsReceipt AS r ON r.CompanyId = @CompanyId AND r.PartnerId = m.PartnerId
    WHERE r.SupplierDocKind IN (2, 3) AND r.SupplierDocKey = @Key AND r.[Status] IN (1, 2, 3) AND r.IsReversal = 0
      AND (r.SupplierDocDate IS NULL OR (r.SupplierDocDate >= @From AND r.SupplierDocDate < @To))
    ORDER BY r.[Status] DESC, r.Id;
END;
