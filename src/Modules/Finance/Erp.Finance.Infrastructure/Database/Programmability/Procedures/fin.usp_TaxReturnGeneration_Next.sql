CREATE OR ALTER PROCEDURE fin.usp_TaxReturnGeneration_Next
    @Take  int = 10
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Cererile de generare din coada (C4.5b), pentru jobul din Worker, in ordinea cererii, din toate firmele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (@Take) g.Id, g.CompanyId, g.ReturnId, g.RequestedBy, g.ReturnVersion
    FROM fin.TaxReturnGeneration AS g
    WHERE g.Status = 1
    ORDER BY g.Id;
END;
