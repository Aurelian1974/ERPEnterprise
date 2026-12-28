CREATE OR ALTER PROCEDURE fin.usp_CashAdvance_MarkOverdue
    @Today  date,
    @UserId int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Jobul zilnic al avansurilor (F1 3.5 si 4.4 pasul 6): avansurile acordate sau decontate partial cu termenul trecut devin Depasit.
    -- Intoarce avansurile marcate (pentru jurnal si, cu fluxul 4.7 din Nucleu, notificari).
    -- Cifrele (SP-29): CashAdvance.Status 1 = acordat, 2 = decontat partial, 4 = depasit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.CashAdvance
    SET Status = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id, inserted.CompanyId, inserted.EmployeeId, inserted.Balance, inserted.SettlementDueDate
    WHERE Status IN (1, 2) AND SettlementDueDate < @Today AND Balance > 0;
END;
