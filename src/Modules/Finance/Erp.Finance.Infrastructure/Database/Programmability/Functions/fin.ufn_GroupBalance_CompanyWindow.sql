CREATE OR ALTER FUNCTION fin.ufn_GroupBalance_CompanyWindow (@ChartId int, @Year smallint, @Month tinyint)
RETURNS TABLE
AS
RETURN
    -- Fereastra fiecarei firme a planului alternativ pentru balanta de grup (C5 3.7, 4.5; C5.4b): de la inceputul anului financiar al firmei care
    -- contine sfarsitul lunii alese pana la luna aleasa, pe chei an * 12 + luna. Firma fara an financiar definit la acea data foloseste anul
    -- calendaristic (ca inainte). Asa soldurile de bilant includ nota de deschidere a anului firmei, iar o firma cu an financiar diferit de cel
    -- calendaristic nu amesteca doi ani financiari.
    SELECT c.CompanyId,
        ISNULL(YEAR(fy.StartDate), @Year) AS FromYear,
        ISNULL(YEAR(fy.StartDate) * 12 + MONTH(fy.StartDate), @Year * 12 + 1) AS FromKey,
        @Year * 12 + @Month AS ToKey
    FROM fin.ChartOfAccountsCompany AS c
    OUTER APPLY (SELECT TOP (1) f.StartDate FROM fin.FiscalYear AS f
                 WHERE f.CompanyId = c.CompanyId AND f.StartDate <= EOMONTH(DATEFROMPARTS(@Year, @Month, 1)) AND f.EndDate >= EOMONTH(DATEFROMPARTS(@Year, @Month, 1))
                 ORDER BY f.StartDate DESC) AS fy
    WHERE c.ChartId = @ChartId;
