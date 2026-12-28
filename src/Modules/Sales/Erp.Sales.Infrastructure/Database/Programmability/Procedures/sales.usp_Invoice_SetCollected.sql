CREATE OR ALTER PROCEDURE sales.usp_Invoice_SetCollected
    @CompanyId   int,
    @Items       sales.InvoiceCollectedList READONLY,
    @OnlyMissing bit
AS
BEGIN
    -- Suma incasata a facturilor (cea alocata in Finante, in moneda facturii) si starea care vine din ea (02.03, V5 3.1): Incasata cand acopera totalul,
    -- altfel Validata. Suma e cea intreaga, nu o diferenta, deci repetarea si ordinea mesajelor nu conteaza; consumatorul o citeste dupa ce a blocat factura.
    -- @OnlyMissing = 1 (jobul zilnic): numai facturile inca neverificate (CollectedAmount NULL), ca sa nu calce peste o suma scrisa intre timp de consumator.
    -- Facturile se cauta dupa cheie (FORCESEEK): planul facut pentru un lot al jobului ar putea parcurge tabela, iar mesajul unei facturi ar astepta dupa altele.
    -- Ciornele, notele de credit si facturile stornate isi pastreaza starea. ModifiedAt se scrie numai cand se schimba starea; ModifiedBy ramane al ultimului
    -- utilizator, fiindca trecerea o face programul. Intoarce numarul facturilor trecute in Incasata.
    -- SalesInvoice.Status: 3 validata, 4 incasata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Written TABLE (OldStatus tinyint NOT NULL, NewStatus tinyint NOT NULL);

    UPDATE i
    SET CollectedAmount = x.CollectedAmount,
        [Status] = s.NewStatus,
        ModifiedAt = CASE WHEN s.NewStatus <> i.[Status] THEN SYSUTCDATETIME() ELSE i.ModifiedAt END
    OUTPUT deleted.[Status], inserted.[Status] INTO @Written (OldStatus, NewStatus)
    FROM @Items AS x JOIN sales.SalesInvoice AS i WITH (FORCESEEK (PK_SalesInvoice (Id))) ON i.Id = x.InvoiceId
    CROSS APPLY (SELECT CASE WHEN i.IsReversal = 1 OR i.[Status] NOT IN (3, 4) THEN i.[Status]
                             WHEN i.TotalAmount > 0 AND x.CollectedAmount >= i.TotalAmount THEN 4
                             ELSE 3 END AS NewStatus) AS s
    WHERE i.CompanyId = @CompanyId AND (@OnlyMissing = 0 OR i.CollectedAmount IS NULL);

    SELECT COUNT(*) FROM @Written WHERE OldStatus = 3 AND NewStatus = 4;
END;
GO
