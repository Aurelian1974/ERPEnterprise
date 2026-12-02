CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_DecideMatch
    @CompanyId    int,
    @InvoiceId    bigint,
    @MatchId      bigint,
    @Decision     tinyint,
    @Reason       nvarchar(500) = NULL,
    @LandedCostId int = NULL,
    @ActorId      int
AS
BEGIN
    -- Decizia pe o diferenta a facturii validate (02.04, A5 4.4, a5-02): 1 acceptata, 2 nota de credit ceruta, 3 corectata prin alt document. Doar diferentele de
    -- cantitate si de pret (rezultatul 3 sau 4), o singura data. Recalculeaza MatchStatus (3 cat timp ramane o diferenta nedecisa, altfel 4) si il intoarce.
    -- Factura care nu e validata sau diferenta deja decisa: 53403; potrivirea lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint;
    SELECT @Status = [Status] FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Factura nu există.', 1;
    IF @Status <> 3
        THROW 53403, N'Diferențele se decid pe factura validată.', 1;
    IF @Decision NOT IN (1, 2, 3)
        THROW 53016, N'Decizia nu este validă.', 1;

    DECLARE @Result tinyint, @Decided tinyint;
    SELECT @Result = m.Result, @Decided = m.Decision
    FROM purch.SupplierInvoiceMatch AS m WITH (UPDLOCK, HOLDLOCK)
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
    WHERE m.Id = @MatchId AND l.InvoiceId = @InvoiceId;
    IF @Result IS NULL
        THROW 53017, N'Diferența nu există pe această factură.', 1;
    IF @Result NOT IN (3, 4) OR @Decided IS NOT NULL
        THROW 53403, N'Diferența nu mai așteaptă o decizie.', 1;

    UPDATE purch.SupplierInvoiceMatch
    SET Decision = @Decision, Reason = NULLIF(LTRIM(RTRIM(@Reason)), N''), DecidedBy = @ActorId, DecidedAt = SYSUTCDATETIME(), LandedCostId = @LandedCostId
    WHERE Id = @MatchId;

    DECLARE @MatchStatus tinyint = CASE WHEN EXISTS (SELECT 1 FROM purch.SupplierInvoiceMatch AS m JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
                                                     WHERE l.InvoiceId = @InvoiceId AND m.Result IN (3, 4) AND m.Decision IS NULL) THEN 3 ELSE 4 END;
    UPDATE purch.SupplierInvoice SET MatchStatus = @MatchStatus, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @InvoiceId;
    SELECT @MatchStatus;
END;
