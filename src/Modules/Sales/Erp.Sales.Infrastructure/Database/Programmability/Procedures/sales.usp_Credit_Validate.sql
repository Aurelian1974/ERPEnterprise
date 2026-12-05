CREATE OR ALTER PROCEDURE sales.usp_Credit_Validate
    @CompanyId int,
    @Id        bigint,
    @UserId    int
AS
BEGIN
    -- Partea notei de credit din validarea facturii (02.03, V6 3.3, 3.4, 3.8), in tranzactia comenzii aplicatiei, dupa sales.usp_Invoice_Validate:
    -- verificarile de creditare sub blocarea facturilor initiale (52720–52722, 52725); aprobarea — nota peste plafonul celui care o valideaza trebuie sa fie
    -- aprobata (52723; nota din retur nu cere aprobare); storno integral (CreditKind 1) trece factura initiala in Stornata si redeschide avizele ei inchise
    -- (Livrat sau Validat), ca sa redevina de facturat; returul notei FS-RC trebuie sa fie verificat (52711) si trece in Inchis. Intoarce avizele redeschise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Kind tinyint, @Reversed bigint, @ReturnId bigint, @Approval tinyint, @Net decimal(19,4);
    SELECT @Kind = CreditKind, @Reversed = ReversedInvoiceId, @ReturnId = CustomerReturnId, @Approval = ApprovalStatus, @Net = ABS(NetAmountRon)
    FROM sales.SalesInvoice WHERE Id = @Id AND CompanyId = @CompanyId AND IsReversal = 1;
    IF @Kind IS NULL
        THROW 52020, N'Nota de credit nu există în firmă.', 1;

    -- Nota tocmai validata are deja starea 3: verificarea o numara o singura data.
    EXEC sales.usp_Credit_Check @CompanyId = @CompanyId, @Id = @Id;

    IF @Kind <> 3 AND ISNULL(@Approval, 0) <> 2
    BEGIN
        DECLARE @Plan TABLE (RequiredLevel tinyint NULL, ApproverLevel tinyint NULL);
        INSERT INTO @Plan EXEC sales.usp_Credit_ApprovalPlan @CompanyId = @CompanyId, @UserId = @UserId, @NetAmountRon = @Net;
        IF @Approval IN (1, 3) OR (SELECT RequiredLevel FROM @Plan) IS NOT NULL
            THROW 52723, N'Nota de credit depășește plafonul dumneavoastră; cereți aprobarea înainte de validare.', 1;
    END;

    DECLARE @Reopened TABLE (Id bigint PRIMARY KEY);
    IF @Kind = 1
    BEGIN
        IF @Reversed IS NULL
            THROW 52725, N'Storno integral are factura stornată.', 1;
        UPDATE sales.SalesInvoice SET [Status] = 8, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Reversed AND [Status] IN (3, 4);
        IF @@ROWCOUNT = 0
            THROW 52721, N'Factura stornată nu mai este validată.', 1;

        UPDATE d SET [Status] = CASE WHEN d.DeliveredAt IS NOT NULL THEN 7 ELSE 3 END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        OUTPUT inserted.Id INTO @Reopened (Id)
        FROM sales.SalesDeliveryNote AS d
        WHERE d.IsInvoiceDelivery = 0 AND d.[Status] = 4
          AND d.Id IN (SELECT dl.DeliveryNoteId FROM sales.SalesInvoiceLine AS l JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = l.DeliveryNoteLineId
                       WHERE l.InvoiceId = @Reversed);
    END;

    IF @ReturnId IS NOT NULL
    BEGIN
        UPDATE sales.CustomerReturn SET [Status] = 4, CreditNoteId = @Id, ClosedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @ReturnId AND CompanyId = @CompanyId AND [Status] = 5;
        IF @@ROWCOUNT = 0
            THROW 52711, N'Returul are linii fără decizie de calitate; nota de credit se emite după decizii.', 1;
    END;

    SELECT RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
    SELECT Id FROM @Reopened;
END;
