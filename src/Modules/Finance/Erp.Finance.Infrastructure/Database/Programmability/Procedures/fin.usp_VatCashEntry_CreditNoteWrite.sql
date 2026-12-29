CREATE OR ALTER PROCEDURE fin.usp_VatCashEntry_CreditNoteWrite
    @CompanyId      int,
    @CreditNoteId   bigint,
    @BaseAmountRon  decimal(19,2),
    @VatAmountRon   decimal(19,2),
    @UserId         int
AS
BEGIN
    -- Randul TVA-ului devenit exigibil al unei note de credit cu TVA la incasare (R130; negativ, sau pozitiv la factura cu TVA negativ, R131), calculat de fin.usp_VatCashEntry_CreditNote si
    -- rotunjit in C# (SP-13), in aceeasi tranzactie: pe partida notei, fara alocare, la data ei contabila. Al doilea rand al aceleiasi note nu se
    -- scrie (idempotent). Cu sumele 0, la nota furnizorului care ia exact tot neexigibilul ramas (TakesLastPending, R209), randul exista numai pentru evenimentul
    -- lui, care cere recalcularea registrului. Intoarce randul scris, in forma randurilor de TVA la incasare ale alocarilor.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit; Side = rolul partidei (Role): 1 = client (TVA colectat), 2 = furnizor (TVA deductibil).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Out TABLE (Id bigint, OpenItemId bigint, Side tinyint, ExigibilityDate date, BaseAmountRon decimal(19,2), VatAmountRon decimal(19,2));
    INSERT INTO fin.VatCashEntry (CompanyId, OpenItemId, AllocationId, Side, ExigibilityDate, BaseAmountRon, VatAmountRon, IsReversal, CreatedBy)
    OUTPUT inserted.Id, inserted.OpenItemId, inserted.Side, inserted.ExigibilityDate, inserted.BaseAmountRon, inserted.VatAmountRon INTO @Out
    SELECT c.CompanyId, c.Id, NULL, c.Role, c.AccountingDate, @BaseAmountRon, @VatAmountRon, 0, @UserId
    FROM fin.OpenItem AS c
    WHERE c.Id = @CreditNoteId AND c.CompanyId = @CompanyId AND c.Kind = 2 AND c.IsVatOnCollection = 1
      AND NOT EXISTS (SELECT 1 FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id AND e.AllocationId IS NULL);

    SELECT v.Id, v.OpenItemId, o.SourceDocumentType, o.SourceDocumentId, v.Side, v.ExigibilityDate, v.BaseAmountRon, v.VatAmountRon, CAST(0 AS bit) AS IsReversal,
        o.PartnerId
    FROM @Out AS v JOIN fin.OpenItem AS o ON o.Id = v.OpenItemId;
END;
