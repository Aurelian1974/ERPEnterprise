CREATE OR ALTER PROCEDURE fin.usp_VatRegister_Summary
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Datele D300 ale unei perioade (C4 3.4): registrul de TVA exigibil in perioada, pe sens (Direction: 1 vanzari, 2 cumparari) si tip de operatiune, cu TVA-ul deductibil (dupa
    -- dreptul de deducere al tipului si procentul de deducere al randului; la factura de furnizor, TVA-ul dedus scris pe rand, egal cu cel din nota, oricare ar fi
    -- tipul, R209) si partea nedeductibila dupa pro-rata (C4.3b); apoi amprenta datelor (C4 3.3: generarea verifica ca nu s-au schimbat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.Direction, v.OperationTypeCode, ISNULL(t.Name, v.OperationTypeCode) AS Name, SUM(v.BaseRon) AS BaseRon, SUM(v.VatRon) AS VatRon,
        SUM(CASE WHEN v.DeductibleVatRon IS NOT NULL AND v.IsProrata = 0 THEN v.DeductibleVatRon ELSE ROUND(d.VatRon * v.DeductionPercent / 100, 2) END) AS DeductibleRon,
        SUM(CASE WHEN v.IsProrata = 1 THEN d.VatRon - ROUND(d.VatRon * v.DeductionPercent / 100, 2) ELSE 0 END) AS ProrataRon
    FROM fin.VatEntry AS v
    OUTER APPLY (SELECT TOP (1) o.Name, o.IsDeductible FROM fin.VatOperationType AS o WHERE o.Code = v.OperationTypeCode ORDER BY o.ValidFrom DESC) AS t
    CROSS APPLY (SELECT COALESCE(v.DeductibleVatRon, CASE WHEN ISNULL(t.IsDeductible, 1) = 1 THEN v.VatRon ELSE 0 END) AS VatRon) AS d
    WHERE v.CompanyId = @CompanyId AND v.ExigibilityDate BETWEEN @From AND @To
    GROUP BY v.Direction, v.OperationTypeCode, t.Name
    ORDER BY v.Direction, v.OperationTypeCode;

    SELECT ISNULL(CHECKSUM_AGG(CHECKSUM(Id, BaseRon, VatRon, OperationTypeCode)), 0) AS Hash, COUNT(*) AS Rows
    FROM fin.VatEntry WHERE CompanyId = @CompanyId AND ExigibilityDate BETWEEN @From AND @To;
END;
