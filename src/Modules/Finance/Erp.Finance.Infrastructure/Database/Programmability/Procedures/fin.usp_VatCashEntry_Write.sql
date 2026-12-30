CREATE OR ALTER PROCEDURE fin.usp_VatCashEntry_Write
    @CompanyId int,
    @Rows      fin.VatCashEntryList READONLY,
    @UserId    int
AS
BEGIN
    -- Randurile de TVA la incasare devenit exigibil pe cote (F3 3.7, R207), socotite in C# (SP-13) in aceeasi tranzactie: de CollectionVatLedger, din
    -- fin.usp_OpenItemVat_State, iar la partea unei note pe mai multe facturi care scade o factura fara cote (R160, R161), de ProportionalCreditVat, din
    -- fin.usp_OpenItemVat_ProportionalNotes. Fara tranzactie sumele ar veni dintr-o stare neblocata, deci apelul e refuzat (51424, SP-03).
    -- AllocationId lipseste la inregistrarea notei de credit; la desfacere (IsReversal = 1) e alocarea desfacuta, si pe randurile notelor.
    -- Partida si alocarea sunt ale firmei, altfel 51021 (SP-25). Side = rolul partidei (Role): 1 = client (TVA colectat), 2 = furnizor (TVA deductibil).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 51424, N'fin.usp_VatCashEntry_Write se apelează doar în tranzacția documentului.', 1;

    IF EXISTS (SELECT 1 FROM @Rows AS i WHERE NOT EXISTS (SELECT 1 FROM fin.OpenItem AS o WHERE o.Id = i.OpenItemId AND o.CompanyId = @CompanyId))
        THROW 51021, N'Partida nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Rows AS i
               WHERE i.AllocationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fin.Allocation AS a WHERE a.Id = i.AllocationId AND a.CompanyId = @CompanyId))
        THROW 51021, N'Alocarea nu există în firma curentă.', 1;

    INSERT INTO fin.VatCashEntry (CompanyId, OpenItemId, AllocationId, Side, ExigibilityDate, BaseAmountRon, VatAmountRon, IsReversal, OperationTypeCode, VatRateCode,
        VatRatePercent, InvoiceVatRon, CreatedBy)
    SELECT @CompanyId, i.OpenItemId, i.AllocationId, o.Role, i.ExigibilityDate, i.BaseRon, i.VatOnCollectionRon, i.IsReversal, i.OperationTypeCode, i.VatRateCode,
        i.VatRatePercent, i.VatRon, @UserId
    FROM @Rows AS i JOIN fin.OpenItem AS o ON o.Id = i.OpenItemId;
END;
