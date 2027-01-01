CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_Lookup
    @CompanyId    int,
    @FiscalCode   nvarchar(30) = NULL,
    @PartnerId    int = NULL,
    @InvoiceNo    nvarchar(40) = NULL,
    @DocKind      tinyint = 1
AS
BEGIN
    -- Cautarile inbox-ului (02.04, A5 4.1 pasii 2 si 5): partenerul dupa CUI (cu sau fara prefixul RO) si factura deja inregistrata a furnizorului cu aceeasi cheie de numar
    -- (fara facturile anulate, stornate si stornarile interne), a oricarui furnizor unit cu el: factura validata ramane pe cel unit (core.fn_PartnerMembers, NUCLEU §7,
    -- R313). Intoarce PartnerId si InvoiceId (NULL daca nu exista).
    -- Cifrele (SP-29): DocKind 1 = factura, 3 = nota de credit; SupplierInvoice.[Status] 4 = stornata, 9 = anulata; IsInternalReversal 0 = nu e stornare interna.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Partner int = @PartnerId;
    IF @Partner IS NULL AND @FiscalCode IS NOT NULL
        SET @Partner = (SELECT TOP (1) Id FROM core.Partner WHERE FiscalCode IN (@FiscalCode, N'RO' + @FiscalCode) ORDER BY IsActive DESC, Id);

    DECLARE @Key nvarchar(40) = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(@InvoiceNo, N' ', N''), N'-', N''), N'/', N''), N'.', N''));
    SELECT @Partner AS PartnerId,
           (SELECT TOP (1) Id FROM purch.SupplierInvoice
            WHERE CompanyId = @CompanyId AND PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@Partner) AS m) AND SupplierDocKey = @Key AND DocKind = @DocKind
              AND [Status] NOT IN (4, 9) AND IsInternalReversal = 0
            ORDER BY Id DESC) AS InvoiceId;
END;
