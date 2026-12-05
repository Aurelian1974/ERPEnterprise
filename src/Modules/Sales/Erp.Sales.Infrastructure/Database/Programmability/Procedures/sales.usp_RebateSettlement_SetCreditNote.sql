CREATE OR ALTER PROCEDURE sales.usp_RebateSettlement_SetCreditNote
    @CompanyId    int,
    @Id           bigint,
    @CreditNoteId bigint,
    @RowVersion   binary(8)
AS
BEGIN
    -- Leaga nota de reducere FS-RED de decontul ei (V6 3.5), in tranzactia apelantului: decontul aprobat trece in „Nota emisa”, iar nota isi tine
    -- decontul. Lipsa (52020); versiune diferita (52017); decont neaprobat sau cu nota deja emisa (52731); decont fara rabat de acordat (52117).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8), @Status tinyint, @ToGrant decimal(19,2);
    SELECT @Current = RowVersion, @Status = [Status], @ToGrant = ToGrant
    FROM sales.RebateSettlement WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Decontul de rabat nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Decontul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 2
        THROW 52731, N'Nota de reducere se emite o singură dată, din decontul aprobat.', 1;
    IF @ToGrant <= 0
        THROW 52117, N'Decontul nu are rabat de acordat.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.SalesInvoice WHERE Id = @CreditNoteId AND CompanyId = @CompanyId AND CreditKind = 5)
        THROW 52018, N'Nota de reducere a decontului nu există.', 1;

    UPDATE sales.RebateSettlement SET [Status] = 3, CreditNoteId = @CreditNoteId WHERE Id = @Id;
    UPDATE sales.SalesInvoice SET RebateSettlementId = @Id WHERE Id = @CreditNoteId;

    -- Versiunea noua a notei, pentru apelant.
    SELECT RowVersion FROM sales.SalesInvoice WHERE Id = @CreditNoteId;
END;
