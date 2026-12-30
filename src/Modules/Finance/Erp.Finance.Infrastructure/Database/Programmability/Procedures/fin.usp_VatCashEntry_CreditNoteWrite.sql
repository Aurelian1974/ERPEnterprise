CREATE OR ALTER PROCEDURE fin.usp_VatCashEntry_CreditNoteWrite
    @CompanyId      int,
    @CreditNoteId   bigint,
    @BaseAmountRon  decimal(19,2),
    @VatAmountRon   decimal(19,2),
    @UserId         int,
    @AllocationId   bigint = NULL,
    @UndoneOn       date = NULL
AS
BEGIN
    -- Randul TVA-ului devenit exigibil al unei note de credit cu TVA la incasare fara randuri pe cote (R130; negativ, sau pozitiv la factura cu TVA negativ, R131),
    -- socotit in C# de ProportionalCreditVat (SP-13) din fin.usp_OpenItemVat_ProportionalNotes, in aceeasi tranzactie (fara ea: 51424, SP-03): pe partida notei, fara alocare, la data ei
    -- contabila. Al doilea rand al aceleiasi note nu se scrie (idempotent). Partea unei note pe mai multe facturi isi scrie randurile pe cotele liniilor ei, cu
    -- fin.usp_VatCashEntry_Write (R160). Cu sumele 0, la nota furnizorului care ia exact tot neexigibilul ramas (TakesLastPending, R209), randul exista numai pentru evenimentul
    -- lui, care cere recalcularea registrului.
    -- Cu @AllocationId (R161): desfacerea acelei alocari a facturii (a firmei, altfel 51021, SP-25) a schimbat ce era exigibil din nota, iar randul e diferenta,
    -- marcata ca desfacere, la data @UndoneOn. Intoarce randul scris, in forma randurilor de TVA la incasare ale alocarilor.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit; Side = rolul partidei (Role): 1 = client (TVA colectat), 2 = furnizor (TVA deductibil).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 51424, N'fin.usp_VatCashEntry_CreditNoteWrite se apelează doar în tranzacția documentului.', 1;

    IF @AllocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fin.Allocation AS a WHERE a.Id = @AllocationId AND a.CompanyId = @CompanyId)
        THROW 51021, N'Alocarea nu există în firma curentă.', 1;

    DECLARE @Out TABLE (OpenItemId bigint, Side tinyint, ExigibilityDate date, BaseAmountRon decimal(19,2), VatAmountRon decimal(19,2), IsReversal bit);
    INSERT INTO fin.VatCashEntry (CompanyId, OpenItemId, AllocationId, Side, ExigibilityDate, BaseAmountRon, VatAmountRon, IsReversal, CreatedBy)
    OUTPUT inserted.OpenItemId, inserted.Side, inserted.ExigibilityDate, inserted.BaseAmountRon, inserted.VatAmountRon, inserted.IsReversal INTO @Out
    SELECT c.CompanyId, c.Id, @AllocationId, c.Role, ISNULL(@UndoneOn, c.AccountingDate), @BaseAmountRon, @VatAmountRon, CASE WHEN @AllocationId IS NULL THEN 0 ELSE 1 END, @UserId
    FROM fin.OpenItem AS c
    WHERE c.Id = @CreditNoteId AND c.CompanyId = @CompanyId AND c.Kind = 2 AND c.IsVatOnCollection = 1
      AND (@AllocationId IS NOT NULL OR NOT EXISTS (SELECT 1 FROM fin.VatCashEntry AS e WHERE e.OpenItemId = c.Id AND e.AllocationId IS NULL));

    SELECT v.OpenItemId, o.SourceDocumentType, o.SourceDocumentId, v.Side, v.ExigibilityDate, v.BaseAmountRon, v.VatAmountRon, v.IsReversal,
        o.PartnerId
    FROM @Out AS v JOIN fin.OpenItem AS o ON o.Id = v.OpenItemId;
END;
