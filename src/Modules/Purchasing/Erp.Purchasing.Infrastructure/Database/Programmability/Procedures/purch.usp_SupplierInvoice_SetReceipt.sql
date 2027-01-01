CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SetReceipt
    @CompanyId int,
    @Id        bigint,
    @ReceiptId bigint,
    @UserId    int
AS
BEGIN
    -- NIR-ul facturii cu receptie (FF-REC; 02.04, A5 4.3, R313), scris in tranzactia validarii ei. Factura trebuie sa fie validata ([Status] = 3), pe tranzactia cu
    -- receptie si fara alt NIR, iar NIR-ul sa fie validat ([Status] = 3), al aceleiasi firme si al aceluiasi furnizor; altfel 53017. Intoarce versiunea noua a facturii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE i
    SET ReceiptId = r.Id, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM purch.SupplierInvoice AS i
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId AND t.Behavior = 'SupplierInvoice.WithReceipt'
    JOIN purch.GoodsReceipt AS r ON r.Id = @ReceiptId AND r.CompanyId = @CompanyId AND r.PartnerId = i.PartnerId AND r.[Status] = 3
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId AND i.[Status] = 3 AND i.ReceiptId IS NULL;
    IF @@ROWCOUNT = 0
        THROW 53017, N'Factura cu recepție sau NIR-ul ei nu există ori nu mai sunt validate.', 1;

    SELECT RowVersion FROM purch.SupplierInvoice WHERE Id = @Id;
END;
