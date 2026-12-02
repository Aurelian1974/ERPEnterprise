CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_Insert
    @CompanyId          int,
    @SpvIndexNo         nvarchar(40),
    @SupplierFiscalCode nvarchar(30) = NULL,
    @SupplierName       nvarchar(200) = NULL,
    @InvoiceNo          nvarchar(40),
    @IssueDate          date,
    @DueDate            date = NULL,
    @InvoiceTypeCode    char(3),
    @CurrencyCode       char(3),
    @NetAmount          decimal(19,4),
    @VatAmount          decimal(19,4),
    @TotalAmount        decimal(19,4),
    @OrderReference     nvarchar(60) = NULL,
    @DespatchReference  nvarchar(60) = NULL,
    @BillingReference   nvarchar(60) = NULL,
    @Xml                nvarchar(max),
    @Lines              nvarchar(max),
    @ActorId            int
AS
BEGIN
    -- Un element nou in inbox-ul e-Factura (02.04, A5 3.1, 4.1 pasul 1), idempotent pe index si firma: acelasi index intoarce elementul existent cu Duplicate = 1 (53402
    -- e tratat de apelant: tacut la job, aratat la incarcarea manuala). @Lines = JSON {LineNo, SellerItemCode, BuyerItemCode, Gtin, Name, UneceCode, Qty, UnitPrice,
    -- NetAmount, VatCategory, VatRatePct}. Intoarce Id-ul si Duplicate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Existing bigint = (SELECT Id FROM purch.EInvoiceInboxItem WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND SpvIndexNo = @SpvIndexNo);
    IF @Existing IS NOT NULL
    BEGIN
        SELECT @Existing AS Id, CAST(1 AS bit) AS Duplicate;
        RETURN;
    END;

    INSERT INTO purch.EInvoiceInboxItem (CompanyId, SpvIndexNo, SupplierFiscalCode, SupplierName, InvoiceNo, IssueDate, DueDate, InvoiceTypeCode, CurrencyCode, NetAmount,
        VatAmount, TotalAmount, OrderReference, DespatchReference, BillingReference, XmlContent, CreatedBy)
    VALUES (@CompanyId, @SpvIndexNo, @SupplierFiscalCode, LEFT(@SupplierName, 200), LEFT(@InvoiceNo, 40), @IssueDate, @DueDate, @InvoiceTypeCode, @CurrencyCode, @NetAmount,
        @VatAmount, @TotalAmount, LEFT(@OrderReference, 60), LEFT(@DespatchReference, 60), LEFT(@BillingReference, 60), @Xml, @ActorId);
    DECLARE @Id bigint = SCOPE_IDENTITY();

    INSERT INTO purch.EInvoiceInboxLine (ItemId, LineNumber, SellerItemCode, BuyerItemCode, Gtin, Name, UneceCode, Qty, UnitPrice, NetAmount, VatCategory, VatRatePct)
    SELECT @Id, [LineNo], LEFT(SellerItemCode, 100), LEFT(BuyerItemCode, 100), LEFT(Gtin, 20), LEFT(Name, 400), LEFT(UneceCode, 10), Qty, UnitPrice, NetAmount,
           LEFT(VatCategory, 4), VatRatePct
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, SellerItemCode nvarchar(200), BuyerItemCode nvarchar(200), Gtin nvarchar(40), Name nvarchar(800), UneceCode nvarchar(20),
        Qty decimal(19,6), UnitPrice decimal(19,6), NetAmount decimal(19,4), VatCategory varchar(10), VatRatePct decimal(9,4));

    SELECT @Id AS Id, CAST(0 AS bit) AS Duplicate;
END;
