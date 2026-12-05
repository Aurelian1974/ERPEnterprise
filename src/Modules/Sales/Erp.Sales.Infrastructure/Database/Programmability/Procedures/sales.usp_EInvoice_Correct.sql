CREATE OR ALTER PROCEDURE sales.usp_EInvoice_Correct
    @CompanyId      int,
    @InvoiceId      bigint,
    @BuyerReference nvarchar(100) = NULL,
    @Lines          nvarchar(max) = NULL,
    @RowVersion     binary(8),
    @UserId         int
AS
BEGIN
    -- Corectia datelor nefiscale dupa respingere (02.03, V5 3.7): referinta cumparatorului si codul articolului la client pe linii (JSON [{LineId,
    -- CustomerItemCode}]). Valorile, cantitatile si cotele nu se schimba aici (52550 e verificat in aplicatie). Doar pe factura respinsa, cu eroare sau
    -- intarziata; cea validata de ANAF nu se corecteaza (52551). Intoarce RowVersion-ul nou.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @EStatus tinyint, @Version binary(8);
    SELECT @EStatus = EInvoiceStatus, @Version = RowVersion FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @InvoiceId AND CompanyId = @CompanyId AND Number IS NOT NULL;
    IF @EStatus IS NULL
        THROW 52020, N'Factura nu există în firmă sau nu este validată.', 1;
    IF @Version <> @RowVersion
        THROW 52017, N'Factura a fost modificată între timp.', 1;
    IF @EStatus = 3
        THROW 52551, N'Factura este deja validată de ANAF; nu se mai corectează.', 1;
    IF @EStatus NOT IN (4, 5, 6)
        THROW 52550, N'Datele e-Factura se corectează doar după respingere sau eroare.', 1;

    DECLARE @Changes TABLE (LineId bigint NOT NULL PRIMARY KEY, CustomerItemCode nvarchar(50) NULL);
    INSERT INTO @Changes (LineId, CustomerItemCode)
    SELECT j.LineId, NULLIF(LTRIM(RTRIM(j.CustomerItemCode)), N'')
    FROM OPENJSON(ISNULL(@Lines, N'[]')) WITH (LineId bigint '$.LineId', CustomerItemCode nvarchar(50) '$.CustomerItemCode') AS j;
    IF EXISTS (SELECT 1 FROM @Changes AS c WHERE NOT EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS l WHERE l.Id = c.LineId AND l.InvoiceId = @InvoiceId))
        THROW 52020, N'O linie corectată nu este a facturii.', 1;

    UPDATE l SET CustomerItemCode = c.CustomerItemCode
    FROM sales.SalesInvoiceLine AS l JOIN @Changes AS c ON c.LineId = l.Id;
    UPDATE sales.SalesInvoice SET BuyerReference = NULLIF(LTRIM(RTRIM(@BuyerReference)), N''), ModifiedAt = sysutcdatetime(), ModifiedBy = @UserId
    WHERE Id = @InvoiceId;
    SELECT RowVersion FROM sales.SalesInvoice WHERE Id = @InvoiceId;
END;
