CREATE OR ALTER PROCEDURE fin.usp_GlAccount_TaxTreatments
    @CompanyId  int
AS
BEGIN
    -- Conturile planului statutar cu tratament fiscal special (macheta c4-05, C4.7b): nedeductibile, protocol, neimpozabile, sociale,
    -- sponsorizari; conturile comune si cele proprii firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT a.Id, a.Code, a.Name, a.TaxTreatment, a.RowVersion
    FROM fin.GlAccount AS a
    JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1
    WHERE a.TaxTreatment <> 1 AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId) AND LEFT(a.Code, 1) IN (N'6', N'7')
    ORDER BY a.Code;
END;
