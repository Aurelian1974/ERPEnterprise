CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_SetStatus
    @CompanyId int,
    @Id        bigint,
    @Status    tinyint,
    @Reason    nvarchar(500) = NULL,
    @InvoiceId bigint = NULL,
    @ActorId   int
AS
BEGIN
    -- Schimbarea starii unui element (02.04, A5 4.1 pasii 5–8): 4 inregistrat (cu factura creata sau legata: factura primeste EInvoiceStatus 4 si indexul SPV), 8 ignorat sau
    -- 9 respins comercial (cu motiv), 3 inapoi „Gata” (factura lui stornata intern sau anulata, A5 4.11). Elementul ignorat ramane (regula 6). Starea nepotrivita: 53403;
    -- motivul lipsa: 53016; factura altei firme sau a altui furnizor: 53017 (factura validata a unui furnizor unit cu cel al
    -- elementului e a aceluiasi furnizor, core.fn_PartnerMembers, NUCLEU §7, R313).
    -- Celelalte cifre (SP-29): starile elementului 1 = nou, 2 = potrivit partial, 3 = gata; SupplierInvoice.[Status] 9 = anulata; EInvoiceStatus 4 = primita din SPV.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current tinyint, @PartnerId int, @IndexNo nvarchar(40);
    SELECT @Current = [Status], @PartnerId = PartnerId, @IndexNo = SpvIndexNo
    FROM purch.EInvoiceInboxItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 53017, N'Elementul din inbox nu există.', 1;

    SET @Reason = NULLIF(LTRIM(RTRIM(@Reason)), N'');
    IF @Status IN (8, 9) AND @Reason IS NULL
        THROW 53016, N'Ignorarea sau respingerea unui element cere motivul.', 1;
    IF (@Status IN (4, 8, 9) AND @Current NOT IN (1, 2, 3)) OR (@Status = 3 AND @Current <> 4) OR @Status NOT IN (3, 4, 8, 9)
        THROW 53403, N'Elementul din inbox nu mai poate trece în această stare.', 1;

    IF @Status = 4
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoice WITH (UPDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId AND [Status] <> 9
                         AND PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m))
            THROW 53017, N'Factura nu există sau nu este a furnizorului elementului.', 1;
        UPDATE purch.SupplierInvoice SET EInvoiceStatus = 4, EInvoiceIndexNo = @IndexNo WHERE Id = @InvoiceId;
    END;

    UPDATE purch.EInvoiceInboxItem
    SET [Status] = @Status, StatusReason = CASE WHEN @Status IN (8, 9) THEN @Reason ELSE StatusReason END,
        InvoiceId = CASE WHEN @Status = 4 THEN @InvoiceId ELSE NULL END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.EInvoiceInboxItem', @DocumentId = @Id,
        @FromStatus = @Current, @ToStatus = @Status, @Reason = @Reason, @UserId = @ActorId;
END;
